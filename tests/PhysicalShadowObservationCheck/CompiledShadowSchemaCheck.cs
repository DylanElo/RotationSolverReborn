using System.Collections.Immutable;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Metadata-only inspection of the actual tested DLL: no Assembly.Load, plugin initialization,
// game services or native calls. Includes closed generic TypeSpec/member ref signatures, not
// just MethodDefinition calls. Reflection strings/dynamic invocations are outside this IL check.
internal static class CompiledShadowSchemaCheck
{
    private const string SchemaNamespace = "RotationSolver.Engine.Helpers";
    private static readonly Dictionary<ushort, OpCode> Ops = typeof(OpCodes).GetFields()
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(op => (ushort)op.Value);

    internal sealed record Result(string[] MissingTypes, int RootTypes, bool RingStaticInitializer, string[] ExternalReferences);

    internal static Result Inspect(Stream stream, IReadOnlySet<string> expectedNames)
    {
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        if (!pe.HasMetadata) throw new BadImageFormatException("Expected managed plugin DLL");
        var md = pe.GetMetadataReader();
        string Simple(string name) => name.Split('`')[0];
        var roots = md.TypeDefinitions.Where(h =>
        {
            var t = md.GetTypeDefinition(h);
            return md.GetString(t.Namespace) == SchemaNamespace && expectedNames.Contains(Simple(md.GetString(t.Name)));
        }).ToHashSet();
        var found = roots.Select(h => Simple(md.GetString(md.GetTypeDefinition(h).Name))).ToHashSet(StringComparer.Ordinal);
        var missing = expectedNames.Where(n => !found.Contains(n)).Order().ToArray();
        // Compiler-generated nested implementation types are inside the same dormant component.
        bool IsShadow(TypeDefinitionHandle h)
        {
            for (var current = h; !current.IsNil; current = md.GetTypeDefinition(current).GetDeclaringType())
                if (roots.Contains(current)) return true;
            return false;
        }
        var provider = new SignatureRefs(IsShadow, expectedNames);
        bool TypeRef(EntityHandle h) => h.Kind switch
        {
            HandleKind.TypeDefinition => provider.GetTypeFromDefinition(md, (TypeDefinitionHandle)h, 0),
            HandleKind.TypeReference => provider.GetTypeFromReference(md, (TypeReferenceHandle)h, 0),
            HandleKind.TypeSpecification => provider.GetTypeFromSpecification(md, null, (TypeSpecificationHandle)h, 0),
            _ => false,
        };
        bool Refers(EntityHandle h)
        {
            if (h.IsNil) return false;
            switch (h.Kind)
            {
                case HandleKind.TypeDefinition:
                case HandleKind.TypeReference:
                case HandleKind.TypeSpecification:
                    return TypeRef(h);
                case HandleKind.MethodDefinition:
                    var method = md.GetMethodDefinition((MethodDefinitionHandle)h);
                    return IsShadow(method.GetDeclaringType())
                        || SignatureRefs.Has(method.DecodeSignature(provider, null));
                case HandleKind.FieldDefinition:
                    var field = md.GetFieldDefinition((FieldDefinitionHandle)h);
                    return IsShadow(field.GetDeclaringType()) || field.DecodeSignature(provider, null);
                case HandleKind.MemberReference:
                    var member = md.GetMemberReference((MemberReferenceHandle)h);
                    return Refers(member.Parent) || (member.GetKind() == MemberReferenceKind.Method
                        ? SignatureRefs.Has(member.DecodeMethodSignature(provider, null))
                        : member.DecodeFieldSignature(provider, null));
                case HandleKind.MethodSpecification:
                    var spec = md.GetMethodSpecification((MethodSpecificationHandle)h);
                    return Refers(spec.Method) || spec.DecodeSignature(provider, null).Any(v => v);
                case HandleKind.StandaloneSignature:
                    var signature = md.GetStandaloneSignature((StandaloneSignatureHandle)h);
                    return signature.GetKind() == StandaloneSignatureKind.LocalVariables
                        ? signature.DecodeLocalSignature(provider, null).Any(v => v)
                        : SignatureRefs.Has(signature.DecodeMethodSignature(provider, null));
                default: return false;
            }
        }
        var references = new List<string>();
        void Record(string where, bool referencesShadow) { if (referencesShadow) references.Add(where); }
        foreach (var handle in md.TypeDefinitions.Where(h => !IsShadow(h)))
        {
            var type = md.GetTypeDefinition(handle);
            var typeName = md.GetString(type.Namespace) + "." + md.GetString(type.Name);
            Record(typeName + " base", Refers(type.BaseType));
            foreach (var i in type.GetInterfaceImplementations())
                Record(typeName + " interface", Refers(md.GetInterfaceImplementation(i).Interface));
            foreach (var f in type.GetFields())
                Record(typeName + "." + md.GetString(md.GetFieldDefinition(f).Name) + " field signature", Refers(f));
            foreach (var m in type.GetMethods())
            {
                var method = md.GetMethodDefinition(m);
                var name = typeName + "." + md.GetString(method.Name);
                Record(name + " method signature", SignatureRefs.Has(method.DecodeSignature(provider, null)));
                if (method.RelativeVirtualAddress == 0) continue;
                var body = pe.GetMethodBody(method.RelativeVirtualAddress);
                Record(name + " locals", Refers(body.LocalSignature));
                foreach (var region in body.ExceptionRegions)
                    if (region.Kind == ExceptionRegionKind.Catch) Record(name + " catch type", Refers(region.CatchType));
                Record(name + " IL reference", Operands(body.GetILBytes()!).Any(Refers));
            }
        }
        var ringStatic = roots.Where(h => md.GetString(md.GetTypeDefinition(h).Name) == "PhysicalShadowObservationRing")
            .Any(h => md.GetTypeDefinition(h).GetMethods().Any(m => md.GetString(md.GetMethodDefinition(m).Name) == ".cctor"));
        return new(missing, roots.Count, ringStatic, references.Distinct().Order().ToArray());
    }

