using System.Text.Json;
using RotationSolver.Engine.Helpers;
using RotationSolver.RebornRotations.Ranged;
using static RotationSolver.RebornRotations.Ranged.MchWildfireContinuation.Stage;

// This compiles production accounting and continuation code. The callback input is the
// sanitized observed handoff; the proposed HC replacement is a boundary check, not a played
// fight or a counterfactual reconstruction of the server's subsequent damage.
using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "mch-wildfire-causal-v1.json")));
var sample = doc.RootElement.GetProperty("cases").EnumerateArray().Single(c =>
    c.GetProperty("native_evidence").GetString() == "sequenced_request_plus_effect_and_selection");
var receipt = sample.GetProperty("receipt_handoff_ms");
var epochs = sample.GetProperty("observed_weave_epochs").EnumerateArray().ToArray();
const uint wf = 2878, hc = 17209, det = 16766, ra = 2876, tact = 16889, barrel = 7414, drill = 16498, fmf = 36982;
const ulong victim = 42, player = 7; // fixture-local identities
const double zero = 100;
double T(JsonElement obj, string key) => zero + obj.GetProperty(key).GetInt32() / 1000d;
int checks = 0;
void Check(bool value, string what)
{
    if (!value) throw new InvalidOperationException(what);
    checks++;
}
bool NotRejected(uint _, double __) => false;

var budget = new WeaveBudget();
var tx = new MchWildfireContinuation();
var prior = epochs[0];
budget.Record(true, drill, 1, 1, T(prior, "effect_ms"), victim);
var priorSlots = prior.GetProperty("accepted_slots").EnumerateArray().ToArray();
budget.RecordRequest(tact, 2, T(priorSlots[0], "ms"), player);
budget.Record(false, tact, 2, 2, T(priorSlots[0], "ms") + .176, player);
Check(budget.Used == 1, "external Tactician consumes first actual slot");
Check(budget.TryUse(true, false, false, barrel, () => {
    budget.RecordRequest(barrel, 3, T(priorSlots[1], "ms"), player, barrel);
    return true;
}, now:T(priorSlots[1], "ms")), "actual Barrel fits second slot");
budget.Record(false, barrel, 3, 3, T(priorSlots[1], "ms") + .046, player);
Check(budget.Used == 2, "prior two native slots consumed");
var attempted = false;
Check(!budget.TryUse(true, false, false, wf, () => { attempted = true; return true; }, now:99.1)
    && !attempted, "third optional weave before FMF is inadmissible, even if the burst prefers WF first");
budget.Record(true, fmf, 4, 4, T(epochs[1], "effect_ms"), victim);
Check(budget.Used == 0, "FMF sequenced effect opens a new GCD epoch");
Check(budget.TryUse(true, false, false, wf, () => {
    budget.RecordRequest(wf, 5, T(receipt, "accepted"), victim, wf);
    return true;
}, now:T(receipt, "accepted")), "first actual native WF slot in new epoch");
MchWildfireContinuation.Stage Read(double now, ulong current = victim, bool visible = false) =>
    tx.Read(budget, now, wf, hc, det, true, current, false, false, true, true, visible, NotRejected);
Check(Read(T(receipt, "accepted") + .1) == AwaitingEffect, "actual accepted WF is still pending before sequenced effect");
budget.Record(false, wf, 5, 5, T(receipt, "effect"), victim);
// The old selection is known to have chosen Reassemble despite an eligible HC at this time.
var choice = T(receipt, "choice");
Check(Read(choice) == HyperchargeNext, "receipt-confirmed post-FMF WF owns a legal HC continuation before displayed status");
Check(Read(choice, victim + 1) == Abandoned && Read(choice) == HyperchargeNext,
    "preview of different target cannot appropriate or mutate correct victim continuation");
Check(budget.Used == 1, "one new-epoch slot remains before optional Reassemble");
Check(!budget.TryUse(true, false, false, hc, () => { attempted = true; return true; },
    reservedSlots:1, now:choice) && !attempted, "counterexample: mandatory utility reserves second slot, cannot sacrifice it");
Check(budget.TryUse(true, false, false, hc, () => {
    budget.RecordRequest(hc, 6, choice, player, hc);
    return true;
}, now:choice), "counterfactual HC replaces only the actual second optional slot when no mandatory reservation");
Check(Read(choice + .001) == AwaitingHypercharge, "accepted HC suppresses duplicate request before gauge appears");
Check(!budget.TryUse(true, false, false, ra, () => { attempted = true; return true; }, now:choice + .002)
    && !attempted, "counterfactual does not create a third weave");
Console.WriteLine($"PASS: {checks} receipt and actual two-slot-prefix checks; no subsequent server credit inferred.");
