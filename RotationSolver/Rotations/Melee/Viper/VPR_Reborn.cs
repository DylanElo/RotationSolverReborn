namespace RotationSolver.Rotations.Melee.Viper;

[Rotation("Reborn", CombatType.PvE, GameVersion = "7.58", RotationType = RotationType.Reborn)]
[SourceCode(Path = "main/Rotations/Melee/Viper/VPR_Reborn.cs")]

public class VPR_Reborn : ViperRotation
{
	#region Config Options

	[RotationConfig(CombatType.PvE, Name = "Hold one charge of Uncoiled Fury after burst for movement")]
	public bool BurstUncoiledFuryHold { get; set; } = true;

	[RotationConfig(CombatType.PvE, Name = "Use up all charges of Uncoiled Fury if you have used Tincture/Gemdraught (Overrides next option)")]
	public bool MedicineUncoiledFury { get; set; } = true;

	[RotationConfig(CombatType.PvE, Name = "Allow Uncoiled Fury and Writhing Snap to overwrite oGCDs when at range")]
	public bool UFGhosting { get; set; } = true;

	[Range(1, 3, ConfigUnitType.None, 1)]
	[RotationConfig(CombatType.PvE, Name = "How many charges of Uncoiled Fury needs to be at before be used inside of melee (Ignores burst, leave at 3 to hold charges for out of melee uptime or burst only)")]
	public int MaxUncoiledStacksUser { get; set; } = 3;

	[Range(1, 30, ConfigUnitType.None, 1)]
	[RotationConfig(CombatType.PvE, Name = "How long on the status time for Swift needs to be to allow reawaken use (setting this too low can lead to dropping buff)")]
	public int SwiftTimer { get; set; } = 10;

	[Range(1, 30, ConfigUnitType.None, 1)]
	[RotationConfig(CombatType.PvE, Name = "How long on the status time for Hunt needs to be to allow reawaken use (setting this too low can lead to dropping buff)")]
	public int HuntersTimer { get; set; } = 10;

	[Range(0, 120, ConfigUnitType.None, 5)]
	[RotationConfig(CombatType.PvE, Name = "How long has to pass on Serpents Ire's cooldown before the rotation starts pooling gauge for burst. Leave this alone if you dont know what youre doing. (Will still use Reawaken if you reach cap regardless of timer)")]
	public int ReawakenDelayTimer { get; set; } = 75;

	[RotationConfig(CombatType.PvE, Name = "Experimental Pot Usage(used up to 5 seconds before SerpentsIre comes off cooldown)")]
	public bool BurstMed { get; set; } = false;

	[RotationConfig(CombatType.PvE, Name = "Restrict GCD use if Serpent's Tail, Twinblood, or Twinfang oGCDs can be used")]
	public bool AbilityPrio2 { get; set; } = true;
	#endregion

	#region Tracking Properties
	// 0 = none, 1 = Hunter's Coil, 2 = Swiftskin's Coil.
	// Locks in the position-based Coil choice so the predicted positional doesn't flip while the player repositions.
	private int _coilChoice = 0;

	public override void DisplayRotationStatus()
	{
		ImGui.Text($"No Last Combo Action: {IsNoActionCombo()}");
		ImGui.Text($"Locked Coil Choice: {(_coilChoice == 1 ? "Hunter's Coil" : _coilChoice == 2 ? "Swiftskin's Coil" : "None")}");
	}
	#endregion

