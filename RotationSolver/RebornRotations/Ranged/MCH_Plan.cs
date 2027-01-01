using RotationSolver.Integrations.IPC;

namespace RotationSolver.RebornRotations.Ranged;

/// <summary>
/// MCH Sync with the burst timing taken from an authored plan instead of inferred from raid buffs.
/// Windows are entries on the "Burst" track of BossMod Reborn's "Utility: MCH" planner module, anchored
/// to boss states like any mitigation entry. BossMod reports them with no action, so nothing auto-casts
/// them; this rotation reads them and decides Wildfire, Barrel and potions from them. Execution, weave
/// ordering and the target/downtime/phase-objective guards are inherited unchanged. Without a plan for
/// the fight it behaves exactly like MCH Sync.
/// </summary>
[Rotation("MCH Plan", CombatType.PvE, GameVersion = "7.55",
	Description = "MCH Sync with burst windows read from your BossMod Reborn plan (Utility: MCH > Burst track). Without a plan it plays exactly like MCH Sync.")]
public sealed class MCH_Plan : MCH_SyncPlus
{
	/// <summary>Must see past one Wildfire recast to know whether a use now is back for the next window.</summary>
	private const float PlanLookAhead = 150f;
	private const float PollInterval = 1f;

	/// <summary>How long the last read windows and the plan latch outlive a BossMod that stops answering.</summary>
	private const float PlanFailureGrace = 5f;

	/// <summary>Buffs that land after a potion window has passed still get its potion, for this long.</summary>
	private const float LatePotionGrace = 30f;

	private List<BMRPlannedAction> _windows = [];
	private DateTime _potionWindowEnd = DateTime.MinValue;
	private DateTime _windowEnd = DateTime.MinValue;
	private DateTime _polledAt = DateTime.MinValue;
	private DateTime _answeredAt = DateTime.MinValue;
	private float _lastEncounterTime;
	private int _planVersion;

	/// <summary>
	/// A Burst window was seen this pull, so the plan is active. BossMod cannot see past a kill-gated phase end: from the last P4
	/// window until P5 starts it reports nothing (replayed), and reading that as "no plan" handed Wildfire and the timed potions
	/// back to MCH Sync's fallbacks in the P4->P5 gap.
	/// </summary>
	private bool _planSeen;

	/// <summary>
	/// The active plan's next window is hidden. The legacy numeric fields remain for existing resource/CT Barrel
	/// preparation consumers; burst admission must never treat this sentinel as a recovery horizon.
	/// </summary>
	private static readonly MCHPlanWindow NextPhaseWindow = new(999f, 1019f, false, MCHPlanWindowKind.Hidden);

	/// <summary>Planned Burst entries, refreshed once a second, with times corrected for the age of the poll.</summary>
	private IEnumerable<MCHPlanWindow> Windows
	{
		get
		{
			var now = DateTime.Now;
			// A wipe (out of combat, or the combat timer restarting) ends the old pull's plan state: otherwise a quick
			// re-pull could inherit last pull's potion window, cached windows, or the plan latch (no-plan fallback lost).
			// BossMod unloading or swapping the plan mid-pull drops the latch too: it only bridges a hidden window of the same plan.
			var encounterTime = EncounterTime;
			var planVersion = BMRPlan_IPCSubscriber.PlanVersion;
			if (!InCombat || encounterTime < _lastEncounterTime || !BMRPlan_IPCSubscriber.IsEnabled || planVersion != _planVersion)
			{
				_planVersion = planVersion;
				_windowEnd = _potionWindowEnd = _polledAt = _answeredAt = DateTime.MinValue;
				_windows = [];
				_planSeen = false;
			}
			_lastEncounterTime = encounterTime;
			if (now - _polledAt >= TimeSpan.FromSeconds(PollInterval))
			{
				_polledAt = now;
				var actions = InCombat && BMRPlan_IPCSubscriber.IsEnabled ? BMRPlan_IPCSubscriber.GetUpcomingPlannedActions(PlanLookAhead) : null;
				if (actions != null)
				{
					_answeredAt = now;
					_windows = [];
					foreach (var a in actions)
					{
						if (a.TrackName == "Burst" && a.ModuleType.EndsWith("ClassMCHUtility", StringComparison.Ordinal))
							_windows.Add(a);
					}
					_planSeen |= _windows.Count > 0;
				}
				else if (now - _answeredAt > TimeSpan.FromSeconds(PlanFailureGrace))
				{
					// No answer is not the same as a hidden window: play without a plan until BossMod answers again.
					_windows = [];
					_windowEnd = _potionWindowEnd = DateTime.MinValue;
					_planSeen = false;
				}
			}
			var age = (float)(now - _answeredAt).TotalSeconds;
			List<MCHPlanWindow> windows = [];
			foreach (var a in _windows)
			{
				var candidate = new MCHPlanWindow(a.ActivationIn - age, a.WindowEndIn - age, a.OptionName == "WindowWithPotion");
				if (candidate.EndIn > 0f)
					windows.Add(candidate);
			}
			return windows;
		}
	}

