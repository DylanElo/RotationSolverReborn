global using RotationSolver.Engine.Data;
using RotationSolver.Engine.Helpers;
using RotationSolver.Updaters;
using RotationSolver.Integrations.IPC;

namespace ECommons.ExcelServices { internal enum Job { BRD, MCH } }
namespace ECommons.Logging { internal static class PluginLog { public static void Debug(string _) {} public static void Error(string _) {} } }
namespace RotationSolver.Integrations.IPC
{
    internal static class BMRPlan_IPCSubscriber
    {
        public static bool IsEnabled = true, HasNativeMchWeaveOwner; public static bool HasNativeBrdWeaveOwner => false;
        public static List<BMRPlannedAction>? Snapshot = [];
        public static bool SubscribeActionsChanged(Action callback) => true;
        public static void UnsubscribeActionsChanged() {}
        public static List<BMRPlannedAction>? GetUpcomingPlannedActions(float _) => Snapshot;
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
    public static ECommons.ExcelServices.Job Job => ECommons.ExcelServices.Job.MCH;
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
            BMRPlanUpdater.Reset();
            StatusHelper.EquivalentActive = false;
            BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner = false;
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
    }
}
