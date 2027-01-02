using RotationSolver.Engine.Helpers;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

var budget = new WeaveBudget();
var checks = 0;
void Check(string name, bool condition)
{
    if (!condition) throw new Exception(name);
    checks++;
}
bool Use(uint id, bool accepted = true, ushort sequence = 0, int reserved = 0, bool utility = false)
    => budget.TryUse(true, false, false, id, () =>
    {
        if (accepted && sequence != 0) budget.RecordRequest(id, sequence);
        return accepted;
    }, reserved, utility);
void Gcd(uint effect = 0) => budget.Record(true, 100, effect);

Check("initial slot available", !budget.Exhausted);
Gcd();
Check("first accepted request leaves one slot before its effect", Use(101, sequence: 1) && budget.Used == 1);
Check("second accepted request exhausts budget before effects", Use(102, sequence: 2) && budget.Exhausted);
var nativeCalls = 0;
Check("third native execution is never invoked", !budget.TryUse(true, false, false, 103, () => { nativeCalls++; return true; }) && nativeCalls == 0);
budget.Record(false, 101, 1, 1);
budget.Record(false, 102, 2, 2);
Check("confirmations settle reservations without spending twice", budget.Used == 2);
Check("third selection is blocked", budget.ShouldBlock(false, false));
Check("true GCD selection remains allowed", !budget.ShouldBlock(true, false));
Check("next accepted GCD waits for its confirmed effect to reset budget", budget.TryUse(true, true, false, 100, () => true) && budget.Exhausted);
Gcd(3);
Check("confirmed GCD resets budget", budget.Used == 0);
Check("failed native use releases reservation", !Use(101, false) && budget.Used == 0);
try { budget.TryUse(true, false, false, 101, () => throw new InvalidOperationException("test")); }
catch (InvalidOperationException) { }
Check("throwing native use releases reservation", budget.Used == 0);
Check("queued accepted request reserves one slot", Use(101) && budget.Used == 1);
Check("repeated queued same-ID request cannot consume another charge", !Use(101) && budget.Used == 1);
budget.RecordRequest(101, 4);
budget.Record(false, 101, 4, 4);
Check("queued request associates its later native sequence once", budget.Used == 1);
Check("same charged action can execute again after confirmation", Use(101, sequence: 5) && budget.Exhausted);
budget.Record(false, 101, 5, 5);
Gcd(6);
budget.RecordRequest(201, 6);
Check("external BMR or manual request spends first slot immediately", budget.Used == 1);
Check("one RSR weave can follow an external request", Use(101, sequence: 7));
Check("two total accepted requests stop third RSR request", !Use(102));
budget.Record(false, 201, 7, 6);
budget.Record(false, 101, 8, 7);
Check("external and RSR confirmations both settle", budget.Used == 2);
Check("outer UseAction observer does not recount inner UseActionLocation request", !budget.RecordRequest(201, 6) && budget.Used == 2);
budget.RecordRequest(202, 8);
Check("manual native input is observed without suppressing it", budget.Used == 3 && budget.Exhausted);
Gcd(9);
Check("first RSR weave before planned utility allowed", Use(101, sequence: 9, reserved: 1));
Check("second filler yields a reserved utility slot", !Use(102, reserved: 1));
Check("reserved native utility remains available", !budget.ShouldBlock(false, false, 1, true));
budget.RecordRequest(201, 10);
Check("BMR utility plus first RSR request fills shared cap", budget.Exhausted);
Check("urgent utility cannot override hard two-weave cap", budget.ShouldBlock(false, false, 1, true));
Gcd(10);
Check("two imminent utilities reserve both slots", !Use(101, reserved: 2));
budget.RecordRequest(201, 11);
budget.RecordRequest(202, 12);
Check("two native utilities use exactly two slots", budget.Used == 2);
budget.Record(false, 201, 11, 11);
budget.Record(false, 202, 12, 12);
Check("duplicate effect does not spend a third slot", budget.Used == 2);
budget.Record(true, 100, 10);
Check("replayed multi-target GCD effect cannot reopen budget", budget.Exhausted);
Gcd(13);
Check("new confirmed GCD still reopens budget after duplicate", !budget.Exhausted);
budget.Record(false, 301, 14, 13);
budget.Record(false, 301, 14, 13);
Check("duplicated manual effect counts once", budget.Used == 1);
Check("potion shares ability budget", Use(49235, sequence: 14) && budget.Exhausted);
budget.Record(false, 49235, 15, 14);
Check("potion confirmation settles once", budget.Used == 2);
Check("mudra exemption remains executable", budget.TryUse(true, false, true, 2259, () => true));
Check("engine outside combat remains uncapped", budget.TryUse(false, false, false, 101, () => true));
budget.Reset();
Check("combat reset clears pending and effects", budget.Used == 0 && Use(101, sequence: 1));
Gcd(1);
Check("new combat can reuse previous effect numbers", budget.Used == 0);
budget.Reset();
budget.Record(true, 100, 1, 0, 709);
Check("no-target absence must last a full GCD before idle reopening", !budget.RefreshIdleWindow(false, 2.5f, 709.1));
Check("downtime Minuet request accepted", budget.TryUse(true, false, false, 3559, () => { budget.RecordRequest(3559, 20, 737); return true; }, now: 737));
budget.Record(false, 3559, 2, 20, 737.1);
Check("idle no-target interval opens fresh window before Troubadour", budget.RefreshIdleWindow(false, 2.5f, 742.8));
budget.RecordRequest(7405, 21, 742.8);
budget.Record(false, 7405, 3, 21, 742.9);
Check("CT Finale survives prior song and planned mitigation", budget.TryUse(true, false, false, 25785, () => { budget.RecordRequest(25785, 22, 744.1); return true; }, now: 744.1));
budget.Record(false, 25785, 4, 22, 744.2);
Check("third action inside same idle GCD duration stays blocked", !budget.RefreshIdleWindow(false, 2.5f, 746) && budget.Exhausted);
Check("available GCD prevents idle reset and restarts absence timer", !budget.RefreshIdleWindow(true, 2.5f, 746.1) && budget.Exhausted);
Check("a single missing-target frame cannot reset old budget", !budget.RefreshIdleWindow(false, 2.5f, 747));
Check("idle reset needs sustained absence and aged actions", budget.RefreshIdleWindow(false, 2.5f, 749.5));
budget.RecordRequest(201, 23, 750);
Check("unconfirmed queued native requests cannot expire into extra actions", !budget.RefreshIdleWindow(false, 2.5f, 800));
budget.Record(false, 201, 5, 23, 800);
Check("late confirmation waits another full GCD duration", !budget.RefreshIdleWindow(false, 2.5f, 801));
Check("settled long-idle window can reopen", budget.RefreshIdleWindow(false, 2.5f, 802.5));
Check("unknown or invalid GCD duration never resets budget", !budget.RefreshIdleWindow(false, float.NaN, 900) && !budget.RefreshIdleWindow(false, 0, 900));
budget.Reset();
budget.Record(true, 100, 50, 0, 1000);
budget.RecordRequest(101, 30, 1000.5);
budget.RecordRequest(102, 31, 1001);
budget.Record(true, 100, 50, 0, 1000.3);
Check("same-counter GCD callback within 1s stays a duplicate", budget.Exhausted);
budget.Record(true, 100, 50, 0, 1002.5);
Check("stale-counter GCD a full GCD later still reopens the budget", budget.Used == 0);


 // Causal receipt regressions (from 2 January architecture audit).
