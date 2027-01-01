namespace RotationSolver.Rotations.Ranged.Machinist;

// Members this fork added to upstream's MCH_Reborn. They live here so that MCH_Reborn.cs
// stays close to upstream. Settings and other attributed members stay there to keep their order.
public partial class MCH_Reborn
{
	protected const float WildfireLateWeaveWindow = 1f;

	/// <summary>
	/// Seconds of uptime a Wildfire window needs to land its six weaponskills. Lives here, not on
	/// the derived scheduler, because the base rotation's own downtime block needs the same number
	/// and was carrying it as a bare 10f literal - two definitions of one window, either of which
	/// could be tuned without the other.
	/// </summary>
	protected const float WildfirePayloadWindow = 10f;

	private bool ShouldRecoverLostFullMetalBurst => ShouldCommitPersonalBurst
		&& FullMetalFieldPvE.EnoughLevel
		&& WildfirePvE.Cooldown.HasOneCharge
		&& !HasFullMetalMachinist
		&& BarrelStabilizerPvE.Cooldown.ElapsedAfter(5f);

	/// <summary>
	/// Allows derived rotations to delay the flexible parts of the burst without
	/// changing Reborn's action priorities or safety checks.
	/// </summary>
	protected virtual bool ShouldCommitPersonalBurst => IsBurst;

	/// <summary>
	/// Whether Wildfire should be committed on the current target.
	/// </summary>
	protected virtual bool ShouldUseWildfire => ShouldCommitPersonalBurst;

	/// <summary>
	/// Holds resources that can safely wait while preserving overcap protection.
	/// </summary>
	protected virtual bool ShouldHoldFlexibleResources => false;

	/// <summary>
	/// Releases a remaining Reassemble charge onto Drill when waiting would lose the use.
	/// </summary>
	protected virtual bool ShouldSpendRemainingReassemble => false;

	/// <summary>
	/// Withholds a ready Reassemble from the next eligible tool GCD so it can land inside an
	/// incoming raid-buff window instead. The caller is responsible for never returning true at
	/// max charges - holding a capped charge is a pure loss, not a delay.
	/// </summary>
	protected virtual bool ShouldHoldReassembleForBuffs => false;

	/// <summary>
	/// Fires when a Queen deployment is SELECTED, with the Battery it would go out at - not when
	/// the cast lands. RotationSolver re-evaluates the same frame speculatively for its next-action
	/// preview, so one real deployment raises this repeatedly; an implementer that logs or counts
	/// must debounce. A no-op by default.
	/// </summary>
	protected virtual void OnQueenDeployed(int battery) { }

	/// <summary>
	/// Allows a derived rotation to release Queen slightly before other burst resources.
	/// </summary>
	protected virtual bool ShouldHoldQueen => ShouldHoldFlexibleResources;

	/// <summary>
	/// A schedule invariant that outranks the generic deploy rules. Takes the projected Battery
	/// gain so an override can still let a deploy through rather than overcap the gauge.
	/// </summary>
	protected virtual bool ShouldHardHoldQueen(int projectedBatteryGain) => false;

	/// <summary>
	/// Whether Excavator should sit on its 30s window rather than being spent the moment Chain Saw
	/// grants it. Excavator pays a fixed 20 Battery, so spending it blind can overshoot a scheduled
	/// Queen target that a 10-Battery Clean Shot would have hit exactly - the delay The Balance
	/// describes for the odd-minute Queens. Default false keeps the base rotation spending on sight.
	/// </summary>
	protected virtual bool ShouldHoldExcavatorForBattery => false;

	/// <summary>Final kill with time for a few Blazing Shots: Heat holds for Wildfire or a combo end nothing after the kill.</summary>
	protected virtual bool FinalKillDumping => false;

	protected virtual bool ShouldReleaseQueenAtMinimumBattery => false;

	/// <summary>
	/// The fight's first Queen, released at the opener's 60 Battery rather than banked. The clock
	/// is 30s, not the 15s this used to carry: the opener reaches 60 on the Excavator that follows
	/// the opener Hypercharge, and a Hypercharge window is a fixed 7.5s, so that Excavator lands at
	/// ~18s every pull (17.7s and 18.0s measured). At 15s this could never fire, which left the
	/// base rotation with no opener release at all and the opener Queen banked to 100.
	/// A derived rotation that tracks per-fight state should override this with a real
	/// "no Queen has deployed yet" test instead of a clock.
	/// </summary>
	protected virtual bool QueenOpenerRelease
		=> Battery == 60 && IsLastGCD(false, ExcavatorPvE) && CombatTime < 30f;