	private MCHPlanWindow? CurrentWindow
	{
		get
		{
			MCHPlanWindow? earliest = null;
			foreach (var w in Windows)
			{
				if (earliest == null || w.StartIn < earliest.Value.StartIn)
					earliest = w;
			}
			return earliest ?? (_planSeen ? NextPhaseWindow : null);
		}
	}

	private bool JustAfterWindow => MCHPlanScheduler.InPreviousWindowGrace(DateTime.Now, _windowEnd, LatePotionGrace);

	/// <summary>Live raid buffs, or the window itself when there are none to wait for. See MCHPlanScheduler.BurstLive.</summary>
	private bool BurstLive(MCHPlanWindow window)
		=> MCHPlanScheduler.BurstLive(PlanWaitsForPartyBuffs, PartyBurstActive, window.StartIn, JustAfterWindow);

	private protected override MCHSyncPlusDecision? PlannedDecision()
	{
		if (CurrentWindow is not { } window) return null;
		if (window.StartIn <= 0f) _windowEnd = DateTime.Now.AddSeconds(window.EndIn);
		var waitsForParty = PlanWaitsForPartyBuffs;
		return MCHPlanScheduler.Evaluate(new MCHPlanSnapshot(
			IsBurst,
			ReserveBurst,
			ObjectiveBanked,
			TimelineAvailable ? DowntimeIn : float.MaxValue,
			WildfirePayloadWindow,
			window.StartIn,
			BurstLive(window),
			!waitsForParty || FullPartyBurstActive,
			SecondsInPartyBurst,
			OverlapWait,
			JustAfterWindow,
			!waitsForParty || SignificantPartyBurstActive,
			window.Kind,
			ShortestActivePartyBuffRemaining,
			MCHPlanScheduler.RecoveryRecast(WildfirePvE.EnoughLevel && WildfirePvE.IsEnabled,
				WildfirePvE.AdjustedID == WildfirePvE.ID && WildfirePvE.Cooldown.HasOneCharge, WildfirePvE.Cooldown.RecastTimeOneChargeRaw),
			MCHPlanScheduler.RecoveryRecast(BarrelStabilizerPvE.EnoughLevel && BarrelStabilizerPvE.IsEnabled,
				BarrelStabilizerPvE.AdjustedID == BarrelStabilizerPvE.ID && BarrelStabilizerPvE.Cooldown.HasOneCharge, BarrelStabilizerPvE.Cooldown.RecastTimeOneChargeRaw)));
	}

	// FRU P4, 31 Dec 14:29:54: a paid capped-Heat Hypercharge was selected 2.2s after the
	// planned window opened, just before the first raid buff. Wildfire joined the running
	// Hypercharge, Full Metal Field landed halfway through it, and the last Drill missed stack six.
	// Protect only a prepared, ready Wildfire after this specific planned window opens. Do not extend
	// the hold when the party never buffs, when a free token is at stake, or after Wildfire starts.
	protected override bool ShouldUseHypercharge
	{
		get
		{
			if (!base.ShouldUseHypercharge) return false;
			if (!InCombat || !IsBurst || !DataCenter.IsInFRU
				|| (CurrentTarget ?? HostileTarget) is not { BaseId: 0x45A9 or 0x45AB }
				|| Heat != 100 || HasHypercharged || IsOverheated || !HasFullMetalMachinist
				|| WildfireUpOrJustPressed || !WildfirePvE.IsEnabled || !WildfirePvE.EnoughLevel
				|| !WildfirePvE.Cooldown.HasOneCharge
				|| TargetEndsBeforeWildfirePayload || DowntimeWithin(WildfirePayloadWindow)
				|| ShouldCommitPersonalBurst)
				return true;

			return CurrentWindow is not { StartIn: >= -4f and <= 0f };
		}
	}

