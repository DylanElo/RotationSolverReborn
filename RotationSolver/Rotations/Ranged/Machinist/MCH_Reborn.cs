namespace RotationSolver.Rotations.Ranged.Machinist;

[Rotation("Reborn", CombatType.PvE, GameVersion = "7.58", RotationType = RotationType.Reborn)]
[SourceCode(Path = "main/Rotations/Ranged/Machinist/MCH_Reborn.cs")]

public partial class MCH_Reborn : MachinistRotation
{

	#region Config Options
	[RotationConfig(CombatType.PvE, Name = "Countdown potion",
		Section = "Potions", Order = 200,
		Tooltip = "Uses the configured burst medicine during the countdown when Auto Burst is enabled. MCH Sync also allows it on the opening Wildfire when you pull without a countdown.")]
	protected bool OpenerBurstMeds { get; set; } = false;

	[RotationConfig(CombatType.PvE, Name = "Show utility and safety settings",
		Section = "Utility and safety", Order = 300,
		Tooltip = "Reveals optional movement, target, mitigation, countdown, and downtime controls.")]
	protected bool ShowMchUtilitySettings { get; set; } = false;

	[RotationConfig(CombatType.PvE, Name = "Bioblaster while moving",
		Parent = nameof(ShowMchUtilitySettings),
		Section = "Utility and safety", Order = 310,
		Tooltip = "Allows Bioblaster as a movement fallback when its normal target checks pass.")]
	protected bool BioMove { get; set; } = true;

	[RotationConfig(CombatType.PvE, Name = "Boss-only Wildfire",
		Parent = nameof(ShowMchUtilitySettings),
		Section = "Utility and safety", Order = 320,
		Tooltip = "Restricts Wildfire to targets identified as bosses.")]
	protected bool WildfireBoss { get; set; } = false;

	[RotationConfig(CombatType.PvE, Name = "Avoid overlapping mitigation",
		Parent = nameof(ShowMchUtilitySettings),
		Section = "Utility and safety", Order = 330,
		Tooltip = "Prevents Tactician and Dismantle from overlapping equivalent active mitigation.")]
	protected bool MitOverlap { get; set; } = true;

	[RotationConfig(CombatType.PvE, Name = "Air Anchor at 1s in countdown",
		Parent = nameof(ShowMchUtilitySettings),
		Section = "Utility and safety", Order = 340,
		Tooltip = "Queues Air Anchor when one second remains in the pull countdown.")]
	protected bool AirAnchorCountdown { get; set; } = false;

	[RotationConfig(CombatType.PvE, Name = "Tactician only for multiple targets",
		Parent = nameof(ShowMchUtilitySettings),
		Section = "Utility and safety", Order = 350,
		Tooltip = "Requires more than one hostile target before automatic Tactician use.")]
	protected bool MultiTact { get; set; } = false;

	[RotationConfig(CombatType.PvE, Name = "Spend Heat before predicted downtime",
		Parent = nameof(ShowMchUtilitySettings),
		Section = "Utility and safety", Order = 360,
		Tooltip = "Uses BossMod Reborn downtime prediction to spend otherwise stranded Heat while preserving an earlier Wildfire window.")]
	public bool BmrDumpBeforeDowntime { get; set; } = true;
	#endregion

	#region Countdown logic
	/// <summary>Whether a potion at the pull is worth it: false when a later planned one would still be waiting on it.</summary>
	protected virtual bool OpenerPotionFits(float secondsToPull) => true;

