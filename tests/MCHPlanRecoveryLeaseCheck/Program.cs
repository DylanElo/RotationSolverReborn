using L = RotationSolver.RebornRotations.Ranged.MchPlanRecoveryLease;

var checks = 0;
void Check(string name, bool yes)
{
    if (!yes) throw new Exception(name);
    checks++;
}
const uint Barrel = 7414, Wf = 2878, Detonator = 16766;
const ulong Player = 0x40000001, Hostile = 0x40001001;
var scope = new L.Context(10, 20, 30, 4, "opening-id", Player, Hostile);
var obs = new L.Observation(scope, true, 100, 250, true, true, 120, 120, 101, LiveBuffAdmission: true);
var attempt = new L.Submission(10001, scope, Barrel, Player, 100, 102);
var accepted = new L.Acceptance(10001, scope, 65535, Barrel, Player, 100.1);
var effect = new L.Effect(10001, scope, 65535, Barrel, Player, 100.4);
var afterBarrel = obs with { Now = 101, BarrelReady = false, FirstReceipt = accepted };
L Beginning()
{
    var l = new L();
    Check("actual dispatch token can begin first intent", l.BeginFirst(obs, L.Step.Barrel, Barrel, Wf, attempt));
    return l;
}
L FirstAccepted()
{
    var l = Beginning();
    l.ObserveAcceptance(accepted);
    Check("exact token sequence raw Barrel self target accepts first intent", l.State == L.Stage.AwaitFirstEffect);
    return l;
}
L ConfirmedFirst()
{
    var l = FirstAccepted();
    l.ObserveEffect(effect);
    Check("exact first effect opens only remaining-action authorization", l.State == L.Stage.ReadyRemaining);
    return l;
}

var preview = new L();
for (var i = 0; i < 8; ++i) Check("repeated pure proposal is viable but not a dispatch", L.CanPropose(obs, L.Step.Barrel));
Check("preview never commits lease", preview.State == L.Stage.None && !preview.CanDispatchRemaining(afterBarrel));
Check("equal recovery deadline cannot fit positive native sequential gap", !L.CanPropose(obs with { EarliestOpeningAt = 220 }, L.Step.Barrel));
Check("unknown hidden opening cannot prove recovery", !L.CanPropose(obs with { EarliestOpeningAt = double.NaN }, L.Step.Barrel));
Check("float sentinel cannot prove recovery", !L.CanPropose(obs with { EarliestOpeningAt = float.MaxValue }, L.Step.Barrel));
Check("unknown earliest native gap cannot prove pair", !L.CanPropose(obs with { EarliestRemainingRequestAt = double.NaN }, L.Step.Barrel));
Check("zero-time simultaneous gap cannot prove pair", !L.CanPropose(obs with { EarliestRemainingRequestAt = obs.Now }, L.Step.Barrel));
Check("unready second action cannot prove initial pair", !L.CanPropose(obs with { WildfireReady = false }, L.Step.Barrel));
Check("without actual live buff admission evidence no extra pair", !L.CanPropose(obs with { LiveBuffAdmission = false }, L.Step.Barrel));
Check("unknown recast cannot prove pair", !L.CanPropose(obs with { BarrelRecovery = double.NaN }, L.Step.Barrel));
Check("unknown stable opening identity cannot prove pair", !L.CanPropose(obs with { Context = scope with { OpeningId = "" } }, L.Step.Barrel));
Check("anonymous dispatch cannot begin", !preview.BeginFirst(obs, L.Step.Barrel, Barrel, Wf, attempt with { Token = 0 }));
Check("Barrel must resolve actual self actor, not intended hostile", !preview.BeginFirst(obs, L.Step.Barrel, Barrel, Wf, attempt with { WireTarget = Hostile }));
Check("Barrel unspecified/self sentinel is not actor identity", !preview.BeginFirst(obs, L.Step.Barrel, Barrel, Wf, attempt with { WireTarget = 0xE0000000 }));
Check("evidence timeout cannot outlive safe remaining dispatch horizon", !preview.BeginFirst(obs, L.Step.Barrel, Barrel, Wf, attempt with { EvidenceExpiresAt = 130.1 }));

