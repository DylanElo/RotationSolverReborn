using ECommons.Hooks.ActionEffectTypes;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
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
StatusEffectObservation[] Rows(long now) => ledger.Snapshot(now).SelectMany(b => b.Entries).ToArray();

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
var rows = Rows(1_000);
Check("same target, same receipt, distinct status/slot", rows.Length == 2
	&& rows[0].SourceId == Source && rows[1].SourceId == Source
	&& rows[0].TargetRawId == KefkaP1 && rows[1].TargetRawId == KefkaP1
	&& rows[0].StatusId == Stormbite && rows[1].StatusId == CausticBite
	&& rows[0].SourceSequence == 17 && rows[1].SourceSequence == 17
	&& rows[0].EffectCounter == 101 && rows[1].EffectCounter == 101
	&& rows[0].EffectSlot == 1 && rows[1].EffectSlot == 2);
Check("copy retains raw params", rows[0].Param0 == 7 && rows[1].Param0 == 8);
var packetBatch = ledger.Snapshot(1_000);
Check("one native packet published with explicitly complete two-entry batch",
	packetBatch.Length == 1 && packetBatch[0].Complete && packetBatch[0].PacketApplicationEntryCount == 2
	&& packetBatch[0].Entries[0].BatchId == packetBatch[0].Entries[1].BatchId);

Check("duplicated packet is idempotent in retained history", Observe(twoDots, at: 1_050) == 0
	&& Rows(1_050).Length == 2);
Check("same sequence distinct counter retains independent evidence", Observe(Packet(17, 102,
	Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite))), at: 1_100) == 1);
Check("same wire numbers different observed source remain distinct", Observe(twoDots, at: 1_120, source: Source + 1) == 2);
Check("late lower sequence is observation, not erased or retimed", Observe(Packet(16, 100,
	Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, CausticBite))), at: 1_200) == 1
	&& Rows(1_200)[^1].ObservedAtMs == 1_200
	&& Rows(1_200)[^1].SourceSequence == 16);
Check("next actor keeps independent raw identity for same status", Observe(Packet(18, 103,
	Target(KefkaP2, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite))), at: 1_300) == 1
	&& Rows(1_300)[^1].TargetRawId == KefkaP2
	&& Rows(1_300).Any(r => r.TargetRawId == KefkaP1 && r.StatusId == Stormbite));
Check("multiple target rows preserve per-target status records", Observe(Packet(19, 104,
	Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite)),
	Target(KefkaP2, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite))), at: 1_400) == 2
	&& Rows(1_400)[^2].TargetRow == 0 && Rows(1_400)[^1].TargetRow == 1);
Check("source-direction row stays raw, no alias to caster", Observe(Packet(20, 105,
	Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectSource, 1234))), at: 1_500) == 1
	&& Rows(1_500)[^1].Kind == ObservedStatusEffectKind.ApplySource
	&& Rows(1_500)[^1].TargetRawId == KefkaP1);
Check("missing target row zero and sentinel retained as unknown raw identity", Observe(Packet(21, 106,
	Target(0, Entry(ActionEffectType.ApplyStatusEffectTarget, 1234)),
	Target(0xE0000000, Entry(ActionEffectType.ApplyStatusEffectSource, 1234))), at: 1_600) == 2
	&& !Rows(1_600)[^1].HasRawTargetIdentity && !Rows(1_600)[^2].HasRawTargetIdentity);
Check("status no-effect/removal/zero entries never become applications", Observe(Packet(22, 107,
	Target(KefkaP1, Entry(ActionEffectType.StatusNoEffect, Stormbite), Entry(ActionEffectType.LoseStatusEffectTarget, Stormbite),
		Entry(ActionEffectType.ApplyStatusEffectTarget, 0))), at: 1_700) == 0);
Check("zero source rejected instead of inventing an owner", Observe(twoDots, at: 1_750, source: 0) == 0);
Check("empty recipient rows not application evidence", Observe(Packet(23, 108), at: 1_800) == 0);
var seqZero = Packet(0, 109, Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite)));
Check("zero sequence with known global counter retains raw marker", Observe(seqZero, at: 1_900) == 1
	&& Rows(1_900)[^1].SourceSequence == 0 && Rows(1_900)[^1].HasWireMarker);