	protected override IAction? CountDownAction(float remainTime)
	{
		if (AirAnchorCountdown && remainTime < 1f && AirAnchorPvE.EnoughLevel && AirAnchorPvE.CanUse(out var act))
		{
			return act;
		}

		if (!AirAnchorCountdown && remainTime < 0.1f && AirAnchorPvE.EnoughLevel && AirAnchorPvE.CanUse(out act))
		{
			return act;
		}

		if (remainTime < 4.75f && ReassemblePvE.CanUse(out act))
		{
			return act;
		}

		if (AirAnchorCountdown && IsBurst && OpenerBurstMeds && remainTime <= 1.5f && OpenerPotionFits(remainTime) && UseBurstMedicine(out act))
		{
			return act;
		}

		if (!AirAnchorCountdown && IsBurst && OpenerBurstMeds && remainTime <= 1f && OpenerPotionFits(remainTime) && UseBurstMedicine(out act))
		{
			return act;
		}

		return base.CountDownAction(remainTime);
	}
	#endregion

	/// <summary>
	/// True when Wildfire is coming soon (within 15s) and we should save Heat.
	/// </summary>
	private bool IsPreBurst => WildfirePvE.EnoughLevel
		&& WildfirePvE.Cooldown.IsCoolingDown
		&& !WildfirePvE.Cooldown.HasOneCharge
		&& WildfirePvE.Cooldown.RecastTimeRemain <= 15;

	protected override bool EmergencyAbility(IAction nextGCD, out IAction? act)
	{
		if (ShouldUseHypercharge && HyperchargePvE.EnoughLevel)
		{
			if (MCHBurstActionPolicy.ShouldForceCappedHypercharge(
				Heat == 100, HasWildfire, HasFullMetalMachinist)
				&& HyperchargePvE.CanUse(out act, skipTTKCheck: true))
			{
				return true;
			}

			if (!WildfirePvE.EnoughLevel)
			{
				if (HyperchargePvE.CanUse(out act, skipTTKCheck: true))
				{
					return true;
				}
			}
			// Heat, not Battery. Hypercharge is paid for out of the Heat gauge; reading the Queen
			// gauge here fired this branch on a full Battery that Hypercharge cannot spend, and
			// stayed silent on the capped Heat it exists to dump. Sub-level-100 path only, which is
			// why it went unnoticed.
			if (!FullMetalFieldPvE.EnoughLevel && (HasWildfire || (WildfirePvE.Cooldown.IsCoolingDown && Heat == 100)))
			{
				if (HyperchargePvE.CanUse(out act, skipTTKCheck: true))
				{
					return true;
				}
			}
			if (MCHBurstActionPolicy.ShouldStartWildfireHypercharge(WildfireUpOrJustPressed, HasFullMetalMachinist))
			{
				if (HyperchargePvE.CanUse(out act, skipTTKCheck: true))
				{
					return true;
				}
			}

			// === BMR: Dump Heat before downtime ===
			// If downtime is imminent (<=15s) and we're not in Wildfire, spend Heat aggressively
			// to avoid losing gauge value during the untargetable phase.
			// Skip if we're already in pre-burst window (Wildfire coming soon and downtime is far).
			if (MCHBurstActionPolicy.ShouldDumpHeatBeforeDowntime(
				BmrDumpBeforeDowntime,
				DowntimeWithin(15f),
				HasWildfire,
				IsOverheated,
				HasHeatForHypercharge,
				IsPreBurst,
				WildfirePvE.Cooldown.RecastTimeRemain,
				DowntimeIn,
				ShouldHoldFlexibleResources))
			{
				if (HyperchargePvE.CanUse(out act, skipTTKCheck: true))
				{
					return true;
				}
			}
		}

		return base.EmergencyAbility(nextGCD, out act);
	}

	#region oGCD Logic
	[RotationDesc(ActionID.TacticianPvE)]
	protected override bool DefenseAreaAbility(IAction nextGCD, out IAction? act)
	{
		var dismantleActive = (CurrentTarget ?? HostileTarget)?.HasStatus(false, StatusID.Dismantled) == true;
		if (MCHMitigationPolicy.ShouldUseTactician(MitOverlap, dismantleActive)
			&& (!MultiTact || NumberOfAllHostilesInMaxRange > 1))
		{
			if (!HeldForPlan(TacticianPvE, singleToo: false) && TacticianPvE.CanUse(out act))
			{
				return true;
			}
		}

		if (TryUseDismantle(out act))
		{
			return true;
		}

		return base.DefenseAreaAbility(nextGCD, out act);
	}

