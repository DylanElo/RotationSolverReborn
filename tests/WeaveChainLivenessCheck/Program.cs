// Composes the production execution chain for one simulated player and checks invariants over time.
// Usage: dotnet run -c Release [--idle-total-zero] [--verbose]; RSR_ROOT points it at another checkout.
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var root = Environment.GetEnvironmentVariable("RSR_ROOT");
for (var at = new DirectoryInfo(AppContext.BaseDirectory); string.IsNullOrEmpty(root); at = at.Parent ?? throw new Exception("RSR root not found"))
    if (Directory.Exists(Path.Combine(at.FullName, "RotationSolver", "Engine"))) root = at.FullName;
SyntaxNode Tree(string p) => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "RotationSolver", p))).GetRoot();
string Name(MemberDeclarationSyntax m) => m switch
{
    MethodDeclarationSyntax x => x.Identifier.Text, PropertyDeclarationSyntax x => x.Identifier.Text,
    DelegateDeclarationSyntax x => x.Identifier.Text, FieldDeclarationSyntax x => x.Declaration.Variables[0].Identifier.Text, _ => ""
};
string Members(SyntaxNode t, string[] names, params string[] optional)
{
    var cls = t.DescendantNodes().OfType<ClassDeclarationSyntax>().First();
    return string.Join("\n", names.Concat(optional).Select(n => cls.Members.FirstOrDefault(m => Name(m) == n)?.WithAttributeLists(default).ToString()
        ?? (optional.Contains(n) ? "" : throw new Exception("production member missing: " + n))));
}
string File_(string p) => Regex.Replace(Regex.Replace(File.ReadAllText(Path.Combine(root, "RotationSolver", p)).TrimStart('\uFEFF'), @"(?m)^using [^;(]+;\r?$", ""), @"(?m)^namespace [^;]+;", "");

var data = Members(Tree("Engine/State/DataCenter.cs"), ["WeaveCapActive", "WeaveLimitReached", "BMRReservedUtilityActions", "BMRUtilityGcdHold", "BMRUtilityAbilityHold",
    "ReservedBmrUtilitySlots", "IsBlockedByWeaveLimit", "TryUseWithinWeaveLimit", "RefreshWeaveBudget", "Weaves",
    "CommandNextAction", "AddCommandAction", "BmrCommandGeneration", "InvalidateBmrCommands", "AddBmrCommandAction", "MarkBmrCommandSelection", "RetainBmrCommands", "CommandIntents", "CommandClock"], "NonUtilityWeaveBlocked", "WeaveCapEnforced", "SuspendBmrCommands");
var invoke = Members(Tree("Rotations/Core/CustomRotation_Invoke.cs"), ["TryInvoke", "Invoke", "_lastLoggedError", "LogErrorOnce"], "BeginGcdSelection", "TryRecoverVoluntaryGcdHold", "IsGcdNominatedAbility", "TryRecoverGcdNominatedAbility");
var updater = Members(Tree("Updaters/ActionUpdater.cs"), ["UpdateNextAction", "UpdateCombatTime", "_startCombatTick", "CanQueueGcd", "CanDoAction", "PlayerHasLockActions", "IsPlayerOccupied", "LogError"]);
var commands = Tree("Commands/RSCommands_Actions.cs");
var cmds = string.Join("\n", commands.DescendantNodes().OfType<FieldDeclarationSyntax>().Where(f => !f.ToString().Contains("PendingTargetDelay"))) + Members(commands, ["CanDoAnAction", "DoAction", "RandomSeconds"]);
var hooks = Members(Tree("Updaters/ActionQueueManager.cs"), ["_useActionHook", "_useActionLocationHook", "UseActionDelegate", "UseActionLocationDelegate", "UseOriginal", "UseActionLocationDetour", "ObserveAccepted"], "LogNativeInvocationFailure");
var watcher = Tree("Engine/Watcher.cs").DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "ActionFromSelf")
    .DescendantNodes().OfType<IfStatementSyntax>().Single(i => i.Condition.ToString() == "set.Header.ActionType == ActionType.Item").ToString();
