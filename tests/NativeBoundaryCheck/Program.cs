using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using ECommons.DalamudServices;
using ECommons.EzIpcManager;
using ECommons.GameHelpers;
using FFXIVClientStructs.FFXIV.Client.Game;
using RotationSolver.Integrations.IPC;

var passed = 0;
void Check(string name,bool condition)
{
    if (!condition) throw new InvalidOperationException(name);
    passed++;
    Console.WriteLine("PASS " + name);
}
bool Near(float value, float expected) => Math.Abs(value - expected) < .001f;
if (args.Contains("--unbound"))
{
    EzIPC.Unbound = true;
    IPCSubscriber_Common.Ready = true;
    Check("unbound endpoint returns unknown, not empty plan", BMRPlan_IPCSubscriber.GetUpcomingPlannedActions(150) == null);
    Check("unbound handoff is not native owner", !BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner && !BMRPlan_IPCSubscriber.HasNativeBrdWeaveOwner);
    Console.WriteLine($"RESULT {passed} passed (unbound endpoint process)");
    return;
}

if (args.Contains("--check-target-only-authority") || args.Contains("--target-only-movement-contract-diagnostic"))
{
    Environment.ExitCode = TargetOnlyAuthorityCheck.Run(args);
    return;
}

if (args.Contains("--invocation-only"))
{
    Environment.ExitCode = NativeInvocationFaultCheck.Run();
    return;
}

var action = new FakeAction();
var cd = new ActionCooldownInfo(action);
void Recast(int synced, int full, int actual, float total, float elapsed, bool active = true)
{
    DataCenter.Level = 70;
    DataCenter.DefaultGCDRemain = DataCenter.DefaultGCDElapsed = 0;
    ActionManager.Synced = (ushort)synced; ActionManager.Full = (ushort)full;
    ActionManager.NativeCharges = (ushort)actual; ActionManager.Millis = 20000;
    ActionManager.Missing = ActionIdHelper.MissingDetail = false;
    ActionIdHelper.Cooling = active;
    ActionIdHelper.Recast(total, elapsed, active);
    action.Info.IsGeneralGCD = action.Info.IsRealGCD = false;
    Player.AnimationLock = 0;
}
Recast(1,3,2,60,0);
Check("synced one-charge action masks native surplus charges", cd.MaxCharges == 1 && cd.CurrentCharges == 0);
Check("synced single recast begins at 20s not full-level 60s", Near(cd.RecastTimeRemainOneCharge,20));
Check("cannot spend when synced single charge unavailable", !cd.HasOneCharge && !cd.CooldownCheck(true,0));
Check("cannot forecast more charges than synced maximum", !cd.WillHaveXCharges(2,1000));
Recast(1,3,2,60,19.99f);
Check("synced charge rejects just before recharge", cd.CurrentCharges == 0 && !cd.HasOneCharge);
Check("synced charge remaining is 0.01s", Near(cd.RecastTimeRemainOneCharge,.01f));
Recast(1,3,2,60,20);
Check("synced charge becomes ready exactly at native first-charge boundary", cd.CurrentCharges == 1 && cd.HasOneCharge);
Check("synced one usable charge is not artificially recharging", Near(cd.RecastTimeRemainOneCharge,0));
Check("synced spare-charge check allows useful charge despite full-level remaining", cd.CooldownCheck(false,0));
Player.AnimationLock = .01f;
Check("ability animation lock still blocks ready synced charge", !cd.CooldownCheck(true,0));
Recast(1,3,3,60,0,false);
Check("inactive detail provides synced one charge", cd.CurrentCharges == 1 && cd.HasOneCharge);
Recast(1,3,3,60,0,false); ActionIdHelper.MissingDetail = true;
Check("missing detail does not invent multi-charge count", cd.CurrentCharges == 1);
ActionManager.Missing = true;
Check("unavailable ActionManager reports zero charges", cd.CurrentCharges == 0);
Recast(2,3,1,60,30);
Check("synced two-charge action reports native current charges", cd.MaxCharges == 2 && cd.CurrentCharges == 1);
Check("remaining to second charge uses next 20s boundary", Near(cd.RecastTimeRemainOneCharge,10));
Check("forecast two usable charges exactly at ten seconds", !cd.WillHaveXCharges(2,9.99f) && cd.WillHaveXCharges(2,10));
Check("cannot forecast third charge when synced to two", !cd.WillHaveXCharges(3,200));
Recast(2,3,2,60,40);
Check("two-charge synced cap permits charge use", cd.CooldownCheck(false,0));
Recast(3,3,1,60,20); DataCenter.Level = 100;
Check("unsynced charge count remains native", cd.MaxCharges == 3 && cd.CurrentCharges == 1);
Check("full-level three charges forecast only at 40 seconds", !cd.WillHaveXCharges(3,39.99f) && cd.WillHaveXCharges(3,40));
Recast(1,3,2,60,19);
DataCenter.DefaultGCDRemain = 1.0f; action.Info.IsRealGCD = true;
Check("GCD action may select a charge that returns by next GCD", cd.CooldownCheck(true,0));
DataCenter.DefaultGCDRemain = .99f;
Check("GCD action may not select a charge that returns after next GCD", !cd.CooldownCheck(true,0));