	[RotationDesc(ActionID.DismantlePvE)]
	protected override bool DefenseSingleAbility(IAction nextGCD, out IAction? act)
	{
		if (TryUseDismantle(out act))
		{
			return true;
		}

		return base.DefenseSingleAbility(nextGCD, out act);
	}

	// Logic for using attack abilities outside of GCD, focusing on burst windows and cooldown management.
	protected override bool AttackAbility(IAction nextGCD, out IAction? act)
	{
		if (FullMetalFieldPvE.EnoughLevel && HasFullMetalMachinist && IsLastAction(false, WildfirePvE))
		{
			return base.AttackAbility(nextGCD, out act);
		}

		var spreadReassembleCount = !DrillPvE.Info.EnoughLevelAndQuest() || (BioblasterPvE.EnoughLevel && !AirAnchorPvE.EnoughLevel) ? 3
			: SpreadShotMasteryTrait.EnoughLevel ? 4 : 5;

		// Reassemble Logic
		// Check next GCD action and conditions for Reassemble.
		var isReassembleUsable =
			nextGCD is IBaseAction reassembleTool && reassembleTool.Cooldown.WillHaveOneCharge(0) &&
			//Reassemble current # of charges and double proc protection
			ReassemblePvE.Cooldown.CurrentCharges > 0 && !HasReassembled &&
			(nextGCD.IsTheSameTo(true, [ChainSawPvE, ExcavatorPvE])
			|| (!ChainSawPvE.EnoughLevel && nextGCD.IsTheSameTo(true, SpreadShotPvE) && ((IBaseAction)nextGCD).Target.AffectedTargets.Length >= spreadReassembleCount)
			|| (nextGCD.IsTheSameTo(false, [AirAnchorPvE]) && !HoldReassembleForChainSawCleave())
			|| (!ChainSawPvE.EnoughLevel && nextGCD.IsTheSameTo(true, DrillPvE))
			|| (!DrillPvE.Info.EnoughLevelAndQuest() && nextGCD.IsTheSameTo(true, CleanShotPvE))
			|| (!CleanShotPvE.EnoughLevel && nextGCD.IsTheSameTo(false, HotShotPvE))
			|| MCHBurstActionPolicy.ShouldSpendReassembleOnDrill(
				ReassemblePvE.Cooldown.CurrentCharges >= ReassemblePvE.Cooldown.MaxCharges,
				ShouldSpendRemainingReassemble,
				nextGCD.IsTheSameTo(false, DrillPvE)
				// a single Drill charge gets banked once the burst starts; the bank flips between this weave and the GCD,
				// so 26 FRU Reassembles (fixed spots ~2:06 / ~4:07) landed on a filler. Wait for the banked Drill instead.
				&& (DrillPvE.Cooldown.CurrentCharges >= 2
					|| !(WildfirePvE.Cooldown.WillHaveOneCharge(3f) || BarrelStabilizerPvE.Cooldown.WillHaveOneCharge(3f)))));
		// Attempt to use Reassemble if it's ready
		if (isReassembleUsable && (!ShouldHoldFlexibleResources
			|| ReassemblePvE.Cooldown.CurrentCharges >= ReassemblePvE.Cooldown.MaxCharges
			|| ShouldSpendRemainingReassemble)
			// An explicit dump request (dying target, downtime) outranks the alignment hold -
			// there is no later window left to save the charge for.
			&& (ShouldSpendRemainingReassemble || !ShouldHoldReassembleForBuffs)
			&& !ShouldHoldTool(ReassemblePvE))
		{
			if (ReassemblePvE.CanUse(out act, usedUp: true))
			{
				return true;
			}
		}

		// The base rotation waits for a committed burst. FRU may prepare earlier in Sync's bounded
		// paths: repeated holds drift the 120s recast, but the prepared tokens still expire after 30s.
		if (ShouldCommitPersonalBurst || ShouldUseBarrelOnCooldown)
		{
			var bmrBlockBarrel = DowntimeWithin(GCDTime(2)) && !CanPrepareBarrelBeforeDowntime;
			if (!bmrBlockBarrel && !ShouldHoldBarrel && BarrelStabilizerPvE.CanUse(out act))
			{
				return true;
			}
		}

		var LowLevelHyperCheck = !AutoCrossbowPvE.EnoughLevel && SpreadShotPvE.CanUse(out _);
		var bmrBlockWildfire = DowntimeWithin(WildfirePayloadWindow);
		if (ShouldUseWildfire && !bmrBlockWildfire)
		{
			if (FullMetalFieldPvE.EnoughLevel)
			{
				if (CanLateWeave && MCHBurstActionPolicy.ShouldUseWildfireAroundFullMetal(
					IsLastGCD(false, FullMetalFieldPvE),
					ShouldRecoverLostFullMetalBurst,
					WeaponRemain <= WildfireLateWeaveWindow,
					HasHeatForHypercharge))
				{
					if (WildfirePvE.CanUse(out act, skipTTKCheck: true))
					{
						if (WildfireResolvedTargetAllowed)
						{
							return true;
						}
					}
				}
			}
			if (!FullMetalFieldPvE.EnoughLevel)
			{
				if (HasHeatForHypercharge && ToolChargeSoon(out _) && !LowLevelHyperCheck)
				{
					if (WeaponRemain < (GCDTime(1) / 2))
					{
						if (WildfirePvE.CanUse(out act, skipTTKCheck: true))
						{
							if (WildfireResolvedTargetAllowed)
							{
								return true;
							}
						}
					}
				}
			}
		}

		// Queen outranks the charge actions for a weave slot. UseQueen returns false unless the
		// deploy decision already says yes, so this cannot deploy early - it only stops a ready
		// Queen from queueing behind Double Check and Checkmate, which have three charges each and
		// are refunded 15s per Blazing Shot, and so claim nearly every weave. That delay is not
		// free: the gauge keeps generating while the Queen waits, and any tool landing in the gap
		// is lost outright. Observed at 17:5x - gauge hit 100 at 377.3s, the Queen did not reach a
		// slot until 380.1s, and the Chain Saw at 379.7s overcapped for a full 20 Battery.
		// A displaced charge is at most 180 potency and has two more charges behind it; the Queen
		// it was delaying is 1184-2368.
		if (!HoldQueenForWildfireWeave && UseQueen(out act, nextGCD))
		{
			return true;
		}

		// Keep setup actions and charge pairs from becoming double/triple weaves.
		// LastAction resets on the next GCD, unlike the persistent LastAbility value.
		var canUseChargeAction = MCHBurstActionPolicy.ShouldUseChargeAction(
			IsLastAction(false, WildfirePvE, HyperchargePvE, ReassemblePvE,
				CheckmatePvE, RicochetPvE, DoubleCheckPvE, GaussRoundPvE));

		// Start Ricochet/Gauss cooldowns rolling after a released Wildfire gets its weave.
		if (canUseChargeAction && !RicochetPvE.Cooldown.IsCoolingDown)
		{
			if (CheckmatePvE.EnoughLevel && CheckmatePvE.CanUse(out act))
			{
				return true;
			}
			if (!CheckmatePvE.EnoughLevel && RicochetPvE.CanUse(out act))
			{
				return true;
			}
		}
		if (canUseChargeAction && !GaussRoundPvE.Cooldown.IsCoolingDown)
		{
			if (DoubleCheckPvE.EnoughLevel && DoubleCheckPvE.CanUse(out act))
			{
				return true;
			}
			if (!DoubleCheckPvE.EnoughLevel && GaussRoundPvE.CanUse(out act))
			{
				return true;
			}
		}

		// Use Hypercharge if wildfire will not be up in 30 seconds or if you hit 100 heat
		if ((!ShouldHoldFlexibleResources || Heat == 100) && !LowLevelHyperCheck && !HasReassembled
			&& (!WildfirePvE.Cooldown.WillHaveOneCharge(30) || ShouldRecoverLostFullMetalBurst || (Heat == 100) || FinalKillDumping))
		{
			if ((MCHBurstActionPolicy.ShouldStartFlexibleHypercharge(LiveComboTime, GCDTime(5)) || FinalKillDumping)
				&& ToolChargeSoon(out act))
			{
				return true;
			}
		}

		// Decide which oGCD to use based on which has more RecastTimeElapsed
		var whichToUse = RicochetPvE.EnoughLevel switch
		{
			true when RicochetPvE.Cooldown.RecastTimeElapsed > GaussRoundPvE.Cooldown.RecastTimeElapsed => "Ricochet",
			true when GaussRoundPvE.Cooldown.RecastTimeElapsed > RicochetPvE.Cooldown.RecastTimeElapsed => "GaussRound",
			true => "Ricochet", // Default to Ricochet if equal
			_ => "GaussRound"
		};

		// Charges are spent, not pooled at the cap: pooling idled them through every downtime and Blazing Shot refund
		// (10-21 FRU: 88 Double Check/Checkmate in P1-P3 vs 100-103 for top MCH; FightSim +1.7..+2.5% on six pulls).
		if (canUseChargeAction
			&& (!FullMetalFieldPvE.EnoughLevel || (FullMetalFieldPvE.EnoughLevel && !nextGCD.IsTheSameTo(false, FullMetalFieldPvE))))
		{
			switch (whichToUse)
			{
				case "Ricochet":
					if (CheckmatePvE.EnoughLevel && CheckmatePvE.CanUse(out act, usedUp: true))
					{
						return true;
					}
					if (!CheckmatePvE.EnoughLevel && RicochetPvE.CanUse(out act, usedUp: true))
					{
						return true;
					}
					break;
				case "GaussRound":
					if (DoubleCheckPvE.EnoughLevel && DoubleCheckPvE.CanUse(out act, usedUp: true))
					{
						return true;
					}
					if (!DoubleCheckPvE.EnoughLevel && GaussRoundPvE.CanUse(out act, usedUp: true))
					{
						return true;
					}
					break;
			}
		}

		return base.AttackAbility(nextGCD, out act);
	}
	#endregion

