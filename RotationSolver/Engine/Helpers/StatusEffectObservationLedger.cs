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
	ObservedStatusEffectKind Kind, ushort StatusId, byte Param0, byte Param1, byte Param2, byte Mult, byte Flags)
{
	internal bool HasRawTargetIdentity => TargetRawId is not (0 or 0xE0000000);
	internal bool HasWireMarker => SourceSequence != 0 || EffectCounter != 0;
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

	internal bool Observe(StatusEffectObservation observation)
	{
		lock (_gate)
		{
			if (observation.Generation != _generation || observation.ObservedAtMs < 0 || observation.SourceId is 0 or 0xE0000000
				|| observation.StatusId == 0 || observation.Kind is not (ObservedStatusEffectKind.ApplyTarget or ObservedStatusEffectKind.ApplySource))
				return false;

			Prune(observation.ObservedAtMs);
			if (IsExpired(observation.ObservedAtMs)) return false;

			var key = WireIdentity.Of(observation);
			// No sequence AND no counter: no identity, so retain separate ambiguous observations.
			if (observation.HasWireMarker && !_recorded.Add(key)) return false;
			if (_observations.Count >= _capacity) RemoveAt(0);
			_observations.Add(observation);
			return true;
		}
	}

	/// <summary>Copy diagnostic history. An entry's presence does not imply an active status.</summary>
	internal StatusEffectObservation[] Snapshot(long nowMs)
	{
		lock (_gate)
		{
			Prune(nowMs);
			return _observations.ToArray();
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
