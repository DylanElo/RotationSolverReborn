// Black Mage offers Manafont and Transpose from GeneralGCD, so an ability can be "the GCD" while both weave slots are used.
// Real code    : BlackMageRotation, BLM_Reborn, BLM_SyncPlus, WeaveBudget; TryInvoke, Invoke, CanDoAction, DoAction and the DataCenter weave gate.
// Modelled     : FightSim's job model and fakes, opened at the game boundary below; an asynchronous client in Boundary.cs.txt.
// Usage        : dotnet run -c Release [--campaign]; RSR_ROOT points it at another checkout.
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var root = Environment.GetEnvironmentVariable("RSR_ROOT");
for (var at = new DirectoryInfo(AppContext.BaseDirectory); string.IsNullOrEmpty(root); at = at.Parent ?? throw new Exception("RSR root not found"))
    if (Directory.Exists(Path.Combine(at.FullName, "RotationSolver", "Engine"))) root = at.FullName;
string Read(string path) => File.ReadAllText(Path.Combine(root, path)).TrimStart('\uFEFF').Replace("\r\n", "\n");
string Sim(string name) => Read($"tests/FightSim/{name}.cs");
string Swap(string text, string from, string to) => text.Contains(from) ? text.Replace(from, to) : throw new Exception("test boundary moved: " + from);

// One production member, text unchanged. Members added by later revisions may be absent from an older checkout.
string Member(string file, string name, bool optional = false)
{
    var found = CSharpSyntaxTree.ParseText(Read("RotationSolver/" + file)).GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>().SingleOrDefault(m =>
        m is MethodDeclarationSyntax d && d.Identifier.Text == name || m is PropertyDeclarationSyntax p && p.Identifier.Text == name);
    return found?.ToFullString() ?? (optional ? "" : throw new Exception("production member missing: " + name));
}
const string InvokeFile = "Rotations/Core/CustomRotation_Invoke.cs", GateFile = "Engine/State/DataCenter.cs", UpdaterFile = "Updaters/ActionUpdater.cs", CommandFile = "Commands/RSCommands_Actions.cs";
var gate = string.Concat(new[] { "WeaveCapActive", "WeaveLimitReached", "BMRReservedUtilityActions", "BMRUtilityGcdHold", "BMRUtilityAbilityHold", "ReservedBmrUtilitySlots",
    "IsBlockedByWeaveLimit", "TryUseWithinWeaveLimit", "RefreshWeaveBudget" }.Select(n => Member(GateFile, n))) + Member(GateFile, "WeaveCapEnforced", optional: true);
var invoke = Member(InvokeFile, "TryInvoke") + Member(InvokeFile, "Invoke") + Member(InvokeFile, "BeginGcdSelection", true) + Member(InvokeFile, "TryRecoverVoluntaryGcdHold", true)
    + (Sim("Fakes").Contains("IsGcdNominatedAbility") ? "" : Member(InvokeFile, "IsGcdNominatedAbility", true) + Member(InvokeFile, "TryRecoverGcdNominatedAbility", true));
var production = $$"""
using RotationSolver.Updaters; using RotationSolver.Commands; using RotationSolver.Engine.State; using Repro;
namespace RotationSolver.Engine.State { internal static partial class DataCenter { {{gate}} } }
namespace RotationSolver.Rotations { using RotationSolver.Engine.Actions; using IBaseAction = RotationSolver.Engine.Actions.IBaseAction; public abstract partial class CustomRotation { {{invoke}} } }
namespace RotationSolver.Updaters { using Player = RotationSolver.Engine.State.Player; internal static partial class ActionUpdater { {{Member(UpdaterFile, "CanQueueGcd")}} {{Member(UpdaterFile, "CanDoAction")}} } }
namespace RotationSolver.Commands { using DateTime = RotationSolver.RebornRotations.DateTime; using Player = RotationSolver.Engine.State.Player;
internal static partial class RSCommands { {{Member(CommandFile, "CanDoAnAction")}} {{Member(CommandFile, "DoAction")}} {{Member(CommandFile, "RandomSeconds")}} } }
""";

// FightSim's fakes, opened where the asynchronous client takes over. Production text is never edited.
var fakes = Sim("Fakes");
fakes = Swap(fakes, "internal static class DataCenter", "internal static partial class DataCenter");
fakes = Regex.Replace(fakes, @"\n[^\n]*public static bool IsBlockedByWeaveLimit\(IAction action\)[^\n]*", "");
fakes = Regex.Replace(fakes, @"public static bool IsMoving => false;[^\n]*", "public static bool IsMoving => Repro.Native.Moving;");
fakes = Swap(fakes, "public static float MovingRaw => 0f;", "public static float MovingRaw => Repro.Native.Moving ? 1f : 0f;");
fakes = Swap(fakes, "public bool IsFriendly { get; set; }", "public bool IsFriendly { get; set; } public bool IsMudra { get; set; } public bool EndSpecial { get; set; }");
fakes = Swap(fakes, "public float CastTime => 2.0f; // only the countdown reads it", "public float CastTime => Repro.Native.CastTime(action.ActionId); public bool IsAbility => !IsRealGCD;");
fakes = Swap(fakes, "if (!Info.EnoughLevel || !Config.IsEnabled || Game.Locked) return false;",
    "if (!Info.EnoughLevel || !Config.IsEnabled || Game.Locked) return false; if (Info.CastTime > 0 && Repro.Native.Moving) return false;");
