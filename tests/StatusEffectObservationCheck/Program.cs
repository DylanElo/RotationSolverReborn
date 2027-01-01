using ECommons.Hooks.ActionEffectTypes;
using RotationSolver.Engine.Helpers;

var ledger = new StatusEffectObservationLedger();
const ulong Source = 0x10000001, KefkaP1 = 0x40000001, KefkaP2 = 0x40000002;
const ushort Stormbite = 1201, CausticBite = 1200; // real 0x4B1/0x4B0 status IDs
const uint IronJaws = 3560;
var checks = 0;
void Check(string name, bool condition)
{
	if (!condition) throw new InvalidOperationException(name);
	Console.WriteLine("PASS " + name);
	checks++;
}

EffectEntry Entry(ActionEffectType type, ushort id, byte p0 = 0) => new() { type = type, value = id, param0 = p0 };
TargetEffect Target(ulong raw, params EffectEntry[] entries) => new(raw, entries);
ActionEffectSet Packet(ushort seq, uint counter, params TargetEffect[] targets)
	=> new(new() { ActionID = IronJaws, SourceSequence = seq, GlobalEffectCounter = counter, ActionTypeByte = 1 }, targets);
int Observe(ActionEffectSet set, long at = 1_000, ulong source = Source, long? generation = null, bool inCombat = true, uint territory = 1363)
	=> StatusEffectObservationProducer.Observe(ledger, generation ?? ledger.Generation, at, territory,
		inCombat, source, set);

var twoDots = Packet(17, 101, Target(KefkaP1,
	Entry(ActionEffectType.Damage, 10), Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite, 7),
	Entry(ActionEffectType.ApplyStatusEffectTarget, CausticBite, 8)));

// Baseline witness: unchanged production Watcher uses this ECommons one-uint-per-target
// projection. The dependency's original target helper picks the first matching entry.
var legacy = twoDots.GetSpecificTypeEffect(ActionEffectType.ApplyStatusEffectTarget);
if (args.Contains("--legacy-projection"))
{
	Console.WriteLine($"LEGACY RED: expected two independent target status applications, projection contains {legacy.Count}");
	return legacy.Count == 2 ? 0 : 1;
}
Check("baseline projection loses Caustic on same target", legacy.Count == 1 && legacy[KefkaP1] == Stormbite);
Check("both Iron Jaws statuses copied, damage ignored", Observe(twoDots) == 2);
var rows = ledger.Snapshot(1_000);
Check("same target, same receipt, distinct status/slot", rows.Length == 2
	&& rows[0].SourceId == Source && rows[1].SourceId == Source
	&& rows[0].TargetRawId == KefkaP1 && rows[1].TargetRawId == KefkaP1
	&& rows[0].StatusId == Stormbite && rows[1].StatusId == CausticBite
	&& rows[0].SourceSequence == 17 && rows[1].SourceSequence == 17
	&& rows[0].EffectCounter == 101 && rows[1].EffectCounter == 101
	&& rows[0].EffectSlot == 1 && rows[1].EffectSlot == 2);
Check("copy retains raw params", rows[0].Param0 == 7 && rows[1].Param0 == 8);
Check("duplicated packet is idempotent in retained history", Observe(twoDots, at: 1_050) == 0
	&& ledger.Snapshot(1_050).Length == 2);
Check("same sequence distinct counter retains independent evidence", Observe(Packet(17, 102,
	Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite))), at: 1_100) == 1);
Check("same wire numbers different observed source remain distinct", Observe(twoDots, at: 1_120, source: Source + 1) == 2);
Check("late lower sequence is observation, not erased or retimed", Observe(Packet(16, 100,
	Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, CausticBite))), at: 1_200) == 1
	&& ledger.Snapshot(1_200)[^1].ObservedAtMs == 1_200
	&& ledger.Snapshot(1_200)[^1].SourceSequence == 16);
Check("next actor keeps independent raw identity for same status", Observe(Packet(18, 103,
	Target(KefkaP2, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite))), at: 1_300) == 1
	&& ledger.Snapshot(1_300)[^1].TargetRawId == KefkaP2
	&& ledger.Snapshot(1_300).Any(r => r.TargetRawId == KefkaP1 && r.StatusId == Stormbite));
Check("multiple target rows preserve per-target status records", Observe(Packet(19, 104,
	Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite)),
	Target(KefkaP2, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite))), at: 1_400) == 2
	&& ledger.Snapshot(1_400)[^2].TargetRow == 0 && ledger.Snapshot(1_400)[^1].TargetRow == 1);
Check("source-direction row stays raw, no alias to caster", Observe(Packet(20, 105,
	Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectSource, 1234))), at: 1_500) == 1
	&& ledger.Snapshot(1_500)[^1].Kind == ObservedStatusEffectKind.ApplySource
	&& ledger.Snapshot(1_500)[^1].TargetRawId == KefkaP1);