	/// <summary>
	/// The Boss-only Wildfire restriction, checked against the target the action actually resolved
	/// to. Written out at four separate call sites before, each dereferencing Target.Target with no
	/// null guard; a derived rotation's predictive gate reads the player's target instead, because
	/// it has to answer before CanUse resolves anything. Those two answers can differ on an add
	/// pull, so keep them distinguishable: this is the authoritative post-resolution check, and a
	/// gate that disagrees only ever costs a wasted evaluation, never a wrong cast.
	/// </summary>
	protected bool WildfireResolvedTargetAllowed
		=> !WildfireBoss || WildfirePvE.Target.Target?.IsBossFromIcon() == true;

	/// <summary>
	/// Enough Heat to open a Hypercharge window, counting the free use Barrel Stabilizer grants.
	/// Was written out three times; the two halves are not interchangeable (Hypercharged pays no
	/// Heat at all), so a copy that drifted to one half would silently change burst feasibility.
	/// </summary>
	protected bool HasHeatForHypercharge => Heat >= 50 || HasHypercharged;

	/// <summary>
	/// Whether Heat may be committed on the current target.
	/// </summary>
	protected virtual bool ShouldUseHypercharge => true;

	/// <summary>Whether a normal, non-expiring Full Metal Field may be committed.</summary>
	protected virtual bool ShouldUseFullMetalField => true;

	/// <summary>Full Metal Field may go with Wildfire on cooldown (no Wildfire to pair with before the buff ends).</summary>
	protected virtual bool FullMetalFieldWithoutWildfire => false;

	/// <summary>Whether a cooldown should be saved for the next phase instead of spent now.</summary>
	protected virtual bool ShouldHoldTool(IBaseAction tool) => false;

	/// <summary>Holds Barrel Stabilizer when its Hypercharged and Full Metal Machinist would have nothing to hit.</summary>
	protected virtual bool ShouldHoldBarrel => false;

	/// <summary>Barrel Stabilizer may go on cooldown without a committed burst (MCH Sync: FRU P3/P4).</summary>
	protected virtual bool ShouldUseBarrelOnCooldown => false;

	protected virtual bool CanPrepareBarrelBeforeDowntime => false;

	/// <summary>
	/// Whether BossMod Reborn timeline data may influence this rotation at all. Every timeline
	/// read in this class and its derivations routes through <see cref="DowntimeWithin"/> and
	/// <see cref="DowntimeIn"/> so that a derived rotation switching this off actually switches
	/// the timeline off - the downtime blocks below used to keep firing regardless, while the
	/// scheduler that knows how to recover from them went quiet.
	/// </summary>
	protected virtual bool TimelineEnabled => true;

	/// <summary>Downtime proximity, honouring <see cref="TimelineEnabled"/>.</summary>
	// Includes the Ice Veil's cast-bound end: BMR reports it as unknown, and the Queen guard missed it
	// (logs: 50-Battery Queen 4.4s before the veil vanished, overdriven 3s later).
	protected bool DowntimeWithin(float seconds) => (TimelineEnabled && BMRDowntimeWithin(seconds)) || CastBoundTargetLifetime <= seconds;

	/// <summary>Seconds until predicted downtime, or MaxValue when the timeline is off.</summary>
	protected float DowntimeIn => Math.Min(TimelineEnabled ? BMRDowntimeIn : float.MaxValue, CastBoundTargetLifetime);

	/// <summary>
	/// FRU Ice Veil (0x45A5) is destroyed when Endless Ice Age finishes casting, and BMR reports that downtime as unknown
	/// (HP-gated phase). Without this a Wildfire was released 6s before the veil vanished and dealt 0.
	/// </summary>
	private static float CastBoundTargetLifetime
		=> (CurrentTarget ?? HostileTarget) is { BaseId: 0x45A5, IsCasting: true } veil
			? Math.Max(0f, veil.TotalCastTime - veil.CurrentCastTime)
			: float.MaxValue;

	/// <summary>How long an accepted Wildfire request counts without its buff or effect. M9S: the buff took 0.9s.</summary>
	private const long WildfireRequestWindowMs = 2000;

	// The buff arrives after the weave behind Wildfire has been chosen: read from the buff alone, Reassemble took that
	// weave and Hypercharge lost its sixth hit (M10S, 31 Dec). The processed effect can be missing too, or no longer
	// be the last action (M9S, 2 Jan), so the accepted request counts on its own.
	protected bool WildfireUpOrJustPressed => HasWildfire || IsLastAction(false, WildfirePvE)
		|| DataCenter.RequestedWithin(WildfirePvE.ID, WildfireRequestWindowMs);

