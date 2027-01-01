namespace RotationSolver.RebornRotations.Ranged;

/// <summary>
/// Pure, one-opening recovery lease for a paired off-window Barrel/Wildfire burst.
/// Not wired to the live engine: the dispatch boundary must provide a stable opening/actor
/// generation and a causally associated native attempt token, not latest-by-action-ID evidence.
/// </summary>
internal sealed class MchPlanRecoveryLease
{
	internal enum Step { Barrel, Wildfire }
	internal enum Stage { None, AwaitFirstAcceptance, AwaitFirstEffect, ReadyRemaining, AwaitSecondAcceptance, AwaitSecondEffect, Complete, Abandoned }

	internal readonly record struct Context(long PullGeneration, long RotationGeneration, long ActorGeneration,
		long PlanRevision, string OpeningId, ulong PlayerActor, ulong HostileActor)
	{
		internal bool Known => PullGeneration > 0 && RotationGeneration > 0 && ActorGeneration > 0
			&& PlanRevision >= 0 && !string.IsNullOrWhiteSpace(OpeningId)
			&& KnownActor(PlayerActor) && KnownActor(HostileActor) && PlayerActor != HostileActor;
	}

	// Ready means the actual owner checked original action identity, native availability and applicable
	// admission gates. This lease never waives range, utility, animation-lock or weave limits.
	internal readonly record struct Observation(Context Context, bool Active, double Now, double EarliestOpeningAt,
		bool WildfireReady, bool BarrelReady, double WildfireRecovery, double BarrelRecovery,
		double EarliestRemainingRequestAt, Acceptance? FirstReceipt = null, bool LiveBuffAdmission = false);

	// A dispatch token is issued only by the actual native-dispatch boundary, never by a preview.
	internal readonly record struct Submission(ulong Token, Context Context, uint RawAction, ulong WireTarget,
		double At, double EvidenceExpiresAt);
	internal readonly record struct Acceptance(ulong Token, Context Context, ushort Sequence, uint RawAction, ulong WireTarget, double At);
	internal readonly record struct Effect(ulong Token, Context Context, ushort Sequence, uint ObservedAction, ulong ObservedTarget, double At);

	private Context _context;
	private uint _barrelId, _wildfireId;
	private Step _first;
	private double _openingAt;
	private double _firstRecovery, _remainingRecovery, _firstEffectAt, _observedAt, _earliestRemainingAt;
	private Submission _submission;
	private Acceptance _firstAcceptance, _secondAcceptance;
	private Effect? _effectBeforeAcceptance;
	internal Stage State { get; private set; }
	internal double RecoveryDeadline => _openingAt;
	private Step Remaining => _first == Step.Barrel ? Step.Wildfire : Step.Barrel;
	private uint RawId(Step step) => step == Step.Barrel ? _barrelId : _wildfireId;
	private ulong WireTarget(Step step) => step == Step.Barrel ? _context.PlayerActor : _context.HostileActor;
	private static bool KnownActor(ulong id) => id is not (0 or 0xE0000000);
	private static bool KnownDuration(double seconds) => double.IsFinite(seconds) && seconds > 0 && seconds < float.MaxValue;
	private static bool ValidOpening(in Observation s) => s.Context.Known && s.Active && double.IsFinite(s.Now)
		&& double.IsFinite(s.EarliestOpeningAt) && s.EarliestOpeningAt < float.MaxValue && s.EarliestOpeningAt > s.Now;

	// Pure arithmetic proposal, not authorization. Simultaneous dispatch is not a feasible pair.
	internal static bool CanPropose(in Observation s, Step first)
	{
		if (first is not (Step.Barrel or Step.Wildfire) || !ValidOpening(s) || !s.LiveBuffAdmission || !s.WildfireReady || !s.BarrelReady || !KnownDuration(s.WildfireRecovery) || !KnownDuration(s.BarrelRecovery)
			|| !double.IsFinite(s.EarliestRemainingRequestAt) || s.EarliestRemainingRequestAt <= s.Now)
			return false;
		var firstRecovery = first == Step.Barrel ? s.BarrelRecovery : s.WildfireRecovery;
		var remainingRecovery = first == Step.Barrel ? s.WildfireRecovery : s.BarrelRecovery;
		return s.Now + firstRecovery <= s.EarliestOpeningAt
			&& s.EarliestRemainingRequestAt + remainingRecovery <= s.EarliestOpeningAt;
	}