	#region Additional oGCD Logic
	[RotationDesc]
	protected override bool EmergencyAbility(IAction nextGCD, out IAction? act)
	{
		//Reawaken Combo
		if (HasReawakenedActive)
		{
			if (FourthLegacyPvE.CanUse(out act))
			{
				return true;
			}

			if (ThirdLegacyPvE.CanUse(out act))
			{
				return true;
			}

			if (SecondLegacyPvE.CanUse(out act))
			{
				return true;
			}

			if (FirstLegacyPvE.CanUse(out act))
			{
				return true;
			}
		}

		// Uncoiled Fury Combo
		switch ((HasPoisedFang, HasPoisedBlood))
		{
			case (true, _):
			if (UncoiledTwinfangPvE.CanUse(out act))
			{
				return true;
			}

			break;
			case (_, true):
			if (UncoiledTwinbloodPvE.CanUse(out act))
			{
				return true;
			}

			break;
			case (false, false):
			if (TimeSinceLastAction.TotalSeconds < 2)
			{
				break;
			}

			if (UncoiledTwinfangPvE.CanUse(out act))
			{
				return true;
			}

			if (UncoiledTwinbloodPvE.CanUse(out act))
			{
				return true;
			}

			break;
		}

		// AOE Dread Combo
		switch ((HasFellHuntersVenom, HasFellSkinsVenom))
		{
			case (true, _):
			if (TwinfangThreshPvE.CanUse(out act))
			{
				return true;
			}

			break;
			case (_, true):
			if (TwinbloodThreshPvE.CanUse(out act))
			{
				return true;
			}

			break;
			case (false, false):
			if (TimeSinceLastAction.TotalSeconds < 2)
			{
				break;
			}

			if (TwinfangThreshPvE.CanUse(out act))
			{
				return true;
			}

			if (TwinbloodThreshPvE.CanUse(out act))
			{
				return true;
			}

			break;
		}

		// Single Target Dread Combo
		switch ((HasHunterVenom, HasSwiftVenom))
		{
			case (true, _):
			if (TwinfangBitePvE.CanUse(out act))
			{
				return true;
			}

			break;
			case (_, true):
			if (TwinbloodBitePvE.CanUse(out act))
			{
				return true;
			}

			break;
			case (false, false):
			if (TimeSinceLastAction.TotalSeconds < 2)
			{
				break;
			}

			if (TwinfangBitePvE.CanUse(out act))
			{
				return true;
			}

			if (TwinbloodBitePvE.CanUse(out act))
			{
				return true;
			}

			break;
		}

		////Serpent Combo oGCDs
		if (LastLashPvE.CanUse(out act))
		{
			return true;
		}

		if (DeathRattlePvE.CanUse(out act))
		{
			return true;
		}

		// Use burst medicine if cooldown for Serpents Ire has elapsed sufficiently
		if (AllowBurstMedicine && InCombat && NoAbilityReady && BurstMed && SerpentsIrePvE.EnoughLevel && SerpentsIrePvE.Cooldown.ElapsedAfter(115)
			&& UseBurstMedicine(out act))
		{
			return true;
		}

		return base.EmergencyAbility(nextGCD, out act);
	}

	[RotationDesc]
	protected override bool MoveForwardAbility(IAction nextGCD, out IAction? act)
	{
		if (SlitherPvE.CanUse(out act))
		{
			return true;
		}
		return base.MoveForwardAbility(nextGCD, out act);
	}

	[RotationDesc]
	protected override bool HealSingleAbility(IAction nextGCD, out IAction? act)
	{
		if (NoAbilityReady && SecondWindPvE.CanUse(out act))
		{
			return true;
		}

		if (NoAbilityReady && BloodbathPvE.CanUse(out act))
		{
			return true;
		}

		return base.HealSingleAbility(nextGCD, out act);
	}

	[RotationDesc]
	protected sealed override bool DefenseAreaAbility(IAction nextGCD, out IAction? act)
	{
		if (NoAbilityReady && FeintPvE.CanUse(out act))
		{
			return true;
		}

		return base.DefenseAreaAbility(nextGCD, out act);
	}

	[RotationDesc]
	protected sealed override bool AntiKnockbackAbility(IAction nextGCD, out IAction? act)
	{
		if (NoAbilityReady && ArmsLengthPvE.CanUse(out act))
		{
			return true;
		}

		return base.AntiKnockbackAbility(nextGCD, out act);
	}