var l = Beginning();
l.ObserveAcceptance(accepted with { Token = 5555 });
Check("same action but unrelated owner token is ignored", l.State == L.Stage.AwaitFirstAcceptance);
Check("provisional dispatch with no native receipt cannot authorize second", !l.CanDispatchRemaining(afterBarrel));
l.ObserveEffect(effect with { Token = 0 });
Check("effect with no accepted first ownership cannot authorize second", l.State == L.Stage.AwaitFirstAcceptance);
l.ObserveAcceptance(accepted);
Check("acceptance isn't a completed action", !l.CanDispatchRemaining(afterBarrel) && l.State == L.Stage.AwaitFirstEffect);
l.ObserveEffect(effect with { Token = 77 });
Check("unrelated effect cannot confirm first", l.State == L.Stage.AwaitFirstEffect);
l.ObserveEffect(effect);
Check("first confirmed while Barrel cooldown now running", l.CanDispatchRemaining(afterBarrel));
Check("unknown or missing first exact receipt blocks remaining", !l.CanDispatchRemaining(afterBarrel with { FirstReceipt = null }));
Check("matching sequence but different dispatch owner doesn't satisfy retention", !l.CanDispatchRemaining(afterBarrel with { FirstReceipt = accepted with { Token = 99 } }));
Check("mandatory utility/native lock can suppress native remaining opportunity", !l.CanDispatchRemaining(afterBarrel with { WildfireReady = false }));
Check("no remaining opportunity before observed legal serial handoff", !l.CanDispatchRemaining(afterBarrel with { Now = 100.5, EarliestRemainingRequestAt = 100.5 }));
Check("unknown remaining earliest legal opportunity is fail closed", !l.CanDispatchRemaining(afterBarrel with { EarliestRemainingRequestAt = double.NegativeInfinity }));
var deadline = l.RecoveryDeadline;
Check("preview with contradictory target is rejected", !l.CanDispatchRemaining(afterBarrel with { Context = scope with { HostileActor = Hostile + 1 } }));
Check("preview cannot abandon or tighten", l.State == L.Stage.ReadyRemaining && deadline == l.RecoveryDeadline);
Check("preview later forecast cannot extend original deadline", !l.CanDispatchRemaining(afterBarrel with { Now = 131, EarliestOpeningAt = 260 }));
Check("preview tighter forecast blocks but does not mutate", !l.CanDispatchRemaining(afterBarrel with { EarliestOpeningAt = 120 }) && l.RecoveryDeadline == deadline);
l.ObserveFrame(afterBarrel with { EarliestOpeningAt = 245 });
Check("actual reported opening tightening is durable", l.RecoveryDeadline == 245);
l.ObserveFrame(afterBarrel with { Now = 102, EarliestOpeningAt = 255 });
Check("actual later forecast cannot extend tightened deadline", l.RecoveryDeadline == 245);
var secondObs = afterBarrel with { Now = 102, EarliestOpeningAt = 255 };
var second = new L.Submission(10002, scope, Wf, Hostile, 102, 104);
Check("remaining actual target must match hostile admission", !l.BeginRemaining(secondObs, second with { WireTarget = Hostile + 1 }));
Check("first dispatch token cannot be reused for second", !l.BeginRemaining(secondObs, second with { Token = accepted.Token }));
Check("same lease admits remaining original Wildfire only once", l.BeginRemaining(secondObs, second));
Check("awaiting native second receipt prevents duplicate", !l.BeginRemaining(secondObs, second));
var wfAccepted = new L.Acceptance(10002, scope, 1, Wf, Hostile, 102.1);
l.ObserveAcceptance(wfAccepted);
Check("new sequenced request across native wrap accepts same lease", l.State == L.Stage.AwaitSecondEffect);
l.ObserveEffect(new L.Effect(10002, scope, 1, Wf, Hostile, 102.5));
Check("exact second effect completes action lease, not damage-stack inference", l.State == L.Stage.Complete && !l.CanDispatchRemaining(secondObs));
Check("one lease is terminal and cannot begin a second attempt", !l.BeginFirst(obs, L.Step.Barrel, Barrel, Wf, attempt));

foreach (var bad in new[] {
    accepted with { Sequence = 0 },
    accepted with { RawAction = Detonator },
    accepted with { WireTarget = 0 },
    accepted with { At = 102.1 },
    accepted with { Context = scope with { PullGeneration = 11 } }
})
{
    l = Beginning(); l.ObserveAcceptance(bad);
    Check("contradictory same-token native acceptance abandons", l.State == L.Stage.Abandoned);
}
foreach (var bad in new[] {
    effect with { Sequence = 0 },
    effect with { ObservedTarget = 0 },
    effect with { ObservedAction = Wf },
    effect with { At = 102.1 },
    effect with { Context = scope with { ActorGeneration = 31 } }
})
{
    l = FirstAccepted(); l.ObserveEffect(bad);
    Check("contradictory same-token effect abandons", l.State == L.Stage.Abandoned);
}
l = Beginning();
l.ObserveEffect(effect with { At = 100.1 });
Check("dispatch-scoped effect-first is buffered but does not authorize remaining", l.State == L.Stage.AwaitFirstAcceptance && !l.CanDispatchRemaining(afterBarrel));
l.ObserveAcceptance(accepted with { At = 100.3 });
Check("matching accepted seq enriches effect-first evidence despite callback ordering", l.State == L.Stage.ReadyRemaining &&
    l.CanDispatchRemaining(afterBarrel with { FirstReceipt = accepted with { At = 100.3 } }));