Check("missing target row zero and sentinel retained as unknown raw identity", Observe(Packet(21, 106,
	Target(0, Entry(ActionEffectType.ApplyStatusEffectTarget, 1234)),
	Target(0xE0000000, Entry(ActionEffectType.ApplyStatusEffectSource, 1234))), at: 1_600) == 2
	&& !ledger.Snapshot(1_600)[^1].HasRawTargetIdentity && !ledger.Snapshot(1_600)[^2].HasRawTargetIdentity);
Check("status no-effect/removal/zero entries never become applications", Observe(Packet(22, 107,
	Target(KefkaP1, Entry(ActionEffectType.StatusNoEffect, Stormbite), Entry(ActionEffectType.LoseStatusEffectTarget, Stormbite),
		Entry(ActionEffectType.ApplyStatusEffectTarget, 0))), at: 1_700) == 0);
Check("zero source rejected instead of inventing an owner", Observe(twoDots, at: 1_750, source: 0) == 0);
Check("empty recipient rows not application evidence", Observe(Packet(23, 108), at: 1_800) == 0);
var seqZero = Packet(0, 109, Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite)));
Check("zero sequence with known global counter retains raw marker", Observe(seqZero, at: 1_900) == 1
	&& ledger.Snapshot(1_900)[^1].SourceSequence == 0 && ledger.Snapshot(1_900)[^1].HasWireMarker);
Check("zero sequence duplicate counter is bounded dedup", Observe(seqZero, at: 1_901) == 0);
var ambiguous = Packet(0, 0, Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite)));
Check("zero sequence and zero counter retained without false dedup", Observe(ambiguous, at: 2_000) == 1
	&& Observe(ambiguous, at: 2_001) == 1 && !ledger.Snapshot(2_001)[^1].HasWireMarker);
var oldGen = ledger.Generation;
ledger.Reset();
Check("reset advances local fence and clears observations", ledger.Generation != oldGen && ledger.Snapshot(2_100).Length == 0);
Check("callback captured before reset cannot repopulate history", Observe(twoDots, at: 2_200, generation: oldGen) == 0);
Check("new generation allows same raw sequence without old evidence", Observe(twoDots, at: 2_200, inCombat: false) == 2
	&& ledger.Snapshot(2_200).All(r => r.Generation == ledger.Generation && !r.InCombatAtObservation));
var savedEntry = twoDots.TargetEffects[0].Entries[1];
twoDots.TargetEffects[0].Entries[1] = Entry(ActionEffectType.ApplyStatusEffectTarget, 999);
Check("observations copy native values, not mutable packet entries", ledger.Snapshot(2_200)[0].StatusId == Stormbite);
twoDots.TargetEffects[0].Entries[1] = savedEntry;
Check("snapshot is independent of callers modifying returned array", new Func<bool>(() => {
	var copy = ledger.Snapshot(2_200); copy[0] = default; return ledger.Snapshot(2_200)[0].StatusId == Stormbite; })());

Check("sequence and effect counter wrap preserve independent raw observations",
	Observe(Packet(ushort.MaxValue, uint.MaxValue, Target(KefkaP1,
		Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite))), at: 2_250) == 1
	&& Observe(Packet(1, 1, Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, CausticBite))), at: 2_251) == 1);
Check("territory metadata remains distinct even without observed reset", Observe(twoDots, at: 2_260, territory: 700) == 2
	&& ledger.Snapshot(2_260)[^1].TerritoryId == 700);
var concurrency = Packet(55, 999, Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite)));
var writes = 0;
Parallel.For(0, 32, _ => Interlocked.Add(ref writes, Observe(concurrency, at: 2_270)));
Check("concurrent duplicate callbacks share one bounded observation", writes == 1);

ledger = new StatusEffectObservationLedger(capacity: 3, retentionMs: 100);
Check("capacity never grows past bound", Observe(twoDots, at: 3_000) == 2 && Observe(twoDots, at: 3_001, source: Source + 1) == 2
	&& ledger.Snapshot(3_001).Length == 3 && ledger.Snapshot(3_001)[0].StatusId == CausticBite);
Check("out-of-order receipt within retention remains copied", Observe(Packet(14, 90,
	Target(KefkaP2, Entry(ActionEffectType.ApplyStatusEffectTarget, CausticBite))), at: 2_980) == 1
	&& ledger.Snapshot(3_001)[^1].ObservedAtMs == 2_980);
Check("TTL expires old out-of-order row, not just queue front", ledger.Snapshot(3_090).All(r => r.ObservedAtMs > 2_980));
Check("expired wire receipt cannot repopulate evidence", Observe(twoDots, at: 2_960) == 0);
Check("TTL evicts observations, not assertions about status expiration", ledger.Snapshot(3_200).Length == 0);

Console.WriteLine($"Status effect observation: {checks} checks passed (production ledger & producer, simulated native packet boundary).");
return 0;
