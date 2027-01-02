using System.Reflection;
using RotationSolver.Integrations.IPC;
using RotationSolver.RebornRotations.Ranged;
using RotationSolver.Rotations.Ranged.Bard;

int passes = 0, failures = 0;
var type = typeof(BRD_Plan);
var flags = BindingFlags.Instance | BindingFlags.NonPublic;
void Set(BRD_Plan plan, string name, object value) => type.GetField(name, flags)!.SetValue(plan, value);
T Get<T>(BRD_Plan plan, string name) => (T)type.GetProperty(name, flags)!.GetValue(plan)!;
T Field<T>(BRD_Plan plan, string name) => (T)type.GetField(name, flags)!.GetValue(plan)!;
void Check(Func<bool> check, string label)
{
    try { if (!check()) throw new InvalidOperationException("assertion false"); Console.WriteLine("PASS " + label); ++passes; }
    catch (Exception ex) { Console.Error.WriteLine("FAIL " + label + ": " + ex.Message); ++failures; }
}
void Poll(BRD_Plan plan) => Set(plan, "_polledAt", DateTime.MinValue);
BRD_Plan Reset()
{
    BRD_Reborn.InCombat = true; BRD_Reborn.PartyBurstStarted = false; BRD_Reborn.DefaultPotion = false;
    DataCenter.CombatTimeRaw = 100; BMRPlan_IPCSubscriber.PlanVersion = 1; BMRPlan_IPCSubscriber.IsEnabled = true;
    BMRPlan_IPCSubscriber.Response = [new("Burst", "BossMod.ClassBRDUtility", -5, 3, "WindowWithPotion")];
    var plan = new BRD_Plan();
    // Establish the real productive open-window/latch path, not synthetic private success.
    Check(() => Get<bool>(plan, "PlanWindowOpen"), "observed open window admitted");
    Check(() => Get<bool>(plan, "PotionNow"), "observed potion window admitted");
    return plan;
}
void Closed(BRD_Plan plan, float answerAge, List<BMRPlannedAction>? response)
{
    // Avoid sleeps, ensure answer is well within/outside the documented 5s.
    Set(plan, "_answeredAt", DateTime.Now.AddSeconds(-answerAge));
    Set(plan, "_windowEnd", DateTime.Now.AddSeconds(-2));
    BMRPlan_IPCSubscriber.Response = response;
    Poll(plan);
}
var recent = Reset(); Closed(recent, 3, null);
Check(() => Get<bool>(recent, "PlanWindowOpen"), "short IPC error preserves recent window grace");
Check(() => Get<bool>(recent, "PotionNow"), "short IPC error preserves observed potion grace");
var stale = Reset(); Closed(stale, 8, null);
Check(() => !Get<bool>(stale, "PlanWindowOpen"), "expired IPC error drops late burst grace");
Check(() => !Get<bool>(stale, "PotionNow"), "expired IPC error drops stale potion grace");
Check(() => !Get<bool>(stale, "HoldBurst") && Get<float>(stale, "PlannedBurstIn") == 0f, "expired IPC error falls back to unplanned behavior");
Check(() => Field<DateTime>(stale, "_windowEnd") == DateTime.MinValue && !Field<bool>(stale, "_windowPotion"), "expired IPC error drops prior window identity and potion flag");
BRD_Reborn.DefaultPotion = true;
Check(() => Get<bool>(stale, "PotionNow"), "fallback potion still follows base policy after expired IPC");
BRD_Reborn.DefaultPotion = false;
BMRPlan_IPCSubscriber.Response = []; Poll(stale);
Check(() => !Get<bool>(stale, "PlanWindowOpen") && !Get<bool>(stale, "PotionNow"), "successful empty reply after failure does not revive old grace");
BMRPlan_IPCSubscriber.Response = [new("Burst", "BossMod.ClassBRDUtility", -2, 10, "WindowWithPotion")]; Poll(stale);
Check(() => Get<bool>(stale, "PlanWindowOpen") && Get<bool>(stale, "PotionNow"), "new observed open window restores legitimate grace");
var hidden = Reset(); Closed(hidden, 8, []);
Check(() => Get<bool>(hidden, "PlanWindowOpen") && Get<bool>(hidden, "PotionNow"), "successful hidden response preserves genuine prior late grace");
Set(hidden, "_windowEnd", DateTime.Now.AddSeconds(-40));
Check(() => !Get<bool>(hidden, "PlanWindowOpen") && Get<bool>(hidden, "HoldBurst"), "successful hidden window latches after legitimate grace expires");
var swap = Reset(); BMRPlan_IPCSubscriber.PlanVersion++; BMRPlan_IPCSubscriber.Response=[]; Poll(swap);
Check(() => !Get<bool>(swap, "PlanWindowOpen") && !Get<bool>(swap, "PotionNow"), "plan change revokes old grace immediately");
var disabled = Reset(); BMRPlan_IPCSubscriber.IsEnabled=false; Poll(disabled);
Check(() => !Get<bool>(disabled,"PlanWindowOpen") && !Get<bool>(disabled,"PotionNow"), "disabled provider revokes old grace immediately");
var wipe=Reset(); BRD_Reborn.InCombat=false; Poll(wipe);
Check(() => !Get<bool>(wipe,"PlanWindowOpen") && !Get<bool>(wipe,"PotionNow"), "wipe revokes old grace immediately");
Console.WriteLine($"BRD plan grace {passes} PASS {failures} FAIL");return failures==0?0:1;
