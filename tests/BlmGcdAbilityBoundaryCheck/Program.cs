using System.Runtime.Loader;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

if (args.Length != 1) { Console.Error.WriteLine("Supply repository root"); return 2; }
var root = Path.GetFullPath(args[0]);
ClassDeclarationSyntax Parse(string relative, string cls)
{
    var bytes = File.ReadAllBytes(Path.Combine(root, relative));
    Console.WriteLine($"{Path.GetFileName(relative)} SHA256={Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()}");
    return CSharpSyntaxTree.ParseText(System.Text.Encoding.UTF8.GetString(bytes)).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single(x => x.Identifier.Text == cls);
}
var invoke = Parse("RotationSolver/Rotations/Core/CustomRotation_Invoke.cs", "CustomRotation");
var blm = Parse("RotationSolver/Rotations/Magical/BlackMage/BLM_Reborn.cs", "BLM_Reborn");
MethodDeclarationSyntax? Find(ClassDeclarationSyntax cls, string name) => cls.Members.OfType<MethodDeclarationSyntax>().SingleOrDefault(x=>x.Identifier.Text==name);
string Files(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,name));
var invokeMethod = Find(invoke, "Invoke") ?? throw new Exception("missing Invoke");
var tryInvoke = Find(invoke, "TryInvoke") ?? throw new Exception("missing TryInvoke");
var assignment = tryInvoke.DescendantNodes().OfType<ExpressionStatementSyntax>().Single(x=>x.ToString()=="newAction = Invoke(out gcdAction);");
var guard = tryInvoke.DescendantNodes().OfType<IfStatementSyntax>().Single(x=>x.Condition.ToString()=="newAction != null && DataCenter.IsBlockedByWeaveLimit(newAction)");
var common = string.Join("\n",new[]{"IsGcdNominatedAbility","TryRecoverGcdNominatedAbility","BeginGcdSelection","TryRecoverVoluntaryGcdHold"}.Select(n=>Find(invoke,n)?.ToString()));
var job = string.Join("\n",new[]{"IsGcdNominatedAbility","TryRecoverGcdNominatedAbility","GeneralAbility"}.Select(n=>Find(blm,n)?.WithAttributeLists(default).ToString()));
// The baseline has neither new hook, and therefore compiles without them. Missing half of the hook pair fails compilation.
var assembled = "#nullable enable\nusing System;using System.Linq;using System.Collections.Generic;\n"+Files("Boundary.cs.txt")
    +"\nclass Rotation : Boundary {"+ common+"\n"+invokeMethod
    +"\n public IAction? Select(out IAction? gcdAction) { IAction? newAction; "+assignment+"\n"+guard+"\nreturn newAction; } }"
    +"\nclass BLM : Rotation {"+job+"}\nclass Viper : Rotation { protected override bool TryRecoverVoluntaryGcdHold(IAction? ability,out IAction? gcd){ ViperRecoveryCalls++; gcd=Fallback;return true; } }"
    +Files("Scenarios.cs.txt");
var comp=CSharpCompilation.Create("BlmGcdAbilityBoundary", [CSharpSyntaxTree.ParseText(assembled)],
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p=>MetadataReference.CreateFromFile(p)),
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
using var stream=new MemoryStream();
var emit=comp.Emit(stream);
if (!emit.Success){foreach(var d in emit.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)) Console.Error.WriteLine(d);return 2;}
stream.Position=0;
return (int)AssemblyLoadContext.Default.LoadFromStream(stream).GetType("Scenarios")!.GetMethod("Run")!.Invoke(null,null)!;
