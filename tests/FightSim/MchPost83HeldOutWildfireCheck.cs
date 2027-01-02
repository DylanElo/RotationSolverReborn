using RotationSolver.Engine.Data;
using RotationSolver.Engine.Helpers;
using RotationSolver.RebornRotations.Ranged;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

// Separate anonymized post-#83 HOLD evidence. Effect/status offsets and
// request/effect-observer offsets use DIFFERENT clocks; never join the clocks,
// infer a native animation lock, or fabricate an effect for an unconfirmed request.
internal static class MchPost83HeldOutWildfireCheck
{
    private static readonly (float At, ActionID Action)[] A =
    [
        (0, WildfirePvE), (1.384f, FullMetalFieldPvE), (1.921f, HyperchargePvE),
        (3.844f, BlazingShotPvE), (5.317f, BlazingShotPvE), (6.791f, BlazingShotPvE),
        (8.264f, BlazingShotPvE), (9.784f, BlazingShotPvE)
    ];

    private static readonly (float At, ActionID Action)[] B =
    [
        (0, WildfirePvE), (1.790f, FullMetalFieldPvE), (2.461f, HyperchargePvE),
        (4.295f, BlazingShotPvE), (5.816f, BlazingShotPvE), (7.379f, BlazingShotPvE),
        (8.899f, BlazingShotPvE), (10.509f, BlazingShotPvE)
    ];

    // Actual observed status increases after eligible effects, and terminal
    // removal status explicitly 05. The missing sixth update is not manufactured.
    private static readonly double[] ACredits = [2.413, 4.692, 6.165, 7.639, 9.114];
    private static readonly double[] BCredits = [2.819, 5.145, 6.664, 8.228, 9.748];
    private const double AEnd = 10.589, BEnd = 10.598;
    private const int ATerminalStack = 5, BTerminalStack = 5; // observed 0x05, independent of landed effect count
    private const ulong Actor = 101; // anonymized fixture identity

