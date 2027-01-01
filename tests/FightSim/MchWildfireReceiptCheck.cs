using System.Reflection;
using RotationSolver.Engine.State;
using RotationSolver.Engine.Helpers;
using RotationSolver.Engine.Data;
using RotationSolver.Engine.Actions;
using static RotationSolver.RebornRotations.Ranged.MchWildfireContinuation.Stage;
using RotationSolver.RebornRotations.Ranged;
using RotationSolver.Rotations.Ranged.Machinist;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

/// <summary>Jan 2 M9S source-level selector, with accepted and effect callbacks delivered separately.</summary>
internal static class MchWildfireReceiptCheck
{
    private static int _checks;
    public static void Run()
    {
        foreach (var fullMetal in new[] { false, true })
        foreach (var confirmed in new[] { false, true })
        foreach (var blocked in new[] { false, true })
            Selector(fullMetal, confirmed, blocked);
        Synced();
        Contract();
        Console.WriteLine($"MCH native receipt transaction: {_checks} checks passed (modeled game boundary).");
    }

    private static void Selector(bool fullMetal, bool confirmed, bool blocked)
    {
        var rotation = (MCH_Plan)typeof(MchQueenDecisionCheck).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [19167u, 100f, true, 1f, null])!;
        Game.IsInFRU = false;
        var plan = typeof(MCH_Plan).GetProperty("SyncPlusBurstPlan", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        plan.SetValue(rotation, Enum.Parse(plan.PropertyType, "Personal"));
        Game.TtkOverride = 250;
        Machinist.Gauge.Heat = 0;
        Machinist.Gauge.Battery = 60;
        Game.Player.Statuses[StatusID.Hypercharged] = 25;
        Game.Player.Statuses[StatusID.FullMetalMachinist] = 25;
        Game.Cooldown(ReassemblePvE).FullAt = 0;
        Game.Cooldown(DrillPvE).FullAt = 0;
        Game.Cooldown(WildfirePvE).FullAt = 0;
        if (!fullMetal)
        {
            if (!MCH_Reborn.FullMetalFieldPvE.CanUse(out var fmf, skipTTKCheck:true)) throw new Exception("FMF fixture not ready");
            Game.Execute(fmf);
        }
        Game.Step(.486f);
        var b = DataCenter.Weaves = new();
        var target = Game.Target.GameObjectId;
        var t = (double)Game.Now;
        Game.Cooldown(WildfirePvE).FullAt = Game.Now + 120;
        b.Record(true, (uint)FullMetalFieldPvE, 3038, 3038, t-.486, target);
        b.RecordRequest((uint)WildfirePvE, 3039, t, target);
        Game.Step(.271f);
        if (confirmed) b.Record(false, (uint)WildfirePvE, 3039, 3039, (double)Game.Now, target);
        Game.Step(.240f);
        // Do not assign LastAction or self/target status; the native effect observer can precede those views.
        if (!MCH_Reborn.DrillPvE.CanUse(out var drill, skipTTKCheck:true)) throw new Exception("Drill fixture not ready");
        if (!MCH_Reborn.HyperchargePvE.CanUse(out _, skipTTKCheck:true)) throw new Exception("HC fixture not ready");
        // The fake boundary models BMR's required weave hold rather than executing BMR or native IPC.
        DataCenter.WeaveSlotsSpent = blocked;
        if (confirmed && !fullMetal && !blocked)
        {
            var reserved = typeof(MCH_SyncPlus).GetProperty("ReserveWildfireReceiptWeave", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Game.CurrentTargetOverride = Game.Player;
            Require(!(bool)reserved.GetValue(rotation)!, "friendly/current mismatch cannot infer hostile receipt victim");
            Game.CurrentTargetOverride = null;
            Require((bool)reserved.GetValue(rotation)!, "preview's temporary ambiguous target must not latch abandonment");
        }
        var selected = rotation.NextAbility(drill);
        var label = $"t+.511 seq3039 FMF-held={fullMetal} effect={confirmed} utility-hold={blocked}";
        if (!fullMetal && confirmed && !blocked)
            Require(selected?.ID == (uint)HyperchargePvE, label + $": expected HC, got {(ActionID?)selected?.ID}");
        else
            Require(selected == null, label + ": receipt must not select an optional oGCD");
        if (fullMetal && confirmed)
            Require(rotation.NextGcd()?.ID == (uint)FullMetalFieldPvE, label + ": confirmed WF keeps prepared FMF next");
        if (blocked && !fullMetal)
            Require(rotation.NextGcd() != null, label + ": do not delay GCD for a blocked slot");
        // Both native and fake render state still need to be checked at .895; no fabricated hit credit.
        Game.Step(.384f);
        Game.Player.Statuses[StatusID.Wildfire_1946] = 9.105f;
        Game.Target.Statuses[StatusID.Wildfire] = 9.105f;
        DataCenter.WeaveSlotsSpent = false;
        if (!fullMetal && !confirmed)
            Require(rotation.NextAbility(drill)?.ID == (uint)HyperchargePvE, label + ": at +.895 actual victim status suffices without callback");
        DataCenter.Weaves = null;
    }
    private static void Synced()
    {
        foreach (var level in new[] { 45, 70, 90, 100 })
        {
            var rotation = (MCH_Plan)typeof(MchQueenDecisionCheck).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [19167u, 120f, true, 1f, null])!;
            Game.IsInFRU = false;
            Game.Level = level;
            Game.TtkOverride = 250;
            Machinist.Gauge.Heat = 50;
            Game.Cooldown(HyperchargePvE).FullAt = 0;
            Game.Cooldown(WildfirePvE).FullAt = Game.Now + 119;
            // A level-synced encounter never needs FMF to start its confirmed payload.
            var b = DataCenter.Weaves = new();
            var t = (double)Game.Now;
            var target = Game.Target.GameObjectId;
            b.RecordRequest((uint)WildfirePvE, 1, t-.511, target);
            b.Record(false,(uint)WildfirePvE, 1,1,t-.24,target);
            var noGcd = BaseAction.Create(ActionID.None, (ref ActionSetting _) => { });
            Require(rotation.NextAbility(noGcd)?.ID == (uint)HyperchargePvE, $"level {level}: confirmed Wildfire continues with paid Heat");
            DataCenter.Weaves = null;
        }
    }