fakes = Swap(fakes, "public static BaseAction Create", "public ActionTargetInfoStub TargetInfo => default; public static BaseAction Create");
fakes = Swap(fakes, "public interface IBaseAction : IAction\n\t{", "public struct ActionTargetInfoStub { public bool IsTargetArea => false; }\n\tpublic interface IBaseAction : IAction\n\t{ ActionTargetInfoStub TargetInfo { get; } "
    + "public static bool ShouldEndSpecial, IgnoreClipping, AutoHealCheck; public static TargetType? TargetOverride; public static void ResetOverrides() { TargetOverride = null; IgnoreClipping = false; }");
fakes = Swap(fakes, "\"HotShotMasteryTrait\" => 76,", "\"HotShotMasteryTrait\" => 76, \"UmbralHeartTrait\" => 58, \"EnhancedFoulTrait\" => 80, \"EnhancedPolyglotTrait\" => 80, \"EnhancedPolyglotIiTrait\" => 98,");
fakes = Swap(fakes, "public static class ActionHelper\n\t{", "public static class ActionHelper\n\t{ " + Member("Engine/Helpers/ActionHelper.cs", "CanUseGCD"));
fakes = Swap(fakes, "public static ActionID GetAdjustedActionId(ActionID id) => Game.Job.Adjusted(id);", "public static ActionID GetAdjustedActionId(ActionID id) => Game.Job.Adjusted(id); public static float CountDownTime => 0f;");
fakes = Swap(fakes, "internal sealed class FakeConfig\n\t{", "internal sealed class FakeConfig\n\t{ public System.Numerics.Vector2 ClickingDelay = new(.1f, .1f); public bool EnableClickingCount, InDebug;");
fakes = Swap(fakes, "uint AdjustedID { get; }\n\t}", "uint AdjustedID { get; } bool Use() => throw new NotSupportedException();\n\t}");
fakes = Swap(fakes, "public uint BaseId { get; init; }", "public uint BaseId { get; init; } public uint CurrentHp => 1;");
fakes = Regex.Replace(fakes, @"(?<![\.\w])Environment\.GetEnvironmentVariable", "System.Environment.GetEnvironmentVariable");

var game = Swap(Sim("Game"), "private static float _gcdReadyAt, _gcdTotal, _lockUntil, _lastActionAt", "internal static float _gcdReadyAt, _gcdTotal, _lockUntil, _lastActionAt");
foreach (var last in new[] { "LastAction", "LastGcd", "LastAbility" }) game = Swap(game, $"public static IAction? {last} {{ get; private set; }}", $"public static IAction? {last} {{ get; set; }}");
var model = Swap(Sim("BlackMage"), "private static float BaseCast(", "internal static float BaseCast(");
model = Swap(model, "public static float Mp { get; private set; }", "public static float Mp { get; set; }");
model = Swap(model, "Gauge.UmbralHearts = 3; Gauge.Paradox = true;", "if (Game.Level >= 58) Gauge.UmbralHearts = 3; Gauge.Paradox = Game.Level >= 90;");
var ids = Sim("Generated.g");
foreach (var (name, value) in new[] { ("MotionTracker", 60001), ("Transcendent", 60002), ("WaningNocturne", 60003) })
    if (!Regex.IsMatch(ids, $@"\b{name}\b")) ids = new Regex(@"(enum StatusID[^{]*\{)").Replace(ids, $"$1 {name} = {value}, ", 1);

var usings = string.Concat(new[] { "System", "System.IO", "System.Linq", "System.Collections.Generic", "System.Threading", "System.Threading.Tasks", "System.Net.Http", "System.Numerics" }
    .Concat(Regex.Matches(Read("tests/FightSim/FightSim.csproj"), "<Using Include=\"([^\"]+)\" />").Select(m => m.Groups[1].Value)).Distinct().Select(u => $"global using {u};\n"));
var sources = new Dictionary<string, string> { ["usings"] = usings, ["production"] = production, ["Fakes"] = fakes, ["Game"] = game, ["BlackMage"] = model, ["Generated"] = ids };
foreach (var name in new[] { "Bard", "BardApplicationTiming", "BlackMageActions", "DowntimeForecast", "FightProfile", "Machinist", "UtilityPolicyFakes", "SavedSettings" })
    if (File.Exists(Path.Combine(root, "tests/FightSim", name + ".cs"))) sources[name] = Sim(name);
foreach (var path in new[] { "Rotations/Magical/BlackMage/BlackMageRotation.cs", "Rotations/Magical/BlackMage/BLM_Reborn.cs", "RebornRotations/Magical/BLM_SyncPlus.cs", "RebornRotations/Shared/SyncTracking.cs",
    "Engine/Helpers/WeaveBudget.cs", "Engine/Helpers/TargetAvailability.cs", "Updaters/PlannedMchUtilityWeave.cs", "Rotations/Ranged/Bard/BardRotation.cs", "Rotations/Ranged/Machinist/MachinistRotation.cs" })
    sources["prod/" + Path.GetFileName(path)] = Read("RotationSolver/" + path);
foreach (var name in new[] { "Boundary", "Scenarios" }) sources[name] = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name + ".cs.txt"));

var parse = new CSharpParseOptions(LanguageVersion.Preview);
var compilation = CSharpCompilation.Create("BlmWeaveComposition", sources.Select(s => CSharpSyntaxTree.ParseText(s.Value, parse, s.Key)),
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(p => !Path.GetFileName(p).StartsWith("BLMWeave")).Select(p => MetadataReference.CreateFromFile(p)),
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
using var stream = new MemoryStream();
var result = compilation.Emit(stream);
if (!result.Success) { foreach (var d in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(40)) Console.Error.WriteLine(d); return 2; }
stream.Position = 0;
return (int)AssemblyLoadContext.Default.LoadFromStream(stream).GetType("Scenarios")!.GetMethod("Run", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [args])!;
