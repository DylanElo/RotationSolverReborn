using System.Reflection;
using System.Collections;
using RotationSolver.Engine.Actions;
using RotationSolver.Engine.Data;
using RotationSolver.Engine.State;
using RotationSolver.RebornRotations.Ranged;
using RotationSolver.Rotations;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

/// <summary>Real MCH Plan/Sync selection and diagnostic members; the game/IPC boundary supplies explicit observations.</summary>
internal static class MchDiagnosticPurityCheck
{
    private static List<string>? _probes, _ui, _logs;
    private static bool _failPlanProbe;
    internal static void ObserveProbe(string name)
    {
        _probes?.Add(name);
        if (_failPlanProbe && name=="plan IPC") throw new InvalidOperationException("synthetic plan poll failure");
    }
    internal static void ObserveActionProbe(ActionID action) => _probes?.Add("CanUse:"+action);
    internal static void ObserveUi(string text) => _ui?.Add(text);
    internal static void ObserveLog(string text) => _logs?.Add(text);
    private static readonly IBaseAction NoGcd = BaseAction.Create(None, (ref ActionSetting _) => { });
    private static int _passed;
    private static readonly List<string> Failed = [];

    private static PropertyInfo Property(object instance,string name) =>
        Types(instance).Select(t=>t.GetProperty(name, BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))
            .First(p=>p!=null)!;
    private static IEnumerable<Type> Types(object instance) { for(var t=instance.GetType();t!=null;t=t.BaseType) yield return t; }
    private static object? Field(object instance,string name) =>
        Types(instance).Select(t=>t.GetField(name, BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))
            .First(f=>f!=null)!.GetValue(instance);
    private static object? Decision(MCH_Plan r) => Property(r,"Decision").GetValue(r);
    private static void LogState(MCH_Plan r) => typeof(MCH_SyncPlus)
        .GetMethod("LogRotationState",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(r,null);
    private static void Require(bool condition,string message) { if(!condition) throw new InvalidOperationException(message); }
    private static void Check(string name,Action act)
    {
        try { act(); _passed++; Console.WriteLine("PASS "+name); }
        catch(Exception e) { Failed.Add(name); Console.WriteLine("FAIL "+name+": "+(e.InnerException?.Message??e.Message)); }
        finally { _probes=null; _ui=null; _logs=null; _failPlanProbe=false; DataCenter.CurrentRotation=null; }
    }

    private static Timeline Fixture() => new("MCH diagnostic purity", "MCH", 200,
        [new("boss",0x45A9,"FRU pair",[[0,2000]],[[0,1]],[[0,100,100]],null)],
        [[0,100,100]],[],[new("Starry Muse","PCT",1.05f,90,130)],
        [new("Dead",101,104)],[new(95,120,false)],[],0,[],[],[],"MCH",["MCH","PCT"],[]);
    private static MCH_Plan Setup(bool logging, float now=100)
    {
        var reset=typeof(MchQueenDecisionCheck).GetMethod("Reset",BindingFlags.Static|BindingFlags.NonPublic)!;
        var r=(MCH_Plan)reset.Invoke(null,[0x45A9u,now,true,1f,Fixture()])!;
        DataCenter.CurrentRotation=r;
        Property(r,"LogBurstReport").SetValue(r,logging);
        Property(r,"UseEncounterTimeline").SetValue(r,false);
        Game.TtkOverride=100;
        Game.ForecastOverride=(90,100);
        Machinist.Gauge.Heat=100;
        Machinist.Gauge.Battery=80;
        Game.Player.Statuses[StatusID.FullMetalMachinist]=25;
        Game.Player.Statuses[StatusID.Hypercharged]=25;
        foreach(var a in new[]{WildfirePvE,HyperchargePvE,FullMetalFieldPvE,BarrelStabilizerPvE})
            Game.Cooldown(a).FullAt=0;
        return r;
    }

    private static string State(MCH_Plan r)
    {
        // All fields below belong to decision, tracking or plan state, never log-only debounce.
        string[] names=["_decision","_decisionComputedAt","_decisionComputedInCombat","_lastEncounterTime",
            "_lastObservedPartyBurstAt","_observedPartyBurstCycle","_partyBurstStartedAt","_anchorWorthyStartedAt",
            "_wildfireReadyAt","_wildfireWasReady","_hadWildfire","_buffWaitStartedAt","_lastPartyBuffScanAt",
            "_expectedPartyBuffs","_activePartyBuffs","_expectedPartyBuffsCount","_pendingWildfireReason",
            "_pendingWildfireActiveBuffs","_pendingWildfireExpectedBuffs","_queenDeployedThisFight","_robotWasActive",
            "_queenGeneratorHoldStartedAt","_reserveHeatForPandora","_planSeen","_polledAt","_answeredAt",
            "_lastAttackableQueenPhase","_windowEnd","_potionWindowEnd","_planVersion","_interruptionStartedAt",
            "_partyAnchorNeedsRecovery"];
        return string.Join("|",names.Select(n=>n+":"+Field(r,n)))+"|seen="+((IEnumerable)Field(r,"_observedPartyBuffs")!).Cast<object>().Count()
            +"|uses="+((IEnumerable)Field(r,"_wildfireUses")!).Cast<object>().Count()
            +"|base-time="+typeof(MCH_SyncPlus).GetField("_lastEncounterTime",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(r)
            +"|dungeon="+string.Join(",",Field(r,"_dungeon")!.GetType().GetFields(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)
                .Where(f=>f.FieldType.IsPrimitive||f.FieldType.IsEnum).Select(f=>f.Name+":"+f.GetValue(Field(r,"_dungeon"))));
    }

    private static (string[] Probes,string[] Ui,string[] Logs) Observe(Action action)
    {
        _probes=[];_ui=[];_logs=[];
        try { action(); return (_probes.ToArray(),_ui.ToArray(),_logs.ToArray()); }
        finally { _probes=null;_ui=null;_logs=null; }
    }

    private static void AssertPureUi(MCH_Plan r,bool expectSample)
    {
        var before=State(r);
        var casts=Game.Casts.Count;
        var observed=Observe(r.DisplayRotationStatus);
        Require(before==State(r),"diagnostic read mutated selector/plan observation state");
        Require(casts==Game.Casts.Count,"diagnostic read emitted selection/cadence trace");
        Require(observed.Logs.Length==0,"UI read emitted selector/plan diagnostic logs");
        Require(observed.Probes.Length==0,"diagnostic read probed native/plan boundary: "+string.Join(",",observed.Probes));
        Require(observed.Ui.Any(x=>x.Contains(expectSample?"cached selector value":"no current selector sample",StringComparison.OrdinalIgnoreCase)),
            "diagnostic did not distinguish prior sample from missing/current invalid state");
        if (expectSample) Require(observed.Ui.Any(x=>x.Contains("may predate latest attempt",StringComparison.Ordinal)),
            "cache stamp alone must not label attempted computation as a fresh completed sample");
    }

    public static void Run()
    {
        var sourceReceipts=typeof(MchDiagnosticPurityCheck).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(a=>a.Key.StartsWith("MCH.SourceSHA256.",StringComparison.Ordinal)||a.Key.StartsWith("MCH.ForkSHA256.",StringComparison.Ordinal)).ToArray();
        if(sourceReceipts.Length!=5 || sourceReceipts.Any(a=>a.Value?.Length!=64))
            throw new InvalidOperationException("Missing compiled Machinist source fingerprints");
        foreach(var source in sourceReceipts)Console.WriteLine($"SOURCE {source.Key} {source.Value}");
        Check("fresh skipped selector UI is pure",()=>{var r=Setup(false);AssertPureUi(r,false);});
        Check("same-time actual selector sample UI is explicitly retrospective",()=>{var r=Setup(false);Decision(r);AssertPureUi(r,true);});
        Check("later skipped selector UI does not roll plan or trackers forward",()=>{var r=Setup(false);Decision(r);Game.Step(5);AssertPureUi(r,false);});
        Check("dead actor UI observes no current selector sample",()=>{var r=Setup(false);Decision(r);Game.Step(2);Require(Game.Player.IsDead,"death fixture missing");AssertPureUi(r,false);});
        Check("out-of-combat UI cannot establish a new observation",()=>{var r=Setup(false,201);Require(!Game.InCombat,"out-of-combat fixture missing");AssertPureUi(r,false);});
        Check("combat end with earlier selector sample is pure",()=>{var r=Setup(false);Decision(r);Game.Step(101);Require(!Game.InCombat,"combat-end fixture missing");AssertPureUi(r,false);});
        Check("old rotation UI after selection changes is pure",()=>{var r=Setup(false);Decision(r);DataCenter.CurrentRotation=new BRD_Plan();AssertPureUi(r,false);});
        Check("old MCH instance with changed native job cannot sample",()=>{var r=Setup(false);Decision(r);Game.Reset(Fixture(),new Bard(.2f,.2f),0);Game.Step(100);AssertPureUi(r,false);});
        Check("same-time preview does not rewrite actual sampled state",()=>{var r=Setup(false);Decision(r);Game.CurrentTargetOverride=new(){GameObjectId=999,BaseId=0x45AB,Name="different actor"};AssertPureUi(r,true);});
        Check("failed selector attempt UI never claims a fresh completed sample",()=>{
            var r=Setup(false); _failPlanProbe=true; bool failed=false;
            try { Decision(r); } catch(TargetInvocationException e) when(e.InnerException?.Message=="synthetic plan poll failure") { failed=true; }
            finally { _failPlanProbe=false; }
            Require(failed,"fixture must fail after decision cache stamp, before completed result");
            AssertPureUi(r,true);
        });
        Check("actual selector can still refresh after skipped UI",()=>{
            (string State,uint? Action) Sample(bool ui){var r=Setup(false);Decision(r);Game.Step(5);if(ui)r.DisplayRotationStatus();var a=r.NextAbility(NoGcd);return(State(r),a?.ID);}
            Require(Sample(false)==Sample(true),"next actual selection differs after earlier UI");
        });
        Check("actual selector can still refresh after death and job state skips",()=>{
            (string State,uint? Action) Sample(bool ui){var r=Setup(false);Decision(r);Game.Step(2);if(ui)r.DisplayRotationStatus();Game.Step(3);var a=r.NextAbility(NoGcd);return(State(r),a?.ID);}
            Require(Sample(false)==Sample(true),"death-time diagnostic advanced tracker or changed future selection");
        });
        Check("direct log of an actual sample adds no native probes",()=>{
            var r=Setup(false);Decision(r);var before=State(r);
            Property(r,"LogBurstReport").SetValue(r,true);
            var seen=Observe(()=>LogState(r));
            Require(seen.Probes.Length==0,"log invoked selector probes: "+string.Join(",",seen.Probes));
            Require(before==State(r),"log mutated selector observation state");
            Require(seen.Logs.Count(x=>x.Contains("gauge[")&&x.Contains("plan[")&&x.Contains("buffs["))==1,
                "pure diagnostic must still emit the gauge/plan/buff snapshot");
            var repeated=Observe(()=>LogState(r));
            Require(repeated.Probes.Length==0 && repeated.Logs.Length==0,"same-state diagnostic should be debounced without probes");
        });
        Check("logging on and off preserves exact actual selector probes and state",()=>{
            (string State,string Probes,uint? Action) Sample(bool logging)
            {var r=Setup(logging);IAction? a=null;var seen=Observe(()=>a=r.NextAbility(NoGcd));return(State(r),string.Join("|",seen.Probes),a?.ID);}
            var off=Sample(false);var on=Sample(true);
            Require(off==on,"logging changed selector native/IPC probes or state; OFF="+off.Probes+" ON="+on.Probes);
        });
        Check("logging toggles before repeated selection do not add speculative probes",()=>{
            (string State,string Probes,uint? Action) Sample(bool logging)
            {var r=Setup(false);Decision(r);Game.Step(5);Property(r,"LogBurstReport").SetValue(r,logging);IAction? a=null;var seen=Observe(()=>a=r.NextAbility(NoGcd));return(State(r),string.Join("|",seen.Probes),a?.ID);}
            Require(Sample(false)==Sample(true),"logging toggles altered later selector probes or decision");
        });
        Console.WriteLine($"MCH diagnostic purity: {_passed} passed, {Failed.Count} failed; actual rotation with modeled action/game boundary.");
        if(Failed.Count!=0)throw new InvalidOperationException(string.Join("; ",Failed));
    }
}
