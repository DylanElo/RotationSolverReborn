namespace RotationSolver.Engine.Helpers;

internal sealed class WeaveBudget
{
	// Native sequence identifies a receipt even if the effect reports a different action ID.
	// An epoch is a local accounting window, not a prediction of server action completion.
	internal readonly record struct Receipt(uint RequestedId, uint ObservedId, long Epoch, bool Confirmed, bool IsGcd,
		double? RequestObservedAt = null, double? EffectObservedAt = null, ulong RequestedTarget = 0, ulong ObservedTarget = 0,
		double? UnsequencedEffectAt = null, ulong UnsequencedTarget = 0, uint RawRequestedId = 0);
	private const int ReceiptLimit = 128;
	private int _used;
	private long _epoch;
	private long _gcdReceiptBoundary;
	private bool _currentGcdHasSequence;
	private ushort _gcdSequence;
	// Local reservation identity is not native wire/transport identity. It only ties
	// cancellation and synchronous raw-ID association to the local TryUse occurrence.
	private readonly record struct Pending(uint ActionId, ushort Sequence, double? UnsequencedEffectAt = null,
		ulong UnsequencedTarget = 0, long LocalReservation = 0);
	private long _nextLocalReservation;
	private long _activeLocalReservation;
	private long _lastUseReservation;
	private readonly List<Pending> _pending = [];
	private readonly Queue<uint> _recentEffects = new();
	private readonly Queue<ushort> _receiptOrder = new();
	private readonly Dictionary<ushort, Receipt> _receipts = new();
	private double _lastGcdAt = double.NegativeInfinity;
	private double _lastAbilityAt = double.NegativeInfinity;
	private double _noGcdSince = double.NaN;
	internal bool Exhausted => _used >= 2;
	internal int Used => _used;
	internal long Epoch => _epoch;
	// Unlike Epoch, this does not advance on native idle recovery.
	internal long GcdReceiptBoundary => _gcdReceiptBoundary;
	internal readonly record struct UseObservation(uint ActionId, long GcdBoundary, bool Accepted);
	internal UseObservation? LastUseObservation { get; private set; }
	internal bool IsAwaitingReceipt(uint actionId) => _pending.Exists(p => p.ActionId == actionId);
	// A confirmed same-ID follow-up after the real native GCD is stronger than a stale raw gauge.
	// Zero/unsequenced GCDs cannot establish this serial ordering.
	internal bool HasConfirmedAfterCurrentGcd(uint actionId)
		=> _currentGcdHasSequence && TryGetLatestReceipt(actionId, out var seq, out var r)
			&& r.Confirmed && !r.IsGcd && After(seq, _gcdSequence);
	internal bool TryGetReceipt(ushort sequence, out Receipt receipt) => _receipts.TryGetValue(sequence, out receipt);
	// Observed identity wins for confirmed actions. Use raw request identity for pending actions:
	// a native adjusted ID read after UseAction may already have transformed (Wildfire/Detonator).
	internal bool TryGetLatestReceipt(uint actionId, out ushort sequence, out Receipt receipt)
	{
		sequence = 0;
		receipt = default;
		var latest = double.NegativeInfinity;
		foreach (var entry in _receipts)
		{
			var r = entry.Value;
			var id = r.Confirmed ? r.ObservedId : r.RawRequestedId != 0 ? r.RawRequestedId : r.RequestedId;
			var at = r.RequestObservedAt ?? r.EffectObservedAt ?? double.NegativeInfinity;
			if (id != actionId || r.Epoch < 0 || at <= latest) continue;
			latest = at;
			sequence = entry.Key;
			receipt = r;
		}
		return sequence != 0;
	}
	internal bool IsRsrRequest { get; private set; }
	private uint _rsrRequestActionId;
	internal readonly record struct UnsequencedObservation(uint ActionId, ulong Target, ushort InferredSequence, string Disposition, double At);
	internal UnsequencedObservation? LastUnsequenced { get; private set; }

	internal bool ShouldBlock(bool isGcd, bool exempt, int reservedSlots = 0, bool reservedUtility = false)
		=> !isGcd && !exempt && (Exhausted || (!reservedUtility && _used + reservedSlots >= 2));