    private static IEnumerable<EntityHandle> Operands(byte[] il)
    {
        for (var i = 0; i < il.Length;)
        {
            ushort code = il[i++];
            if (code == 0xfe) code = (ushort)(0xfe00 | il[i++]);
            var opcode = Ops[code];
            if (opcode.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType
                or OperandType.InlineTok or OperandType.InlineSig)
                yield return MetadataTokens.EntityHandle(BitConverter.ToInt32(il, i));
            i += opcode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                _ => 4,
            };
        }
    }

    private sealed class SignatureRefs(Func<TypeDefinitionHandle, bool> isShadow, IReadOnlySet<string> expected)
        : ISignatureTypeProvider<bool, object?>
    {
        internal static bool Has(MethodSignature<bool> signature) => signature.ReturnType || signature.ParameterTypes.Any(v => v);
        public bool GetArrayType(bool elementType, ArrayShape shape) => elementType;
        public bool GetByReferenceType(bool elementType) => elementType;
        public bool GetFunctionPointerType(MethodSignature<bool> signature) => Has(signature);
        public bool GetGenericInstantiation(bool genericType, ImmutableArray<bool> typeArguments) => genericType || typeArguments.Any(v => v);
        public bool GetGenericMethodParameter(object? genericContext, int index) => false;
        public bool GetGenericTypeParameter(object? genericContext, int index) => false;
        public bool GetModifiedType(bool modifier, bool unmodifiedType, bool isRequired) => modifier || unmodifiedType;
        public bool GetPinnedType(bool elementType) => elementType;
        public bool GetPointerType(bool elementType) => elementType;
        public bool GetPrimitiveType(PrimitiveTypeCode typeCode) => false;
        public bool GetSZArrayType(bool elementType) => elementType;
        public bool GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => isShadow(handle);
        public bool GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var type = reader.GetTypeReference(handle);
            var own = reader.GetString(type.Namespace) == SchemaNamespace
                && expected.Contains(reader.GetString(type.Name).Split('`')[0]);
            return own || (type.ResolutionScope.Kind == HandleKind.TypeReference
                && GetTypeFromReference(reader, (TypeReferenceHandle)type.ResolutionScope, 0));
        }
        public bool GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    }
}