	#region GCD Logic
	protected override bool GeneralGCD(out IAction? act)
	{
		if (StatusHelper.PlayerWillStatusEnd(3, true, StatusID.FullMetalMachinist)
			&& FullMetalFieldPvE.CanUse(out act, skipTTKCheck: true))
		{
			return true;
		}

		// On FRU's two-boss return, consume Reassemble on cleave before a single-target tool steals it.
		if (HasReassembled && !IsOverheated && DataCenter.IsInFRU
			&& (CurrentTarget ?? HostileTarget) is { BaseId: 0x45A9 or 0x45AB })
		{
			if (ExcavatorPvE.CanUse(out act, skipTTKCheck: true) && ExcavatorPvE.Target.AffectedTargets.Length >= 2) return true;
			if (ChainSawPvE.CanUse(out act) && ChainSawPvE.Target.AffectedTargets.Length >= 2) return true;
		}

		// Once Reassemble is spent, consume it on a usable tool before combo preservation can steal it.
		IAction? reassembledAction = null;
		var reassembledTool = MCHBurstActionPolicy.SelectReassembledTool(HasReassembled, IsOverheated,
			tool => (ActionID)tool switch
			{
				ActionID.AirAnchorPvE => HotShotMasteryTrait.EnoughLevel && AirAnchorPvE.CanUse(out reassembledAction),
				ActionID.DrillPvE => DrillPvE.CanUse(out reassembledAction, usedUp: true),
				ActionID.ExcavatorPvE => ExcavatorPvE.CanUse(out reassembledAction, skipTTKCheck: true),
				ActionID.ChainSawPvE => ChainSawPvE.CanUse(out reassembledAction),
				_ => false,
			});
		if (reassembledTool != 0)
		{
			act = reassembledAction;
			return true;
		}

		// ensure combo is not broken, okay to drop during overheat
		if (IsLastComboAction(true, SlugShotPvE) && LiveComboTime >= GCDTime(1) && LiveComboTime <= GCDTime(2) && !IsOverheated)
		{
			// 3
			if (HeatedCleanShotPvE.EnoughLevel && HeatedCleanShotPvE.CanUse(out act))
			{
				return true;
			}
			if (!HeatedCleanShotPvE.EnoughLevel && CleanShotPvE.CanUse(out act))
			{
				return true;
			}
		}

		// ensure combo is not broken, okay to drop during overheat
		if (IsLastComboAction(true, SplitShotPvE) && LiveComboTime >= GCDTime(1) && LiveComboTime <= GCDTime(2) && !IsOverheated)
		{
			// 2
			if (HeatedSlugShotPvE.EnoughLevel && HeatedSlugShotPvE.CanUse(out act))
			{
				return true;
			}
			if (!HeatedSlugShotPvE.Info.EnoughLevelAndQuest() && SlugShotPvE.CanUse(out act))
			{
				return true;
			}
		}

		// Overheated AOE
		// Before level 92, Gauss Round is single-target, reducing the lost refund value.
		if (AutoCrossbowPvE.CanUse(out act) && AutoCrossbowPvE.Target.AffectedTargets.Length
			>= MCHBurstActionPolicy.AutoCrossbowTargetCount(DoubleCheckPvE.EnoughLevel && CheckmatePvE.EnoughLevel))
		{
			return true;
		}

		// Overheated ST
		if (BlazingShotPvE.EnoughLevel && BlazingShotPvE.CanUse(out act))
		{
			return true;
		}
		if (!BlazingShotPvE.EnoughLevel && HeatBlastPvE.CanUse(out act))
		{
			return true;
		}

		// Only for the moment before Overheated shows. LastAction outlives a boss leaving, and the charge abilities wait on it
		// too: with no time limit here, a Hypercharge just before a jump left nothing to press when the boss came back.
		if (IsLastAction(false, HyperchargePvE) && HeatBlastPvE.Info.EnoughLevelAndQuest()
			&& HyperchargePvE.Cooldown.IsCoolingDown && !HyperchargePvE.Cooldown.ElapsedAfter(3f))
		{
			return base.GeneralGCD(out act);
		}

		// Drill AOE
		if ((BioMove || (!IsMoving && !BioMove)) && BioblasterPvE.CanUse(out act, usedUp: true))
		{
			return true;
		}

		// ST Big GCDs
		if (HotShotMasteryTrait.EnoughLevel && !ShouldHoldTool(AirAnchorPvE) && AirAnchorPvE.CanUse(out act))
		{
			return true;
		}

		// for opener: only use the first charge of Drill after AirAnchor when there are two
		if (!ShouldHoldTool(DrillPvE) && DrillPvE.CanUse(out act, usedUp: false))
		{
			return true;
		}

		if (!HotShotMasteryTrait.EnoughLevel && HotShotPvE.CanUse(out act))
		{
			return true;
		}

		// Use the combo finisher on sight unless holding it lands a scheduled Queen exactly. This
		// used to be unconditional, which also made the ExcavatorReady expiry check further down
		// unreachable - the delay mechanism was written and then defeated by this call.
		if (!ShouldHoldExcavatorForBattery && ExcavatorPvE.CanUse(out act, skipTTKCheck: true))
		{
			return true;
		}

		// ChainSaw is always used after Drill
		if (!ShouldHoldTool(ChainSawPvE) && ChainSawPvE.CanUse(out act))
		{
			return true;
		}

		if (ShouldUseFullMetalField
			&& !AirAnchorPvE.CanUse(out _) && !ChainSawPvE.CanUse(out _) && !ExcavatorPvE.CanUse(out _) && !HasExcavatorReady
			&& !IsLastGCD(false, ChainSawPvE) && DrillPvE.Cooldown.CurrentCharges < 2 && (!WildfirePvE.Cooldown.IsCoolingDown || IsLastAction(false, WildfirePvE) || FullMetalFieldWithoutWildfire))
		{
			if (FullMetalFieldPvE.CanUse(out act, skipTTKCheck: true))
			{
				return true;
			}
		}

		if (!ShouldHoldFlexibleResources && !ShouldHoldTool(DrillPvE) && DrillPvE.CanUse(out act, usedUp: true))
		{
			return true;
		}

		if (StatusHelper.PlayerWillStatusEnd(3, true, StatusID.ExcavatorReady))
		{
			if (ExcavatorPvE.CanUse(out act, skipTTKCheck: true))
			{
				return true;
			}
		}

		// 1 AOE
		if (!IsOverheated)
		{
			if (ScattergunPvE.EnoughLevel)
			{
				if (ScattergunPvE.CanUse(out act))
				{
					return true;
				}
			}
			if (!ScattergunPvE.EnoughLevel)
			{
				if (SpreadShotPvE.CanUse(out act))
				{
					return true;
				}
			}
		}

		// 3 ST
		if (HeatedCleanShotPvE.EnoughLevel && HeatedCleanShotPvE.CanUse(out act))
		{
			return true;
		}
		if (!HeatedCleanShotPvE.EnoughLevel && CleanShotPvE.CanUse(out act))
		{
			return true;
		}
		// 2 ST
		if (HeatedSlugShotPvE.EnoughLevel && HeatedSlugShotPvE.CanUse(out act))
		{
			return true;
		}
		if (!HeatedSlugShotPvE.Info.EnoughLevelAndQuest() && SlugShotPvE.CanUse(out act))
		{
			return true;
		}
		// 1 ST
		if (HeatedSplitShotPvE.EnoughLevel && HeatedSplitShotPvE.CanUse(out act))
		{
			return true;
		}
		if (!HeatedSplitShotPvE.Info.EnoughLevelAndQuest() && SplitShotPvE.CanUse(out act))
		{
			return true;
		}

		return base.GeneralGCD(out act);
	}
	#endregion