Check("zero sequence duplicate counter is bounded dedup", Observe(seqZero, at: 1_901) == 0);
var ambiguous = Packet(0, 0, Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite)));
Check("zero sequence and zero counter retained without false dedup", Observe(ambiguous, at: 2_000) == 1
	&& Observe(ambiguous, at: 2_001) == 1 && !Rows(2_001)[^1].HasWireMarker);
var oldGen = ledger.Generation;
ledger.Reset();
Check("reset advances local fence and clears observations", ledger.Generation != oldGen && Rows(2_100).Length == 0);
Check("callback captured before reset cannot repopulate history", Observe(twoDots, at: 2_200, generation: oldGen) == 0);
Check("new generation allows same raw sequence without old evidence", Observe(twoDots, at: 2_200, inCombat: false) == 2
	&& Rows(2_200).All(r => r.Generation == ledger.Generation && !r.InCombatAtObservation));
var savedEntry = twoDots.TargetEffects[0].Entries[1];
twoDots.TargetEffects[0].Entries[1] = Entry(ActionEffectType.ApplyStatusEffectTarget, 999);
Check("observations copy native values, not mutable packet entries", Rows(2_200)[0].StatusId == Stormbite);
twoDots.TargetEffects[0].Entries[1] = savedEntry;
Check("snapshot is independent of callers modifying returned array", new Func<bool>(() => {
	var copy = ledger.Snapshot(2_200); copy[0].Entries[0] = default; return Rows(2_200)[0].StatusId == Stormbite; })());

Check("sequence and effect counter wrap preserve independent raw observations",
	Observe(Packet(ushort.MaxValue, uint.MaxValue, Target(KefkaP1,
		Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite))), at: 2_250) == 1
	&& Observe(Packet(1, 1, Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, CausticBite))), at: 2_251) == 1);
Check("territory metadata remains distinct even without observed reset", Observe(twoDots, at: 2_260, territory: 700) == 2
	&& Rows(2_260)[^1].TerritoryId == 700);
var concurrency = Packet(55, 999, Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite)));
var writes = 0;
Parallel.For(0, 32, _ => Interlocked.Add(ref writes, Observe(concurrency, at: 2_270)));
Check("concurrent duplicate callbacks share one bounded observation", writes == 1);

ledger = new StatusEffectObservationLedger(capacity: 3, retentionMs: 100);
Check("capacity never grows past bound", Observe(twoDots, at: 3_000) == 2 && Observe(twoDots, at: 3_001, source: Source + 1) == 2
	&& Rows(3_001).Length == 3 && Rows(3_001)[0].StatusId == CausticBite);
var retained = ledger.Snapshot(3_001);
Check("capacity truncation is explicitly marked incomplete, new packet complete",
	retained.Length == 2 && !retained[0].Complete && retained[0].PacketApplicationEntryCount == 2
	&& retained[0].Entries.Length == 1 && retained[1].Complete);
Check("out-of-order receipt within retention remains copied", Observe(Packet(14, 90,
	Target(KefkaP2, Entry(ActionEffectType.ApplyStatusEffectTarget, CausticBite))), at: 2_980) == 1
	&& Rows(3_001)[^1].ObservedAtMs == 2_980);
Check("TTL expires old out-of-order row, not just queue front", Rows(3_090).All(r => r.ObservedAtMs > 2_980));
Check("expired wire receipt cannot repopulate evidence", Observe(twoDots, at: 2_960) == 0);
Check("TTL evicts observations, not assertions about status expiration", Rows(3_200).Length == 0);

// Read concurrently with multiple complete packets, capacity intentionally sufficient.
ledger = new StatusEffectObservationLedger(capacity: 512, retentionMs: 120_000);
var partial = 0;
var done = 0;
var reader = Task.Run(() =>
{
	do
	{
		foreach (var batch in ledger.Snapshot(5_000))
			if (!batch.Complete || batch.Entries.Length != 2) Interlocked.Increment(ref partial);
	} while (Volatile.Read(ref done) == 0);
});
Parallel.For(0, 100, i => Observe(Packet((ushort)(i + 1), (uint)(i + 1), Target(KefkaP1,
	Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite),
	Entry(ActionEffectType.ApplyStatusEffectTarget, CausticBite))), at: 5_000));
Volatile.Write(ref done, 1);
reader.Wait();
Check("concurrent snapshots never observe half-published native packets", partial == 0
	&& ledger.Snapshot(5_000).Length == 100 && ledger.Snapshot(5_000).All(b => b.Complete));
