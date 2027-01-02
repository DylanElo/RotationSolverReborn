// Compiles REAL CODE from an RSR checkout and steps it frame by frame against a small native-game model (Sim.cs.txt, PORT).
//  Unmodified whole files : ViperRotation.cs, VPR_Reborn.cs, VPR_SyncPlus.cs, Shared/SyncTracking.cs, WeaveBudget.cs
//  Unmodified members     : CustomRotation.TryInvoke/Invoke/Ability; the DataCenter weave gate + RefreshWeaveBudget;
//                           DataCenter.DefaultGCDRemain/CalculatedActionAhead; ActionHelper.CanUseGCD
//  Faked                  : everything else (Stubs.cs.txt)
// Usage: dotnet run -c Release [--soak SECONDS [--inputs]]; RSR_ROOT points it at another checkout.
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var root = Environment.GetEnvironmentVariable("RSR_ROOT");
for (var at = new DirectoryInfo(AppContext.BaseDirectory); string.IsNullOrEmpty(root); at = at.Parent ?? throw new Exception("RSR root not found"))
    if (Directory.Exists(Path.Combine(at.FullName, "RotationSolver", "Engine"))) root = at.FullName;
string Path_(string f) => Path.Combine(root, "RotationSolver", f);
var vpr = File.ReadAllText(Path_("Rotations/Melee/Viper/VPR_Reborn.cs"));
var viper = File.ReadAllText(Path_("Rotations/Melee/Viper/ViperRotation.cs"));
var sync = File.ReadAllText(Path_("RebornRotations/Melee/VPR_SyncPlus.cs"));
var tracking = File.ReadAllText(Path_("RebornRotations/Shared/SyncTracking.cs"));
var budget = File.ReadAllText(Path_("Engine/Helpers/WeaveBudget.cs"));
var invoke = File.ReadAllText(Path_("Rotations/Core/CustomRotation_Invoke.cs"));
var ability = File.ReadAllText(Path_("Rotations/Core/CustomRotation_Ability.cs"));
var dc = File.ReadAllText(Path_("Engine/State/DataCenter.cs"));
var dcGcd = File.ReadAllText(Path_("Engine/State/DataCenter.JobAndGcd.cs"));
var helper = File.ReadAllText(Path_("Engine/Helpers/ActionHelper.cs"));

SyntaxNode Tree(string s) => CSharpSyntaxTree.ParseText(s).GetRoot();
string Member(string source, string name) => Tree(source).DescendantNodes().OfType<MemberDeclarationSyntax>()
    .Single(m => m is MethodDeclarationSyntax d && d.Identifier.Text == name
        || m is PropertyDeclarationSyntax p && p.Identifier.Text == name
        || m is FieldDeclarationSyntax f && f.Declaration.Variables.Any(v => v.Identifier.Text == name)).ToFullString();
string? MemberOrNull(string source, string name) { try { return Member(source, name); } catch (InvalidOperationException) { return null; } }

var customRotation = "using ECommons.ExcelServices;\nnamespace RotationSolver.Rotations { public partial class CustomRotation {\n"
    + Member(invoke, "TryInvoke") + Member(invoke, "Invoke") + MemberOrNull(invoke, "BeginGcdSelection") + MemberOrNull(invoke, "TryRecoverVoluntaryGcdHold") + MemberOrNull(invoke, "IsGcdNominatedAbility") + MemberOrNull(invoke, "TryRecoverGcdNominatedAbility") + Member(ability, "TrueNorthLastWeaveRemain") + Member(ability, "Ability") + "}}\n";
string[] gate = ["Weaves", "WeaveCapActive", "WeaveCapEnforced", "WeaveLimitReached", "BMRReservedUtilityActions", "BMRUtilityGcdHold", "BMRUtilityAbilityHold",
    "ReservedBmrUtilitySlots", "NonUtilityWeaveBlocked", "IsBlockedByWeaveLimit", "TryUseWithinWeaveLimit", "RefreshWeaveBudget", "WeaveObservationTime"];
var dataCenter = "namespace RotationSolver.Engine.State { internal static partial class DataCenter {\n"
    + string.Concat(gate.Select(n => MemberOrNull(dc, n))) + Member(dcGcd, "DefaultGCDRemain") + Member(dcGcd, "CalculatedActionAhead") + "}}\n"
    + "namespace RotationSolver.Engine.Helpers { internal static class ActionHelper { " + Member(helper, "CanUseGCD") + "}}\n";