	[RotationDesc]
	protected sealed override bool InterruptAbility(IAction nextGCD, out IAction? act)
	{
		if (NoAbilityReady && LegSweepPvE.CanUse(out act))
		{
			return true;
		}

		return base.InterruptAbility(nextGCD, out act);
	}
	#endregion

	protected virtual bool AllowSerpentsIre => RattlingCoilStacks < MaxRattling;
	protected virtual bool AllowViceCombo => RattlingCoilStacks < MaxRattling;
	protected virtual bool AllowReawaken => LiveComboTime > GCDTime(6)
		&& ((SerpentsIrePvE.EnoughLevel && (!SerpentsIrePvE.Cooldown.ElapsedAfter(ReawakenDelayTimer) || SerpentOffering == 100)) || !SerpentsIrePvE.EnoughLevel)
		&& SwiftTime > SwiftTimer && HuntersTime > HuntersTimer;
	protected virtual bool AllowUncoiledFury => true;
	protected virtual bool PreferUncoiledFury => false;
	protected virtual bool SpendFuryBeforeFreeReawaken => false;
	protected virtual bool AllowBurstMedicine => true;

	protected virtual bool TryUseReawaken(out IAction? act)
	{
		act = null;
		return AllowReawaken && IsBurst && ReawakenPvE.CanUse(out act, skipComboCheck: true);
	}

	protected virtual bool TryUseUncoiledFury(out IAction? act, bool preferred = false)
	{
		act = null;
		return (!preferred || PreferUncoiledFury) && AllowUncoiledFury && UncoiledFuryPvE.CanUse(out act, usedUp: true);
	}

	protected virtual bool TryUseViceCombo(bool aoe, out IAction? act)
	{
		act = null;
		return AllowViceCombo && (aoe ? VicepitPvE : VicewinderPvE).CanUse(out act, usedUp: true);
	}

	#region oGCD Logic

	protected override bool AttackAbility(IAction nextGCD, out IAction? act)
	{
		if (IsBurst && AllowSerpentsIre)
		{
			if (!SerpentsLineageTrait.EnoughLevel)
			{
				if (SerpentsIrePvE.CanUse(out act))
				{
					return true;
				}
			}

			if (SerpentsLineageTrait.EnoughLevel && ReawakenPvE.IsEnabled)
			{
				if (SerpentsIrePvE.CanUse(out act))
				{
					return true;
				}
			}
		}

		return base.AttackAbility(nextGCD, out act);
	}
	#endregion

	#region GCD Logic
	private bool _followupHeldThisSelection;
	private long _followupGcdBoundary = -1;
	private double _followupDeadline = double.NaN;
	private uint _followupAcceptedAction;

	protected override void BeginGcdSelection()
	{
		base.BeginGcdSelection();
		_followupHeldThisSelection = false;
		var boundary = DataCenter.Weaves.GcdReceiptBoundary;
		if (_followupGcdBoundary != boundary || NoAbilityReady || !DataCenter.InCombat || !DataCenter.State || !AbilityPrio2)
		{
			_followupGcdBoundary = boundary;
			_followupDeadline = double.NaN;
			_followupAcceptedAction = 0;
		}
		// Only actual native attempts are observations. Repeated CanUse or target changes
		// are not attempts, and must not renew this lease.
		if (DataCenter.Weaves.LastUseObservation is { } last && last.GcdBoundary == boundary
			&& IsFollowupAction((ActionID)last.ActionId))
		{
			if (last.Accepted) _followupAcceptedAction = last.ActionId;
			else if (_followupAcceptedAction == last.ActionId) _followupAcceptedAction = 0; // refused by the server afterwards
		}
	}