	// BossMod already answers during the countdown, with times counted from now.
	protected override bool OpenerPotionFits(float secondsToPull)
	{
		var actions = BMRPlan_IPCSubscriber.IsEnabled
			? BMRPlan_IPCSubscriber.GetUpcomingPlannedActions(secondsToPull + MCHPlanScheduler.PotionRecast)
			: null;
		if (actions == null) return true;
		List<MCHPlanWindow> windows = [];
		foreach (var a in actions)
		{
			if (a.TrackName == "Burst" && a.ModuleType.EndsWith("ClassMCHUtility", StringComparison.Ordinal))
				windows.Add(new(a.ActivationIn, a.WindowEndIn, a.OptionName == "WindowWithPotion"));
		}
		return MCHPlanScheduler.OpenerPotionFits(windows, secondsToPull);
	}

	/// <summary>
	/// Potion only in a planned potion window, right as Wildfire is about to go. BossMod drops a window once it ends,
	/// so its potion is remembered for a grace period: late buffs that fire Wildfire still get the potion.
	/// </summary>
	private protected override bool? PlannedPotionNow
	{
		get
		{
			var window = CurrentWindow;
			// Armed only once the window has opened, like PlannedDecision: CurrentWindow can be up to 150s ahead,
			// and arming on a future window made any earlier raid buff read as its late grace.
			if (window is { Potion: true, StartIn: <= 0f } open) _potionWindowEnd = DateTime.Now.AddSeconds(open.EndIn);
			// ReserveBurst covers Auto Burst off and the dungeon reserve; a banked phase end pots in the next phase.
			if (window is { } next && !ReserveBurst && !ObjectiveBanked && MCHPlanScheduler.PotsAhead(next.Potion, next.StartIn, WildfirePvE.Cooldown.WillHaveOneCharge(next.StartIn)))
				return true;
			var burstLive = window is { } current ? BurstLive(current) : PartyBurstActive;
			return MCHPlanScheduler.PotionDue(window, burstLive, DateTime.Now < _potionWindowEnd.AddSeconds(LatePotionGrace)) is bool due
				? due && WildfirePvE.Cooldown.HasOneCharge && ShouldUseWildfire
				: null;
		}
	}

	/// <summary>Reassemble and the fallback paths align to the planned window instead of a learned cadence.</summary>
	// The NextPhaseWindow stand-in (999s) reaches the downtime Barrel too, which reads it as "next burst far enough".
	// In FRU that is what lets the CT Barrel fire (P5's window is hidden behind the P4 kill but really ~117s+ out).
	// Do not turn unknown into null here: that kills the CT Barrel. It only misfires where a hidden window comes <110s
	// after a downtime; fix that with a real lower bound for the hidden window, not by dropping the stand-in.
	private protected override float? SecondsUntilExpectedPartyBurst
		=> CurrentWindow is { StartIn: > 0f } window ? window.StartIn : base.SecondsUntilExpectedPartyBurst;

	private protected override float? BarrelPreparationIn
		=> CurrentWindow is { } window ? Math.Max(0f, window.StartIn) : base.BarrelPreparationIn;
}

internal enum MCHPlanWindowKind { Reported, Hidden }

internal readonly record struct MCHPlanWindow(float StartIn, float EndIn, bool Potion, MCHPlanWindowKind Kind = MCHPlanWindowKind.Reported);

internal readonly record struct MCHPlanSnapshot(
	bool AutoBurst,
	bool Reserved,
	bool ObjectiveBanked,
	float DowntimeIn,
	float PayloadWindow,
	float WindowStartIn,
	bool LiveRaidBuffs,
	bool AllRaidBuffs = false,
	float SecondsInBurst = 0f,
	float OverlapWait = 0f,
	bool JustAfterWindow = false,
	bool PartyBurstStarted = true,
	MCHPlanWindowKind WindowKind = MCHPlanWindowKind.Reported,
	float FullBuffRemaining = float.NaN,
	float WildfireRecovery = float.NaN,
	float BarrelRecovery = float.NaN);

/// <summary>The plan-driven burst decision, as one pure function over a snapshot.</summary>
internal static class MCHPlanScheduler
{
	/// <summary>Live raid buffs this close to a planned start pull the window in to them.</summary>
	internal const float WindowSlide = 8f;

	/// <summary>
	/// A potion window pots up to this far ahead (Wildfire must be back for it): the 30s tincture still covers the
	/// burst and is back that much sooner. FRU: the crystals pot has to be back for the P4 burst when Oracle appears.
	/// </summary>
	internal const float PotionLead = 10f;

