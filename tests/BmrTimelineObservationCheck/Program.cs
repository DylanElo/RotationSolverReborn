using System.Text.Json.Nodes;
using RotationSolver.Integrations.IPC;

// Synthetic wire object matching BossModReborn TimelineObservationV1 at 4cf7720266.
// Literal independent JSON avoids round-tripping consumer DTOs to manufacture required fields.
const string wire = """
{
 "SchemaVersion":1,"ProviderSession":"a7d32f4a-41a1-4aca-a1cf-b004e14fcbd0",
 "ObservationTick":42,"FrameQpc":1000000,"QpcFrequency":1000,"WorldFrameTimestampTicks":639000000000000000,
 "TerritoryID":1363,"ContentID":1234,"Availability":"ActiveState","PlayerTargetInstanceID":512,"RequestedActorInstanceID":512,
 "RequestedActor":{"InstanceID":512,"OID":19506,"SpawnIndex":2,"ActorType":"Enemy","Targetable":true,"Dead":false,"Destroyed":false,
   "Ally":false,"CurrentHP":90,"MaxHP":100,"ObservedCast":{"ActionID":12345,"ActionType":"Spell","RawActionID":16789561,
   "TargetInstanceID":4096,"ReportedElapsedSeconds":2.5,"ReportedTotalSeconds":8,"ReportedRemainingSeconds":5.5,"Interruptible":true,"EventHappened":false}},
 "ObservedPrimaryActor":{"InstanceID":256,"OID":19504,"SpawnIndex":1,"ActorType":"Enemy","Targetable":false,"Dead":false,"Destroyed":false,
   "Ally":false,"CurrentHP":100,"MaxHP":100,"ObservedCast":null},
 "Module":{"ModuleType":"BossMod.DMU","PrimaryActorInstanceID":256,"PrimaryActorOID":19504,
   "StateMachineIdentity":"e99ba70a-b32d-4458-918a-8a8f5ff82abd","ActivationSequence":1,"TransitionSequence":2,
   "StateMachineUpdatedAtTicks":639000000000000000,"StateEnteredAtTicks":638999999990000000,"StateFrameAligned":true,
   "PhaseIndex":1,"PhaseName":"P2","StateID":1024,"StateName":"Nominal cast","ElapsedSeconds":1,"PhaseConditionMayInterrupt":true},
 "NominalForecast":{"LookAheadSeconds":10,"CurrentNominalRemainingSeconds":2,"CurrentStateOverdue":false,"StopReason":"EndOfStateChain",
   "States":[
     {"StateID":1024,"Name":"first","EndHints":["DowntimeStart"],"AuthoredDurationSeconds":3,"EstimatedStartsIn":null,
      "EstimatedEndsIn":2,"Timing":"AuthoredEstimate","SuccessorCount":1,"SuccessorIDs":[1025],
      "TargetabilityCheck":{"Subject":"PrimaryActor","ExpectedTargetable":false,"MinimumCheckDelaySeconds":0.5}},
     {"StateID":1025,"Name":"second","EndHints":[],"AuthoredDurationSeconds":3,"EstimatedStartsIn":2,
      "EstimatedEndsIn":5,"Timing":"AuthoredEstimate","SuccessorCount":0,"SuccessorIDs":[],
      "TargetabilityCheck":{"Subject":"DynamicActor","ExpectedTargetable":true,"MinimumCheckDelaySeconds":1}}
   ]}
}
""";