l = Beginning();
l.ObserveEffect(effect with { Sequence = 99 });
l.ObserveAcceptance(accepted);
Check("conflicting buffered source seq cannot support continuation", l.State == L.Stage.Abandoned);
l = Beginning();
l.ObserveEffect(effect with { Sequence = 99 });
l.ObserveEffect(effect);
Check("two contradictory effect-first sequences abandon before acceptance", l.State == L.Stage.Abandoned);
l = Beginning();
l.ObserveFrame(obs with { Now = 103 });
Check("no native receipt by explicit deadline abandons", l.State == L.Stage.Abandoned);
l.ObserveAcceptance(accepted);
Check("late matching receipt cannot revive abandoned dispatch", l.State == L.Stage.Abandoned);
l = FirstAccepted(); l.Reject(accepted.Token);
Check("matching actual cancellation/rejection abandons", l.State == L.Stage.Abandoned);
foreach (var contradiction in new[] {
    afterBarrel with { Active = false },
    afterBarrel with { Context = scope with { PullGeneration = 11 } },
    afterBarrel with { Context = scope with { RotationGeneration = 21 } },
    afterBarrel with { Context = scope with { ActorGeneration = 31 } },
    afterBarrel with { Context = scope with { PlanRevision = 5 } },
    afterBarrel with { Context = scope with { OpeningId = "different-opening" } },
    afterBarrel with { Context = scope with { HostileActor = Hostile + 1 } },
    afterBarrel with { EarliestOpeningAt = double.NaN },
    afterBarrel with { FirstReceipt = null },
    afterBarrel with { FirstReceipt = accepted with { Token = 44 } },
    afterBarrel with { WildfireRecovery = double.NaN },
    afterBarrel with { EarliestRemainingRequestAt = double.NaN },
    afterBarrel with { EarliestRemainingRequestAt = 131 },
    afterBarrel with { Now = 100.3 },
    afterBarrel with { Now = 131, EarliestOpeningAt = 250 }
})
{
    l = ConfirmedFirst();
    l.ObserveFrame(contradiction);
    Check("actual context/horizon/receipt loss permanently abandons", l.State == L.Stage.Abandoned);
    Check("return of old snapshot does not revive", !l.CanDispatchRemaining(afterBarrel));
}
l = ConfirmedFirst();
l.ObserveFrame(afterBarrel with { WildfireRecovery = 125, Now = 101 });
Check("real recovery increase cannot subsequently be relaxed by shorter sample", !l.CanDispatchRemaining(afterBarrel with { Now = 126, WildfireRecovery = 120 }));
l = ConfirmedFirst();
l.ObserveFrame(afterBarrel with { WildfireReady = false });
Check("valid native lock defers without overriding actual utility or ability readiness", l.State == L.Stage.ReadyRemaining &&
    !l.CanDispatchRemaining(afterBarrel with { WildfireReady = false }));
Check("actual remaining opportunity returns before deadline", l.CanDispatchRemaining(afterBarrel));
var reversed = new L();
var wfFirst = attempt with { Token = 700, RawAction = Wf, WireTarget = Hostile };
Check("a proven Wildfire-first transaction uses hostile actor, not self", reversed.BeginFirst(obs, L.Step.Wildfire, Barrel, Wf, wfFirst));
var wfFirstReceipt = accepted with { Token = 700, RawAction = Wf, WireTarget = Hostile };
reversed.ObserveAcceptance(wfFirstReceipt);
reversed.ObserveEffect(effect with { Token = 700, ObservedAction = Wf, ObservedTarget = Hostile });
var reversedNext = obs with { Now = 101, WildfireReady = false, FirstReceipt = wfFirstReceipt };
Check("Wildfire-first continuation can request remaining self Barrel", reversed.CanDispatchRemaining(reversedNext));
Check("Wildfire-first rejects hostile target for remaining Barrel", !reversed.BeginRemaining(reversedNext, new(701, scope, Barrel, Hostile, 101, 103)));
Check("Wildfire-first accepts only self Barrel at owned dispatch", reversed.BeginRemaining(reversedNext, new(701, scope, Barrel, Player, 101, 103)));
reversed.ObserveAcceptance(new(701, scope, 1, Barrel, Player, 101.1));
reversed.ObserveEffect(new(701, scope, 1, Barrel, Player, 101.4));
Check("reverse ordered pair completes only after matching self effect", reversed.State == L.Stage.Complete);
Console.WriteLine($"PASS: {checks} paired recovery lease assertions; pure contract, no actual native ownership claim.");
