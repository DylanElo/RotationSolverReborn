using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var root = args.Length == 2 && args[0] == "--source" ? Path.GetFullPath(args[1])
    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
SyntaxNode Read(string path)
{
    var text = File.ReadAllText(Path.Combine(root, "RotationSolver", path));
    Console.WriteLine($"SOURCE {path} {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}");
    return CSharpSyntaxTree.ParseText(text).GetRoot();
}
string Method(SyntaxNode node, string name, bool optional = false)
{
    var method = node.DescendantNodes().OfType<MethodDeclarationSyntax>().SingleOrDefault(m => m.Identifier.Text == name);
    return method?.ToString() ?? (optional ? "" : throw new Exception($"Missing {name}"));
}
var commands = Read("Commands/RSCommands_Actions.cs");
var basic = Read("Commands/RSCommands_BasicInfo.cs");
var state = Read("Commands/RSCommands_StateSpecialCommand.cs");
var updater = Read("Updaters/MajorUpdater.cs");
var plugin = Read("RotationSolverPlugin.cs");
var fields = string.Join("\n", commands.DescendantNodes().OfType<FieldDeclarationSyntax>().Where(f =>
    f.Declaration.Variables.Any(v => v.Identifier.Text is "_targetDelayPending" or "_pendingTargetDelay")));
var ticket = commands.DescendantNodes().OfType<RecordDeclarationSyntax>().SingleOrDefault(r => r.Identifier.Text == "PendingTargetDelay");
var production = "static class RSCommands { private static bool _commandsEnabled=true; static bool started; static Random random=new(1); static HashSet<string> _registeredCommands=[]; static string _stateString=\"\"; static void UpdateToast(){} public static void TestEnable()=>_commandsEnabled=true; public static void TestSetState(StateCommandType t,IpcStateOverrides? o=null)=>ApplyState(t,JobRole.None,null,o);" + fields + ticket + "\n" +
    Method(commands, "SetTargetWithDelay") + Method(commands, "InvalidatePendingTargetDelay", optional:true) +
    Method(commands, "CanIssueDelayedFreeTarget", optional:true) + Method(commands, "UpdateTargetFromNextAction") +
    Method(commands, "SwitchTargetForAction") + Method(basic, "Disable") + Method(state, "ApplyState") + "}\n";
production += "static class MajorUpdater {" + updater.DescendantNodes().OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.Text == "IsValid") +
    "public static void TestInvalid()=>InvalidateActionFrame();public static void TestFree(bool valid)=>MiscAndTargetFreelyUpdate(valid);" +
    Method(updater, "InvalidateActionFrame") + Method(updater, "MiscAndTargetFreelyUpdate") + "}\n";
production += "static class RotationSolverPlugin { static uint _lastResyncedTerritoryId; public static void TestTerritory(uint id)=>ClientState_TerritoryChanged(id);" + Method(plugin, "ClientState_TerritoryChanged") + "}\n";
var generated = "using System; using System.Collections.Generic; using System.Linq; using System.Threading; using System.Numerics;\n" +
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Boundary.cs.txt")) + production +
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios.cs.txt"));
var compilation = CSharpCompilation.Create("DelayedFreeTarget", [CSharpSyntaxTree.ParseText(generated)],
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)),
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
using var stream = new MemoryStream();
var result = compilation.Emit(stream);
if (!result.Success)
{
    File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "generated.cs"), generated);
    foreach (var d in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) Console.Error.WriteLine(d);
    return 2;
}
stream.Position = 0;
var assembly = AssemblyLoadContext.Default.LoadFromStream(stream);
return (int)assembly.GetType("Scenarios")!.GetMethod("Run")!.Invoke(null,null)!;