	private bool TryUseDismantle(out IAction? act)
	{
		act = null;
		var rangedMitigationActive = StatusHelper.PlayerHasStatus(false, StatusHelper.RangePhysicalDefense);
		return MCHMitigationPolicy.ShouldUseDismantle(MitOverlap, rangedMitigationActive)
			&& !HeldForPlan(DismantlePvE, singleToo: true)
			&& DismantlePvE.CanUse(out act);
	}

	/// <summary>
	/// An automatic use waits when the BossMod plan needs the action again within its recast, so an unplanned cast
	/// does not take the planned one.
	/// </summary>
	private static bool HeldForPlan(IBaseAction action, bool singleToo)
		=> Integrations.IPC.BMRPlan_IPCSubscriber.PlanNeedsSoon(action.ID, action.Cooldown.RecastTimeOneChargeRaw, singleToo);

	/// <summary>
	/// Reserve one charge for the next Chain Saw cleave without delaying tools or capping Reassemble.
	/// </summary>
	private bool HoldReassembleForChainSawCleave()
	{
		var nextToolIn = DataCenter.DefaultGCDRemain + GCDTime(1);
		if (ShouldSpendRemainingReassemble || ShouldHoldTool(ChainSawPvE)
			|| ReassemblePvE.Cooldown.CurrentCharges >= ReassemblePvE.Cooldown.MaxCharges
			|| ReassemblePvE.Cooldown.RecastTimeRemain <= nextToolIn
			|| HasExcavatorReady
			|| ((IsLastComboAction(true, SplitShotPvE) || IsLastComboAction(true, SlugShotPvE))
				&& LiveComboTime <= GCDTime(3))
			|| (HasFullMetalMachinist && StatusHelper.PlayerWillStatusEnd(3 + GCDTime(1), true, StatusID.FullMetalMachinist))
			|| (DrillPvE.IsEnabled && DrillPvE.EnoughLevel
				&& (DrillPvE.Cooldown.CurrentCharges >= DrillPvE.Cooldown.MaxCharges
					|| (DrillPvE.Cooldown.CurrentCharges == 0 && DrillPvE.Cooldown.WillHaveOneCharge(nextToolIn))
					|| DrillPvE.Cooldown.RecastTimeRemain <= nextToolIn)))
		{
			return false;
		}

		return ChainSawPvE.CanUse(out _) && ChainSawPvE.Target.AffectedTargets.Length >= 2;
	}

	/// <summary>
	/// True when a tool GCD comes back inside the eight seconds a Hypercharge dump occupies, which
	/// is the window where starting one pushes that tool late.
	///
	/// Deliberately reads nothing but cooldowns. This used to live inline inside ToolChargeSoon,
	/// below its own ShouldUseHypercharge early-return, which made ToolChargeSoon the only path
	/// that could see it - and ToolChargeSoon guards exactly one of the six Hypercharge call sites.
	/// The other five nest directly inside ShouldUseHypercharge and were unguarded. Pulling the
	/// cooldown test out here gives that property something it can read without calling back into
	/// ToolChargeSoon, which would recurse through the early-return.
	/// </summary>
	protected bool ToolChargeWithinRestWindow
	{
		get
		{
			// A tool that only comes back after the final kill is nothing to protect.
			var rest = ToolRestSeconds;
			var REST_TIME = FinalKillIn < rest ? FinalKillIn : rest;
			// Cannot AOE: on AoE targeting the single-target tools are not the priority this
			// window protects, so nothing is worth delaying Hypercharge for.
			if (SpreadShotPvE.CanUse(out _)) return false;

			// Disabled or unlearned tools cannot use the protected GCD slot.
			return MCHBurstActionPolicy.ShouldProtectTool(
				AirAnchorPvE.IsEnabled, AirAnchorPvE.Info.EnoughLevelAndQuest(), AirAnchorPvE.Cooldown.WillHaveOneCharge(REST_TIME))
				|| (!AirAnchorPvE.EnoughLevel && MCHBurstActionPolicy.ShouldProtectTool(
					HotShotPvE.IsEnabled, HotShotPvE.Info.EnoughLevelAndQuest(), HotShotPvE.Cooldown.WillHaveOneCharge(REST_TIME)))
				|| MCHBurstActionPolicy.ShouldProtectTool(
					DrillPvE.IsEnabled, DrillPvE.Info.EnoughLevelAndQuest(), DrillPvE.Cooldown.WillHaveXCharges(DrillPvE.Cooldown.MaxCharges, REST_TIME))
				|| MCHBurstActionPolicy.ShouldProtectTool(
					ChainSawPvE.IsEnabled, ChainSawPvE.Info.EnoughLevelAndQuest(), ChainSawPvE.Cooldown.WillHaveOneCharge(REST_TIME));
		}
	}

