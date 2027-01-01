using RotationSolver.Engine.Helpers;

namespace RotationSolver.RebornRotations.Ranged;

/// <summary>
/// Bridges the short receipt-to-visible-state handoff only. It neither commits a future burst nor
/// estimates its damage, and a request is never evidence of a completed action or a Wildfire stack.
/// </summary>
internal sealed class MchWildfireContinuation
{
	internal enum Stage : byte
	{
		None,
		AwaitingEffect,
		FullMetalFirst,
		HyperchargeNext,
		AwaitingHypercharge,
		Abandoned
	}

	// ACT M9S: .271s acceptance->effect, .895s acceptance->visible status.
	// Reserve optional abilities for at most one second while awaiting the effect. Once confirmed,
	// bridge at most 1.5 seconds from the request; normal live-status policy owns the rest.
	internal const double RequestGrace = 1.0;
	internal const double HandoffGrace = 1.5;
	private (ushort Sequence, double At) _abandoned;

	private static bool Known(ulong id) => id is not (0 or 0xE0000000);

	// Only this explicit game-frame observation may latch abandonment. Candidate probes and
	// diagnostic reads never write it. Temporary missing/ambiguous target and cooldown views
	// suspend the handoff but do not destroy it.
	internal void Observe(WeaveBudget? budget, double now, uint wildfireId, bool sessionActive, ulong concreteHostile, bool liveTargetPayload,
		Func<uint, double, bool> rejectedSince)
	{
		if (budget == null || !budget.TryGetLatestReceipt(wildfireId, out var sequence, out var wf)
			|| wf.RequestObservedAt is not double at || !double.IsFinite(at) || now < at || now - at > HandoffGrace)
			return;
		var changedActor = Known(concreteHostile) &&
			(Known(wf.RequestedTarget) && wf.RequestedTarget != concreteHostile ||
			wf.Confirmed && Known(wf.ObservedTarget) && wf.ObservedTarget != concreteHostile);
		if (!sessionActive || changedActor || !wf.Confirmed && (rejectedSince(wildfireId, at) || !liveTargetPayload && now - at > RequestGrace))
			_abandoned = (sequence, at);
	}

	internal Stage Read(WeaveBudget? budget, double now, uint wildfireId, uint hyperchargeId, uint detonatorId,
		bool active, ulong currentHostile, bool fullMetal, bool overheated, bool canPayHypercharge,
		bool hyperchargeReady, bool liveTargetPayload,
		Func<uint, double, bool> rejectedSince)
	{
		if (budget == null || !budget.TryGetLatestReceipt(wildfireId, out var sequence, out var wf))
			return Stage.None;

		// Require actual native accepted request evidence. A bare effect can support the legacy
		// status-based policy but isn't a request/receipt transaction with an identified owner.
		if (wf.RequestObservedAt is not double at || !double.IsFinite(at) || now < at || now - at > HandoffGrace)
			return Stage.None;

		var key = (sequence, at);
		if (_abandoned == key) return Stage.Abandoned;
		// Reject a target swap, disappearance, death or contradictory request/effect identities.
		// 0 and E0000000 are unspecified wire targets, not hostile actor identities.
		if (!active || !Known(currentHostile) || overheated)
			return Stage.Abandoned;
		if (Known(wf.RequestedTarget) && wf.RequestedTarget != currentHostile)
			return Stage.Abandoned;
		if (wf.Confirmed && Known(wf.ObservedTarget) && wf.ObservedTarget != currentHostile)
			return Stage.Abandoned;
		if (!Known(wf.RequestedTarget) && !(wf.Confirmed && Known(wf.ObservedTarget)))
			return Stage.None;
		if (budget.TryGetLatestReceipt(detonatorId, out var detonatorSequence, out var det)
			&& Later(detonatorSequence, sequence) && det.Confirmed)
			return Stage.Abandoned;

		// A new Hypercharge request owns its own observation gap. Never recommend a duplicate
		// from a still-stale Heat/Overheat view; if it was rejected, yield to ordinary live policy.
		if (budget.TryGetLatestReceipt(hyperchargeId, out var hcSequence, out var hc)
			&& Later(hcSequence, sequence)
			&& (hc.RequestObservedAt ?? hc.EffectObservedAt) is double hcAt && hcAt >= at)
		{
			if (!hc.Confirmed && rejectedSince(hyperchargeId, hcAt)) return Stage.Abandoned;
			return Stage.AwaitingHypercharge;
		}

		if (!canPayHypercharge || !hyperchargeReady) return Stage.Abandoned;

		if (!wf.Confirmed)
		{
			if (rejectedSince(wildfireId, at)) return Stage.Abandoned;
			// If the effect callback is missing but the actual victim carries our active
			// Wildfire, preserve the ordinary status-based continuation without claiming
			// that the request receipt confirmed or any weaponskill was credited.
			if (!liveTargetPayload)
				return now - at > RequestGrace ? Stage.Abandoned : Stage.AwaitingEffect;
		}
		if (wf.EffectObservedAt is double effect && effect - at > RequestGrace) return Stage.Abandoned;
		return wf.EffectObservedAt.HasValue || liveTargetPayload
			? fullMetal ? Stage.FullMetalFirst : Stage.HyperchargeNext
			: Stage.None;
	}

	private static bool Later(ushort candidate, ushort anchor)
		=> candidate != 0 && anchor != 0 && (ushort)(candidate - anchor) is > 0 and < 32768;
}