var context = new BmrObservationContext(Guid.NewGuid(), 1363, 1234, new(512, 19506, 2));
var budget = TimeSpan.FromMilliseconds(250);
int checks = 0;
void Require(bool ok, string name) { if (!ok) throw new Exception("FAIL " + name); Console.WriteLine("PASS " + name); ++checks; }
JsonObject Clone() => JsonNode.Parse(wire)!.AsObject();
string Mutate(Action<JsonObject> edit) { var o = Clone(); edit(o); return o.ToJsonString(); }
BmrObservationResult Read(string? json = wire, BmrTimelineObservationBoundary? boundary = null, BmrObservationContext? ctx = null,
	long requestAt = 1000010, long receivedAt = 1000020, long acceptedAt = 1000030, long frequency = 1000,
	Func<BmrObservationContext>? liveContext = null, Func<ulong,float,string?>? fetch = null, TimeSpan? age = null, float horizon = 10)
{
	var clock = new Queue<long>([requestAt, receivedAt, acceptedAt]);
	return (boundary ?? new()).Read(liveContext ?? (() => ctx ?? context),
		fetch ?? ((_, _) => json), () => clock.Dequeue(), frequency, age ?? budget, horizon);
}
void Reject(string json, BmrObservationFailure expected, string name, BmrObservationContext? ctx = null)
{
	var result = Read(json, ctx: ctx);
	Require(result.Failure == expected && result.Receipt == null, $"{name} ({result.Failure})");
}

var reader = new BmrTimelineObservationBoundary();
var valid = Read(boundary: reader, fetch: (id, horizon) =>
{
	Require(id == 512 && horizon == 10, "explicit actor and horizon reach adapter");
	return wire;
});
var receipt = valid.Receipt!;
Require(valid.Failure == BmrObservationFailure.None && receipt is { NominalStatus: "AuthoredEstimate" }, "valid producer schema");
Require(receipt.Actor is { InstanceID: 512, OID: 19506, CurrentHP: 90, Targetable: true } && receipt.ObservedPrimaryActor is { InstanceID: 256, Targetable: false },
	"observed target separate from untargetable primary");
Require(receipt.Actor.ObservedCast is { ActionID: 12345, ReportedRemainingSeconds: 5.5f, TargetInstanceID: 4096 }
	&& receipt.NominalForecast!.CurrentNominalRemainingSeconds == 2, "observed cast and authored countdown are distinct");
Require(receipt.Generation is { ActivationSequence: 1, TransitionSequence: 2, PhaseIndex: 1, StateID: 1024 }
	&& receipt.Frame.ObservationTick == 42 && receipt.RequestQpc == 1000010 && receipt.ReceiptQpc == 1000020,
	"provider state and local request/response provenance");
Require(receipt.NominalForecast!.States[1].TargetabilityCheck?.Subject == "DynamicActor", "unbound declaration retained only as nominal metadata");
Require(reader.IsCurrent(receipt, context, receipt.Generation, 1000100, 1000, budget), "fresh receipt/current generation");
Require(!reader.IsCurrent(receipt, context, receipt.Generation, 1000300, 1000, TimeSpan.FromSeconds(10)), "cannot extend original freshness budget");
Require(!reader.IsCurrent(receipt, context with { Actor = new(513, 19506, 2) }, receipt.Generation, 1000040, 1000, budget), "changed actor invalidates receipt");
Require(!reader.IsCurrent(receipt, context, receipt.Generation with { TransitionSequence = 3 }, 1000040, 1000, budget), "changed phase/state generation invalidates receipt");
Require(!reader.IsCurrent(receipt, context with { ConsumerEpoch = Guid.NewGuid() }, receipt.Generation, 1000040, 1000, budget), "changed local encounter epoch invalidates receipt");