	internal bool TryUse(bool enforce, bool isGcd, bool exempt, uint actionId, Func<bool> use,
		int reservedSlots = 0, bool reservedUtility = false, double now = 0)
	{
		if (!enforce || isGcd || exempt) return use();
		if (ShouldBlock(isGcd, exempt, reservedSlots, reservedUtility)
			|| _pending.Exists(p => p.ActionId == actionId)) return false;

		// The native return alone is provisional; the sequence callback promotes it.
		var reservation = checked(++_nextLocalReservation);
		_pending.Add(new(actionId, 0, LocalReservation: reservation));
		_used++;
		// Native observers can be called synchronously, including nested dispatch
		// and GCD/reset callbacks. Restore the caller's scope rather than losing it.
		var priorRequest = IsRsrRequest;
		var priorActionId = _rsrRequestActionId;
		var priorReservation = _activeLocalReservation;
		IsRsrRequest = true;
		_rsrRequestActionId = actionId;
		_activeLocalReservation = reservation;
		var gcdBoundary = _gcdReceiptBoundary;
		try
		{
			var accepted = use();
			// A later-started invocation or a new GCD/reset must not be overwritten
			// by a delayed outer return. This is local evidence only.
			if (gcdBoundary == _gcdReceiptBoundary && reservation > _lastUseReservation)
			{
				_lastUseReservation = reservation;
				LastUseObservation = new(actionId, gcdBoundary, accepted);
			}
			if (accepted)
			{
				_lastAbilityAt = Math.Max(_lastAbilityAt, now);
				return true;
			}
		}
		catch
		{
			CancelProvisional(reservation);
			throw;
		}
		finally
		{
			IsRsrRequest = priorRequest;
			_rsrRequestActionId = priorActionId;
			_activeLocalReservation = priorReservation;
		}
		CancelProvisional(reservation);
		return false;
	}

	private void CancelProvisional(long reservation)
	{
		// A newer same-ID reservation can exist after a GCD or reset while the
		// original invocation is still unwinding. Never release it by alias.
		var index = _pending.FindIndex(p => p.LocalReservation == reservation && p.Sequence == 0);
		if (index >= 0)
		{
			var observed = _pending[index].UnsequencedEffectAt.HasValue;
			_pending.RemoveAt(index);
			if (!observed) _used--;
		}
	}

	// Serial-number comparison handles the native ushort wrap; zero means unavailable.
	private static bool After(ushort candidate, ushort anchor)
		=> candidate != 0 && anchor != 0 && (ushort)(candidate - anchor) is > 0 and < 32768;

	private bool BeforeCurrentGcd(ushort sequence)
		=> sequence != 0 && _gcdSequence != 0 && !After(sequence, _gcdSequence);

	private void StoreReceipt(ushort sequence, Receipt receipt)
	{
		if (sequence == 0) return;
		if (!_receipts.ContainsKey(sequence))
		{
			_receiptOrder.Enqueue(sequence);
			if (_receiptOrder.Count > ReceiptLimit) _receipts.Remove(_receiptOrder.Dequeue());
		}
		_receipts[sequence] = receipt;
	}

	internal bool RecordRequest(uint actionId, ushort sequence, double now = 0, ulong target = 0, uint rawRequestedId = 0)
	{
		if (sequence == 0) return false;
		if (_receipts.TryGetValue(sequence, out var prior))
		{
			if (!prior.RequestObservedAt.HasValue)
				StoreReceipt(sequence, prior with { RequestedId = actionId, RequestObservedAt = now, RequestedTarget = target, RawRequestedId = rawRequestedId });
			return false;
		}
		if (BeforeCurrentGcd(sequence))
		{
			StoreReceipt(sequence, new(actionId, 0, -1, false, false, RequestObservedAt: now, RequestedTarget: target, RawRequestedId: rawRequestedId));
			return true;
		}
		StoreReceipt(sequence, new(actionId, 0, _epoch, false, false, RequestObservedAt: now, RequestedTarget: target, RawRequestedId: rawRequestedId));
		_lastAbilityAt = Math.Max(_lastAbilityAt, now);
		// UseAction can transform the adjusted ID before the request observer runs. The raw
		// action may identify the exact currently executing RSR reservation, never an unrelated
		// old or external provisional debit. The wire sequence still supplies acceptance.
		var matchesActiveRaw = IsRsrRequest && (rawRequestedId != 0 ? rawRequestedId : actionId) == _rsrRequestActionId;
		var reserved = matchesActiveRaw
			? _pending.FindIndex(p => p.LocalReservation == _activeLocalReservation && p.Sequence == 0)
			: _pending.FindIndex(p => p.ActionId == actionId && p.Sequence == 0
				&& p.LocalReservation != _activeLocalReservation);
		if (reserved >= 0)
		{
			var provisional = _pending[reserved];
			if (provisional.UnsequencedEffectAt.HasValue)
			{
				StoreReceipt(sequence, _receipts[sequence] with { UnsequencedEffectAt = provisional.UnsequencedEffectAt, UnsequencedTarget = provisional.UnsequencedTarget });
				_pending.RemoveAt(reserved);
			}
			else _pending[reserved] = provisional with { Sequence = sequence };
		}
		else
		{
			_pending.Add(new(actionId, sequence));
			_used++;
		}
		return true;
	}

