global using RotationSolver.Engine.Data;
using RotationSolver.Engine.Helpers;
using RotationSolver.Updaters;
using RotationSolver.Integrations.IPC;

namespace ECommons.ExcelServices { internal enum Job { BRD, MCH, SAM } }
namespace ECommons.Logging { internal static class PluginLog { public static void Debug(string _) {} public static void Error(string _) {} } }
namespace RotationSolver.Integrations.IPC
{
    internal static class BMRPlan_IPCSubscriber
    {
        public static bool IsEnabled = true, HasNativeMchWeaveOwner; public static bool HasNativeBrdWeaveOwner => false;
        public static List<BMRPlannedAction>? Snapshot = [];
        public static bool ThrowOnRead;
        public static int Polls;
        public static Action? Changed;
        public static bool SubscribeActionsChanged(Action callback) { Changed = callback; return true; }
        public static void UnsubscribeActionsChanged() => Changed = null;
        public static List<BMRPlannedAction>? GetUpcomingPlannedActions(float _) { Polls++; if (ThrowOnRead) throw new InvalidOperationException("read failure"); return Snapshot; }
    }
}
internal enum ActionID : uint
{
    TacticianPvE = 16889, DismantlePvE = 2887, TroubadourPvE = 7405,
    NaturesMinnePvE = 7408, TheWardensPaeanPvE = 3561
}
internal sealed class TestAction(uint id)
{
    public uint ID => id;
    public string Name => id.ToString();
    public bool EnoughLevel => true;
    public TestCharges Cooldown { get; } = new();
}
internal sealed class TestCharges { public int CurrentCharges = 1; }
internal static class TestActionLookup
{
    public static TestAction? GetActionFromID(this ActionID id, bool _, TestAction[] a, TestAction[] b) =>
        a.Concat(b).FirstOrDefault(act => act.ID == (uint)id);
}
internal static class Service
{
    public static uint GetAdjustedActionId(uint id) => id;
    public static TestConfig Config { get; } = new();
}
internal sealed class TestConfig { public bool UseBmrPlan = true; public float BMRPlanLookAheadSeconds = 60; }
internal static class RotationUpdater { public static TestAction[]? CurrentRotationActions { get; set; } }
internal static class ActionUpdater { public static TestAction? NextGCDAction => null; }
internal static class PlannedMchUtilityWeave
{
    public static bool CanReserveBrdUtility(params object[] _) => false;
    public static bool CanReserveMchUtility(params object[] _) => false;
    public static bool ShouldReserveUtilityWindow(float a, float b, float c) => false;
    public static bool ShouldHoldAbilityForUtility(float _) => false;
    public static bool ShouldHoldGcdForUtility(float a, float b, float c) => false;
}
internal static class StatusHelper
{
    public static bool EquivalentActive;
    public static object RangePhysicalDefense => new();
    public static bool PlayerHasStatus(bool fromSelf, object status) => EquivalentActive;
}
internal sealed record TestDuty(TestAction[] AllActions);
internal static class DataCenter
{
    internal static List<BMRPlannedAction> BMRPlannedActions = [];
    public static bool InCombat => true;
    public static ECommons.ExcelServices.Job Job = ECommons.ExcelServices.Job.MCH;
    public static TestDuty? CurrentDutyRotation => null;
    public static float DefaultGCDTotal => 2.5f;
    public static float DefaultGCDRemain => 2.5f;
    public static bool WeaveLimitReached => false;
    public static HashSet<uint> BMRReservedUtilityActions = [];
    public static bool BMRUtilityGcdHold, BMRUtilityAbilityHold;
    internal static OwnedCommandQueue<TestAction, object?> Queue = new();
    public static long BmrCommandGeneration => Queue.Generation;
    public static void InvalidateBmrCommands() => Queue.InvalidatePlans();
    public static void ResetBmrPlanData() { InvalidateBmrCommands(); BMRPlannedActions = []; }
    public static bool AddBmrCommandAction(long gen, uint planId, TestAction act, double deadline) =>
        Queue.AddPlan(gen, planId, act.ID, act, null, deadline);
    public static IReadOnlyDictionary<uint, double> SuspendBmrCommands(long gen) =>
        Queue.SuspendPlans(gen, Environment.TickCount64 / 1000d);
    public static IReadOnlyList<uint> RetainBmrCommands(long gen, IReadOnlyDictionary<uint,double> deadlines, IReadOnlySet<uint>? transientlyBlocked = null) =>
        Queue.RetainPlans(gen, deadlines, transientlyBlocked, Environment.TickCount64 / 1000d);
}
internal static class PlanUpdaterBoundary
{
    internal static void Run(Action<string, bool> check)
    {
        const uint id = (uint)ActionID.TacticianPvE;
        void Reset()
        {
            DataCenter.Queue = new();
            DataCenter.Job = ECommons.ExcelServices.Job.MCH;
            BMRPlanUpdater.Reset();
            StatusHelper.EquivalentActive = false;
            BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner = false;
            BMRPlan_IPCSubscriber.IsEnabled = true;
            BMRPlan_IPCSubscriber.ThrowOnRead = false;
            BMRPlan_IPCSubscriber.Polls = 0;
            Service.Config.UseBmrPlan = true;
            BMRPlan_IPCSubscriber.Snapshot = [new("MCH", "Tactician", "UseIfNotActive", 1, id, -1, 25, 0, 0)];
            RotationUpdater.CurrentRotationActions = [new(id)];
        }
        bool Pending() => DataCenter.Queue.Peek(Environment.TickCount64 / 1000d) != null;
        Reset();
        BMRPlanUpdater.Update();
        check("production updater admits active unfulfilled delegated command", Pending());
        StatusHelper.EquivalentActive = true;
        BMRPlanUpdater.Update();
        check("production updater revokes conditionally blocked pending lease", !Pending());
        StatusHelper.EquivalentActive = false;
        BMRPlanUpdater.Update();
        check("production updater re-admits never-selected pending lease within same window", Pending());

        Reset();
        BMRPlanUpdater.Update();
        DataCenter.Queue.MarkPotentialSelection(id, Environment.TickCount64 / 1000d);
        StatusHelper.EquivalentActive = true;
        BMRPlanUpdater.Update();
        check("possibly submitted lease is nevertheless revoked on status change", !Pending());
        StatusHelper.EquivalentActive = false;
        BMRPlanUpdater.Update();
        check("possibly submitted lease is not re-admitted on uncertain outcome", !Pending());

        Reset();
        BMRPlanUpdater.Update();
        StatusHelper.EquivalentActive = true;
        BMRPlanUpdater.Update();
        var action = RotationUpdater.CurrentRotationActions![0];
        action.Cooldown.CurrentCharges = 0;
        StatusHelper.EquivalentActive = false;
        BMRPlanUpdater.Update();
        check("never-selected re-admission requires a ready native charge", !Pending());
        action.Cooldown.CurrentCharges = 1;
        BMRPlanUpdater.Update();
        check("same conditional lease can re-admit once charge is ready", Pending());

        Reset();
        BMRPlanUpdater.Update();
        StatusHelper.EquivalentActive = true;
        BMRPlanUpdater.Update();
        BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner = true;
        BMRPlanUpdater.Update();
        check("no RSR command survives native ownership", !Pending());
        BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner = false;
        StatusHelper.EquivalentActive = false;
        BMRPlanUpdater.Update();
        check("transient native ownership permanently abandons uncertain retry", !Pending());

        Reset();
        BMRPlanUpdater.Update();
        DataCenter.Queue.Remove(DataCenter.Queue.Peek(Environment.TickCount64 / 1000d)!);
        StatusHelper.EquivalentActive = true;
        BMRPlanUpdater.Update();
        StatusHelper.EquivalentActive = false;
        BMRPlanUpdater.Update();
        check("already completed/pruned lease is not recreated", !Pending());

        Reset();
        BMRPlanUpdater.Update();
        StatusHelper.EquivalentActive = true;
        // Same raw plan action ID with a separate target is not enough provenance for safe retry.
        DataCenter.BMRPlannedActions.Add(new("MCH", "Tactician", "UseIfNotActive", 1, id, -1, 25, 1, 0));
        BMRPlanUpdater.Update();
        check("mixed-target same-id lease revoked", !Pending());
        DataCenter.BMRPlannedActions.RemoveAt(1);
        StatusHelper.EquivalentActive = false;
        BMRPlanUpdater.Update();
        check("ambiguous same-id target never authorizes retry", !Pending());
        // Source-linked actual callback: poisoned BMR sends the existing
        // Plan.ActionsChanged event, revoking command generation before
        // scheduled (potentially 5-second) fallback polling.
        Reset();
        DataCenter.Job = ECommons.ExcelServices.Job.SAM;
        BMRPlanUpdater.Update();
        var beforeChange = DataCenter.BmrCommandGeneration;
        var pollsBeforeChange = BMRPlan_IPCSubscriber.Polls;
        check("held delegated lease exists pre-revocation", Pending());
        DataCenter.Queue.AddManual(999, new(999), null, Environment.TickCount64 / 1000d + 25);
        BMRPlan_IPCSubscriber.Snapshot = null; // invalid provider refuses further reads
        BMRPlan_IPCSubscriber.Changed?.Invoke();
        check("actual event invalidates physical command queue immediately, without waiting for poll",
            DataCenter.BmrCommandGeneration != beforeChange && BMRPlan_IPCSubscriber.Polls == pollsBeforeChange);
        check("manual command preserved through plan revocation",
            DataCenter.Queue.Peek(Environment.TickCount64 / 1000d)?.Action.ID == 999);
        DataCenter.Queue.Remove(DataCenter.Queue.Peek(Environment.TickCount64 / 1000d)!);
        BMRPlanUpdater.Update();
        check("invalid provider cannot restore stale command on forced next poll",
            !Pending() && DataCenter.BMRPlannedActions.Count == 0 && BMRPlan_IPCSubscriber.Polls == pollsBeforeChange + 1);
        // Force a scheduled poll without wall-clock sleeps (same actual updater and queue).
        void ForcePoll()
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            typeof(BMRPlanUpdater).GetField("_lastPollTimestamp", flags)!.SetValue(null, 0L);
            typeof(BMRPlanUpdater).GetField("_lastPollAttemptTimestamp", flags)?.SetValue(null, 0L);
            BMRPlanUpdater.Update();
        }
        // A failed read is not an authoritative empty plan or proof of non-execution.
        Reset();
        BMRPlanUpdater.Update();
        var snapshot = BMRPlan_IPCSubscriber.Snapshot;
        DataCenter.Queue.MarkPotentialSelection(id, Environment.TickCount64 / 1000d);
        DataCenter.Queue.Remove(DataCenter.Queue.Peek(Environment.TickCount64 / 1000d)!);
        BMRPlan_IPCSubscriber.Snapshot = null;
        ForcePoll();
        check("unreadable snapshot clears stale published holds and actions", DataCenter.BMRPlannedActions.Count == 0 && !DataCenter.BMRUtilityGcdHold && !DataCenter.BMRUtilityAbilityHold);
        BMRPlan_IPCSubscriber.Snapshot = snapshot;
        ForcePoll();
        check("unreadable snapshot cannot requeue an already selected or settled action", !Pending());