var ahead = Members(Tree("Engine/Helpers/ActionHelper.cs"), ["CanUseGCD"]);
var vpr = Members(Tree("Rotations/Melee/Viper/VPR_Reborn.cs"), ["GeneralGCD", "EmergencyAbility", "AllowSerpentsIre", "AllowReawaken", "AllowViceCombo", "AllowUncoiledFury", "PreferUncoiledFury",
    "SpendFuryBeforeFreeReawaken", "AllowBurstMedicine", "TryUseViceCombo", "TryUseReawaken", "TryUseUncoiledFury"],
    // present from RSR 6d1d5e72 on
    "_followupHeldThisSelection", "_followupGcdBoundary", "_followupDeadline", "_followupAcceptedAction", "BeginGcdSelection", "IsFollowupAction", "TryRecoverVoluntaryGcdHold", "SelectGcdWithoutPendingHold");
var shared = File_("Engine/Helpers/WeaveBudget.cs") + File_("Engine/Helpers/OwnedCommandQueue.cs") + File_("Engine/Data/BMRPlannedAction.cs")
    + File_("Updaters/PlannedMchUtilityWeave.cs").Replace("ECommons.ExcelServices.", "").Replace("Engine.Data.", "") + File_("Updaters/BMRPlanUpdater.cs").Replace("ECommons.ExcelServices.", "");

// RSR a7918b8a5 added two ref parameters to UseOriginal.
var nativeRefs = hooks.Contains("ref bool originalEntered");
var production = $$"""
static partial class DataCenter { {{data}} }
partial class CustomRotation { {{invoke}} }
static partial class ActionUpdater { {{updater}} }
static partial class RSCommands { {{cmds}} }
static unsafe partial class ActionQueueManager { {{hooks}} }
static class Watcher { internal static void ActionFromSelf(ActionEffectSet set) { {{watcher}} } }
static class ActionHelper { {{ahead}} }
partial class VprRotation { {{vpr}} }
{{shared}}
""";
// The clock is a platform boundary; nothing else in production text is rewritten.
production = production.Replace("Environment.TickCount64", "Clock.Tick").Replace("DateTime.Now", "Clock.Now").Replace("Stopwatch.GetTimestamp()", "Clock.Tick")
    .Replace("Stopwatch.GetElapsedTime(", "Clock.Elapsed(");
var here = AppContext.BaseDirectory;
string boundary = File.ReadAllText(Path.Combine(here, "Boundary.cs.txt")).Replace("=> UseOriginal(ActionManager.Instance(), type, id, 1, 0, 0, 0, null);", nativeRefs
        ? "{ var entered = false; bool? result = null; return UseOriginal(ActionManager.Instance(), type, id, 1, 0, 0, 0, null, ref entered, ref result); }"
        : "=> UseOriginal(ActionManager.Instance(), type, id, 1, 0, 0, 0, null);"), scenarios = File.ReadAllText(Path.Combine(here, "Scenarios.cs.txt"));
var vprActions = Regex.Matches(vpr, @"\b\w+PvE\b").Select(m => m.Value).Distinct().ToArray();
var ids = Regex.Matches(production + boundary + scenarios, @"ActionID\.(\w+PvE)").Select(m => m.Groups[1].Value).Concat(vprActions).Distinct().ToArray();
var statuses = Regex.Matches(production + boundary, @"StatusID\.(\w+)").Select(m => m.Groups[1].Value).Distinct();
var source = "using System; using System.Linq; using System.Collections.Generic; using System.Numerics; using System.Diagnostics;\n"
    + "enum ActionID : uint { None, " + string.Join(", ", ids.Select((n, i) => $"{n} = {1000 + i}")) + " }\nenum StatusID { " + string.Join(", ", statuses) + " }\n"
    + boundary.Replace("// VPR ACTIONS", string.Join("\n", vprActions.Select(a => $"internal readonly BaseAction {a} = World.Action(ActionID.{a});"))) + production + scenarios;
var compilation = CSharpCompilation.Create("Chain", [CSharpSyntaxTree.ParseText(source)],
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)),
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
using var stream = new MemoryStream();
var result = compilation.Emit(stream);
if (!result.Success)
{
    File.WriteAllText(Path.Combine(here, "generated.cs"), source);
    foreach (var d in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(40)) Console.Error.WriteLine(d);
    return 2;
}
stream.Position = 0;
Console.WriteLine("ROOT " + root);
return (int)AssemblyLoadContext.Default.LoadFromStream(stream).GetType("Scenarios")!.GetMethod("Run")!.Invoke(null, [args])!;