	/// <summary>A tool returning within this many seconds holds Hypercharge back.</summary>
	protected virtual float ToolRestSeconds => 8f;

	// Logic for Hypercharge
	private bool ToolChargeSoon(out IAction? act)
	{
		if (!ShouldUseHypercharge || ToolChargeWithinRestWindow)
		{
			act = null;
			return false;
		}

		return HyperchargePvE.CanUse(out act, skipTTKCheck: true);
	}
}

internal static class MCHMitigationPolicy
{
	internal static bool ShouldUseTactician(bool restrictOverlap, bool dismantleActive)
		=> !restrictOverlap || !dismantleActive;

	internal static bool ShouldUseDismantle(bool restrictOverlap, bool rangedMitigationActive)
		=> !restrictOverlap || !rangedMitigationActive;
}

internal static class MCHBurstActionPolicy
{
	internal static uint SelectReassembledTool(bool hasReassembled, bool isOverheated, Func<uint, bool> canUse)
	{
		if (!hasReassembled || isOverheated) return 0;
		if (canUse((uint)ActionID.AirAnchorPvE)) return (uint)ActionID.AirAnchorPvE;
		if (canUse((uint)ActionID.DrillPvE)) return (uint)ActionID.DrillPvE;
		if (canUse((uint)ActionID.ExcavatorPvE)) return (uint)ActionID.ExcavatorPvE;
		if (canUse((uint)ActionID.ChainSawPvE)) return (uint)ActionID.ChainSawPvE;
		return 0;
	}