IPCSubscriber_Common.Ready = true;
uint tactician = (uint)ActionID.TacticianPvE;
var actionPlan = new BMRPlannedAction("ClassMCHUtility","Tactician","Use",1,tactician,42,52,0,0);
string ValidPlan(params BMRPlannedAction[] plan) => JsonSerializer.Serialize(plan);
EzIPC.Reply = _ => ValidPlan(actionPlan);
var upcoming = BMRPlan_IPCSubscriber.GetUpcomingPlannedActions(150);
Check("valid plan JSON preserves exact DTO fields", upcoming is { Count: 1 } && upcoming[0] == actionPlan);
foreach (var bad in new[]{ "", "null", "{", "{}", "[{]" })
{
    EzIPC.Reply = _ => bad;
    Check("unreadable/absent answer is unknown: " + bad, BMRPlan_IPCSubscriber.GetUpcomingPlannedActions(150) == null);
}
EzIPC.Reply = _ => throw new InvalidOperationException("provider unloaded");
Check("throwing endpoint is unknown", BMRPlan_IPCSubscriber.GetUpcomingPlannedActions(150) == null);
EzIPC.Reply = _ => "[]";
Check("readable empty plan is distinct from transport failure", BMRPlan_IPCSubscriber.GetUpcomingPlannedActions(150) is { Count: 0 });
EzIPC.Reply = _ => ValidPlan(actionPlan);
Check("recovery after failure reads new plan", BMRPlan_IPCSubscriber.GetUpcomingPlannedActions(150) is { Count: 1 });
foreach (var (version,mch,brd) in new[]{(0,false,false),(1,true,false),(2,true,true),(3,true,true)})
{
    EzIPC.Version = () => version;
    Check($"handoff v{version} ownership", BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner == mch && BMRPlan_IPCSubscriber.HasNativeBrdWeaveOwner == brd);
}
EzIPC.Version = () => throw new InvalidOperationException("old BMR");
Check("handoff throw fails open to legacy ownership", !BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner && !BMRPlan_IPCSubscriber.HasNativeBrdWeaveOwner);
EzIPC.Version = () => 2; IPCSubscriber_Common.Ready = false;
Check("disconnected plugin cannot own weave", !BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner && !BMRPlan_IPCSubscriber.HasNativeBrdWeaveOwner);
IPCSubscriber_Common.Ready = true;
DataCenter.InCombat = true; Service.Config.UseBmrPlan = true;
void AgeCache()
{
    const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
    if (typeof(BMRPlan_IPCSubscriber).GetField("_cooldownPlanCache", flags) is { } cache)
        cache.SetValue(null, null);
    else
        typeof(BMRPlan_IPCSubscriber).GetField("_cooldownPlanAt", flags)!.SetValue(null,Environment.TickCount64-1100);
}
AgeCache();
Check("soon planned action reserves matching cooldown", BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
var reads = EzIPC.Reads;
Check("same polling interval reuses cached answer", BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads == reads);
Check("unrelated action is not held", !BMRPlan_IPCSubscriber.PlanNeedsSoon((uint)ActionID.DismantlePvE,90,false));
Check("recast exactly equal to plan activation does not hold", !BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,42,false));
DataCenter.CommandStatus = AutoStatus.DefenseArea;
Check("manual defense bypasses hold", !BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
DataCenter.CommandStatus = AutoStatus.DefenseSingle;
Check("single command bypass only when configured", !BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,true) && BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
DataCenter.CommandStatus = AutoStatus.None;
IPCSubscriber_Common.Ready = false;
Check("unready IPC ignores cached plan", !BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
IPCSubscriber_Common.Ready = true;
AgeCache(); EzIPC.Reply = _ => throw new InvalidOperationException("disconnected");
Check("failed fresh poll releases cooldown instead of stale hold", !BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
AgeCache(); EzIPC.Reply = _ => ValidPlan(actionPlan);
Check("fresh successful poll resumes hold after outage", BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
DataCenter.InCombat = false;
Check("outside combat no plan hold", !BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
DataCenter.InCombat = true; Service.Config.UseBmrPlan = false; EzIPC.Version = () => 0;
Check("no native owner and no enabled planner means no hold", !BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));

int calls = 0;
var gate = Svc.PluginInterface.Gate;
Svc.PluginInterface.Missing = true;
Check("missing actions-changed endpoint returns false", !BMRPlan_IPCSubscriber.SubscribeActionsChanged(() => calls++));
Svc.PluginInterface.Missing = false; gate.ThrowSubscribe = true;
Check("subscription exception returns false", !BMRPlan_IPCSubscriber.SubscribeActionsChanged(() => calls++));
gate.ThrowSubscribe = false;
Check("subscription recovers", BMRPlan_IPCSubscriber.SubscribeActionsChanged(() => calls++));
var versionBefore = BMRPlan_IPCSubscriber.PlanVersion;
gate.Raise();
Check("plan-changed callback increments version exactly once", calls == 1 && BMRPlan_IPCSubscriber.PlanVersion == versionBefore+1);
Check("resubscription succeeds", BMRPlan_IPCSubscriber.SubscribeActionsChanged(() => calls += 10));
gate.Raise();
Check("replacing subscriber does not duplicate old callbacks", calls == 11 && BMRPlan_IPCSubscriber.PlanVersion == versionBefore+2);
BMRPlan_IPCSubscriber.UnsubscribeActionsChanged();
gate.Raise();
Check("normal unsubscribe removes event", calls == 11 && BMRPlan_IPCSubscriber.PlanVersion == versionBefore+2);
// BMR's Dispose emits only Disposed after clearing prior events. RSR subscribes
// only to Plan.ActionsChanged. A short provider/readiness gap can therefore have
// no such event, even if observed by PlanNeedsSoon. Exercise real subscriber
// read path, simulated transport observations only (not a real Dalamud reload).
var cacheFailures=new List<string>();
void CacheCheck(string label, bool ok)
{
    if(ok) Check(label,true);
    else { Console.WriteLine("FAIL "+label); cacheFailures.Add(label); }
}
Service.Config.UseBmrPlan=true;
DataCenter.InCombat=true;
DataCenter.CommandStatus=0;
IPCSubscriber_Common.Ready=true;
EzIPC.Version=()=>2;
EzIPC.Reply=_=>ValidPlan(actionPlan);
AgeCache();
Check("context-loss fixture primes actual positive reservation",BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
int beforeLoss=EzIPC.Reads;
IPCSubscriber_Common.Ready=false;
Check("observed disconnected frame releases hold without IPC",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeLoss);
EzIPC.Reply=_=>"[]";
IPCSubscriber_Common.Ready=true;
CacheCheck("observed reconnect within cache interval reads new empty provider plan",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeLoss+1);
int afterReconnect=EzIPC.Reads;
CacheCheck("new empty plan reuses normal cache cadence",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==afterReconnect);

EzIPC.Reply=_=>ValidPlan(actionPlan);
AgeCache();
Check("combat boundary fixture primes positive reservation",BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
DataCenter.InCombat=false;
Check("observed out of combat cannot hold",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
DataCenter.InCombat=true;
EzIPC.Reply=_=>"[]";
int beforeCombat=EzIPC.Reads;
CacheCheck("new observed combat context cannot reuse prior positive plan",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeCombat+1);

EzIPC.Reply=_=>ValidPlan(actionPlan);
AgeCache();
Check("owner boundary fixture primes positive",BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
Service.Config.UseBmrPlan=false;
EzIPC.Version=()=>0;
Check("observed no planner nor native owner cannot hold",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
Service.Config.UseBmrPlan=true;
EzIPC.Reply=_=>"[]";
int beforeOwner=EzIPC.Reads;
CacheCheck("restored observed ownership context rereads instead of prior positive",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeOwner+1);

EzIPC.Reply=_=>ValidPlan(actionPlan);
AgeCache();
Check("failure boundary fixture primes positive",BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
AgeCache();
EzIPC.Reply=_=>throw new InvalidOperationException("unreadable provider");
int beforeFailure=EzIPC.Reads;
CacheCheck("failed fresh refresh does not retain prior positive",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeFailure+1);
CacheCheck("same context unreadable attempt is throttled but never positive",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeFailure+1);
IPCSubscriber_Common.Ready=false;
Check("observed gap after failed refresh still cannot hold",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
IPCSubscriber_Common.Ready=true;
EzIPC.Reply=_=>ValidPlan(actionPlan);
CacheCheck("observed reconnect bypasses failed-attempt cadence and fresh positive returns",BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeFailure+2);

Check("subscribe actual existing plan-change gate for cache boundary",BMRPlan_IPCSubscriber.SubscribeActionsChanged(()=>{}));
EzIPC.Reply=_=>ValidPlan(actionPlan);
AgeCache();
Check("event boundary fixture primes positive",BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
EzIPC.Reply=_=>"[]";
int beforeEvent=EzIPC.Reads;
gate.Raise();
CacheCheck("delivered event invalidates cached positive immediately",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeEvent+1);
AgeCache();
EzIPC.Reply=_=>{gate.Raise(); return ValidPlan(actionPlan);};
CacheCheck("event during actual read cannot publish prior context",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
EzIPC.Reply=_=>"[]";
CacheCheck("next read after raced event uses new context",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
AgeCache();
int beforeThrowEvent=EzIPC.Reads;
EzIPC.Reply=_=>{gate.Raise(); throw new InvalidOperationException("old provider query failed during revocation");};
CacheCheck("event during throwing query releases advice",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeThrowEvent+1);
EzIPC.Reply=_=>ValidPlan(actionPlan);
CacheCheck("throwing old generation cannot throttle or resurrect current generation",BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeThrowEvent+2);
EzIPC.Reply=_=>ValidPlan(actionPlan);
gate.Raise();
CacheCheck("a subsequent valid generation can acquire healthy advice",BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false));
BMRPlan_IPCSubscriber.UnsubscribeActionsChanged();
EzIPC.Reply=_=>"[]";
int beforeDetach=EzIPC.Reads;
CacheCheck("explicit event-subscription detach cannot retain prior positive advice",!BMRPlan_IPCSubscriber.PlanNeedsSoon(tactician,90,false) && EzIPC.Reads==beforeDetach+1);
BMRPlan_IPCSubscriber.UnsubscribeActionsChanged();
if(cacheFailures.Count!=0){ Console.WriteLine($"AUTHORITY RESULT {cacheFailures.Count} failed"); Environment.ExitCode=1; return; }
Check("resubscription before disposal", BMRPlan_IPCSubscriber.SubscribeActionsChanged(() => calls++));
BMRPlan_IPCSubscriber.Dispose();
gate.Raise();
Check("dispose removes callback and releases binding", calls == 11 && IPCSubscriber_Common.Disposed == 1);

// Missing binding must be tested in a fresh process before the CLR type initializer.
var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
    start.ArgumentList.Add(typeof(FakeAction).Assembly.Location);
start.ArgumentList.Add("--unbound");
using var child = Process.Start(start)!;
child.WaitForExit();
Check("unbound endpoint subprocess succeeds", child.ExitCode == 0);
Console.WriteLine($"RESULT {passed} passed (production cooldown and IPC subscriber, simulated external boundary)");
Environment.ExitCode = NativeInvocationFaultCheck.Run();