budget.Reset();
budget.Record(true, 100, 10000, 400, 0);
budget.RecordRequest(2878, 401, 1.80);
budget.Record(true, 101, 10002, 402, 2.50);
budget.Record(false, 2878, 10001, 401, 2.52);
Check("late old-epoch receipt cannot debit new GCD", budget.Used == 0);
budget.RecordRequest(17209, 403, 3.16);
Check("one actual new-epoch weave leaves a slot", budget.Used == 1 && !budget.Exhausted);
budget.Record(false, 2878, 10003, 401, 3.17);
Check("duplicate old receipt with another effect counter cannot debit new GCD", budget.Used == 1);

budget.Reset();
budget.Record(true, 100, 11000, 500, 0);
budget.RecordRequest(2878, 501, .5);
budget.Record(false, 12345, 11001, 501, .8);
Check("transformed action receipt settles by native sequence, not guessed action ID", budget.Used == 1);
budget.Record(false, 12345, 11002, 501, .9);
Check("same receipt cannot spend twice even with another effect counter", budget.Used == 1);

budget.Reset();
budget.Record(true, 100, 12000, 65534, 0);
budget.RecordRequest(2878, 65535, 1);
budget.Record(true, 101, 12002, 1, 2.5);
budget.Record(false, 2878, 12001, 65535, 2.6);
Check("sequence wrap does not make an old acknowledgement current", budget.Used == 0);
budget.Record(false, 2876, 12003, 2, 2.8);
Check("effect-only observation after wrapped GCD accounts normally", budget.Used == 1);
budget.Record(false, 2878, 12004, 65533, 2.9);
Check("unmatched but provably older effect does not consume current slots", budget.Used == 1);
budget.Record(true, 100, 12005, 65534, 3.0);
Check("out-of-order old GCD cannot reopen current budget", budget.Used == 1);

budget.Reset();
budget.Record(true, 100, 13000, 600, 0);
budget.RecordRequest(2878, 599, .1);
Check("late request observation from before GCD does not charge current slots", budget.Used == 0);
budget.Record(false, 2878, 13001, 599, .2);
Check("late callback after late request still cannot charge current slots", budget.Used == 0);