Reject(Mutate(j => j["SchemaVersion"] = 2), BmrObservationFailure.UnsupportedSchema, "reject unsupported schema");
Reject(Mutate(j => j.Remove("SchemaVersion")), BmrObservationFailure.Malformed, "missing schema");
Reject("""{"SchemaVersion":"1"}""", BmrObservationFailure.Malformed, "schema wrong type");
Reject(wire.Replace("\"SchemaVersion\":1", "\"SchemaVersion\":1,\"SchemaVersion\":1"), BmrObservationFailure.Malformed, "duplicate property");
Reject(Mutate(j => j["RequestedActor"]!.AsObject().Remove("Targetable")), BmrObservationFailure.Malformed, "required actor observation absent");
Reject(Mutate(j => j["Module"]!.AsObject().Remove("PhaseIndex")), BmrObservationFailure.Malformed, "required epoch field absent");
Reject(Mutate(j => j["NominalForecast"]!["States"]!.AsArray()[0]!["EstimatedEndsIn"] = "NaN"), BmrObservationFailure.Malformed, "nonfinite ETA string");
Reject(Mutate(j => j["Module"]!["StateFrameAligned"] = false), BmrObservationFailure.Malformed, "contradictory freshness flag");
Reject(Mutate(j => j["RequestedActorInstanceID"] = 256), BmrObservationFailure.ActorMismatch, "mismatched request");
Reject(Mutate(j => j["RequestedActor"] = null), BmrObservationFailure.ActorMismatch, "missing actor never substitutes primary");
Reject(Mutate(j => j["RequestedActor"]!["OID"] = 19504), BmrObservationFailure.ActorMismatch, "reused actor ID with wrong OID");
Reject(Mutate(j => j["RequestedActor"]!["SpawnIndex"] = 7), BmrObservationFailure.ActorMismatch, "reused actor ID with wrong known slot");
Reject(Mutate(j => j["TerritoryID"] = 1238), BmrObservationFailure.EncounterMismatch, "wrong territory");
Reject(Mutate(j => j["ContentID"] = 1235), BmrObservationFailure.EncounterMismatch, "wrong content identity");
Reject(Mutate(j => j["ObservedPrimaryActor"]!["InstanceID"] = 987), BmrObservationFailure.Malformed, "contradictory observed primary identity");
Reject(Mutate(j => j["FrameQpc"] = 999000), BmrObservationFailure.StaleOrClockMismatch, "stale provider frame despite recent receipt");
Reject(Mutate(j => j["FrameQpc"] = 1000021), BmrObservationFailure.StaleOrClockMismatch, "frame timestamp after receipt");
Reject(Mutate(j => j["QpcFrequency"] = 999), BmrObservationFailure.StaleOrClockMismatch, "unrelated clock domain");
Require(Read(requestAt: 1000100, receivedAt: 1000040).Failure == BmrObservationFailure.StaleOrClockMismatch, "backward receipt clock");
Require(Read(receivedAt: 1000400, acceptedAt: 1000400).Failure == BmrObservationFailure.StaleOrClockMismatch, "slow transport outside caller budget");
Require(Read(age: TimeSpan.Zero).Failure == BmrObservationFailure.InvalidRequest, "no implicit freshness budget");
Require(Read(ctx: context with { Actor = new(0, 19506) }).Failure == BmrObservationFailure.InvalidRequest, "no implicit player target fallback");
Require(Read(horizon: float.NaN).Failure == BmrObservationFailure.InvalidRequest, "invalid horizon");
Require(Read(null, reader).Failure == BmrObservationFailure.TransportUnavailable
	&& !reader.IsCurrent(receipt, context, receipt.Generation, 1000040, 1000, budget), "missing endpoint revokes prior read");
Require(Read(fetch: (_, _) => throw new InvalidOperationException()).Failure == BmrObservationFailure.TransportUnavailable, "throwing optional endpoint fails closed");

var nextContext = context with { ConsumerEpoch = Guid.NewGuid() };
int calls = 0;
Require(Read(liveContext: () => ++calls == 1 ? context : nextContext).Failure == BmrObservationFailure.ContextChanged, "context changes during request");
var transition = Mutate(j =>
{
	j["FrameQpc"] = 1000030; j["ObservationTick"] = 43;
	j["Module"]!["TransitionSequence"] = 3; j["Module"]!["StateID"] = 1026;
	j["NominalForecast"]!["States"]!.AsArray()[0]!["StateID"] = 1026;
});
var oldRead = Read(boundary: reader);
var newer = Read(transition, reader, requestAt: 1000040, receivedAt: 1000050, acceptedAt: 1000060);
Require(newer.Receipt?.Generation.TransitionSequence == 3 && !reader.IsCurrent(oldRead.Receipt!, context, oldRead.Receipt!.Generation, 1000061, 1000, budget),
	"new transition creates a new receipt token");
Require(Read(wire, reader, requestAt: 1000070, receivedAt: 1000080, acceptedAt: 1000090).Failure == BmrObservationFailure.OutOfOrder,
	"older state/frame replay rejected");
Require(Read(Mutate(j => j["Module"]!["PhaseIndex"] = 2), new BmrTimelineObservationBoundary()).Receipt != null,
	"fresh independent observation may establish current phase");
