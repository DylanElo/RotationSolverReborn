namespace RotationSolver.Engine.Helpers;

/// <summary>Separate explicit commands from revocable planner leases. Caller serializes access.</summary>
internal sealed class OwnedCommandQueue<TAction, TTarget>
{
	internal sealed record Entry(uint ActionId, TAction Action, TTarget Target, double Deadline, uint? PlanActionId);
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

	internal void RetainPlans(long generation, IReadOnlyDictionary<uint, double> deadlines)
	{
		if (generation != Generation) return;
		for (var i = _entries.Count - 1; i >= 0; --i)
		{
			var entry = _entries[i];
			if (entry.PlanActionId is not uint id) continue;
			if (!deadlines.TryGetValue(id, out var deadline) || !double.IsFinite(deadline))
				_entries.RemoveAt(i);
			else if (deadline < entry.Deadline)
				_entries[i] = entry with { Deadline = deadline };
		}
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