budget.Reset();
budget.Record(true, 100, 14000, 700, 0);
Check("unsequenced native return is provisional", budget.TryUse(true, false, false, 2878, () => true, now: 1) && budget.Used == 1);
Check("provisional request stays reserved during native queue opportunity", !budget.RefreshIdleWindow(false, 2.5f, 1.1));
Check("sustained idle without native receipt releases provisional reservation", budget.RefreshIdleWindow(false, 2.5f, 4) && budget.Used == 0);
Check("release does not fabricate an accepted request", budget.TryUse(true, false, false, 2878, () => false, now: 4.1) == false && budget.Used == 0);


budget.Reset();
budget.Record(true, 100, 15000, 800, 0);
budget.RecordRequest(2878, 802, 2.51);
budget.Record(false, 2878, 15002, 802, 2.52);
budget.RecordRequest(2876, 803, 2.53);
budget.Record(true, 101, 15001, 801, 2.54);
Check("delayed GCD effect retains already observed later native weaves", budget.Used == 2);
budget.Record(false, 2876, 15003, 803, 2.6);
Check("retained later pending receipt settles once", budget.Used == 2);


budget.Reset();
budget.Record(true, 100, 16000, 900, 0);
budget.TryUse(true, false, false, 2878, () => true, now: 1);
Check("idle evidence must be continuous", !budget.RefreshIdleWindow(false, 2.5f, 1.1, nativeIdle: true));
Check("queued or casting native state interrupts idle evidence", !budget.RefreshIdleWindow(false, 2.5f, 3.5, nativeIdle: false));
Check("post-queue idle timer begins anew", !budget.RefreshIdleWindow(false, 2.5f, 4, nativeIdle: true));
Check("provisional release requires full observed idle interval", budget.RefreshIdleWindow(false, 2.5f, 6.5, nativeIdle: true));


budget.Reset();
budget.Record(true, 100, 17000, 1000, 0);
budget.RecordRequest(2878, 1001, 1);
budget.Record(false, 2878, 17001, 1001, 1.1);
budget.Record(true, 101, 17000, 1002, 2.5);
Check("new native GCD sequence wins over stale global effect counter", budget.Used == 0);


budget.Reset();
budget.Record(true, 100, 18000, 1100, 0);
budget.RecordRequest(2878, 1101, .5, 123);
budget.Record(false, 12345, 18001, 1101, .8, 123);
Check("receipt preserves original and observed identity and target",
    budget.TryGetReceipt(1101, out var evidence) && evidence.RequestedId == 2878 &&
    evidence.ObservedId == 12345 && evidence.RequestedTarget == 123 &&
    evidence.ObservedTarget == 123 && evidence.RequestObservedAt == .5 && evidence.EffectObservedAt == .8);
budget.Record(true, 100, 18002, 1102, 2.5);
Check("old receipt identity survives later GCD", budget.TryGetReceipt(1101, out var old) && old.Epoch != budget.Epoch);
budget.Record(false, 111, 18003, 1103, 2.8, 456);
budget.RecordRequest(111, 1103, 2.9, 456);
Check("effect-first receipt can be enriched without double-counting",
    budget.TryGetReceipt(1103, out var enriched) && enriched.RequestedId == 111 &&
    enriched.RequestObservedAt == 2.9 && enriched.EffectObservedAt == 2.8 && budget.Used == 1);


budget.Reset();
budget.Record(true, 100, 19000, 1200, 0);
budget.RecordRequest(2878, 1201, .5);
budget.RecordRequest(2876, 1202, 1);
Check("GCD request itself does not open next budget", budget.ObserveGcdRequest(100, 1203, 2.5, 123) && budget.Exhausted);
budget.Record(true, 100, 19001, 1203, 2.7, 123);
Check("GCD effect opens budget and preserves request evidence", budget.Used == 0 &&
    budget.TryGetReceipt(1203, out var gcdReceipt) && gcdReceipt.RequestObservedAt == 2.5 &&
    gcdReceipt.EffectObservedAt == 2.7 && gcdReceipt.IsGcd);


budget.Reset();
budget.Record(true, 100, 20000, 1300, 0);
budget.ObserveGcdRequest(100, 1301, .2, 123);
budget.Record(false, 101, 20001, 1301, .4, 123);
Check("effect category mismatch is counted on observed ability and retained as evidence",
    budget.Used == 1 && budget.TryGetReceipt(1301, out var corrected) && !corrected.IsGcd && corrected.RequestedId == 100);


budget.Reset();
budget.Record(true, 100, 21000, 1400, 0);
budget.RecordRequest(2878, 1401, .5, 123);
budget.Record(false, 2878, 21001, 0, .75, 123);
Check("unique source-zero acknowledgement settles slots without inventing wire confirmation",
    budget.Used == 1 && budget.TryGetReceipt(1401, out var fallback) && !fallback.Confirmed &&
    fallback.UnsequencedEffectAt == .75);
