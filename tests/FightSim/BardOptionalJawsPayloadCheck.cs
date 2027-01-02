using System.Reflection;
using RotationSolver.Engine.Actions;
using RotationSolver.Engine.Data;
using RotationSolver.Engine.State;
using RotationSolver.Rotations.Ranged.Bard;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

// Production-source GCD selection on the modeled action/status boundary.
// A finite transformed Blast entitlement that cannot survive another normal GCD
// is compared only with OPTIONAL buff-end Iron Jaws, never genuinely due upkeep.
internal static class BardOptionalJawsPayloadCheck
{
    internal static void Run(Timeline timeline)
    {
        int pass = 0, fail = 0;
        void Check(string label, bool ok)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {label}"); if (ok) pass++; else fail++;
        }
        TimelineActor Actor(string name, uint id, float x, bool targetable) => new(name,id,name,[[0f,targetable?1000f:50f]],[[0f,1f]],[[0f,x,110f]],null);
        BRD_Reborn Reset(float blast=1.8f, float dots=40f, bool burst=true, int level=100, bool enableBlast=true,
            int targets=1, float downtime=float.MaxValue, float ttk=500f, bool targetable=true)
        {
            var fixture=timeline with
            {
                Duration=1000,
                Actors=Enumerable.Range(0,targets).Select(i=>Actor("boss"+i,0x45A9u+(uint)i,100f+i,targetable)).ToList(),
                PartyJobs=["BRD","NIN"], PartyBuffs=[], PlayerDebuffs=[], EnemyDebuffs=[], LoggedCasts=[], EnemyCasts=[],
                PlayerTarget=[],PlayerPos=[[0f,100f,100f]], PlanWindows=[]
            };
            Game.Reset(fixture,new Bard(.2f,.2f),0);
            Game.Step(100f); Game.Level=level; Game.TtkOverride=ttk; Game.ForecastOverride=(downtime,float.MaxValue);
            Bard.Gauge.SoulVoice=0;
            foreach(var target in Game.Hostiles)
            {
                target.Statuses[StatusID.Stormbite]=dots;
                target.Statuses[StatusID.CausticBite]=dots;
                if(burst) target.Statuses[StatusID.Dokumori]=10f;
            }
            if(burst)
            {
                Game.Player.Statuses[StatusID.BattleVoice]=2f;
                Game.Player.Statuses[StatusID.RagingStrikes]=2f;
                Game.Player.Statuses[StatusID.Medicated]=10f;
            }
            Game.AutoBurst=burst;
            if(blast>0f) Game.Player.Statuses[StatusID.BlastArrowReady]=blast;
            BRD_Reborn.BlastArrowPvE.Config.IsEnabled=enableBlast;
            return new BRD_Reborn();
        }
        var selector=typeof(BRD_Reborn).GetMethod("GeneralGCD",BindingFlags.Instance|BindingFlags.NonPublic)!;
        IAction? SelectAction(BRD_Reborn r)
        {
            object?[] args=[null];
            return (bool)selector.Invoke(r,args)! ? args[0] as IAction : null;
        }
        ActionID Select(BRD_Reborn r) => SelectAction(r) is { } a ? (ActionID)a.ID : 0;
        void Selects(string name,BRD_Reborn rotation,ActionID expected)
        {
            var actual=Select(rotation);
            Check($"{name}: expected {expected}, got {actual}",actual==expected);
        }
        var previous=BRD_Reborn.BlastArrowPvE.Config.IsEnabled;
        try
        {
            var last=Reset();
            Check("fixture admits native-modeled transformed Blast before deadline", BRD_Reborn.BlastArrowPvEReady && BRD_Reborn.BlastArrowPvE.CanUse(out _));
            Selects("finite last-chance Blast outranks optional early jaws",last,BlastArrowPvE);
            var sequence=Reset();
            var chosen=SelectAction(sequence);
            if(chosen is not null)Game.Execute(chosen);
            Game.Step(Game.GcdTotal+.01f);
            Check("one selected modeled GCD spends Blast before it expires rather than dropping entitlement",
                Game.DamageApplications.Any(d=>d.Applied&&d.Action=="BlastArrow")&&!BRD_Reborn.BlastArrowPvEReady);
            Selects("long Blast entitlement preserves optional burst snapshot",Reset(blast:7f),IronJawsPvE);
            Selects("no Blast entitlement preserves optional burst snapshot",Reset(blast:0f),IronJawsPvE);
            Selects("disabled Blast preserves optional burst snapshot",Reset(enableBlast:false),IronJawsPvE);
            Selects("synced level without Blast preserves optional burst snapshot",Reset(level:80),IronJawsPvE);
            Selects("genuinely due ordinary jaws remains prior even if Blast short",Reset(dots:1.2f),IronJawsPvE);
            Selects("no-burst ordinary Blast remains",Reset(burst:false),BlastArrowPvE);
            Selects("imminent downtime skips optional snapshot, keeps existing Blast",Reset(downtime:5f),BlastArrowPvE);
            Selects("AoE last-chance Blast outranks optional early jaws",Reset(targets:3),BlastArrowPvE);
            Selects("AoE distant Blast preserves optional snapshot",Reset(blast:7f,targets:3),IronJawsPvE);
            var hawk=Reset();
            Game.Player.Statuses[StatusID.BattleVoice]=3.2f;Game.Player.Statuses[StatusID.RagingStrikes]=3.2f;
            Game.Player.Statuses[StatusID.HawksEye_3861]=20f;
            Selects("existing early Hawk spend remains prior rather than altering other payload policies",hawk,RefulgentArrowPvE);
            Selects("currently untargetable actor cannot admit Blast",Reset(targetable:false),0);
            var boundary=Reset();
            Game.Player.Statuses[StatusID.BlastArrowReady]=DataCenter.GCDTime(1);
            Selects("entitlement exactly one normal GCD does not gain last-chance privilege",boundary,IronJawsPvE);
            Selects("insufficient modeled current application lead preserves optional snapshot",Reset(blast:.2f),IronJawsPvE);
            Selects("unknown actor lifetime cannot enlarge last-chance exception",Reset(ttk:float.NaN),IronJawsPvE);
            Selects("short target lifetime keeps ordinary existing Blast, no optional snapshot",Reset(ttk:4f),BlastArrowPvE);
            var other=Reset(targets:2);
            var priorCanTarget=BRD_Reborn.BlastArrowPvE.Setting.CanTarget;
            try
            {
                var otherActor=Game.Hostiles[1];
                BRD_Reborn.BlastArrowPvE.Setting.CanTarget=t=>t==otherActor;
                Selects("Blast resolved to another actor does not enlarge exception",other,IronJawsPvE);
            }
            finally { BRD_Reborn.BlastArrowPvE.Setting.CanTarget=priorCanTarget; }
            Selects("unknown timer sentinel does not gain last-chance privilege",Reset(blast:float.MaxValue),IronJawsPvE);
            // Conservative exclusion of all observed/pending other major payloads:
            // do not solve both-expire ambiguity by silently making Blast higher priority.
            foreach(var entitlement in new[]{StatusID.Barrage,StatusID.ResonantArrowReady,StatusID.RadiantEncoreReady})
            {
                foreach(var (timer,label) in new[]{(1.8f,"expiring"),(float.MaxValue,"unknown"),(20f,"distant")})
                {
                    var competing=Reset();
                    Game.Player.Statuses[entitlement]=timer;
                    Selects($"competing {entitlement} {label} preserves existing optional branch",competing,IronJawsPvE);
                }
            }
            var onlyOrdinary=Reset(burst:false);Game.Player.Statuses[StatusID.Barrage]=10f;
            Selects("ordinary Barrage remains before Blast outside optional branch",onlyOrdinary,RefulgentArrowPvE);
            var manualBuffs=Reset();Game.AutoBurst=false;
            Selects("manual AutoBurst off with live buffs preserves optional snapshot",manualBuffs,IronJawsPvE);
        }
        finally { BRD_Reborn.BlastArrowPvE.Config.IsEnabled=previous; }