	private static bool IsFollowupAction(ActionID action)
		=> action is ActionID.DeathRattlePvE or ActionID.LastLashPvE
			or ActionID.FirstLegacyPvE or ActionID.SecondLegacyPvE or ActionID.ThirdLegacyPvE or ActionID.FourthLegacyPvE
			or ActionID.TwinfangBitePvE or ActionID.TwinbloodBitePvE or ActionID.TwinfangThreshPvE or ActionID.TwinbloodThreshPvE
			or ActionID.UncoiledTwinfangPvE or ActionID.UncoiledTwinbloodPvE;

	protected override bool TryRecoverVoluntaryGcdHold(IAction? selectedAbility, out IAction? gcd)
	{
		gcd = null;
		if (!_followupHeldThisSelection || NoAbilityReady || !DataCenter.InCombat || !DataCenter.State || DataCenter.IsPvP
			|| WaitingForActionUpdate || DataCenter.MergedStatus.HasFlag(AutoStatus.NoCasting))
			return false;

		var selected = selectedAbility?.AdjustedID ?? 0;
		var blocked = selectedAbility != null && DataCenter.IsBlockedByWeaveLimit(selectedAbility);
		var followup = selectedAbility != null && IsFollowupAction((ActionID)selected);
		var awaiting = followup && DataCenter.Weaves.IsAwaitingReceipt(selected);
		var alreadyAccepted = followup && (_followupAcceptedAction == selected
			|| DataCenter.Weaves.HasConfirmedAfterCurrentGcd(selected));
		var full = DataCenter.NonUtilityWeaveBlocked;
		if (DataCenter.DefaultGCDRemain <= 0 && DataCenter.AllHostileTargets.Count > 0
			&& double.IsNaN(_followupDeadline))
		{
			var observedGcd = DataCenter.DefaultGCDTotal;
			// A single nominal weave (~0.6s) plus a short receipt/status margin.
			// This is a strict overdue-GCD ceiling, not a latency guarantee.
			_followupDeadline = DataCenter.WeaveObservationTime
				+ (float.IsFinite(observedGcd) && observedGcd > 0 ? Math.Min(observedGcd, 0.9f) : 0);
		}
		var expired = DataCenter.WeaveObservationTime >= _followupDeadline;
		// Do not preempt an actual command or duty ability with this job-specific recovery, but do not wait on one the game keeps refusing.
		if (selectedAbility != null && !followup && !blocked && !expired)
			return false;
		// Preserve actual legal follow-ups within the bounded late-weave opportunity.
		// A repeated unresolved native attempt cannot renew the deadline.
		if (followup && !full && !blocked && !awaiting && !alreadyAccepted && !expired)
			return false;

		if (!full && !expired)
			return blocked || awaiting || alreadyAccepted; // suppress duplicates, not the underlying receipt

		// Only the VPR tail was voluntarily withheld. Restore GCD selection overrides
		// without rescanning the actual ability or re-running the common GCD pipeline.
		IBaseAction.ResetOverrides();
		IBaseAction.IgnoreClipping = true;
		if (SelectGcdWithoutPendingHold(out var candidate) && candidate != null
			&& !DataCenter.IsBlockedByWeaveLimit(candidate))
		{
			gcd = candidate;
			return true;
		}
		// No legal GCD (e.g. target loss or external hold). Never fabricate a GCD.
		return blocked || awaiting || alreadyAccepted;
	}

	protected override bool GeneralGCD(out IAction? act)
	{
		// A pending follow-up must not hold the next GCD if the shared budget cannot admit it.
		if (AbilityPrio2 && !DataCenter.NonUtilityWeaveBlocked && !NoAbilityReady)
		{
			if ((UFGhosting || (!UFGhosting && NoAbilityReady)) && !HasHostilesInRange && TryUseUncoiledFury(out act))
			{
				return true;
			}

			if ((UFGhosting || (!UFGhosting && NoAbilityReady)) && !HasHostilesInRange && WrithingSnapPvE.CanUse(out act))
			{
				return true;
			}

			_followupHeldThisSelection = true;
			return base.GeneralGCD(out act);
		}
		return SelectGcdWithoutPendingHold(out act);
	}