budget.Record(false, 2878, 21001, 0, .8, 123);
Check("duplicate source-zero callback does not debit again", budget.Used == 1);
budget.Record(false, 2878, 21002, 1401, .9, 123);
Check("later sequenced effect enriches fallback without additional debit",
    budget.Used == 1 && budget.TryGetReceipt(1401, out var upgraded) && upgraded.Confirmed &&
    upgraded.EffectObservedAt == .9 && upgraded.UnsequencedEffectAt == .75);
Check("second weave remains available after fallback", budget.TryUse(true, false, false, 17209, () => true, now: 1));

budget.Reset();
budget.Record(true, 100, 22000, 1500, 0);
budget.RecordRequest(2878, 1501, .2, 123);
budget.RecordRequest(2878, 1502, .3, 123);
budget.Record(false, 2878, 22001, 0, .4, 123);
Check("ambiguous same-ID source-zero effect debits no additional slot",
    budget.Used == 2 && budget.TryGetReceipt(1501, out var a) && !a.Confirmed && !a.UnsequencedEffectAt.HasValue &&
    budget.TryGetReceipt(1502, out var b) && !b.Confirmed && !b.UnsequencedEffectAt.HasValue);

budget.Reset();
budget.Record(true, 100, 23000, 1600, 0);
budget.RecordRequest(2878, 1601, .2, 123);
budget.Record(false, 2878, 23001, 0, .4, 456);
Check("different concrete targets cannot be associated",
    budget.Used == 2 && budget.TryGetReceipt(1601, out var mismatch) && !mismatch.UnsequencedEffectAt.HasValue);

budget.Reset();
budget.Record(true, 100, 24000, 1700, 0);
budget.RecordRequest(2878, 1701, .3, 123);
budget.Record(true, 101, 24002, 1702, 2.5);
budget.RecordRequest(2878, 1703, 2.9, 123);
budget.Record(false, 2878, 24003, 0, 3, 123);
Check("compatible older unresolved receipt prevents claiming a unique current association",
    budget.Used == 1 && budget.TryGetReceipt(1703, out var uncertain) && !uncertain.UnsequencedEffectAt.HasValue);

budget.Reset();
budget.Record(true, 100, 25000, 1800, 0);
Check("effect-first provisional keeps one slot when later native receipt is observed",
    budget.TryUse(true, false, false, 2878, () => { budget.Record(false, 2878, 25001, 0, .5, 123); budget.RecordRequest(2878, 1801, .51, 123); return true; }, now: .49) &&
    budget.Used == 1 && budget.TryGetReceipt(1801, out var provisional) && !provisional.Confirmed && provisional.UnsequencedEffectAt == .5);
Check("settled provisional can be followed by another legal weave", budget.TryUse(true, false, false, 17209, () => true, now: .6));

budget.Reset();
budget.Record(true, 100, 26000, 1900, 0);
budget.Record(true, 101, 26002, 0, 2.5);
budget.Record(false, 2878, 26003, 1899, 2.6);
Check("unsequenced GCD does not erase earlier proven serial lower bound", budget.Used == 0);

// Jan2 MCH boundary: native is called with 2878, then its adjusted ID may already be 16766.
budget.Reset();
budget.Record(true, 100, 27000, 2000, 0);
Check("post-use adjusted Wildfire consumes exactly one active RSR reservation",
    budget.TryUse(true, false, false, 2878, () => {
        budget.RecordRequest(16766, 2001, .2, 123, rawRequestedId: 2878);
        return true;
    }, now:.1) && budget.Used == 1 && budget.TryGetReceipt(2001, out var transformed)
        && transformed.RequestedId == 16766 && transformed.RawRequestedId == 2878 && !transformed.Confirmed);
budget.Record(false, 2878, 27001, 2001, .471, 123);
Check("transformed request confirmation follows native sequence, preserving a free slot",
    budget.Used == 1 && budget.TryGetReceipt(2001, out var transformedEffect)
    && transformedEffect.Confirmed && transformedEffect.ObservedId == 2878);
Check("legal second weave fits after transformed first weave", budget.TryUse(true, false, false, 17209, () => true, now:.711));
Check("transformed first weave still blocks a third weave", !budget.TryUse(true, false, false, 2876, () => true, now:1));
budget.Reset();
budget.Record(true, 100, 28000, 2100, 0);
budget.TryUse(true, false, false, 2878, () => true, now:.1);
budget.RecordRequest(16766, 2101, .2, 123, rawRequestedId:2878);
Check("external transformed raw action cannot steal a prior unrelated provisional RSR debit", budget.Used == 2);
budget.Reset();
budget.Record(true, 100, 29000, 2200, 0);
budget.TryUse(true, false, false, 2878, () => {
    budget.RecordRequest(16766, 2201, .2, 123, rawRequestedId: 2878); return true;
}, now:.1);
budget.Record(false, 2878, 29001, 0, .471, 123);
Check("source-zero observed raw action stays inferred, not confirmed, after transformed RSR request",
    budget.Used == 1 && budget.TryGetReceipt(2201, out var rawInferred) && !rawInferred.Confirmed
    && rawInferred.UnsequencedEffectAt == .471);

