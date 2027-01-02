namespace RotationSolver.Engine.Helpers;

/// <summary>Separate explicit commands from revocable planner leases. Caller serializes access.</summary>
internal sealed class OwnedCommandQueue<TAction, TTarget>
{
	internal sealed record Entry(uint ActionId, TAction Action, TTarget Target, double Deadline, uint? PlanActionId, bool SelectionObserved = false);
	private readonly List<Entry> _entries = [];
	internal long Generation { get; private set; }

	internal void AddManual(uint actionId, TAction action, TTarget target, double deadline)
	{
		_entries.RemoveAll(e => e.PlanActionId == null && e.ActionId == actionId);
		if (double.IsFinite(deadline)) _entries.Add(new(actionId, action, target, deadline, null));
	}

	internal bool AddPlan(long generation, uint planActionId, uint actionId, TAction action, TTarget target, double deadline)
	{
		if (generation != Generation || !double.IsFinite(deadline)) return false;
		_entries.RemoveAll(e => e.PlanActionId == planActionId);
		_entries.Add(new(actionId, action, target, deadline, planActionId));
		return true;
	}

	internal void InvalidatePlans()
	{
		Generation++;
		_entries.RemoveAll(e => e.PlanActionId != null);
	}

	// A final selector recommendation might already be submitted before the next plan refresh.
	// Keep that uncertainty: losing a lease is not evidence the action was never pressed.
	internal void MarkPotentialSelection(uint actionId, double now)
	{
		for (var i = 0; i < _entries.Count; ++i)
		{
			var entry = _entries[i];
			if (entry.PlanActionId != null && entry.ActionId == actionId
				&& entry.Deadline >= now && !entry.SelectionObserved)
				_entries[i] = entry with { SelectionObserved = true };
		}
	}

	// Only a never-selected, transiently blocked lease can be re-admitted within its active window.
	// Disappearance, ownership/target changes, expiry and uncertain dispatch are not retry signals.
	internal IReadOnlyList<uint> RetainPlans(long generation, IReadOnlyDictionary<uint, double> deadlines,
		IReadOnlySet<uint>? transientlyBlocked = null, double now = double.NaN)
	{
		if (generation != Generation) return [];
		List<uint>? readmit = null;
		for (var i = _entries.Count - 1; i >= 0; --i)
		{
			var entry = _entries[i];
			if (entry.PlanActionId is not uint id) continue;
			if (!deadlines.TryGetValue(id, out var deadline) || !double.IsFinite(deadline))
			{
				if (!entry.SelectionObserved && entry.Deadline >= now && transientlyBlocked?.Contains(id) == true)
					(readmit ??= []).Add(id);
				_entries.RemoveAt(i);
			}
			else if (deadline < entry.Deadline)
				_entries[i] = entry with { Deadline = deadline };
		}
		return readmit ?? [];
	}

	// On an unreadable plan snapshot no lease stays executable. Return the exact
	// original deadlines of unexpired, never-selected leases for bounded reconsideration.
	internal IReadOnlyDictionary<uint, double> SuspendPlans(long generation, double now)
	{
		var retry = new Dictionary<uint, double>();
		if (generation != Generation || !double.IsFinite(now)) return retry;
		for (var i = _entries.Count - 1; i >= 0; --i)
		{
			var entry = _entries[i];
			if (entry.PlanActionId is not uint id) continue;
			if (!entry.SelectionObserved && entry.Deadline > now)
				retry[id] = entry.Deadline;
			_entries.RemoveAt(i);
		}
		return retry;
	}

	internal Entry? Peek(double now)
	{
		_entries.RemoveAll(e => e.Deadline < now);
		Entry? best = null;
		foreach (var entry in _entries)
		{
			if (entry.PlanActionId != null && _entries.Exists(e => e.PlanActionId == null && e.ActionId == entry.ActionId)) continue;
			if (best == null || entry.Deadline < best.Deadline) best = entry;
		}
		return best;
	}

	internal TTarget? GetTarget(uint actionId, double now)
	{
		Entry? best = null;
		foreach (var entry in _entries)
		{
			if (entry.ActionId != actionId || entry.Deadline < now) continue;
			if (best == null || (entry.PlanActionId == null && best.PlanActionId != null) ||
				((entry.PlanActionId == null) == (best.PlanActionId == null) && entry.Deadline < best.Deadline)) best = entry;
		}
		return best == null ? default : best.Target;
	}

	internal void Remove(Entry entry) => _entries.Remove(entry);
}