ledger = new StatusEffectObservationLedger(capacity: 1, retentionMs: 120_000);
Check("even a packet larger than capacity cannot look complete", Observe(twoDots, at: 5_100) == 2
	&& ledger.Snapshot(5_100).Single().PacketApplicationEntryCount == 2
	&& !ledger.Snapshot(5_100).Single().Complete);

ledger = new StatusEffectObservationLedger();
Check("first packet copy stored", Observe(Packet(77, 77, Target(KefkaP1,
	Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite))), at: 5_200) == 1);
Check("partial duplicate filtering remains incomplete, not sole application", Observe(Packet(77, 77,
	Target(KefkaP1, Entry(ActionEffectType.ApplyStatusEffectTarget, Stormbite),
		Entry(ActionEffectType.ApplyStatusEffectTarget, CausticBite))), at: 5_201) == 1
	&& !ledger.Snapshot(5_201)[^1].Complete
	&& ledger.Snapshot(5_201)[^1].PacketApplicationEntryCount == 2);

if (args.Length == 1 && File.Exists(args[0]))
{
	var path = Path.GetFullPath(args[0]);
	AssemblyLoadContext.Default.Resolving += (_, name) =>
	{
		var dependency = Path.Combine(Path.GetDirectoryName(path)!, $"{name.Name}.dll");
		if (!File.Exists(dependency)) dependency = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
			"XIVLauncher", "addon", "Hooks", "dev", $"{name.Name}.dll");
		return File.Exists(dependency) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(dependency) : null;
	};
	var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
	MethodInfo Method(string type, string name) => assembly.GetType(type, true)!.GetMethod(name,
		BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
	var watcher = Method("RotationSolver.Engine.Watcher", "ActionFromSelf");
	var watcherCalls = Calls(watcher);
	var producerIndex = watcherCalls.FindIndex(m => m.Name == "Observe" && m.DeclaringType?.Name == "StatusEffectObservationProducer");
	var receiptIndex = watcherCalls.FindLastIndex(m => m.Name == "Record" && m.DeclaringType?.Name == "WeaveBudget");
	var originalStatusIndex = watcherCalls.FindLastIndex(m => m.Name == "set_ApplyStatus");
	Check("compiled Watcher retains original receipt and pending status before additive producer",
		receiptIndex >= 0 && originalStatusIndex >= 0 && producerIndex > receiptIndex && producerIndex > originalStatusIndex
		&& watcher.GetMethodBody()!.ExceptionHandlingClauses.Any(c => c.Flags == ExceptionHandlingClauseOptions.Finally));
	var producer = Calls(Method("RotationSolver.Engine.Helpers.StatusEffectObservationProducer", "Observe"));
	Check("compiled producer publishes one batch and does not project only first status",
		producer.Count(m => m.Name == "ObserveBatch" && m.DeclaringType?.Name == "StatusEffectObservationLedger") == 1
		&& producer.Any(m => m.Name == "get_Item" && m.DeclaringType?.Name == "TargetEffect")
		&& producer.All(m => m.Name != "GetSpecificTypeEffect" && m.Name != "CanUse"));
	Check("compiled reset path clears observation history", Calls(Method("RotationSolver.Engine.State.DataCenter", "ResetCombatRecords"))
		.Any(m => m.Name == "Reset" && m.DeclaringType?.Name == "StatusEffectObservationLedger"));
}
Console.WriteLine($"Status effect observation: {checks} checks passed (production ledger & producer, simulated native packet boundary).");
return 0;

static List<MethodBase> Calls(MethodInfo method)
{
	var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
		.Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => unchecked((ushort)o.Value));
	var il = method.GetMethodBody()!.GetILAsByteArray()!;
	var calls = new List<MethodBase>();
	for (var i = 0; i < il.Length;)
	{
		ushort code = il[i++];
		if (code == 0xfe) code = (ushort)(0xfe00 | il[i++]);
		var op = opcodes[code];
		if (op.OperandType == OperandType.InlineMethod) calls.Add(method.Module.ResolveMethod(BitConverter.ToInt32(il, i))!);
		i += op.OperandType switch
		{
			OperandType.InlineNone => 0,
			OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
			OperandType.InlineVar => 2, OperandType.InlineI8 or OperandType.InlineR => 8,
			OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i), _ => 4,
		};
	}
	return calls;
}