	internal static bool ShouldProtectTool(bool enabled, bool learned, bool chargeReadySoon)
		=> enabled && learned && chargeReadySoon;

	internal static int AutoCrossbowTargetCount(bool upgradedShots) => upgradedShots ? 6 : 3;

	internal static bool ShouldUseWildfireAroundFullMetal(
		bool lastGcdWasFullMetal,
		bool recoverLostFullMetalBurst, bool lateWeave, bool hasHeatForWildfire)
		=> lateWeave && hasHeatForWildfire
			&& (lastGcdWasFullMetal || recoverLostFullMetalBurst);

	internal static bool ShouldDumpHeatBeforeDowntime(
		bool enabled,
		bool downtimeSoon,
		bool hasWildfire,
		bool isOverheated,
		bool hasHeatResource,
		bool isPreBurst,
		float wildfireReadyIn,
		float downtimeIn,
		bool holdFlexibleResources)
		=> enabled && downtimeSoon && !hasWildfire && !isOverheated
			&& hasHeatResource
			&& !(isPreBurst && wildfireReadyIn <= downtimeIn)
			&& !holdFlexibleResources;

	internal static bool ShouldForceCappedHypercharge(
		bool heatCapped, bool hasWildfire, bool hasFullMetalMachinist)
		=> heatCapped && !(hasWildfire && hasFullMetalMachinist);