budget.Reset();
budget.Record(true, 100, 30000, 2300, 0);
budget.TryUse(true, false, false, 2878, () => {
    budget.RecordRequest(16766, 2301, .2, 123, rawRequestedId: 2878); return true;
}, now:.1);
budget.Record(false, 16766, 30001, 0, .471, 123);
Check("unique transformed adjusted-ID effect is inferred but not confirmed",
    budget.Used == 1 && budget.TryGetReceipt(2301, out var adjustedInferred)
    && adjustedInferred.UnsequencedEffectAt == .471 && !adjustedInferred.Confirmed);
budget.Reset();
budget.Record(true, 100, 31000, 2400, 0);
budget.TryUse(true, false, false, 2878, () => {
    budget.RecordRequest(16766, 2401, .2, 123, rawRequestedId: 2878); return true;
}, now:.1);
budget.Record(false, 16766, 31001, 0, .471, 456);
Check("transformed adjusted ID never associates an incompatible concrete target",
    budget.Used == 2 && budget.TryGetReceipt(2401, out var adjustedMismatch)
    && !adjustedMismatch.UnsequencedEffectAt.HasValue);

// Observation-only recovery metadata must not alter accounting or shorten native-request lifetimes.
budget.Reset();
budget.Record(true, 100, 32000, 2500, 0);
var actualGcd = budget.GcdReceiptBoundary;
budget.RecordRequest(34645, 2501, .5);
Check("external same-ID followup is pending, not confirmed", budget.IsAwaitingReceipt(34645) && !budget.HasConfirmedAfterCurrentGcd(34645));
Check("duplicate receipt query neither spends nor changes GCD identity", budget.Used == 1 && budget.GcdReceiptBoundary == actualGcd && !budget.LastUseObservation.HasValue);
Check("duplicate external same-ID does not invoke a new native delegate", !budget.TryUse(true, false, false, 34645, () => throw new Exception("duplicate executed")));
budget.Record(false, 34645, 32001, 2501, .8);
Check("same-window external confirmation beats stale raw readiness", !budget.IsAwaitingReceipt(34645) && budget.HasConfirmedAfterCurrentGcd(34645));
var idleEpoch = budget.Epoch;
Check("first idle frame does not reopen", !budget.RefreshIdleWindow(false, 2.5f, 1));
Check("idle epoch does not reopen a followup episode identity", budget.RefreshIdleWindow(false, 2.5f, 4) && budget.Epoch > idleEpoch && budget.GcdReceiptBoundary == actualGcd && budget.HasConfirmedAfterCurrentGcd(34645));
budget.ObserveGcdRequest(34631, 2502, 4.1, 123);
Check("GCD request is not effect boundary", budget.GcdReceiptBoundary == actualGcd && budget.HasConfirmedAfterCurrentGcd(34645));
budget.Record(true, 34631, 32002, 2502, 4.3);
Check("confirmed GCD changes recovery boundary and old followup proof", budget.GcdReceiptBoundary == actualGcd + 1 && !budget.HasConfirmedAfterCurrentGcd(34645));
budget.Record(false, 34645, 32003, 2501, 4.5);
Check("duplicate late old proc cannot revalidate in new window", budget.Used == 0 && !budget.HasConfirmedAfterCurrentGcd(34645));
Check("actual RSR false return is observed without accepted receipt", !budget.TryUse(true, false, false, 34645, () => false, now:4.6)
    && budget.LastUseObservation is { ActionId: 34645, Accepted: false } refused && refused.GcdBoundary == budget.GcdReceiptBoundary
    && !budget.IsAwaitingReceipt(34645) && budget.Used == 0);
Check("actual provisional true return is not confirmation", budget.TryUse(true, false, false, 34645, () => true, now:4.7)
    && budget.LastUseObservation is { ActionId: 34645, Accepted: true } accepted && accepted.GcdBoundary == budget.GcdReceiptBoundary
    && budget.IsAwaitingReceipt(34645) && !budget.HasConfirmedAfterCurrentGcd(34645) && budget.Used == 1);