    internal static int Run()
    {
        int count = 0;
        void Require(bool condition, string label)
        {
            Console.WriteLine($"{(condition ? "PASS" : "INVALID")} {label}");
            if (!condition) throw new InvalidOperationException(label);
            count++;
        }
        static bool Near(double a, double b) => Math.Abs(a - b) < .001;
        static int LandedBeforeRemoval((float At, ActionID Action)[] events, double end)
            => events.Count(e => (e.Action is FullMetalFieldPvE or BlazingShotPvE) && e.At < end);

        var a = MchHeldOutWildfireCheck.Model(A);
        var b = MchHeldOutWildfireCheck.Model(B);
        Require(a.Landed == 6 && a.Credit == 6 && LandedBeforeRemoval(A, AEnd) == 6
            && ACredits.Length == ATerminalStack && ATerminalStack == 5, "A fixed effect simulator credits six but observed terminal stack is 5 of six actual landed effects");
        Require(b.Landed == 6 && b.Credit == 5 && LandedBeforeRemoval(B, BEnd) == 6
            && BCredits.Length == BTerminalStack && BTerminalStack == 5, "B fixed effect simulator credits five, six actual landed effects, observed terminal stack five");
        Require(ACredits.Zip(A.Where(e => e.Action is FullMetalFieldPvE or BlazingShotPvE)).All(p => p.First > p.Second.At && p.First < AEnd)
            && BCredits.Zip(B.Where(e => e.Action is FullMetalFieldPvE or BlazingShotPvE)).All(p => p.First > p.Second.At && p.First < BEnd),
            "five observed stack updates follow five respective landed effects; no sixth update inferred");
        Require(Near(AEnd - A[^1].At, .805) && Near(BEnd - B[^1].At, .089),
            "A/B final effect to observed removal margins .805s/.089s; not server deadlines");
        Require(a.ReceiptStageAtFinal == MchWildfireContinuation.Stage.None && b.ReceiptStageAtFinal == MchWildfireContinuation.Stage.None,
            "receipt continuation has expired before both final effect observations");

        // Native trace clock normalized to WF request=0 independently of ACT effect offsets.
        // Preserve observed WF/FMF request serial ordering (B skips an unrelated ID).
        // HC uses a synthetic matching sequence and all effect packet identifiers are
        // synthetic controls for the receipt account; no game action is reconstructed.
        var ba = new WeaveBudget();
        ba.RecordRequest((uint)WildfirePvE, 701, 0, Actor);
        ba.Record(false, (uint)WildfirePvE, 1001, 701, .222, Actor);
        ba.ObserveGcdRequest((uint)FullMetalFieldPvE, 702, .978, Actor);
        Require(ba.TryGetReceipt(702, out var aPending) && !aPending.Confirmed && aPending.EffectObservedAt is null
            && ba.GcdReceiptBoundary == 0, "A FMF request alone neither confirms action nor opens GCD receipt boundary");
        ba.Record(true, (uint)FullMetalFieldPvE, 1002, 702, 1.520, Actor);
        Require(ba.TryGetReceipt(702, out var aFmf) && aFmf.Confirmed && aFmf.IsGcd
            && Near(aFmf.EffectObservedAt!.Value - aFmf.RequestObservedAt!.Value, .542)
            && ba.GcdReceiptBoundary == 1, "A observed FMF latency .542s and only one confirmed FMF receipt");
        ba.RecordRequest((uint)HyperchargePvE, 703, 1.857, Actor);
        ba.Record(false, (uint)HyperchargePvE, 1003, 703, 2.048, Actor);
        Require(ba.HasConfirmedAfterCurrentGcd((uint)HyperchargePvE),
            "A matched Hypercharge receipt follows confirmed FMF sequence");

        // Six successful normal request intervals observed in native trace.
        double[] successIntervals = [.981, .982, .980, .974, .988, .985];
        double[] successFmfLatencies = [.286, .163, .321, .161, .216, .103];
        Require(.978 >= successIntervals.Min() && .978 <= successIntervals.Max()
            && .542 > successFmfLatencies.Max(),
            "A WF-to-FMF request cadence falls within successful range; observed FMF response latency above comparator range");

        var bb = new WeaveBudget();
        bb.RecordRequest((uint)WildfirePvE, 801, 0, Actor);
        bb.Record(false, (uint)WildfirePvE, 2001, 801, .125, Actor);
        bb.ObserveGcdRequest((uint)FullMetalFieldPvE, 802, .840, Actor);
        bb.ObserveGcdRequest((uint)FullMetalFieldPvE, 804, 1.824, Actor);
        Require(bb.GcdReceiptBoundary == 0 && bb.TryGetReceipt(802, out var pending1) && !pending1.Confirmed
            && pending1.EffectObservedAt is null && bb.TryGetReceipt(804, out var pending2) && !pending2.Confirmed
            && pending2.EffectObservedAt is null
            && Near(pending2.RequestObservedAt!.Value - pending1.RequestObservedAt!.Value, .984),
            "B two observed FMF requests .984s apart; neither request alone is an effect or fresh GCD");
        bb.Record(true, (uint)FullMetalFieldPvE, 2002, 804, 1.895, Actor);
        Require(bb.GcdReceiptBoundary == 1 && bb.TryGetReceipt(802, out var unresolved) && !unresolved.Confirmed
            && unresolved.ObservedId == 0 && unresolved.EffectObservedAt is null
            && bb.TryGetLatestReceipt((uint)FullMetalFieldPvE, out var seq, out var confirmed)
            && seq == 804 && confirmed.Confirmed && confirmed.ObservedTarget == Actor,
            "B one matched FMF effect confirms retry sequence only; earlier unmatched request remains unresolved");
        bb.RecordRequest((uint)HyperchargePvE, 805, 2.466, Actor);
        bb.Record(false, (uint)HyperchargePvE, 2003, 805, 2.560, Actor);
        Require(bb.HasConfirmedAfterCurrentGcd((uint)HyperchargePvE) && bb.GcdReceiptBoundary == 1
            && bb.TryGetReceipt(802, out var stillUnconfirmed) && !stillUnconfirmed.Confirmed,
            "B matched Hypercharge receipt does not resolve earlier unmatched FMF");
        Console.WriteLine($"Post-#83 held-out observation: A model {a.Credit}/6, B model {b.Credit}/6; both observed terminal 5/6; {count} controls passed.");
        Console.WriteLine("DIAGNOSTIC HOLD: A normal request spacing with delayed FMF observation and B unmatched FMF request/retry are distinct evidence classes. No server-rejection, legal late-weave slack, or clipping inference.");
        return 0;
    }
}