	// GCD acceptance is evidence, not permission to reopen the window. Only its effect opens it.
	internal bool ObserveGcdRequest(uint actionId, ushort sequence, double now, ulong target)
	{
		if (sequence == 0) return false;
		if (_receipts.TryGetValue(sequence, out var prior))
		{
			if (!prior.RequestObservedAt.HasValue)
				StoreReceipt(sequence, prior with { RequestedId = actionId, RequestObservedAt = now, RequestedTarget = target });
			return false;
		}
		StoreReceipt(sequence, new(actionId, 0, BeforeCurrentGcd(sequence) ? -1 : _epoch,
			false, true, RequestObservedAt: now, RequestedTarget: target));
		return true;
	}


	internal void Record(bool isGcd, uint actionId = 0, uint effectSequence = 0, ushort sourceSequence = 0, double now = 0, ulong target = 0)
	{
		// Wire identity takes precedence over the time at which callbacks reach us.
		if (sourceSequence == 0) LastUnsequenced = new(actionId, target, 0, isGcd ? "gcd-boundary" : "duplicate-or-unmatched", now);
		var known = _receipts.TryGetValue(sourceSequence, out var receipt);
		if (known && receipt.Confirmed) return;
		if (isGcd && BeforeCurrentGcd(sourceSequence)) return;

		if (effectSequence != 0)
		{
			if (sourceSequence == 0 && _recentEffects.Contains(effectSequence) &&
				!(isGcd && now - _lastGcdAt >= 1d)) return;
			_recentEffects.Enqueue(effectSequence);
			if (_recentEffects.Count > 64) _recentEffects.Dequeue();
		}

		if (isGcd)
		{
			_gcdReceiptBoundary++;
			_currentGcdHasSequence = sourceSequence != 0;
			var oldEpoch = _epoch++;
			// A delayed GCD callback must preserve any already observed later native weaves.
			var later = new HashSet<ushort>();
			foreach (var p in _receipts)
				if (p.Value.Epoch == oldEpoch && !p.Value.IsGcd && After(p.Key, sourceSequence)) later.Add(p.Key);
			foreach (var sequence in later)
				_receipts[sequence] = _receipts[sequence] with { Epoch = _epoch };
			_pending.RemoveAll(p => !later.Contains(p.Sequence));
			_used = later.Count;
			if (sourceSequence != 0) _gcdSequence = sourceSequence;
			_lastGcdAt = now;
			_noGcdSince = double.NaN;
			StoreReceipt(sourceSequence, known ? receipt with { ObservedId = actionId, Epoch = _epoch, Confirmed = true, IsGcd = true, EffectObservedAt = now, ObservedTarget = target }
				: new(0, actionId, _epoch, true, true, EffectObservedAt: now, ObservedTarget: target));
			return;
		}

		if ((known && receipt.Epoch != _epoch) || BeforeCurrentGcd(sourceSequence))
		{
			StoreReceipt(sourceSequence, known ? receipt with { ObservedId = actionId, Confirmed = true, IsGcd = false, EffectObservedAt = now, ObservedTarget = target }
				: new(0, actionId, -1, true, false, EffectObservedAt: now, ObservedTarget: target));
			return;
		}

		_lastAbilityAt = Math.Max(_lastAbilityAt, now);
		if (sourceSequence == 0)
		{
			SettleUnsequenced(actionId, now, target);
			return;
		}
		var request = sourceSequence != 0
			? _pending.FindIndex(p => p.Sequence == sourceSequence)
			: -1;
		if (request < 0 && !known)
			request = _pending.FindIndex(p => p.ActionId == actionId && p.Sequence == 0);
		if (request >= 0) _pending.RemoveAt(request);
		else if (!known || receipt.IsGcd) _used++;
		StoreReceipt(sourceSequence, known ? receipt with { ObservedId = actionId, Confirmed = true, IsGcd = false, EffectObservedAt = now, ObservedTarget = target }
			: new(0, actionId, _epoch, true, false, EffectObservedAt: now, ObservedTarget: target));
	}

	// Zero is not a wire identity. Account for at most one compatible current request,
	// while retaining the weaker provenance separately from sequenced effect confirmation.
	private static bool TargetsCompatible(ulong lhs, ulong rhs)
		=> lhs == 0 || rhs == 0 || lhs == 0xE0000000 || rhs == 0xE0000000 || lhs == rhs;

