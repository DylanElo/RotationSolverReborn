namespace RotationSolver.Engine.Helpers;

/// <summary>
/// Observes one actual selected-action dispatch, not candidate selection or ambient action execution.
/// Unowned/nested/missing native hook evidence remains unowned. No rotation reads this observation yet.
/// </summary>
internal static class NativeDispatchOwnership
{
	[ThreadStatic] private static Scope? _current;
	private static long _nextToken;
	internal static bool HasScope => _current != null;

	internal static Scope? Begin(object logicalAction, uint logicalId, ulong player, uint territory, long session, double now)
	{
		if (_current is { } existing)
		{
			existing.Invalidate("nested-selected-dispatch"); // two selected execution scopes on one native stack are ambiguous
			return null;
		}
		if (logicalId == 0 || !KnownActor(player) || territory == 0 || session <= 0 || !double.IsFinite(now)) return null;
		var token = Interlocked.Increment(ref _nextToken);
		if (token <= 0) return null;
		_current = new Scope(token, logicalAction, logicalId, player, territory, session, now);
		return _current;
	}

	internal static bool Prepare(object logicalAction, nuint manager, uint rawAction, ulong target, ushort before, double now)
		=> _current?.Prepare(logicalAction, manager, rawAction, target, before, now) == true;

	internal static HookObservation EnterHook(nuint manager, uint type, uint rawAction, ulong target, bool location)
	{
		var scope = _current;
		scope?.EnterHook(manager, type, rawAction, target, location);
		return new HookObservation(scope);
	}

	internal static void ObserveAccepted(nuint manager, uint type, uint rawAction, ulong target, ushort before, ushort sequence, double now)
		=> _current?.ObserveAccepted(manager, type, rawAction, target, before, sequence, now);

	internal static void ObserveReturn(bool used, ushort sequence, double now)
		=> _current?.ObserveReturn(used, sequence, now);

	private static bool KnownActor(ulong id) => id is not (0 or 0xE0000000);

	internal readonly struct HookObservation(Scope? scope) : IDisposable
	{
		public void Dispose() => scope?.ExitHook();
	}

	internal sealed class Scope(long token, object logicalAction, uint logicalId, ulong player, uint territory, long session, double startedAt) : IDisposable
	{
		private bool _invalid, _prepared, _claimed, _returned;
		internal string Disposition { get; private set; } = "unobserved";
		private int _hookDepth;
		private nuint _manager;
		private uint _rawAction;
		private ulong _wireTarget;
		private ushort _before, _acceptedSequence;
		private double _preparedAt, _acceptedAt, _returnedAt;

		internal void Invalidate(string reason = "scope-invalidated")
		{
			if (!_invalid) Disposition = reason;
			_invalid = true;
		}

		internal bool Prepare(object action, nuint manager, uint rawAction, ulong target, ushort before, double now)
		{
			if (_invalid || _prepared || !ReferenceEquals(logicalAction, action) || manager == 0
				|| rawAction == 0 || !KnownActor(target) || !double.IsFinite(now) || now < startedAt)
			{
				Invalidate("invalid-or-repeated-native-preparation");
				return false;
			}
			_prepared = true;
			_manager = manager;
			_rawAction = rawAction;
			_wireTarget = target;
			_before = before;
			_preparedAt = now;
			return true;
		}

		private bool Matches(nuint manager, uint type, uint rawAction, ulong target)
			=> manager == _manager && type == 1 && rawAction == _rawAction && target == _wireTarget;

		internal void EnterHook(nuint manager, uint type, uint rawAction, ulong target, bool location)
		{
			// Reject nesting, even apparently matching callbacks, until the native nesting
			// contract is independently validated. This is a precision-first observation.
			if (_hookDepth != 0) Invalidate("nested-native-hook");
			else if (!_prepared || _claimed || location || !Matches(manager, type, rawAction, target))
				Invalidate("unarmed-or-mismatched-native-hook");
			_claimed = true;
			_hookDepth++;
		}

		internal void ExitHook()
		{
			if (_hookDepth <= 0) Invalidate("unbalanced-native-hook");
			else _hookDepth--;
		}

		internal void ObserveAccepted(nuint manager, uint type, uint rawAction, ulong target, ushort before, ushort sequence, double now)
		{
			if (_invalid) return;
			if (_hookDepth != 1 || !_claimed || _acceptedSequence != 0 || !Matches(manager, type, rawAction, target)
				|| before != _before || sequence == 0 || sequence == before || !double.IsFinite(now) || now < _preparedAt)
			{
				Invalidate("missing-or-conflicting-native-acceptance");
				return;
			}
			_acceptedSequence = sequence;
			_acceptedAt = now;
		}

		internal void ObserveReturn(bool used, ushort sequence, double now)
		{
			if (_invalid) return;
			if (_returned || !used || !_claimed || _hookDepth != 0 || _acceptedSequence == 0
				|| sequence != _acceptedSequence || !double.IsFinite(now) || now < _acceptedAt)
			{
				Invalidate("native-return-lacks-exact-acceptance");
				return;
			}
			_returned = true;
			_returnedAt = now;
		}

		internal WeaveBudget.DispatchProof? Finish(bool used, nuint currentManager, ushort finalSequence, ulong currentPlayer, uint currentTerritory, long currentSession, double now)
		{
			if (!ReferenceEquals(_current, this) || _invalid || !_returned || !used || _hookDepth != 0
				|| currentManager != _manager || finalSequence != _acceptedSequence
				|| currentPlayer != player || currentTerritory != territory || currentSession != session
				|| !double.IsFinite(now) || now < _returnedAt)
			{
				Invalidate("dispatch-end-context-or-sequence-unknown");
				return null;
			}
			// A proof describes this exact selected call; no plan marker, future hostile
			// transaction, server status or damage credit is inferred from it.
			Invalidate("owned-dispatch"); // one publication only
			return new(token, session, player, territory, logicalId, _rawAction, _wireTarget, _acceptedSequence, startedAt, _acceptedAt, now);
		}

		public void Dispose()
		{
			if (ReferenceEquals(_current, this)) _current = null;
			Invalidate();
		}
	}
}