	private static bool SubmissionMatches(in Submission attempt, in Observation s, uint action, ulong target)
		=> attempt.Token != 0 && attempt.Context == s.Context && attempt.RawAction == action
			&& KnownActor(attempt.WireTarget) && attempt.WireTarget == target && attempt.At == s.Now
			&& double.IsFinite(attempt.EvidenceExpiresAt) && attempt.EvidenceExpiresAt > attempt.At;

	// Called only when the owner elects to submit the first actual native action. This creates
	// an awaiting intent, not an accepted lease and not permission to press its other action.
	internal bool BeginFirst(in Observation s, Step first, uint barrelId, uint wildfireId, in Submission attempt)
	{
		if (State != Stage.None || barrelId == 0 || wildfireId == 0 || barrelId == wildfireId || !CanPropose(s, first))
			return false;
		var raw = first == Step.Barrel ? barrelId : wildfireId;
		var target = first == Step.Barrel ? s.Context.PlayerActor : s.Context.HostileActor;
		var remainingRecovery = first == Step.Barrel ? s.WildfireRecovery : s.BarrelRecovery;
		if (!SubmissionMatches(attempt, s, raw, target) || attempt.EvidenceExpiresAt > s.EarliestOpeningAt - remainingRecovery)
			return false;
		_context = s.Context;
		_barrelId = barrelId;
		_wildfireId = wildfireId;
		_first = first;
		_openingAt = s.EarliestOpeningAt;
		_firstRecovery = first == Step.Barrel ? s.BarrelRecovery : s.WildfireRecovery;
		_remainingRecovery = remainingRecovery;
		_earliestRemainingAt = s.EarliestRemainingRequestAt;
		_submission = attempt;
		_observedAt = attempt.At;
		State = Stage.AwaitFirstAcceptance;
		return true;
	}

	internal void ObserveAcceptance(in Acceptance receipt)
	{
		if (State is not (Stage.AwaitFirstAcceptance or Stage.AwaitSecondAcceptance)) return;
		if (receipt.Token == 0 || receipt.Token != _submission.Token) return; // unrelated evidence, no ownership
		var first = State == Stage.AwaitFirstAcceptance;
		var recovery = first ? _firstRecovery : _remainingRecovery;
		if (receipt.Context != _context || receipt.Sequence == 0 || receipt.RawAction != _submission.RawAction
			|| receipt.WireTarget != _submission.WireTarget || !double.IsFinite(receipt.At)
			|| receipt.At < _submission.At || receipt.At > _submission.EvidenceExpiresAt
			|| receipt.At + recovery > _openingAt || !first && receipt.Sequence == _firstAcceptance.Sequence)
		{
			Abandon();
			return;
		}
		if (first) _firstAcceptance = receipt;
		else _secondAcceptance = receipt;
		_observedAt = Math.Max(_observedAt, receipt.At);
		State = first ? Stage.AwaitFirstEffect : Stage.AwaitSecondEffect;
		if (_effectBeforeAcceptance is Effect early)
		{
			_effectBeforeAcceptance = null;
			ObserveEffect(early);
		}
	}

	internal void ObserveEffect(in Effect effect)
	{
		if (State is not (Stage.AwaitFirstAcceptance or Stage.AwaitFirstEffect or Stage.AwaitSecondAcceptance or Stage.AwaitSecondEffect))
			return;
		if (effect.Token == 0 || effect.Token != _submission.Token) return;
		if (effect.Context != _context || effect.Sequence == 0 || effect.ObservedAction != _submission.RawAction
			|| effect.ObservedTarget != _submission.WireTarget || !double.IsFinite(effect.At)
			|| effect.At < _submission.At || effect.At > _submission.EvidenceExpiresAt)
		{
			Abandon();
			return;
		}
		_observedAt = Math.Max(_observedAt, effect.At);
		// The hook can observe an effect inside the native call before its returning observer
		// records acceptance. Keep evidence without granting permission; require a matching
		// independently accepted sequence when the native request observer eventually returns.
		if (State is Stage.AwaitFirstAcceptance or Stage.AwaitSecondAcceptance)
		{
			if (_effectBeforeAcceptance is Effect prior && prior.Sequence != effect.Sequence)
			{
				Abandon();
				return;
			}
			_effectBeforeAcceptance ??= effect;
			return;
		}
		var first = State == Stage.AwaitFirstEffect;
		var acceptance = first ? _firstAcceptance : _secondAcceptance;
		if (effect.Sequence != acceptance.Sequence)
		{
			Abandon();
			return;
		}
		if (first) _firstEffectAt = Math.Max(effect.At, acceptance.At);
		State = first ? Stage.ReadyRemaining : Stage.Complete;
	}