var providerChanged = Mutate(j => j["ProviderSession"] = Guid.NewGuid());
Require(Read(providerChanged, reader).Failure == BmrObservationFailure.ProviderGenerationChanged, "provider replacement explicitly revokes generation");
Require(Read(transition, reader, requestAt: 1000040, receivedAt: 1000050, acceptedAt: 1000060).Failure == BmrObservationFailure.ProviderGenerationChanged,
	"old provider cannot resurrect a revoked context");
Require(Read(providerChanged, reader, nextContext).Receipt != null, "new explicit local epoch can establish fresh provider");
var rollover = new BmrTimelineObservationBoundary();
Require(Read(boundary: rollover).Receipt != null, "initial activation");
Require(Read(Mutate(j => j["Module"]!["ActivationSequence"] = 2), rollover).Failure == BmrObservationFailure.ProviderGenerationChanged,
	"same actor/state in new activation does not reuse receipt");

var noModule = Mutate(j => { j["Availability"] = "NoActiveModule"; j["Module"] = null; j["NominalForecast"] = null; });
var loss = new BmrTimelineObservationBoundary();
Require(Read(boundary: loss).Receipt != null && Read(noModule, loss).Failure == BmrObservationFailure.NoActiveModule
	&& Read(wire, loss).Failure == BmrObservationFailure.ProviderGenerationChanged, "observed module removal revokes old activation");
var overdue = Mutate(j =>
{
	var f = j["NominalForecast"]!; f["CurrentNominalRemainingSeconds"] = -1; f["CurrentStateOverdue"] = true; f["StopReason"] = "CurrentStateOverdue";
	var rows = f["States"]!.AsArray(); rows.RemoveAt(1); rows[0]!["Timing"] = "Unknown"; rows[0]!["EstimatedEndsIn"] = null;
	j["RequestedActor"]!["Targetable"] = false;
});
var expired = Read(overdue).Receipt;
Require(expired is { NominalForecast: null, NominalStatus: "CurrentStateOverdue", Actor.Targetable: false }, "overdue estimate rejected, actual targetability retained");
var branch = Mutate(j =>
{
	var f = j["NominalForecast"]!; f["StopReason"] = "UnresolvedBranch";
	var rows = f["States"]!.AsArray(); rows.RemoveAt(1); rows[0]!["SuccessorCount"] = 2; rows[0]!["SuccessorIDs"] = new JsonArray(1025, 1026);
});
Require(Read(branch).Receipt is { NominalForecast: null, NominalStatus: "UnresolvedBranch" }, "unresolved branch has no usable forecast");
var staleState = Mutate(j =>
{
	j["Module"]!["StateMachineUpdatedAtTicks"] = 638999999999999999L; j["Module"]!["StateFrameAligned"] = false;
	var f = j["NominalForecast"]!; f["StopReason"] = "StateNotUpdatedAtObservation";
	var rows = f["States"]!.AsArray(); rows.RemoveAt(1); rows[0]!["Timing"] = "Unknown"; rows[0]!["EstimatedEndsIn"] = null;
});
Require(Read(staleState).Receipt is { NominalForecast: null, NominalStatus: "StateNotUpdatedAtObservation", Actor.CurrentHP: 90 }, "fresh actor facts are not stale timeline facts");
Require(Read(Mutate(j => j["NominalForecast"]!["StopReason"] = "PhaseBoundary")).Receipt is { NominalForecast: null }, "phase cut never yields a future deadline");
Reject(Mutate(j => j["NominalForecast"]!["States"]!.AsArray()[1]!["SuccessorCount"] = 1), BmrObservationFailure.Malformed, "inconsistent successor metadata");
Reject(Mutate(j => j["NominalForecast"]!["States"]!.AsArray()[1]!["StateID"] = 9999), BmrObservationFailure.Malformed, "chain linkage mismatch");
if (args.Length == 1) CompiledReaderCheck.Run(args[0], Require);
else if (args.Length != 0) throw new ArgumentException("Usage: BmrTimelineObservationCheck [RotationSolver.dll]");
Console.WriteLine($"{checks} producer-wire, temporal observation and optional compiled-reader checks passed.");
