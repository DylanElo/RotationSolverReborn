using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

internal static class CompiledReaderCheck
{
	internal static void Run(string path, Action<bool, string> require)
	{
		using var stream = File.OpenRead(path);
		using var pe = new PEReader(stream);
		var md = pe.GetMetadataReader();
		TypeDefinitionHandle Type(string name) => md.TypeDefinitions.Single(h =>
		{
			var t = md.GetTypeDefinition(h);
			return md.GetString(t.Namespace) == "RotationSolver.Integrations.IPC" && md.GetString(t.Name) == name;
		});
		var reader = Type("BmrPlanOccurrenceObservationReader");
		var boundary = Type("BmrPlanOccurrenceObservationBoundary");
		MethodDefinitionHandle Method(TypeDefinitionHandle t, string name) => md.GetTypeDefinition(t).GetMethods()
			.Single(h => md.GetString(md.GetMethodDefinition(h).Name) == name);
		var read = Method(reader, "Read");
		var isCurrent = Method(reader, "IsCurrent");
		var fetch = Method(reader, "Fetch");
		var readBoundary = Method(boundary, "Read");
		var currentBoundary = Method(boundary, "IsCurrent");
		var ops = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!)
			.ToDictionary(op => (ushort)op.Value);
		IEnumerable<(OpCode Op, int Token)> Operands(MethodDefinitionHandle h)
		{
			var rva = md.GetMethodDefinition(h).RelativeVirtualAddress;
			if (rva == 0) yield break;
			var il = pe.GetMethodBody(rva).GetILBytes()!;
			for (int i = 0; i < il.Length;)
			{
				ushort code = il[i++];
				if (code == 0xFE) code = (ushort)(0xFE00 | il[i++]);
				var op = ops[code];
				if (op.OperandType is OperandType.InlineMethod or OperandType.InlineString)
					yield return (op, BitConverter.ToInt32(il, i));
				i += op.OperandType switch
				{
					OperandType.InlineNone => 0, OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
					OperandType.InlineVar => 2, OperandType.InlineI8 or OperandType.InlineR => 8,
					OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i), _ => 4,
				};
			}
		}
		EntityHandle Unwrap(EntityHandle h) => h.Kind == HandleKind.MethodSpecification
			? Unwrap(md.GetMethodSpecification((MethodSpecificationHandle)h).Method) : h;
		IEnumerable<EntityHandle> Calls(MethodDefinitionHandle h) => Operands(h).Where(o => o.Op.OperandType == OperandType.InlineMethod)
			.Select(o => Unwrap(MetadataTokens.EntityHandle(o.Token)));
		string MethodName(EntityHandle h) => h.Kind switch
		{
			HandleKind.MethodDefinition => md.GetString(md.GetMethodDefinition((MethodDefinitionHandle)h).Name),
			HandleKind.MemberReference => md.GetString(md.GetMemberReference((MemberReferenceHandle)h).Name),
			_ => "",
		};
		require(Calls(read).Contains((EntityHandle)readBoundary) && Calls(read).Contains((EntityHandle)fetch),
			"compiled optional reader delegates transport and validation to the tested boundary");
		require(Calls(isCurrent).Contains((EntityHandle)currentBoundary), "compiled receipt freshness uses tested boundary");
		require(Operands(fetch).Any(o => o.Op == OpCodes.Ldstr &&
			md.GetUserString(MetadataTokens.UserStringHandle(o.Token & 0xffffff)) == "BossModReborn.Plan.GetOccurrenceObservationV1")
			&& Calls(fetch).Any(h => MethodName(h) == "GetIpcSubscriber") && Calls(fetch).Any(h => MethodName(h) == "get_HasFunction") && Calls(fetch).Any(h => MethodName(h) == "InvokeFunc"),
			"compiled transport references exact versioned endpoint");
		require(!md.GetTypeDefinition(reader).GetMethods().Any(h => md.GetString(md.GetMethodDefinition(h).Name) == ".cctor"),
			"optional reader has no eager static IPC binding");
		var readerMethods = md.GetTypeDefinition(reader).GetMethods().Select(h => (EntityHandle)h).ToHashSet();
		var boundaryMethods = new HashSet<EntityHandle> { readBoundary, currentBoundary, Method(boundary, ".ctor") };
		require(!md.MethodDefinitions.Any(h => md.GetMethodDefinition(h).GetDeclaringType() != reader
			&& md.GetMethodDefinition(h).GetDeclaringType() != boundary && Calls(h).Any(boundaryMethods.Contains)),
			"compiled validation boundary has no direct external callers");
		require(!md.MethodDefinitions.Any(h => md.GetMethodDefinition(h).GetDeclaringType() != reader && Calls(h).Any(readerMethods.Contains)),
			"compiled plugin has no external callers of optional plan occurrence reader");
	}
}
