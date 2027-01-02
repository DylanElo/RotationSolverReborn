using System.Reflection;
using RotationSolver.Engine.Actions;
using RotationSolver.Engine.Data;
using RotationSolver.RebornRotations.Ranged;
using RotationSolver.Engine.Helpers;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

// Offline observation boundary. Times are effect-observation offsets, NOT requests/casts/server clock.
// This anonymous relative-time fixture intentionally separates six landed effects
// from independent status evidence. It cannot establish native/server timing.
// The release check protects the evidence distinction; it is not live rotation success.
internal static class MchHeldOutWildfireCheck
{
    private static readonly (float At, ActionID Action)[] Observed =
    [
        (0, WildfirePvE), (1.839f, FullMetalFieldPvE), (2.275f, HyperchargePvE),
        (4.237f, BlazingShotPvE), (5.869f, BlazingShotPvE), (7.261f, BlazingShotPvE),
        (8.709f, BlazingShotPvE), (10.365f, BlazingShotPvE)
    ];

    internal static int Run()
    {
        int checks = 0;
        void Require(bool passed, string description)
        {
            Console.WriteLine($"{(passed ? "PASS" : "INVALID")} {description}");
            if (!passed) throw new Exception(description);
            checks++;
        }

        var exact = Model(Observed);
        var ideal = Model(Observed.Select(e => e.Action == BlazingShotPvE && e.At > 9.8f ? (9.8f, e.Action) : e).ToArray());
        // Observation of local debuff removal was 10.613s after WF effect; visible stack never rose above five.
        // Merely treating that removal time as the credit horizon overcounts to six.
        var visibleRemoval = Observed.Count(e => e.Action is FullMetalFieldPvE or BlazingShotPvE && e.At < 10.613f);
        var fixedWindow = Observed.Count(e => e.Action is FullMetalFieldPvE or BlazingShotPvE && e.At < 10.0f);
        Require(exact.Credit == 5 && exact.Landed == 6, "actual model with effect timestamps: 6 landed weaponskills, 5 modeled credits");
        Require(ideal.Credit == 6 && ideal.Landed == 6, "synthetic earlier-final-effect control: 6 credits, equal eligible hits");
        Require(visibleRemoval == 6 && fixedWindow == 5, "receipt-before-visible-removal count overstates observed maximum stack; no server deadline inferred");
        Require(exact.InstantStatus && exact.InstantLastAction, "existing Game.Execute sets immediate LastAction and own+target status for instant WF");
        Require(exact.ReceiptStageAtFinal == MchWildfireContinuation.Stage.None, "receipt continuation has expired before sixth observed hit; it cannot claim credit");
        Console.WriteLine($"Held-out observation: model {exact.Credit}/6, earlier-effect control {ideal.Credit}/6, observed maximum status 5/6; {checks} controls passed.");
        Console.WriteLine("DIAGNOSTIC HOLD: exact action requests/selector frames/animation locks and server credit are not available. No timing or clip policy candidate.");
        return 0;
    }

    internal static (int Credit, int Landed, bool InstantStatus, bool InstantLastAction, MchWildfireContinuation.Stage ReceiptStageAtFinal)
        Model((float At, ActionID Action)[] events)
    {
        _ = (MCH_Plan)typeof(MchQueenDecisionCheck).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [19167u, 120f, true, 1f, null])!;
        Game.TtkOverride = 250;
        var start = Game.Now;
        Machinist.Gauge.Heat = 85;
        Game.Player.Statuses[StatusID.FullMetalMachinist] = 25;
        Game.Player.Statuses[StatusID.Hypercharged] = 25;
        Game.Cooldown(WildfirePvE).FullAt = 0;
        Game.Cooldown(HyperchargePvE).FullAt = 0;
        var target = Game.Target;
        var budget = new WeaveBudget();
        var continuation = new MchWildfireContinuation();
        int credit = 0;
        bool instantStatus = false, instantLast = false;
        var stage = MchWildfireContinuation.Stage.None;
        foreach (var (offset, id) in events)
        {
            var dt = start + offset - Game.Now;
            if (dt > 0) Game.Step(dt);
            // Only WF uses Game.Execute, to prove its instant-action behavior. The remaining
            // events are effect callbacks: applying them via Game.Execute would falsely treat
            // mismatched effect timestamps as request timings, e.g. HC at FMF + .436.
            if (id == WildfirePvE)
            {
                var action = (IBaseAction)typeof(RotationSolver.Rotations.Ranged.Machinist.MachinistRotation).GetProperty(id.ToString(), BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
                if (!action.CanUse(out var selected, skipTTKCheck: true)) throw new Exception("WF fixture unavailable");
                Game.Execute(selected);
                instantStatus = Game.Player.HasStatus(true, StatusID.Wildfire_1946) && target.HasStatus(true, StatusID.Wildfire);
                instantLast = Game.LastAction?.ID == (uint)WildfirePvE;
                // Synthetic positive receipt control, deliberately NOT claimed as the actual request timestamp.
                budget.RecordRequest((uint)id, 701, start-.27, target.GameObjectId);
                budget.Record(false,(uint)id,701,701,start,target.GameObjectId);
            }
            else Game.Job.Execute(Game.Job.Spec(id), target, [target]);
            if (offset == events[^1].At)
                stage = continuation.Read(budget, Game.Now,(uint)WildfirePvE,(uint)HyperchargePvE,(uint)DetonatorPvE,
                    true, target.GameObjectId, false, false, true, true, target.HasStatus(true, StatusID.Wildfire), (_,_)=>false);
            // Read real model tuple, not a second estimator of credit. After detonation, last observed stack is retained.
            var modelState = typeof(Machinist).GetField("_wildfire", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Game.Job);
            if (modelState != null)
                credit = (int)modelState.GetType().GetField("Item3")!.GetValue(modelState)!;
        }
        Game.Step(1f);
        if (!Game.DamageByAction.ContainsKey("Wildfire")) throw new Exception("fixture never detonated");
        var landed = Game.DamageApplications.Count(d => d.Applied && d.Target == "boss"
            && d.Action is "FullMetalField" or "BlazingShot");
        return (credit, landed, instantStatus, instantLast, stage);
    }
}