var text = vpr + viper + sync + ability;
var actionNames = Regex.Matches(text, @"\b([A-Z]\w+(?:PvE|PvP))\b").Select(m => m.Groups[1].Value).Where(n => !n.StartsWith("Modify") && !n.StartsWith("Is")).Distinct().ToArray();
var statusNames = Regex.Matches(text, @"StatusID\.(\w+)").Select(m => m.Groups[1].Value).Distinct().ToArray();
var traits = Regex.Matches(text, @"\b(\w+Trait)\b").Select(m => m.Groups[1].Value).Distinct();
var modifies = Regex.Matches(viper, @"static partial void (Modify(\w+))\(").Select(m => (Method: m.Groups[1].Value, Action: m.Groups[2].Value)).ToArray();
var role = new[] { "TrueNorthPvE", "ShirkPvE", "ProvokePvE", "ArmsLengthPvE", "InterjectPvE", "LegSweepPvE", "HeadGrazePvE", "SecondWindPvE", "BloodbathPvE", "FeintPvE", "AddlePvE" };
var allActions = actionNames.Concat(role).Concat(modifies.Select(m => m.Action)).Concat(["SprintPvE"]).Distinct().ToArray();
var generated = "namespace RotationSolver.Engine.Data { public enum ActionID : uint { None=0," + string.Join(',', allActions.Select((a, i) => $"{a}={i + 1}")) + "}\n public enum StatusID : ushort { None=0," + string.Join(',', statusNames.Select((s, i) => $"{s}={i + 1}")) + "} }\n"
    + "namespace RotationSolver.Rotations { public partial class CustomRotation {" + string.Concat(role.Select(a => $"public BaseAction {a} {{get;}} = BaseAction.Create(ActionID.{a}, null);")) + "}}\n"
    + "namespace RotationSolver.Rotations.Melee.Viper { public partial class ViperRotation : CustomRotation {"
    + string.Concat(modifies.Select(m => $"static partial void {m.Method}(ref ActionSetting setting); public BaseAction {m.Action} {{get;}} = BaseAction.Create(ActionID.{m.Action}, {m.Method});"))
    + string.Concat(traits.Select(t => $"public static BaseTrait {t} {{get;}} = new();")) + " public static Gauge JobGauge => FightSim.Game.Gauge; } }\n";

const string usings = "global using System; global using System.Linq; global using System.Collections.Generic; global using System.ComponentModel; global using RotationSolver.Engine; global using RotationSolver.Engine.State; global using RotationSolver.Engine.Data; global using RotationSolver.Engine.Helpers; global using RotationSolver.Engine.Actions; global using RotationSolver.Engine.Attributes; global using RotationSolver.Configuration; global using RotationSolver.Rotations; global using Dalamud.Game.ClientState.Objects.Types; global using Dalamud.Bindings.ImGui; global using static RotationSolver.Engine.Statics;\n";
string Local(string f) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, f));
var sources = new Dictionary<string, string> { ["usings"] = usings, ["stubs"] = Local("Stubs.cs.txt"), ["sim"] = Local("Sim.cs.txt"), ["generated"] = generated, ["customRotation"] = customRotation, ["dataCenter"] = dataCenter, ["VPR_Reborn"] = vpr, ["ViperRotation"] = viper, ["VPR_SyncPlus"] = sync, ["SyncTracking"] = tracking, ["WeaveBudget"] = budget };
var compilation = CSharpCompilation.Create("VprWeaveComposition", sources.Select(s => CSharpSyntaxTree.ParseText(s.Value, path: s.Key)),
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(p => !Path.GetFileName(p).StartsWith("VPRWeave")).Select(p => MetadataReference.CreateFromFile(p)),
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
using var stream = new MemoryStream();
var result = compilation.Emit(stream);
if (!result.Success) { foreach (var d in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(60)) Console.Error.WriteLine(d); return 2; }
stream.Position = 0;
Console.WriteLine($"RSR root {root}");
return (int)AssemblyLoadContext.Default.LoadFromStream(stream).GetType("FightSim.Scenarios")!.GetMethod("Run", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, [args])!;