	private void SettleUnsequenced(uint actionId, double now, ulong target)
	{
		var compatible = -1;
		var matches = 0;
		for (var i = 0; i < _pending.Count; i++)
		{
			var pending = _pending[i];
			if (pending.UnsequencedEffectAt.HasValue) continue;
			if (pending.Sequence == 0)
			{
				if (pending.ActionId != actionId) continue;
			}
			else
			{
				if (!_receipts.TryGetValue(pending.Sequence, out var r) || !TargetsCompatible(r.RequestedTarget, target)) continue;
				// A transformed active reservation retains its pre-use ID in Pending. Its
				// sequenced request records both identities, so either can account for an
				// otherwise unique source-zero effect. Never promote inferred evidence.
				if (pending.ActionId != actionId
					&& !(r.RawRequestedId == pending.ActionId && r.RequestedId == actionId)) continue;
			}
			compatible = i;
			matches++;
		}
		if (matches == 0)
		{
			_used++; // no compatible current reservation: conservative effect-only debit
			LastUnsequenced = new(actionId, target, 0, "effect-only-debit", now);
			return;
		}
		if (matches != 1)
		{
			LastUnsequenced = new(actionId, target, 0, "ambiguous-current", now);
			return; // already accounted for, but cannot identify which
		}
		// An unresolved same-action receipt from an older epoch could also own this callback.
		foreach (var old in _receipts.Values)
			if (old.Epoch != _epoch && !old.IsGcd && !old.Confirmed && !old.UnsequencedEffectAt.HasValue
				&& (old.RequestedId == actionId || old.RawRequestedId == actionId) && TargetsCompatible(old.RequestedTarget, target))
			{
				LastUnsequenced = new(actionId, target, 0, "ambiguous-old-and-current", now);
				return;
			}
		var current = _pending[compatible];
		if (current.Sequence == 0)
		{
			// Effect-first: let the accepted-request observer enrich this provisional entry.
			_pending[compatible] = current with { UnsequencedEffectAt = now, UnsequencedTarget = target };
			LastUnsequenced = new(actionId, target, 0, "provisional-association", now);
			return;
		}
		StoreReceipt(current.Sequence, _receipts[current.Sequence] with { UnsequencedEffectAt = now, UnsequencedTarget = target });
		_pending.RemoveAt(compatible);
		LastUnsequenced = new(actionId, target, current.Sequence, "inferred-association", now);
	}


	internal bool RefreshIdleWindow(bool hasGcd, float gcdDuration, double now, bool nativeIdle = true)
	{
		if (!double.IsFinite(now)) return false;
		if (hasGcd || !nativeIdle)
		{
			_noGcdSince = double.NaN;
			return false;
		}
		if (double.IsNaN(_noGcdSince)) _noGcdSince = now;
		if (!float.IsFinite(gcdDuration) || gcdDuration <= 0
			|| now - _noGcdSince < gcdDuration || now - _lastGcdAt < gcdDuration || now - _lastAbilityAt < gcdDuration)
			return false;

		// Native idle evidence requires an empty action queue, no cast and no animation lock.
		// A provisional success with no matching sequence may be released after sustained idle.
		// Sequenced native requests still require an observed effect/cancellation or a new GCD.
		if (_pending.Exists(p => p.Sequence != 0)) return false;
		_pending.Clear();
		_epoch++;
		_used = 0;
		return true;
	}

	// The server refused this request: no effect will follow, so neither the slot nor the pending entry may outlive it.
	// Both the source sequence and the action must match, so a refusal that is not ours changes nothing.
	internal bool Reject(ushort sequence, uint actionId)
	{
		var index = sequence == 0 || actionId == 0 ? -1 : _pending.FindIndex(p => p.Sequence == sequence);
		if (index < 0) return false;
		var refused = _pending[index];
		if (refused.ActionId != actionId && !(_receipts.TryGetValue(sequence, out var receipt)
			&& (receipt.RequestedId == actionId || receipt.RawRequestedId == actionId)))
			return false;
		// Correct the local result only while it still describes this same invocation.
		if (refused.LocalReservation != 0 && refused.LocalReservation == _lastUseReservation)
			LastUseObservation = new(refused.ActionId, _gcdReceiptBoundary, false);
		_pending.RemoveAt(index);
		_used--;
		return true;
	}

	internal void Reset()
	{
		_used = 0;
		_epoch++;
		_gcdReceiptBoundary++;
		LastUseObservation = null;
		_currentGcdHasSequence = false;
		_gcdSequence = 0;
		_pending.Clear();
		_recentEffects.Clear();
		_receipts.Clear();
		_receiptOrder.Clear();
		LastUnsequenced = null;
		_lastGcdAt = _lastAbilityAt = double.NegativeInfinity;
		_noGcdSince = double.NaN;
	}
}