    private static void Contract()
    {
        // Use native action IDs in the pure receipt harness; generated FightSim enum values are local.
        const uint wf = 2878, hc = 17209, det = 16766;
        const ulong victim = 0x4000BC6D;
        var rejected = new Dictionary<uint, double>();
        var b = new WeaveBudget();
        var tx = new MchWildfireContinuation();
        double start = 100;
        MchWildfireContinuation.Stage Read(double offset, ulong target = victim, bool active = true, bool metal = false,
            bool overheat = false, bool pay = true, bool ready = true, bool visible = false) =>
                tx.Read(b, start + offset, wf, hc, det, active, target, metal, overheat, pay, ready, visible,
                    (id, since) => rejected.TryGetValue(id, out var at) && at >= since);
        void Observe(double offset, ulong target = victim, bool active = true, bool visible = false) =>
            tx.Observe(b, start + offset, wf, active, target, visible,
                (id, since) => rejected.TryGetValue(id, out var at) && at >= since);
        void Reset()
        {
            b = new();
            tx = new();
            rejected.Clear();
        }
        void Request(ulong target = victim)
        {
            // Raw ID survives even if post-use adjustment already reports Detonator.
            b.TryUse(true, false, false, wf, () => { b.RecordRequest(det, 3039, start, target, rawRequestedId: wf); return true; }, now:start);
        }
        void Effect(ulong target = victim) => b.Record(false, wf, 3039, 3039, start + .271, target);

        // Native true alone: no sequence, no transaction.
        b.TryUse(true, false, false, wf, () => true, now: start);
        Require(Read(.1) == MchWildfireContinuation.Stage.None, "provisional native return cannot commit receipt");
        Reset();
        Request();
        Require(Read(.1) == AwaitingEffect, "raw accepted request, no effect");
        Require(Read(.511) == AwaitingEffect, "no speculative HC on unconfirmed accepted request");
        b.Record(false, wf, 55, 0, start+.6, victim);
        Require(Read(.7) == AwaitingEffect, "unsequenced inferred receipt does not prove effect");
        Require(b.TryGetReceipt(3039, out var inferred) && !inferred.Confirmed && inferred.UnsequencedEffectAt.HasValue,
            "inferred effect recorded separately");
        Require(Read(.895, visible:true) == HyperchargeNext, "verified live victim status preserves legacy continuation if effect callback is missing");
        Require(Read(1.1) == Abandoned, "missing effect timeout");
        Observe(1.1);
        Effect();
        Require(Read(1.2) == Abandoned, "late confirmation cannot resurrect abandoned reservation");
        Require(Read(1.6) == MchWildfireContinuation.Stage.None, "after deadline ordinary policy owns action");

        Reset();
        Request(); Effect();
        Require(Read(.511) == HyperchargeNext, "exact confirmed incident before visible status");
        Require(Read(.511, metal:true) == FullMetalFirst, "prepared field owns next GCD");
        b.RecordRequest(det, 3039, start + .45, victim, rawRequestedId:wf);
        b.Record(false, wf, 44, 3039, start + .49, victim);
        Require(b.TryGetReceipt(3039, out var receipt) && receipt.RequestObservedAt == start && receipt.EffectObservedAt == start + .271,
            "duplicate callbacks do not extend deadline");
        Require(Read(.511, target:0) == Abandoned, "temporary unresolved target cannot reserve");
        Require(Read(.511, ready:false) == Abandoned, "preview with temporarily unavailable cooldown cannot reserve");
        Require(Read(.511) == HyperchargeNext, "read-only candidate/diagnostic probes cannot latch abandonment");
        Observe(.511, target:0);
        Require(Read(.511) == HyperchargeNext, "authoritative unresolved target is neutral");
        Observe(.511, target:victim+1);
        Require(Read(.511, target:victim+1) == Abandoned, "observed target switch releases reservation");
        Require(Read(.6) == Abandoned, "switching back does not resurrect reservation");
        Reset();
        Request(); Effect(victim+1);
        Require(Read(.511) == Abandoned, "actual different effect target invalidates previous promise");
        Reset();
        Request(0xE0000000); Effect();
        Require(Read(.511) == HyperchargeNext, "confirmed resolved actor can disambiguate unknown native request target");
        Reset();
        Request(0); Effect(0);
        Require(Read(.511) == MchWildfireContinuation.Stage.None, "unknown actor never creates a receipt transaction");

        Reset();
        Request(); rejected[wf] = start + .2;
        Require(Read(.511) == Abandoned, "reported rejection closes unconfirmed request");
        Reset();
        Request(); Effect(); rejected[wf] = start - .01;
        Require(Read(.511) == HyperchargeNext, "old rejection does not close new request");
        Require(Read(.511, active:false) == Abandoned, "inactive or imminent forced downtime cancels reservation");
        Observe(.511, active:false);
        Require(Read(.6) == Abandoned, "no revival of abandoned reservation after raise/return");
        b.Reset();
        Require(Read(.7) == MchWildfireContinuation.Stage.None, "wipe or territory budget reset clears receipt");

        Reset();
        Request(); Effect();
        Require(Read(.511, pay:false) == Abandoned, "invalid cost, disabled or unlearned HC releases reservation");
        Reset();
        Request(); Effect();
        Require(Read(.511, ready:false) == Abandoned, "unavailable Hypercharge cooldown releases reservation");
        Reset();
        Request(); Effect();
        Require(Read(.511, overheat:true) == Abandoned, "running overheat needs no new Hypercharge");
        Reset();
        Request(); Effect();
        b.RecordRequest(hc, 3040, start+.511, 1, hc);
        Require(Read(.6) == AwaitingHypercharge, "accepted HC cannot be recommended twice while gauge lags");
        b.Record(false, hc, 3040, 3040, start+.75, 1);
        Require(Read(.8) == AwaitingHypercharge, "HC effect precedes gauge propagation");
        Require(Read(1.6) == MchWildfireContinuation.Stage.None, "bounded, no persistent reservation");
        Reset();
        Request(); Effect();
        b.Record(false, det, 3040, 3040, start+.5, 1);
        Require(Read(.6) == Abandoned, "terminal Detonator closes transaction");

        Reset();
        // Same source sequence effect arrives before the request observer, using known resolved target.
        Effect();
        Require(Read(.3) == MchWildfireContinuation.Stage.None, "effect-only is not promoted as an accepted-request transaction");
        b.RecordRequest(det, 3039, start, victim, rawRequestedId:wf);
        Require(Read(.511) == HyperchargeNext, "matching later accepted request completes receipt");
        Reset();
        b.RecordRequest(wf, ushort.MaxValue, start, victim, wf);
        b.Record(false, wf, 10, ushort.MaxValue, start+.271, victim);
        b.RecordRequest(hc, 1, start+.511, 1, hc);
        Require(Read(.6) == AwaitingHypercharge, "source sequence wrap is ordered correctly");
        Reset();
        Request(); Effect();
        b.Record(true, (uint)FullMetalFieldPvE, 3040, 3040, start+.4, victim);
        Require(Read(.511) == HyperchargeNext, "FMF/GCD effect rollover must preserve the earlier WF transaction");
    }

    private static void Require(bool pass, string what)
    {
        if (!pass) throw new InvalidOperationException(what);
        ++_checks;
    }
}