	/// <summary>
	/// What confirms a window. With party sync, live raid buffs. Without any to wait for (no raid-buff jobs in the party,
	/// or Automatic in a dungeon) the planned window is the burst by itself: waiting on buffs there never committed Wildfire or Barrel.
	/// </summary>
	internal static bool BurstLive(bool waitsForPartyBuffs, bool liveRaidBuffs, float windowStartIn, bool justAfterWindow)
		=> waitsForPartyBuffs ? liveRaidBuffs : windowStartIn <= 0f || justAfterWindow;

	internal const float PotionRecast = 270f;

	/// <summary>A window starting this close to the pull is the opener's own.</summary>
	private const float OpenerSpan = 30f;

	/// <summary>
	/// A potion at the pull is back after its recast. With the plan's next one sooner than that (DMU 2:07) the pull goes
	/// without, unless the plan pots the opener too. A later one (FRU 6:18) leaves the pull potion alone.
	/// </summary>
	internal static bool OpenerPotionFits(IReadOnlyList<MCHPlanWindow> windows, float secondsToPull)
	{
		var earlyNext = false;
		foreach (var w in windows)
		{
			if (!w.Potion) continue;
			var fromPull = w.StartIn - secondsToPull;
			if (fromPull <= OpenerSpan) return true;
			earlyNext |= fromPull < PotionRecast;
		}
		return !earlyNext;
	}

	internal static bool PotsAhead(bool potion, float startIn, bool wildfireBackInTime)
		=> potion && startIn > 0f && startIn <= PotionLead && wildfireBackInTime;

	/// <summary>The window is where the burst is expected; live raid buffs are what confirm it.</summary>
	internal static bool IsOpen(float startIn, float endIn, bool liveRaidBuffs)
		=> liveRaidBuffs && endIn > 0f && startIn <= WindowSlide;

	/// <summary>
	/// Null hands potions to the timed fallbacks. A remembered window's grace outlives the window itself:
	/// BossMod drops the last one when it ends, and late buffs must still get its potion.
	/// </summary>
	internal static bool? PotionDue(MCHPlanWindow? window, bool liveRaidBuffs, bool inLateGrace)
		=> window is { Potion: true } w && IsOpen(w.StartIn, w.EndIn, liveRaidBuffs) || liveRaidBuffs && inLateGrace ? true
			: window is null ? null : false;

	internal static bool InPreviousWindowGrace(DateTime now, DateTime previousOpenedWindowEnd, float grace)
		=> previousOpenedWindowEnd != DateTime.MinValue
			&& now >= previousOpenedWindowEnd && (now - previousOpenedWindowEnd).TotalSeconds < grace;

	// A missing/invalid native recast is not permission to spend. A disabled/unsynced action is
	// irrelevant to recovery. A transformed action (e.g. Detonator) or unavailable original charge cannot prove recovery.
	internal static float RecoveryRecast(bool relevant, bool originalActionReady, float recast)
		=> !relevant ? 0f : originalActionReady && recast is > 0f and < float.MaxValue ? recast : float.NaN;

	private static bool HasReportedOpening(MCHPlanSnapshot s)
		=> s.WindowKind == MCHPlanWindowKind.Reported && float.IsFinite(s.WindowStartIn) && s.WindowStartIn < float.MaxValue;

	internal static bool HasExtraRecoveryArithmetic(MCHPlanSnapshot s)
		=> HasReportedOpening(s)
			&& s.WildfireRecovery is >= 0f and < float.MaxValue
			&& s.BarrelRecovery is >= 0f and < float.MaxValue
			&& Math.Max(s.WildfireRecovery, s.BarrelRecovery) > 0f
			&& Math.Max(s.WildfireRecovery, s.BarrelRecovery) <= s.WindowStartIn - WindowSlide;