var prior = budget.GcdReceiptBoundary;
budget.Reset();
Check("explicit reset changes identity and purges observation", budget.GcdReceiptBoundary == prior + 1 && budget.LastUseObservation == null && budget.Used == 0);
budget.Record(true, 100, 33000, 0, 0);
budget.Record(false, 34645, 33001, 2510, 1);
Check("unsequenced GCD does not invent current-serial confirmation", !budget.HasConfirmedAfterCurrentGcd(34645));
budget.Reset();
budget.Record(true, 100, 34000, 65534, 0);
budget.RecordRequest(34645, 65535, .5);
budget.Record(false, 34645, 34001, 65535, .8);
Check("valid followup after wrapped-serial predecessor", budget.HasConfirmedAfterCurrentGcd(34645));
budget.Record(true, 34631, 34002, 1, 2.5);
Check("actual wrapped new GCD invalidates old proof", !budget.HasConfirmedAfterCurrentGcd(34645));
budget.RecordRequest(34645, 2, 2.6);
budget.Record(false, 34645, 34003, 2, 2.7);
Check("source serial current-window proof exists before next unsequenced GCD", budget.HasConfirmedAfterCurrentGcd(34645));
budget.Record(true, 100, 34004, 0, 5);
Check("unsequenced new GCD cannot reuse prior sequenced anchor as current proof", !budget.HasConfirmedAfterCurrentGcd(34645));


// Local reservation occurrence regressions: an outer callback may unwind after nested work.
{
    const uint A=200, B=201, Alias=999;
    const ulong Target=77;
    void RaceStart(WeaveBudget w) => w.Record(true,100,1,400,1);
    bool RaceUse(WeaveBudget w,uint id,Func<bool> send,double now) => w.TryUse(true,false,false,id,send,now:now);

    // Outer local caller returns after a new GCD and a nested callback started a new reservation.
    // Native result belongs only to the occurrence that began before that GCD.
    var w=new WeaveBudget(); RaceStart(w);
    var outer=w.TryUse(true,false,false,A,()=>{
        w.Record(true,100,2,401,3);
        Check("new GCD opens one actual local reservation", RaceUse(w,A,()=>true,3.05));
        return false;
    },now:1.2);
    Check("old false cannot cancel same-ID reservation belonging to new GCD", !outer && w.Used==1 && w.IsAwaitingReceipt(A));
    Check("outer return cannot replace newer local result",w.LastUseObservation is { ActionId:A, Accepted:true } obs && obs.GcdBoundary==w.GcdReceiptBoundary);
    Check("second current-window local action allowed", RaceUse(w,B,()=>true,3.1));
    Check("third current-window action not executed", !RaceUse(w,Alias,()=>true,3.2));

    // Same failure through an escaping native/observer exception, without claiming whether that old
    // exception occurred before or after physical acceptance. Current reservation stays independent.
    w.Reset(); RaceStart(w);
    try {
        RaceUse(w,A,()=>{
            w.Record(true,100,2,401,3);
            RaceUse(w,A,()=>true,3.05);
            throw new InvalidOperationException("synthetic delayed fault");
        },1.2);
    } catch(InvalidOperationException) {}
    Check("old fault cannot cancel new same-ID reservation",w.Used==1 && w.IsAwaitingReceipt(A));

    // A nested different-ID local call may return before the outer observer runs.
    // Raw ID is the only existing evidence linking transformed ID to current local reservation.
    w.Reset(); RaceStart(w);
    RaceUse(w,A,()=>{
        RaceUse(w,B,()=>{w.RecordRequest(B,401,1.3,Target,B);return true;},1.25);
        w.RecordRequest(Alias,402,1.4,Target,A);
        return true;
    },1.2);
    Check("nested return restores outer active raw reservation",w.Used==2 && w.TryGetReceipt(402,out var raceTransformed) && raceTransformed.RawRequestedId==A);
    w.Record(false,A,3,402,1.5,Target);
    w.Record(false,B,4,401,1.6,Target);
    Check("both transformed/nested receipts settle exactly once", w.Used==2 && !w.IsAwaitingReceipt(A) && !w.IsAwaitingReceipt(B));
    Check("settled nested double weave does not open third slot",!RaceUse(w,Alias,()=>true,1.7));

    // Ordinary false and effect-first behavior stay untouched.
    w.Reset(); RaceStart(w);
    Check("known false without accepted/effect evidence cancels own reservation", !RaceUse(w,A,()=>false,1.1) && w.Used==0);
    RaceUse(w,A,()=>{w.Record(false,A,2,0,1.2,Target);return false;},1.1);
    Check("source-zero effect keeps conservative debit even when return false",w.Used==1 && !w.IsAwaitingReceipt(A));
    w.Reset(); RaceStart(w);
    RaceUse(w,A,()=>true,1.1);
    Check("unknown pending provisional is not accepted receipt",w.Used==1 && w.IsAwaitingReceipt(A) && !w.TryGetLatestReceipt(A,out _,out _));
    Check("native busy cannot release provisional",!w.RefreshIdleWindow(false,2.5f,2,nativeIdle:false) && w.Used==1);
    Check("first continuous native idle observation",!w.RefreshIdleWindow(false,2.5f,3));
    Check("existing sustained idle recovery releases provisional only",w.RefreshIdleWindow(false,2.5f,5.5) && w.Used==0);

    // Distinct old native sequence proven before current GCD never spends current slots.
    w.Reset(); RaceStart(w);
    w.RecordRequest(A,401,1.1,Target,A);
    w.Record(true,100,2,402,3);
    w.Record(false,A,3,401,3.1,Target);
    Check("known prior-epoch late confirmation remains free of current debit",w.Used==0);
}