        var track=typeof(BRD_Reborn).GetMethod("TrackDotSnapshots",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var dotsField=typeof(BRD_Reborn).GetField("_dots",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var observed=Reset(blast:0,dots:20,burst:false);
        var observedTarget=Game.Hostiles[0];
        (float Remain,float Snapshot) Observation()=>
            ((Dictionary<ulong,(float Remain,float Snapshot)>)dotsField.GetValue(observed)!)[observedTarget.GameObjectId];
        track.Invoke(observed,null);
        Game.Player.Statuses[StatusID.RagingStrikes]=2f;
        observedTarget.Statuses[StatusID.Stormbite]=float.MaxValue; // pending/unreadable timer boundary only
        track.Invoke(observed,null);
        Check("pending observation preserves prior finite timer rather than using current buff as confirmed snapshot",Observation()==(20f,1f));
        Game.Player.Statuses.Remove(StatusID.RagingStrikes);
        observedTarget.Statuses[StatusID.Stormbite]=45f;
        track.Invoke(observed,null);
        Check("later finite jump stores observation-time estimate after buff faded, not an application-receipt multiplier",Observation()==(45f,1f));
        observedTarget.Statuses[StatusID.Stormbite]=20f;
        track.Invoke(observed,null);
        Game.Player.Statuses[StatusID.RagingStrikes]=2f;
        observedTarget.Statuses[StatusID.Stormbite]=45f;
        track.Invoke(observed,null);
        Check("timer jump alone samples current buff even with no modeled native action request or effect",Math.Abs(Observation().Snapshot-1.15f)<.001f && Game.Casts.Count==0);

        Console.WriteLine($"BRD optional Jaws/Blast boundary: {pass} passed, {fail} failed; actual selector with modeled status/native action boundary.");
        if(fail!=0)throw new InvalidOperationException("BRD optional Jaws/Blast boundary failed");
    }
}