	internal static MCHSyncPlusDecision Evaluate(MCHPlanSnapshot s)
	{
		if (!s.AutoBurst) return new(MCHSyncPlusBurstGate.Free, MCHSyncPlusResourcePlan.Spend, "burst is off");
		if (s.Reserved) return new(MCHSyncPlusBurstGate.Hold, MCHSyncPlusResourcePlan.Bank, "reserved for the next boss");
		if (s.ObjectiveBanked)
			return new(MCHSyncPlusBurstGate.Hold, MCHSyncPlusResourcePlan.Bank, MCHSyncPlusScheduler.PhaseObjectiveReason);
		if (s.DowntimeIn is >= 0f && s.DowntimeIn < s.PayloadWindow)
			return new(MCHSyncPlusBurstGate.Hold, MCHSyncPlusResourcePlan.Spend, MCHSyncPlusScheduler.DowntimeDumpReason,
				MCHSyncPlusDowntimeAction.Dump);

		// Late buffs still count after the planned window has passed; Wildfire and Barrel never go without them.
		// Partial buffs wait for the rest like MCH Sync (Wildfire snapshots the buffs live when it is cast),
		// unless downtime is too close to wait.
		// Partial buffs ahead of the window (an early Divination in P4: Wildfire on 2/4 with the party's
		// burst at 10:42) bank until the window opens, and the overlap wait counts from the opening, not the first buff.
		// The window opens 8s early only once the party's burst has started (BRD Plan's rule): a lone early buff
		// let the wait run out 2s before the planned start, and Wildfire went before the rest of the party.
		var reportedOpening = HasReportedOpening(s);
		var nearOpening = reportedOpening && s.WindowStartIn <= WindowSlide;
		if (s.LiveRaidBuffs)
		{
			// A full observed overlap may pull a window forward beyond the ordinary slide only
			// when those actual buffs still reach its authored opening. The hidden-phase sentinel,
			// unknown duration and distant early buffs do not establish that this is the same burst.
			var fullOverlap = !nearOpening && reportedOpening && s.AllRaidBuffs
				&& s.FullBuffRemaining is > 0f and < float.MaxValue && s.FullBuffRemaining > s.WindowStartIn;
			var extraRecoveryFits = !nearOpening && !fullOverlap && !s.JustAfterWindow && HasExtraRecoveryArithmetic(s);
			// Recovery arithmetic is not a paired dispatch. Once Barrel is pressed, the next selector
			// frame must not guess that its unavailable charge belongs to a new optional burst.
			// MchPlanRecoveryLease defines the receipt-bound continuation contract; native dispatch
			// ownership/provenance is not yet supplied. Fail closed on optional paired entry.
			var pairedExtra = extraRecoveryFits && s.WildfireRecovery > 0f && s.BarrelRecovery > 0f;
			if (pairedExtra)
				return new(MCHSyncPlusBurstGate.Hold, MCHSyncPlusResourcePlan.Spend,
					"extra burst awaits dispatch-scoped recovery lease");
			var extraBurst = extraRecoveryFits; // only one relevant irreversible action (e.g. unsynced Barrel)
			if (!nearOpening && !fullOverlap && !s.JustAfterWindow && !extraBurst)
				return new(MCHSyncPlusBurstGate.Hold, MCHSyncPlusResourcePlan.Spend,
					reportedOpening ? "early raid buffs; irreversible burst cannot recover for authored opening" : "next authored opening is hidden");
			if (fullOverlap)
				return new(MCHSyncPlusBurstGate.Commit, MCHSyncPlusResourcePlan.Spend, "full live raid buffs overlap the authored opening");

			var opening = s.PartyBurstStarted ? WindowSlide : 0f;
			// Negative until the window opens; the time left before it then counts as part of the wait.
			var sinceOpening = opening - s.WindowStartIn;
			var secondsIn = s.JustAfterWindow || extraBurst ? s.SecondsInBurst : Math.Min(s.SecondsInBurst, sinceOpening);
			var remainingWait = Math.Max(0f, s.OverlapWait - secondsIn);
			var noTimeToWait = s.DowntimeIn is >= 0f and < float.MaxValue && remainingWait + s.PayloadWindow > s.DowntimeIn;
			if (!s.JustAfterWindow && !extraBurst && sinceOpening < 0f && !s.AllRaidBuffs && !noTimeToWait)
				return new(MCHSyncPlusBurstGate.Hold, MCHSyncPlusResourcePlan.Bank, $"raid buffs early; planned window in {s.WindowStartIn:F1}s");
			return s.AllRaidBuffs || remainingWait <= 0f || noTimeToWait
				? new(MCHSyncPlusBurstGate.Commit, MCHSyncPlusResourcePlan.Spend, extraBurst ? "extra burst recovers before next authored opening" : "raid buffs are up")
				: new(MCHSyncPlusBurstGate.Hold, MCHSyncPlusResourcePlan.Bank, "waiting for the rest of the raid buffs");
		}
		if (nearOpening)
			return new(MCHSyncPlusBurstGate.Hold, MCHSyncPlusResourcePlan.Bank,
				s.WindowStartIn > 0f ? $"planned window in {s.WindowStartIn:F1}s" : "planned window open; waiting for raid buffs");
		return new(MCHSyncPlusBurstGate.Hold, MCHSyncPlusResourcePlan.Spend, reportedOpening ? $"saving Wildfire for the planned window in {s.WindowStartIn:F0}s" : "next authored opening is hidden");
	}
}