        Reset();
        BMRPlanUpdater.Update();
        snapshot = BMRPlan_IPCSubscriber.Snapshot;
        BMRPlan_IPCSubscriber.Snapshot = null;
        ForcePoll();
        check("unreadable snapshot never leaves a stale delegated command executable", !Pending());
        BMRPlan_IPCSubscriber.Snapshot = snapshot;
        ForcePoll();
        check("recover only a provably never-selected active lease", Pending());
        Reset();
        BMRPlanUpdater.Update();
        snapshot = BMRPlan_IPCSubscriber.Snapshot;
        var originalDeadline = Environment.TickCount64 / 1000d + 2.0;
        DataCenter.Queue.RetainPlans(DataCenter.BmrCommandGeneration, new Dictionary<uint, double> { [id] = originalDeadline });
        BMRPlan_IPCSubscriber.Snapshot = null;
        ForcePoll();
        BMRPlan_IPCSubscriber.Snapshot = snapshot;
        ForcePoll();
        check("fresh read cannot extend the original lease deadline",
            DataCenter.Queue.Peek(Environment.TickCount64 / 1000d)?.Deadline == originalDeadline);
        BMRPlan_IPCSubscriber.Snapshot = null;
        ForcePoll();
        System.Threading.Thread.Sleep(2050);
        BMRPlan_IPCSubscriber.Snapshot = snapshot;
        ForcePoll();
        check("expired suspended lease cannot be renewed by a later same-id snapshot", !Pending());
        Reset();
        BMRPlanUpdater.Update();
        snapshot = BMRPlan_IPCSubscriber.Snapshot;
        BMRPlan_IPCSubscriber.Snapshot = null;
        ForcePoll();
        RotationUpdater.CurrentRotationActions![0].Cooldown.CurrentCharges = 0;
        BMRPlan_IPCSubscriber.Snapshot = [new("MCH", "Tactician", "UseIfNotActive", 1, id, -1, 1.5f, 0, 0)];
        ForcePoll();
        check("shorter observed window does not enqueue while charge unavailable", !Pending());
        System.Threading.Thread.Sleep(1600);
        RotationUpdater.CurrentRotationActions![0].Cooldown.CurrentCharges = 1;
        BMRPlan_IPCSubscriber.Snapshot = snapshot;
        ForcePoll();
        check("a later long snapshot cannot renew the shorter observed deadline", !Pending());