// Actual-source receipt ledger replay of the Jan 3 DMU 01:17 stall.
// Relative monotonic receipt times are from the native trace, not ACT timestamps.
// Synthetic packet counters/targets stand in for unavailable IDs; no extra observed damage is invented.
{
    const uint Clean = 7413, Queen = 16501, SecondWind = 7541, Excavator = 36981, Drill = 16498;
    const ulong Boss = 0x4000688F, Self = 0x100A525C;
    var w = new WeaveBudget();
    w.ObserveGcdRequest(Clean, 5119, 0, Boss);
    w.Record(true, Clean, 1, 5119, .265, Boss);
    var before = w.GcdReceiptBoundary;
    w.RecordRequest(Queen, 5120, .718, Self, Queen);
    w.Record(false, Queen, 2, 5120, 1.078, Self);
    w.RecordRequest(SecondWind, 5121, 1.5, Self, SecondWind);
    Check("DMU stall two real weave slots reserved while Second Wind is pending", w.Used == 2 && w.IsAwaitingReceipt(SecondWind));

    var requests = new (ushort seq, double time)[] { (5122, 2.515), (5123, 5), (5124, 7.5), (5125, 10), (5126, 12.5) };
    foreach (var (seq, at) in requests)
    {
        // TryUse allows a GCD to reach the native boundary; each observed accepted
        // sequence is accounted separately, not treated as a GCD effect.
        Check("DMU stall GCD acceptance does not reopen slots " + seq,
            w.TryUse(true, true, false, Excavator, () => w.ObserveGcdRequest(Excavator, seq, at, Boss))
            && w.Used == 2 && w.GcdReceiptBoundary == before);
    }
    w.Record(false, SecondWind, 3, 5121, 12.828, Self);
    Check("DMU stall delayed Second Wind confirms without a new GCD", w.Used == 2 && w.GcdReceiptBoundary == before
        && w.TryGetReceipt(5121, out var sw) && sw.Confirmed && sw.IsGcd == false && sw.EffectObservedAt == 12.828);
    w.Record(true, Excavator, 4, 5122, 13.328, Boss);
    Check("DMU stall first observed Excavator effect reopens exactly one window", w.Used == 0
        && w.GcdReceiptBoundary == before + 1 && w.TryGetReceipt(5122, out var ex) && ex.Confirmed);
    Check("DMU stall no synthetic effects for the four retries",
        requests.Skip(1).All(r => w.TryGetReceipt(r.seq, out var receipt) && !receipt.Confirmed && !receipt.EffectObservedAt.HasValue));
    w.ObserveGcdRequest(Drill, 5127, 13.89, Boss);
    w.Record(true, Drill, 5, 5127, 14.14, Boss);
    Check("DMU stall observed Drill restores another real boundary", w.GcdReceiptBoundary == before + 2 && w.Used == 0);

    // Synthetic counterfactual: a retry effect could arrive after a newer GCD.
    // The old callback must be recorded for evidence, without reopening or debiting
    // the current budget. This was not seen in the actual trace.
    w.RecordRequest(SecondWind, 5128, 14.875, Self, SecondWind);
    var current = w.GcdReceiptBoundary;
    w.Record(true, Excavator, 6, 5123, 15, Boss);
    Check("synthetic delayed old GCD preserves current budget", w.GcdReceiptBoundary == current && w.Used == 1
        && w.IsAwaitingReceipt(SecondWind));
    Check("synthetic delayed old GCD retains observed evidence", w.TryGetReceipt(5123, out var late)
        && late.Confirmed && late.IsGcd && late.Epoch == -1 && late.RequestObservedAt == 5 && late.RequestedTarget == Boss
        && late.EffectObservedAt == 15 && late.ObservedTarget == Boss);
    w.Record(true, Excavator, 7, 5123, 15.5, Boss);
    Check("synthetic duplicate stale GCD does not replace first observation", w.TryGetReceipt(5123, out late)
        && late.EffectObservedAt == 15 && w.GcdReceiptBoundary == current && w.Used == 1);
    w.Record(true, 999, 8, 5118, 15.6, Boss);
    Check("synthetic unmatched stale GCD records evidence without becoming active", w.TryGetReceipt(5118, out var unmatched)
        && unmatched.Confirmed && unmatched.Epoch == -1 && !unmatched.RequestObservedAt.HasValue
        && !w.TryGetLatestReceipt(999, out _, out _) && w.Used == 1 && w.GcdReceiptBoundary == current);
    w.ObserveGcdRequest(999, 5118, 15.7, Boss);
    Check("synthetic stale effect-first receipt enriches with request without re-opening", w.TryGetReceipt(5118, out unmatched)
        && unmatched.Confirmed && unmatched.RequestObservedAt == 15.7 && unmatched.EffectObservedAt == 15.6
        && unmatched.Epoch == -1 && w.GcdReceiptBoundary == current && w.Used == 1);
}

