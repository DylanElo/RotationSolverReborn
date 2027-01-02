// Compiles the REAL, unmodified Samurai sources (SamuraiRotation.cs, SAM_Reborn.cs, SAM_SyncPlus.cs, SAMSyncCycle.cs,
// SyncTracking.cs, WeaveBudget.cs) and the real CustomRotation.Invoke and DataCenter weave members, against the fakes in
// Fakes.cs.txt (game state, CanUse port, dispatcher port) and runs Scenarios.cs.txt.
// Usage: dotnet run -c Release [--campaign] [--verbose]; RSR_ROOT points it at another checkout.
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
var root = Environment.GetEnvironmentVariable("RSR_ROOT");
for (var at = new DirectoryInfo(AppContext.BaseDirectory); string.IsNullOrEmpty(root); at = at.Parent ?? throw new Exception("RSR root not found"))
    if (Directory.Exists(Path.Combine(at.FullName, "RotationSolver", "Engine"))) root = at.FullName;
string Read(string p) => File.ReadAllText(Path.Combine(root, "RotationSolver", p)).TrimStart('\uFEFF');
var job = Read("Rotations/Melee/Samurai/SamuraiRotation.cs");
var reborn = Read("Rotations/Melee/Samurai/SAM_Reborn.cs");
var sync = Read("RebornRotations/Melee/SAM_SyncPlus.cs");
var cycle = Read("RebornRotations/Melee/SAMSyncCycle.cs");
var tracking = Read("RebornRotations/Shared/SyncTracking.cs");
var budget = Read("Engine/Helpers/WeaveBudget.cs");
string Members(string file, string cls, params string[] names)
{
    var c = CSharpSyntaxTree.ParseText(Read(file)).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First(x => x.Identifier.Text == cls);
    return string.Join("\n", names.Select(n => c.Members.SingleOrDefault(m => m is MethodDeclarationSyntax d && d.Identifier.Text == n || m is PropertyDeclarationSyntax p && p.Identifier.Text == n)?.ToString() ?? (n is "BeginGcdSelection" or "TryRecoverVoluntaryGcdHold" or "IsGcdNominatedAbility" or "TryRecoverGcdNominatedAbility" or "WeaveCapEnforced" ? "" : throw new Exception("missing " + n))));
}
var invoke = Members("Rotations/Core/CustomRotation_Invoke.cs", "CustomRotation", "Invoke", "BeginGcdSelection", "TryRecoverVoluntaryGcdHold", "IsGcdNominatedAbility", "TryRecoverGcdNominatedAbility");
var weave = Members("Engine/State/DataCenter.cs", "DataCenter", "Weaves", "WeaveCapActive", "WeaveCapEnforced", "WeaveLimitReached", "BMRReservedUtilityActions", "BMRUtilityGcdHold", "BMRUtilityAbilityHold", "ReservedBmrUtilitySlots", "IsBlockedByWeaveLimit", "TryUseWithinWeaveLimit");
var fakes = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fakes.cs.txt"));
var scenarios = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios.cs.txt"));
var all = job + reborn + sync + invoke + fakes + scenarios;
var modifies = Regex.Matches(job, @"static partial void Modify(\w+)\(").Select(m => m.Groups[1].Value).ToHashSet();
var actions = Regex.Matches(all, @"\b([A-Z]\w+Pv[EP])\b").Select(m => m.Value).Where(a => !a.StartsWith("Modify") && !a.StartsWith("Has")).Concat(modifies).Distinct().Order().ToArray();
var statuses = Regex.Matches(all + tracking, @"StatusID\.(\w+)").Select(m => m.Groups[1].Value).Distinct().Order();
var gen = "namespace RotationSolver.Engine.Data { public enum ActionID : uint { None, " + string.Join(", ", actions) + " } public enum StatusID : uint { None, " + string.Join(", ", statuses) + " } }\n"
    + "namespace RotationSolver.Rotations.Melee.Samurai { public partial class SamuraiRotation : RotationSolver.Rotations.CustomRotation {"
    + string.Join("\n", modifies.Select(a => $"static partial void Modify{a}(ref ActionSetting setting); public static BaseAction {a} {{ get; }} = BaseAction.Create(ActionID.{a}, (ref ActionSetting s) => Modify{a}(ref s));"))
    + string.Join("\n", actions.Except(modifies).Where(a => Regex.IsMatch(job + reborn + sync, $@"(?<![\.\w]){a}\b")).Select(a => $"public static BaseAction {a} {{ get; }} = BaseAction.Create(ActionID.{a}, (ref ActionSetting s) => {{}});"))
    + "} }\n";
var usings = string.Join("", new[] { "System", "System.Linq", "System.IO", "System.Collections.Generic", "System.ComponentModel", "RotationSolver.Engine", "RotationSolver.Engine.State", "RotationSolver.Engine.Actions", "RotationSolver.Engine.Attributes", "RotationSolver.Configuration.RotationConfig", "RotationSolver.Engine.Data", "RotationSolver.Engine.Helpers", "RotationSolver.Rotations" }.Select(u => $"global using {u};\n"));
var files = new (string, string)[] {
    ("usings", usings), ("SamuraiRotation", job), ("SAM_Reborn", reborn), ("SAM_SyncPlus", sync), ("SAMSyncCycle", cycle), ("SyncTracking", tracking), ("WeaveBudget", budget), ("generated", gen),
    ("Fakes", fakes.Replace("// REAL_INVOKE", invoke).Replace("// REAL_WEAVE", weave)), ("Scenarios", scenarios) };
var opt = new CSharpParseOptions(LanguageVersion.Preview);
var comp = CSharpCompilation.Create("SamCompositionGenerated", files.Select(f => CSharpSyntaxTree.ParseText(f.Item2, opt, f.Item1)),
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)),
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true));
using var ms = new MemoryStream();
var r = comp.Emit(ms);
if (!r.Success) { foreach (var d in r.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(60)) Console.WriteLine(d); return 2; }
ms.Position = 0;
Console.WriteLine($"REAL sources from {root}");
var asm = AssemblyLoadContext.Default.LoadFromStream(ms); var t = asm.GetType("Scenarios") ?? throw new Exception("no Scenarios: " + string.Join(",", asm.GetTypes().Select(x => x.FullName).Take(20)));
return (int)(t.GetMethod("Run") ?? throw new Exception("no Run")).Invoke(null, new object[] { args })!;