	private bool SelectGcdWithoutPendingHold(out IAction? act)
	{
		////Reawaken Combo
		if (OuroborosPvE.CanUse(out act))
		{
			return true;
		}

		if (FourthGenerationPvE.CanUse(out act))
		{
			return true;
		}

		if (ThirdGenerationPvE.CanUse(out act))
		{
			return true;
		}

		if (SecondGenerationPvE.CanUse(out act))
		{
			return true;
		}

		if (FirstGenerationPvE.CanUse(out act))
		{
			return true;
		}

		if (TryUseReawaken(out act)) return true;

		if (NoAbilityReady && (!HasReadyToReawaken || SpendFuryBeforeFreeReawaken)
			&& !WillSwiftEnd && !WillHunterEnd && TryUseUncoiledFury(out act, preferred: true))
		{
			return true;
		}

		if (LiveComboTime > GCDTime(1) && !WillSwiftEnd && !WillHunterEnd)
		{
			// Uncoiled Fury Overcap protection
			var isTargetBoss = CurrentTarget?.IsBossFromTTK() ?? false;
			var isTargetDying = CurrentTarget?.IsDying() ?? false;
			if ((MaxRattling == RattlingCoilStacks || RattlingCoilStacks >= MaxUncoiledStacksUser || (isTargetBoss && isTargetDying && RattlingCoilStacks > 0)) && (!HasReadyToReawaken || SpendFuryBeforeFreeReawaken) && NoAbilityReady)
			{
				if (TryUseUncoiledFury(out act))
				{
					return true;
				}
			}

			if (MedicineUncoiledFury && StatusHelper.PlayerHasStatus(true, StatusID.Medicated) && (!HasReadyToReawaken || SpendFuryBeforeFreeReawaken) && NoAbilityReady)
			{
				if (TryUseUncoiledFury(out act))
				{
					return true;
				}
			}

			if ((RattlingCoilStacks > 1
				|| !BurstUncoiledFuryHold)
				&& SerpentsIrePvE.Cooldown.JustUsedAfter(30)
				&& (!HasReadyToReawaken || SpendFuryBeforeFreeReawaken)
				&& NoAbilityReady)
			{
				if (TryUseUncoiledFury(out act))
				{
					return true;
				}
			}
		}

		////AOE Dread Combo
		if (PitActive)
		{
			if (HasHunterAndSwift)
			{
				if (WillSwiftEnd)
				{
					if (SwiftskinsDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
					{
						return true;
					}
				}

				if (WillHunterEnd)
				{
					if (HuntersDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
					{
						return true;
					}
				}

				switch (HunterOrSwiftEndsFirst)
				{
					case "Hunter":
					if (HuntersDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
					{
						return true;
					}

					break;
					case "Swift":
					if (SwiftskinsDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
					{
						return true;
					}

					break;
					case "Equal":
					case null:
					default:
					if (HuntersDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
					{
						return true;
					}

					if (SwiftskinsDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
					{
						return true;
					}

					break;
				}
			}
			if (!HasHunterAndSwift)
			{
				if (!IsSwift)
				{
					if (SwiftskinsDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
					{
						return true;
					}
				}

				if (!IsHunter)
				{
					if (HuntersDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
					{
						return true;
					}
				}
			}
		}

		if (!PitActive)
		{
			if (SwiftskinsDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
			{
				return true;
			}

			if (HuntersDenPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true))
			{
				return true;
			}
		}

		if (LiveComboTime > GCDTime(3) && IsSwift && VicepitPvE.Cooldown.CurrentCharges > 0)
		{
			if (VicepitPvE.Cooldown.CurrentCharges == 1 && VicepitPvE.Cooldown.RecastTimeRemainOneCharge < 10)
			{
				if (TryUseViceCombo(true, out act))
				{
					return true;
				}
			}
			if (TryUseViceCombo(true, out act))
			{
				return true;
			}
		}

		//AOE Serpent Combo
		// aoe 3
		switch ((HasGrimHunter, HasGrimSkin))
		{
			case (true, _):
			if (JaggedMawPvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
			{
				return true;
			}

			break;
			case (_, true):
			if (BloodiedMawPvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
			{
				return true;
			}

			break;
			case (false, false):
			if (JaggedMawPvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
			{
				return true;
			}

			if (BloodiedMawPvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
			{
				return true;
			}

			break;
		}

		// aoe 2
		if (SwiftskinsBitePvE.EnoughLevel)
		{
			if (HasHunterAndSwift)
			{
				switch (HunterOrSwiftEndsFirst)
				{
					case "Hunter":
					if (HuntersBitePvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
					{
						return true;
					}

					break;
					case "Swift":
					if (SwiftskinsBitePvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
					{
						return true;
					}

					break;
					case "Equal":
					case null:
					default:
					if (SwiftskinsBitePvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
					{
						return true;
					}

					break;
				}
			}

			if (!HasHunterAndSwift)
			{
				if (!IsHunter && !IsSwift)
				{
					if (SwiftskinsBitePvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
					{
						return true;
					}
				}

				if (!IsSwift)
				{
					if (SwiftskinsBitePvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
					{
						return true;
					}
				}

				if (!IsHunter)
				{
					if (HuntersBitePvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
					{
						return true;
					}
				}
			}
		}
		if (!SwiftskinsBitePvE.EnoughLevel)
		{
			if (HuntersBitePvE.CanUse(out act, skipAoeCheck: true, skipStatusProvideCheck: true, skipComboCheck: true))
			{
				return true;
			}
		}

		// aoe 1
		if (!FlankstingStrikePvE.EnoughLevel || IsNoActionCombo() || IsLastComboAction(ActionID.FlankstingStrikePvE, ActionID.FlanksbaneFangPvE, ActionID.HindstingStrikePvE, ActionID.HindsbaneFangPvE, ActionID.JaggedMawPvE, ActionID.BloodiedMawPvE)
			|| (!JaggedMawPvE.EnoughLevel && IsLastComboAction(ActionID.SteelMawPvE, ActionID.ReavingMawPvE, ActionID.HuntersBitePvE, ActionID.SwiftskinsBitePvE)))
		{
			switch ((HasSteel, HasReavers))
			{
				case (true, _):
				if (SteelMawPvE.CanUse(out act))
				{
					return true;
				}

				break;
				case (_, true):
				if (ReavingMawPvE.CanUse(out act))
				{
					return true;
				}

				if (!ReavingMawPvE.EnoughLevel && SteelMawPvE.CanUse(out act, skipStatusProvideCheck: true))
				{
					return true;
				}

				break;
				case (false, false):
				if (ReavingMawPvE.CanUse(out act))
				{
					return true;
				}

				if (SteelMawPvE.CanUse(out act))
				{
					return true;
				}

				break;
			}
		}

		////Single Target Dread Combo
		// Try using Coil thats buff provided will end soon
		// then try using Coil that you can hit positional on
		// then try using Coil that will end first
		var canHunterCoil = HuntersCoilPvE.CanUse(out var hunterCoilAct, skipStatusProvideCheck: true);
		var canSwiftCoil = SwiftskinsCoilPvE.CanUse(out var swiftCoilAct, skipStatusProvideCheck: true);

		if (DreadActive)
		{
			// Clear the locked Coil choice once a Coil has actually been cast.
			if (_coilChoice != 0 && IsLastGCD(true, HuntersCoilPvE, SwiftskinsCoilPvE))
			{
				_coilChoice = 0;
			}

			if (HasHunterAndSwift)
			{
				if (WillSwiftEnd && canSwiftCoil)
				{
					act = swiftCoilAct;
					return true;
				}

				if (WillHunterEnd && canHunterCoil)
				{
					act = hunterCoilAct;
					return true;
				}

				// Honor a previously locked choice so the predicted positional doesn't change while repositioning.
				if (_coilChoice == 1 && canHunterCoil)
				{
					act = hunterCoilAct;
					return true;
				}

				if (_coilChoice == 2 && canSwiftCoil)
				{
					act = swiftCoilAct;
					return true;
				}

				if (canHunterCoil && HuntersCoilPvE.Target.Target != null && CanHitPositional(EnemyPositional.Flank, HuntersCoilPvE.Target.Target))
				{
					_coilChoice = 1;
					act = hunterCoilAct;
					return true;
				}

				if (canSwiftCoil && SwiftskinsCoilPvE.Target.Target != null && CanHitPositional(EnemyPositional.Rear, SwiftskinsCoilPvE.Target.Target))
				{
					_coilChoice = 2;
					act = swiftCoilAct;
					return true;
				}

				switch (HunterOrSwiftEndsFirst)
				{
					case "Hunter":
					if (canHunterCoil)
					{
						act = hunterCoilAct;
						return true;
					}

					break;
					case "Swift":
					if (canSwiftCoil)
					{
						act = swiftCoilAct;
						return true;
					}

					break;
					case "Equal":
					case null:
					default:
					if (canHunterCoil)
					{
						act = hunterCoilAct;
						return true;
					}

					if (canSwiftCoil)
					{
						act = swiftCoilAct;
						return true;
					}

					break;
				}
			}

			if (!HasHunterAndSwift)
			{
				if (!IsHunter && !IsSwift)
				{
					// Honor a previously locked choice so the predicted positional doesn't change while repositioning.
					if (_coilChoice == 1 && canHunterCoil)
					{
						act = hunterCoilAct;
						return true;
					}

					if (_coilChoice == 2 && canSwiftCoil)
					{
						act = swiftCoilAct;
						return true;
					}

					if (canHunterCoil && HuntersCoilPvE.Target.Target != null && CanHitPositional(EnemyPositional.Flank, HuntersCoilPvE.Target.Target))
					{
						_coilChoice = 1;
						act = hunterCoilAct;
						return true;
					}

					if (canSwiftCoil && SwiftskinsCoilPvE.Target.Target != null && CanHitPositional(EnemyPositional.Rear, SwiftskinsCoilPvE.Target.Target))
					{
						_coilChoice = 2;
						act = swiftCoilAct;
						return true;
					}

					if (canHunterCoil)
					{
						act = hunterCoilAct;
						return true;
					}

					if (canSwiftCoil)
					{
						act = swiftCoilAct;
						return true;
					}
				}

				if (!IsSwift && canSwiftCoil)
				{
					act = swiftCoilAct;
					return true;
				}

				if (!IsHunter && canHunterCoil)
				{
					act = hunterCoilAct;
					return true;
				}
			}
		}

		if (!DreadActive)
		{
			_coilChoice = 0;

			if (canHunterCoil)
			{
				act = hunterCoilAct;
				return true;
			}

			if (canSwiftCoil)
			{
				act = swiftCoilAct;
				return true;
			}
		}

		if (LiveComboTime > GCDTime(3) && IsSwift)
		{
			if (VicewinderPvE.Cooldown.CurrentCharges == 1 && VicewinderPvE.Cooldown.RecastTimeRemainOneCharge < 10)
			{
				if (TryUseViceCombo(false, out act))
				{
					return true;
				}
			}
			if (TryUseViceCombo(false, out act))
			{
				return true;
			}
		}

		//Single Target Serpent Combo
		// st 3
		switch ((HasHindstung, HasHindsbane, HasFlankstung, HasFlanksbane))
		{
			case (true, _, _, _):
			if (HindstingStrikePvE.CanUse(out act, skipStatusProvideCheck: true))
			{
				return true;
			}

			break;
			case (_, true, _, _):
			if (HindsbaneFangPvE.CanUse(out act, skipStatusProvideCheck: true))
			{
				return true;
			}

			break;
			case (_, _, true, _):
			if (FlankstingStrikePvE.CanUse(out act, skipStatusProvideCheck: true))
			{
				return true;
			}

			break;
			case (_, _, _, true):
			if (FlanksbaneFangPvE.CanUse(out act, skipStatusProvideCheck: true))
			{
				return true;
			}

			break;
			case (false, false, false, false):
			if (HindstingStrikePvE.CanUse(out act, skipStatusProvideCheck: true))
			{
				return true;
			}

			if (HindsbaneFangPvE.CanUse(out act, skipStatusProvideCheck: true))
			{
				return true;
			}

			if (FlankstingStrikePvE.CanUse(out act, skipStatusProvideCheck: true))
			{
				return true;
			}

			if (FlanksbaneFangPvE.CanUse(out act, skipStatusProvideCheck: true))
			{
				return true;
			}

			break;
		}

		// st 2
		if (SwiftskinsStingPvE.EnoughLevel)
		{
			if (HasHunterAndSwift)
			{
				if (HasHind || HasFlank)
				{
					if (HasHind)
					{
						if (SwiftskinsStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}
					}

					if (HasFlank)
					{
						if (HuntersStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}
					}
				}

				if (!HasHind && !HasFlank)
				{
					switch (HunterOrSwiftEndsFirst)
					{
						case "Hunter":
						if (HuntersStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}

						break;
						case "Swift":
						if (SwiftskinsStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}

						break;
						case "Equal":
						case null:
						default:
						if (SwiftskinsStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}

						break;
					}
				}
			}

			if (!HasHunterAndSwift)
			{
				if (HasHind || HasFlank)
				{
					if (HasHind)
					{
						if (SwiftskinsStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}
					}

					if (HasFlank)
					{
						if (HuntersStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}
					}
				}

				if (!HasHind && !HasFlank)
				{
					if (!IsHunter && !IsSwift)
					{
						if (SwiftskinsStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}
					}

					if (!IsSwift)
					{
						if (SwiftskinsStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}
					}

					if (!IsHunter)
					{
						if (HuntersStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
						{
							return true;
						}
					}
				}
			}
		}
		if (!SwiftskinsStingPvE.EnoughLevel)
		{
			if (HuntersStingPvE.CanUse(out act, skipStatusProvideCheck: true, skipComboCheck: true))
			{
				return true;
			}
		}

		// st 1
		if (!JaggedMawPvE.EnoughLevel || IsNoActionCombo() || IsLastComboAction(ActionID.FlankstingStrikePvE, ActionID.FlanksbaneFangPvE, ActionID.HindstingStrikePvE, ActionID.HindsbaneFangPvE, ActionID.JaggedMawPvE, ActionID.BloodiedMawPvE))
		{
			switch ((HasSteel, HasReavers))
			{
				case (true, _):
				if (SteelFangsPvE.CanUse(out act))
				{
					return true;
				}

				break;
				case (_, true):
				if (ReavingFangsPvE.CanUse(out act))
				{
					return true;
				}

				break;
				case (false, false):
				if (ReavingFangsPvE.CanUse(out act))
				{
					return true;
				}

				if (SteelFangsPvE.CanUse(out act))
				{
					return true;
				}

				break;
			}
		}

		//Ranged
		if ((UFGhosting || (!UFGhosting && NoAbilityReady)) && TryUseUncoiledFury(out act))
		{
			return true;
		}

		if ((UFGhosting || (!UFGhosting && NoAbilityReady)) && WrithingSnapPvE.CanUse(out act))
		{
			return true;
		}

		return base.GeneralGCD(out act);
	}
	#endregion
}
