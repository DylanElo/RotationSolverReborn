using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Runtime.Loader;

// Compiles the production raid buff list against a faked party. Only external state is faked.
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
var file = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "RotationSolver/Rotations/Core/CustomRotation_OtherInfo.cs"))).GetCompilationUnitRoot();
string[] wanted = ["Buffs", "_buffs", "_partyBuffJobMask", "PartyBuffsVersion", "StatusList", "_buffsTick", "_buffJobs", "RadiantFinaleInfo", "JobBuffs", "AddJobBuffs", "StatusType", "StatusInfo"];
var members = wanted.Select(name => file.DescendantNodes().OfType<MemberDeclarationSyntax>().Single(m => m switch
{
    PropertyDeclarationSyntax p => p.Identifier.Text == name,
    MethodDeclarationSyntax f => f.Identifier.Text == name,
    FieldDeclarationSyntax d => d.Declaration.Variables.Any(v => v.Identifier.Text == name),
    BaseTypeDeclarationSyntax t => t.Identifier.Text == name,
    _ => false
}).ToString());
var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Boundary.cs.txt")).Replace("// PRODUCTION MEMBERS", string.Join("\n", members));
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
var compilation = CSharpCompilation.Create("PartyBuffListCompiled", [CSharpSyntaxTree.ParseText(source)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
using var stream = new MemoryStream();
var result = compilation.Emit(stream);
if (!result.Success) { foreach (var d in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) Console.Error.WriteLine(d); return 1; }
stream.Position = 0;
return (int)AssemblyLoadContext.Default.LoadFromStream(stream).GetType("Scenarios")!.GetMethod("Run")!.Invoke(null, null)!;
