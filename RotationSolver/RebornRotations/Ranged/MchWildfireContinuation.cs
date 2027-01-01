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
		Stage Abandon()
		{
			_abandoned = key;
			return Stage.Abandoned;
		}

		// Reject a target swap, disappearance, death or contradictory request/effect identities.
		// 0 and E0000000 are unspecified wire targets, not hostile actor identities.
		static bool Known(ulong id) => id is not (0 or 0xE0000000);
		if (!active || !Known(currentHostile) || overheated)
			return Abandon();
		if (Known(wf.RequestedTarget) && wf.RequestedTarget != currentHostile)
			return Abandon();
		if (wf.Confirmed && Known(wf.ObservedTarget) && wf.ObservedTarget != currentHostile)
			return Abandon();
		if (!Known(wf.RequestedTarget) && !(wf.Confirmed && Known(wf.ObservedTarget)))
			return Stage.None;
		if (budget.TryGetLatestReceipt(detonatorId, out var detonatorSequence, out var det)
			&& Later(detonatorSequence, sequence) && det.Confirmed)
			return Abandon();

		// A new Hypercharge request owns its own observation gap. Never recommend a duplicate
		// from a still-stale Heat/Overheat view; if it was rejected, yield to ordinary live policy.
		if (budget.TryGetLatestReceipt(hyperchargeId, out var hcSequence, out var hc)
			&& Later(hcSequence, sequence)
			&& (hc.RequestObservedAt ?? hc.EffectObservedAt) is double hcAt && hcAt >= at)
		{
			if (!hc.Confirmed && rejectedSince(hyperchargeId, hcAt)) return Abandon();
			return Stage.AwaitingHypercharge;
		}

		if (!canPayHypercharge || !hyperchargeReady) return Abandon();

		if (!wf.Confirmed)
		{
			if (rejectedSince(wildfireId, at)) return Abandon();
			// If the effect callback is missing but the actual victim carries our active
			// Wildfire, preserve the ordinary status-based continuation without claiming
			// that the request receipt confirmed or any weaponskill was credited.
			if (!liveTargetPayload)
				return now - at > RequestGrace ? Abandon() : Stage.AwaitingEffect;
		}
		return wf.EffectObservedAt.HasValue || liveTargetPayload
			? fullMetal ? Stage.FullMetalFirst : Stage.HyperchargeNext
			: Stage.None;
	}

	private static bool Later(ushort candidate, ushort anchor)
		=> candidate != 0 && anchor != 0 && (ushort)(candidate - anchor) is > 0 and < 32768;
}