        Reset();
        BMRPlanUpdater.Update();
        snapshot = BMRPlan_IPCSubscriber.Snapshot;
        BMRPlan_IPCSubscriber.Snapshot = null;
        ForcePoll();
        BMRPlan_IPCSubscriber.Snapshot = snapshot;
        ForcePoll();
        check("restored valid lease pending", Pending());
        BMRPlan_IPCSubscriber.Snapshot = [
            new("MCH", "Tactician", "UseIfNotActive", 1, id, -1, 25, 0, 0),
            new("MCH", "Tactician", "UseIfNotActive", 1, id, -1, 25, 1, 0)];
        ForcePoll();
        check("mixed-target ambiguity revokes restored lease", !Pending());
        BMRPlan_IPCSubscriber.Snapshot = snapshot;
        ForcePoll();
        check("restored lease not readmitted after target ambiguity", !Pending());



        Reset();
        BMRPlanUpdater.Update();
        DataCenter.Queue.MarkPotentialSelection(id, Environment.TickCount64 / 1000d);
        BMRPlan_IPCSubscriber.ThrowOnRead = true;
        ForcePoll();
        var attempts = BMRPlan_IPCSubscriber.Polls;
        // Use normal five-second non-BRD/MCH retry interval to avoid timing flakes under parallel CI load.
        DataCenter.Job = ECommons.ExcelServices.Job.SAM;
        BMRPlanUpdater.Update();
        check("failed poll doesn’t hammer provider each frame", attempts == BMRPlan_IPCSubscriber.Polls);
        BMRPlan_IPCSubscriber.ThrowOnRead = false;
        ForcePoll();
        check("throwing read cannot requeue a possibly selected command", !Pending());