if (args.Length == 1)
{
    var path = Path.GetFullPath(args[0]);
    AssemblyLoadContext.Default.Resolving += (_, name) =>
    {
        var dependency = Path.Combine(Path.GetDirectoryName(path)!, $"{name.Name}.dll");
        if (!File.Exists(dependency)) dependency = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "addon", "Hooks", "dev", $"{name.Name}.dll");
        return File.Exists(dependency) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(dependency) : null;
    };
    var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    MethodInfo Method(string type, string method) => assembly.GetType(type, true)!.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)!;
    var execute = Method("RotationSolver.Commands.RSCommands", "DoAction");
    var data = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(Path.GetDirectoryName(path)!, "RotationSolver.dll"));
    var guard = data.GetType("RotationSolver.Engine.State.DataCenter", true)!.GetMethod("TryUseWithinWeaveLimit", BindingFlags.Static | BindingFlags.NonPublic)!;
    Check("production final execution uses tested shared guard", Calls(execute).Any(m => m.Name == guard.Name && m.DeclaringType == guard.DeclaringType));
    Check("production shared execution calls actual budget TryUse", Calls(guard).Any(m => m.Name == "TryUse" && m.DeclaringType?.Name == "WeaveBudget"));
    Check("UseAction observer reaches native accepted-request recorder", Calls(Method("RotationSolver.Updaters.ActionQueueManager", "UseOriginal")).Any(m => m.Name == "ObserveAccepted"));
    Check("native BMR UseActionLocation path reaches same observer", Calls(Method("RotationSolver.Updaters.ActionQueueManager", "UseActionLocationDetour")).Any(m => m.Name == "ObserveAccepted"));
    Check("native accepted-request observer records budget before effects", Calls(Method("RotationSolver.Updaters.ActionQueueManager", "ObserveAccepted")).Any(m => m.Name == "RecordRequest" && m.DeclaringType?.Name == "WeaveBudget"));
    Check("effect handler settles actual native sequence", Calls(Method("RotationSolver.Engine.Watcher", "ActionFromSelf")).Any(m => m.Name == "Record" && m.DeclaringType?.Name == "WeaveBudget"));
    Check("native observer captures GCD request without opening budget", Calls(Method("RotationSolver.Updaters.ActionQueueManager", "ObserveAccepted")).Any(m => m.Name == "ObserveGcdRequest" && m.DeclaringType?.Name == "WeaveBudget"));
    Check("both native request and effect paths emit causal receipt evidence", Calls(Method("RotationSolver.Updaters.ActionQueueManager", "ObserveAccepted")).Any(m => m.Name == "ActionReceipt") && Calls(Method("RotationSolver.Engine.Watcher", "ActionFromSelf")).Any(m => m.Name == "ActionReceipt"));
    Check("receipt log refers to retained sequence evidence", Calls(Method("RotationSolver.Engine.Helpers.ActionTracer", "ActionReceipt")).Any(m => m.Name == "TryGetReceipt"));

    var idleGuard = data.GetType("RotationSolver.Engine.State.DataCenter", true)!.GetMethod("RefreshWeaveBudget", BindingFlags.Static | BindingFlags.NonPublic)!;
    Check("native idle boundary checks both casting and animation lock", Calls(idleGuard).Any(m => m.Name == "get_IsCasting") && Calls(idleGuard).Any(m => m.Name == "get_AnimationLock"));
    Check("native idle boundary calls tested budget refresh", Calls(idleGuard).Any(m => m.Name == "RefreshIdleWindow"));
}
Console.WriteLine($"PASS: {checks} weave request, execution, reservation, and effect checks");

static List<MethodBase> Calls(MethodInfo method)
{
    var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => unchecked((ushort)o.Value));
    var il = method.GetMethodBody()!.GetILAsByteArray()!;
    var calls = new List<MethodBase>();
    for (var i = 0; i < il.Length;)
    {
        ushort code = il[i++];
        if (code == 0xfe) code = (ushort)(0xfe00 | il[i++]);
        var op = opcodes[code];
        if (op.OperandType == OperandType.InlineMethod) calls.Add(method.Module.ResolveMethod(BitConverter.ToInt32(il, i))!);
        i += op.OperandType switch { OperandType.InlineNone => 0, OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1, OperandType.InlineVar => 2, OperandType.InlineI8 or OperandType.InlineR => 8, OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i), _ => 4 };
    }
    return calls;
}