	private double EffectiveOpening(in Observation s) => Math.Min(_openingAt, s.EarliestOpeningAt);
	private bool ValidContext(in Observation s) => ValidOpening(s) && s.Context == _context && s.Now >= _observedAt;
	private bool RemainingReady(in Observation s) => Remaining == Step.Barrel ? s.BarrelReady : s.WildfireReady;
	private double RemainingRecovery(in Observation s) => Remaining == Step.Barrel ? s.BarrelRecovery : s.WildfireRecovery;

	// Repeated previews do not tighten or abandon the original lease. Actual frame observations
	// are the only path that updates the deadline or records context/receipt loss.
	internal bool CanDispatchRemaining(in Observation s)
	{
		if (State != Stage.ReadyRemaining || !ValidContext(s) || s.FirstReceipt != _firstAcceptance || !RemainingReady(s)
			|| !KnownDuration(RemainingRecovery(s)))
			return false;
		var deadline = EffectiveOpening(s);
		return s.Now >= _firstEffectAt && double.IsFinite(s.EarliestRemainingRequestAt)
			&& s.EarliestRemainingRequestAt > _firstAcceptance.At && s.Now >= Math.Max(_earliestRemainingAt, s.EarliestRemainingRequestAt)
			&& _firstAcceptance.At + _firstRecovery <= deadline
			&& s.Now + Math.Max(_remainingRecovery, RemainingRecovery(s)) <= deadline;
	}

	internal void ObserveFrame(in Observation s)
	{
		if (State is Stage.None or Stage.Complete or Stage.Abandoned) return;
		if (!ValidContext(s))
		{
			Abandon();
			return;
		}
		_observedAt = s.Now;
		_openingAt = EffectiveOpening(s); // never extend on a forecast sliding later
		var firstAccepted = State != Stage.AwaitFirstAcceptance;
		if (firstAccepted && (s.FirstReceipt != _firstAcceptance || _firstAcceptance.At + _firstRecovery > _openingAt))
		{
			Abandon();
			return;
		}
		if (State != Stage.ReadyRemaining && s.Now > _submission.EvidenceExpiresAt)
		{
			Abandon();
			return;
		}
		if (State is Stage.AwaitFirstAcceptance or Stage.AwaitFirstEffect or Stage.ReadyRemaining)
		{
			if (!KnownDuration(RemainingRecovery(s)))
			{
				Abandon();
				return;
			}
			_remainingRecovery = Math.Max(_remainingRecovery, RemainingRecovery(s));
			if (!double.IsFinite(s.EarliestRemainingRequestAt) || s.EarliestRemainingRequestAt < 0)
			{
				Abandon();
				return;
			}
			_earliestRemainingAt = Math.Max(_earliestRemainingAt, s.EarliestRemainingRequestAt);
			if (Math.Max(s.Now, _earliestRemainingAt) + _remainingRecovery > _openingAt) Abandon();
		}
	}

	internal bool BeginRemaining(in Observation s, in Submission attempt)
	{
		if (!CanDispatchRemaining(s) || attempt.Token == _firstAcceptance.Token
			|| !SubmissionMatches(attempt, s, RawId(Remaining), WireTarget(Remaining))
			|| attempt.EvidenceExpiresAt > EffectiveOpening(s))
			return false;
		_openingAt = EffectiveOpening(s);
		_remainingRecovery = Math.Max(_remainingRecovery, RemainingRecovery(s));
		_submission = attempt;
		_effectBeforeAcceptance = null;
		_observedAt = attempt.At;
		State = Stage.AwaitSecondAcceptance;
		return true;
	}

	// Rejection/cancellation must belong to this actual pending token. An unknown native outcome
	// can also be explicitly abandoned by the owner, but never relabelled successful or retried.
	internal void Reject(ulong token)
	{
		if (token != 0 && token == _submission.Token) Abandon();
	}

	internal void Abandon()
	{
		if (State is not (Stage.None or Stage.Complete or Stage.Abandoned)) State = Stage.Abandoned;
	}
}