	internal static bool ShouldStartWildfireHypercharge(bool hasWildfire, bool hasFullMetalMachinist)
		=> hasWildfire && !hasFullMetalMachinist;

	internal static bool ShouldSpendReassembleOnDrill(bool chargesCapped, bool spendRemainingCharge, bool nextGcdIsDrill)
		=> (chargesCapped || spendRemainingCharge) && nextGcdIsDrill;

	internal static bool ShouldUseChargeAction(bool lastActionBlocksCharge)
		=> !lastActionBlocksCharge;

	internal static bool ShouldStartFlexibleHypercharge(float liveComboTime, float safetyWindow)
		=> liveComboTime <= 0f || liveComboTime > safetyWindow;
}

internal static class MCHBatteryPolicy
{
	/// <summary>
	/// The largest SINGLE imminent Battery gain, not the sum of everything within a couple of
	/// GCDs. Callers use this to answer "will the gauge cap before I can deploy?", and that
	/// question is about the next generator only - the ones after it are each preceded by another
	/// chance to deploy, so folding them in claims an overcap that cannot happen.
	///
	/// Summing them cost real Queens: at 50 Battery with Chain Saw and Air Anchor both near, the
	/// old sum read 110 and force-deployed a 50-Battery Queen, while the gauge actually climbed
	/// +20/+20/+10 over the next twelve seconds and reached exactly 100.
	///
	/// Excavator is also counted once. It used to arrive both bundled into chainSawGain (40 =
	/// Chain Saw plus the Excavator it grants) and again through excavatorReady.
	/// </summary>
	internal static int ProjectedBatteryGain(
		bool tenBatteryGcdNext,
		bool airAnchorSoon,
		int chainSawGain,
		bool excavatorReady)
		=> Math.Max(
			Math.Max(tenBatteryGcdNext ? 10 : 0, airAnchorSoon ? 20 : 0),
			Math.Max(chainSawGain, excavatorReady ? 20 : 0));

	internal static bool WouldOvercap(int battery, int projectedBatteryGain)
		=> projectedBatteryGain > 0 && battery + projectedBatteryGain > 100;

	internal static bool ShouldDeployQueen(
		byte battery,
		int projectedBatteryGain,
		bool queenHeld,
		bool burstWindow,
		bool openerRelease)
	{
		if (battery < 50) return false;
		if (WouldOvercap(battery, projectedBatteryGain)) return true;
		if (queenHeld) return false;
		return openerRelease || burstWindow || battery >= 90;
	}
}
