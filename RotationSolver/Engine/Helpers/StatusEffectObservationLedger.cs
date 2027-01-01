namespace RotationSolver.Engine.Helpers;

/// <summary>Native effect direction, not an assertion that the resulting status is already visible.</summary>
internal enum ObservedStatusEffectKind : byte
{
	ApplyTarget = 14,
	ApplySource = 15,
}

/// <summary>
/// A copied native application-effect entry. TargetRawId is the packet's target row, not the
/// animation target or CurrentTarget. Source-kind recipient is deliberately not resolved.
/// ObservedAtMs is local receipt time, not server application time, snapshot time, or expiry.
/// Generation is a local reset fence, not a server encounter ID. Sequence/counter are raw receipt markers.
/// </summary>
internal readonly record struct StatusEffectObservation(
	long Generation, long ObservedAtMs, uint TerritoryId, bool InCombatAtObservation,
	ulong SourceId, ulong TargetRawId, uint ActionId, byte ActionType,
	ushort SourceSequence, uint EffectCounter, int TargetRow, int EffectSlot,
	ObservedStatusEffectKind Kind, ushort StatusId, byte Param0, byte Param1, byte Param2, byte Mult, byte Flags,
	long BatchId = 0, int PacketApplicationEntryCount = 0, int PacketOrdinal = 0)
{
	internal bool HasRawTargetIdentity => TargetRawId is not (0 or 0xE0000000);
	internal bool HasWireMarker => SourceSequence != 0 || EffectCounter != 0;
}

/// <summary>
/// A local native-effect packet batch. Retention/dedup can leave only some of its copied application
/// entries, so Complete refers to retained row coverage, not status visibility or native acceptance.
/// </summary>
internal readonly record struct StatusEffectObservationBatch(long Generation, long BatchId,
	int PacketApplicationEntryCount, StatusEffectObservation[] Entries)
{
	internal bool Complete => Entries.Length == PacketApplicationEntryCount;
}

/// <summary>
/// Bounded diagnostic history, not live status state and not request/selection authority.
/// Retention bounds memory and exact duplicate detection; it does not define status duration.
/// </summary>
internal sealed class StatusEffectObservationLedger
{
	internal const int DefaultCapacity = 512;
	internal const long DefaultRetentionMs = 120_000;
	private readonly object _gate = new();
	private readonly int _capacity;
	private readonly long _retentionMs;
	private readonly List<StatusEffectObservation> _observations = [];
	private readonly HashSet<WireIdentity> _recorded = [];
	private long _generation;
	private long _nextBatchId;
	private long _newestSeenAt;

	private readonly record struct WireIdentity(uint Territory, ulong Source, ulong Target, uint Action, byte ActionType,
		ushort Sequence, uint Counter, int TargetRow, int Slot, ObservedStatusEffectKind Kind, ushort Status,
		byte Param0, byte Param1, byte Param2, byte Mult, byte Flags)
	{
		internal static WireIdentity Of(StatusEffectObservation e) => new(e.TerritoryId, e.SourceId, e.TargetRawId, e.ActionId,
			e.ActionType, e.SourceSequence, e.EffectCounter, e.TargetRow, e.EffectSlot, e.Kind, e.StatusId,
			e.Param0, e.Param1, e.Param2, e.Mult, e.Flags);
	}

	internal StatusEffectObservationLedger(int capacity = DefaultCapacity, long retentionMs = DefaultRetentionMs)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(retentionMs);
		_capacity = capacity;
		_retentionMs = retentionMs;
	}

	internal long Generation { get { lock (_gate) return _generation; } }

	/// <summary>
	/// Atomically publish all observed application entries from one native effect packet. A reader
	/// can never see the middle of an insertion. Retention may later truncate a prior batch.
	/// </summary>
	internal int ObserveBatch(IReadOnlyList<StatusEffectObservation> packet)
	{
		if (packet.Count == 0) return 0;
		lock (_gate)
		{
			var first = packet[0];
			// Reject an interrupted/foreign/malformed batch before publishing any row.
			foreach (var e in packet)
			{
				if (e.Generation != _generation || e.ObservedAtMs < 0 || e.SourceId is 0 or 0xE0000000
					|| e.StatusId == 0 || e.Kind is not (ObservedStatusEffectKind.ApplyTarget or ObservedStatusEffectKind.ApplySource)
					|| e.ObservedAtMs != first.ObservedAtMs || e.SourceId != first.SourceId || e.TerritoryId != first.TerritoryId
					|| e.InCombatAtObservation != first.InCombatAtObservation
					|| e.ActionId != first.ActionId || e.ActionType != first.ActionType
					|| e.SourceSequence != first.SourceSequence || e.EffectCounter != first.EffectCounter)
					return 0;
			}
			Prune(first.ObservedAtMs);
			if (IsExpired(first.ObservedAtMs)) return 0;

			var count = 0;
			var batchId = ++_nextBatchId;
			for (var i = 0; i < packet.Count; i++)
			{
				var e = packet[i];
				var key = WireIdentity.Of(e);
				// No sequence AND no counter: no identity, so retain separate ambiguous observations.
				if (e.HasWireMarker && !_recorded.Add(key)) continue;
				if (_observations.Count >= _capacity) RemoveAt(0);
				_observations.Add(e with { BatchId = batchId, PacketApplicationEntryCount = packet.Count, PacketOrdinal = i });
				count++;
			}
			return count;
		}
	}

	/// <summary>
	/// Copy diagnostic batches; Complete explicitly identifies full retained packet coverage.
	/// Entries do not imply an active status. Never infer a missing packet row from a partial batch.
	/// </summary>
	internal StatusEffectObservationBatch[] Snapshot(long nowMs)
	{
		lock (_gate)
		{
			Prune(nowMs);
			List<StatusEffectObservationBatch> batches = [];
			for (var start = 0; start < _observations.Count;)
			{
				var first = _observations[start];
				var end = start + 1;
				while (end < _observations.Count && _observations[end].BatchId == first.BatchId) end++;
				batches.Add(new(first.Generation, first.BatchId, first.PacketApplicationEntryCount,
					_observations.GetRange(start, end - start).ToArray()));
				start = end;
			}
			return batches.ToArray();
		}
	}

	internal void Reset()
	{
		lock (_gate)
		{
			_generation++;
			_newestSeenAt = 0;
			_observations.Clear();
			_recorded.Clear();
		}
	}

	private bool IsExpired(long observedAtMs) => _newestSeenAt - observedAtMs > _retentionMs;

	private void Prune(long nowMs)
	{
		_newestSeenAt = Math.Max(nowMs, _newestSeenAt);
		// Receipt callbacks can be recorded out of order; don't assume the front is the only old row.
		for (var i = _observations.Count - 1; i >= 0; i--)
			if (IsExpired(_observations[i].ObservedAtMs)) RemoveAt(i);
	}

	private void RemoveAt(int index)
	{
		var e = _observations[index];
		if (e.HasWireMarker) _recorded.Remove(WireIdentity.Of(e));
		_observations.RemoveAt(index);
	}
}