        Reset();
        BMRPlanUpdater.Update();
        BMRPlan_IPCSubscriber.Snapshot = [];
        ForcePoll();
        check("authoritative empty still revokes pending actions", !Pending());
        BMRPlan_IPCSubscriber.Snapshot = [new("MCH", "Tactician", "UseIfNotActive", 1, id, -1, 25, 0, 0)];
        ForcePoll();
        check("later authoritative active window can be admitted", Pending());

        Reset();
        BMRPlanUpdater.Update();
        snapshot = BMRPlan_IPCSubscriber.Snapshot;
        BMRPlan_IPCSubscriber.Snapshot = null;
        ForcePoll();
        BMRPlan_IPCSubscriber.Snapshot = snapshot;
        BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner = true;
        ForcePoll();
        check("authority changed during failed read blocks never-selected retry", !Pending());

        Reset();
        BMRPlanUpdater.Update();
        DataCenter.Queue.MarkPotentialSelection(id, Environment.TickCount64 / 1000d);
        BMRPlan_IPCSubscriber.Snapshot = null;
        ForcePoll();
        DataCenter.InvalidateBmrCommands(); // a genuine plan generation change
        BMRPlan_IPCSubscriber.Snapshot = [new("MCH", "Tactician", "UseIfNotActive", 1, id, -1, 25, 0, 0)];
        ForcePoll();
        check("explicit generation change revokes prior ambiguous admission", Pending());

    }
}