	/// <summary>
	/// A Queen cast spends both weave slots, so it must not take the late weave a committed Wildfire
	/// needs ahead of Full Metal Field (live 10-31: the 60 Battery opener Queen ate it, Heat was 0
	/// when the post-Field slot opened, and the opener Wildfire was never cast or came 5s late).
	/// </summary>
	protected virtual bool HoldQueenForWildfireWeave => false;

	protected bool UseQueen(out IAction? act, IAction nextGCD, bool onlyToAvoidOvercap = false)
	{
		act = null;
		if (!InCombat || IsRobotActive)
		{
			return false;
		}

		// The selected GCD is authoritative, including explicit commands. Speculative generators
		// must be enabled and learned before they can justify spending Battery early.
		var airAnchorSoon = nextGCD.IsTheSameTo(false, HotShotPvE, AirAnchorPvE)
			|| (AirAnchorPvE.EnoughLevel
				? MCHBurstActionPolicy.ShouldProtectTool(AirAnchorPvE.IsEnabled,
					AirAnchorPvE.Info.EnoughLevelAndQuest(), AirAnchorPvE.Cooldown.WillHaveOneCharge(GCDTime(2)))
				: MCHBurstActionPolicy.ShouldProtectTool(HotShotPvE.IsEnabled,
					HotShotPvE.Info.EnoughLevelAndQuest(), HotShotPvE.Cooldown.WillHaveOneCharge(GCDTime(2))));
		var chainSawSoon = nextGCD.IsTheSameTo(false, ChainSawPvE)
			|| MCHBurstActionPolicy.ShouldProtectTool(ChainSawPvE.IsEnabled,
				ChainSawPvE.Info.EnoughLevelAndQuest(), ChainSawPvE.Cooldown.WillHaveOneCharge(GCDTime(2)));
		var excavatorReady = nextGCD.IsTheSameTo(false, ExcavatorPvE)
			|| MCHBurstActionPolicy.ShouldProtectTool(ExcavatorPvE.IsEnabled,
				ExcavatorPvE.Info.EnoughLevelAndQuest(), HasExcavatorReady);
		// Chain Saw is worth its own 20 here. The Excavator it grants is a separate, later GCD and
		// reaches the projection through excavatorReady when it is actually ready.
		var projectedBatteryGain = MCHBatteryPolicy.ProjectedBatteryGain(
			nextGCD.IsTheSameTo(false, CleanShotPvE, HeatedCleanShotPvE),
			airAnchorSoon,
			chainSawSoon ? 20 : 0,
			excavatorReady);
		if (onlyToAvoidOvercap && !MCHBatteryPolicy.WouldOvercap(Battery, projectedBatteryGain)) return false;
		// A hard hold is an encounter/schedule invariant, so it must win before the generic
		// overcap escape inside MCHBatteryPolicy. Treating it as an ordinary hold let a projected
		// generator deploy a low-Battery Queen even when Sync+ was explicitly reserving the gauge.
		// It is handed the projection so a hold that only exists to reach a higher Battery target
		// can stand down rather than cap the gauge, which reserves nothing and loses the surplus.
		if (ShouldHardHoldQueen(projectedBatteryGain)) return false;

		var queenHeld = ShouldHoldQueen;
		// The virtual, not a second inline copy of the predicate. This local used to duplicate the
		// derived rotation's opener test with its own stale bounds, so fixing one left the other
		// dead - and for the base rotation, where ShouldReleaseQueenAtMinimumBattery is false, this
		// was the only opener path there was.
		var openerRelease = QueenOpenerRelease;
		var deployBattery = Battery;
		if (MCHBatteryPolicy.ShouldDeployQueen(
			Battery,
			projectedBatteryGain,
			queenHeld,
			ShouldReleaseQueenAtMinimumBattery,
			openerRelease)
			&& TryDeployQueen(out act))
		{
			OnQueenDeployed(deployBattery);
			return true;
		}
		return false;
	}

	/// <summary>
	/// The TTK guard stays on, including at a full gauge. Skipping it at 100 Battery was tried once
	/// and reverted the same session: it cost more than it saved. The stall it was meant
	/// to fix bled 40 Battery over 10.4s, but without it a Lindwurm pull dumped a full
	/// 100-Battery Queen into a ~14s untargetable phase at 5:21 for literally 0 damage, and another
	/// at 6:36 with 1.8s left in the fight. On this encounter the downtime guard cannot help -
	/// the BossMod module loads but reports "downtime in: unknown" - so TTK is the only backstop
	/// against deploying into downtime, and a wasted Queen is dearer than a capped gauge.
	/// </summary>
	protected virtual bool TryDeployQueen(out IAction? act)
		=> AutomatonQueenPvE.EnoughLevel
			? AutomatonQueenPvE.CanUse(out act)
			: RookAutoturretPvE.CanUse(out act);
}
