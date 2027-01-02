using RotationSolver.RebornRotations;
using RotationSolver.RebornRotations.Ranged;

namespace RotationSolver.Rotations.Ranged.Bard;

[Rotation("Reborn", CombatType.PvE, GameVersion = "7.58", RotationType = RotationType.Reborn,
	Description = "Please make sure that the three song times add up to 120 seconds, Wanderers default first song for now.")]
[SourceCode(Path = "main/Rotations/Ranged/Bard/BRD_Reborn.cs")]

public partial class BRD_Reborn : BardRotation
{
	#region Config Options

	[Range(1, 5, ConfigUnitType.Seconds, 0.1f)]
	[RotationConfig(CombatType.PvE, Name = "Buff Alignment Timer (Experimental, do not touch if you don't understand it)")]
	public float BuffAlignment { get; set; } = 1;

	[RotationConfig(CombatType.PvE, Name = "Attempt to assign Raging Strikes, Battle Voice, and Radiant Finale to specific ogcd slots (Experimental)")]
	public bool OGCDTimers { get; set; } = false;

	[RotationConfig(CombatType.PvE, Name = "FRU potion bursts: combat times in seconds, comma separated (replaces the countdown potion in FRU only)")]
	public string PotionTimes { get; set; } = "240,630,970";

	[RotationConfig(CombatType.PvE, Name = "FRU: pad Fatebreaker so it dies at the end of its enrage cast")]
	public bool PadFatebreaker { get; set; } = true;

	[RotationConfig(CombatType.PvE, Name = "Only use DOTs on targets with Boss Icon")]
	public bool DOTBoss { get; set; } = false;

	[RotationConfig(CombatType.PvE, Name = "Skip DOT check for Barrage usage")]
	public bool DOTBarrage { get; set; } = false;

	[Range(80, 100, ConfigUnitType.None, 5)]
	[RotationConfig(CombatType.PvE, Name = "Soul Voice Threshold for Apex Arrow")]
	public float SoulVoiceConfig { get; set; } = 100;

	[Range(1, 45, ConfigUnitType.Seconds, 1)]
	[RotationConfig(CombatType.PvE, Name = "Wanderer's Minuet Uptime")]
	public float WANDTime { get; set; } = 43;

	[Range(0, 45, ConfigUnitType.Seconds, 1)]
	[RotationConfig(CombatType.PvE, Name = "Mage's Ballad Uptime")]
	public float MAGETime { get; set; } = 43;

	[Range(0, 45, ConfigUnitType.Seconds, 1)]
	[RotationConfig(CombatType.PvE, Name = "Army's Paeon Uptime")]
	public float ARMYTime { get; set; } = 34;

	[RotationConfig(CombatType.PvE, Name = "First Song")]
	private protected SongTrack FirstSong { get; set; } = SongTrack.WanderersMinuet;

	[RotationConfig(CombatType.PvE, Name = "Second Song")]
	private protected SongTrack SecondSong { get; set; } = SongTrack.MagesBallad;

	[RotationConfig(CombatType.PvE, Name = "Third Song")]
	private protected SongTrack ThirdSong { get; set; } = SongTrack.ArmysPaeon;

	[RotationConfig(CombatType.PvE, Name = "Use Warden's Paean on other players")]
	public bool BRDEsuna { get; set; } = true;

	[RotationConfig(CombatType.PvE, Name = "Prevent the use of defense abilties during burst")]
	private protected bool BurstDefense { get; set; } = true;

	private float WANDRemainTime => 45 - WANDTime;
	private float MAGERemainTime => 45 - MAGETime;
	private float ARMYRemainTime => 45 - ARMYTime;

	private bool InBurstStatus => (!BattleVoicePvE.Info.EnoughLevelAndQuest() && HasRagingStrikes)
		|| (BattleVoicePvE.Info.EnoughLevelAndQuest() && !RadiantFinalePvE.EnoughLevel && HasRagingStrikes && HasBattleVoice)
		|| (MinstrelsCodaTrait.EnoughLevel && HasRagingStrikes && HasRadiantFinale && HasBattleVoice);

	#endregion

	#region Countdown logic
	// Defines logic for actions to take during the countdown before combat starts.
	protected override IAction? CountDownAction(float remainTime)
	{
		// tincture needs to be used on -0.7s exactly
		if (!DataCenter.IsInFRU && IsBurst && remainTime <= 0.7f && UseBurstMedicine(out var act))
		{
			return act;
		}
		return base.CountDownAction(remainTime);
	}
	#endregion

	#region oGCD Logic
	protected override bool EmergencyAbility(IAction nextGCD, out IAction? act)
	{
		if (StatusHelper.PlayerHasStatus(false, StatusID.Doom))
		{
			if (TheWardensPaeanPvE.CanUse(out act))
			{
				return true;
			}
		}

		// FRU only: top logs pot 1.5-4s before Raging Strikes in the listed bursts, never on the countdown.
		if (IsBurst && PotionNow && RagingStrikesPvE.EnoughLevel
			&& (RagingStrikesPvE.Cooldown.WillHaveOneChargeGCD(1) || HasRagingStrikes || PotionBeforeBurst) && UseBurstMedicine(out act))
		{
			return true;
		}

		// Earliest burst buff nearly over: Barrage goes now so its Refulgent and Resonant Arrow still land in it. The DoT-proc and
		// Empyreal waits below cost ~100 potency; they starved FRU P4's burst (fresh bosses, DoTs applied inside it) of
		// Barrage for all 20s, ~500 lost. Hawk's Eye still blocks: GeneralGCD spends that proc first under Raging Strikes.
		if (HasRagingStrikes && StatusHelper.PlayerWillStatusEnd(BarrageLastCall, true, StatusID.BattleVoice, StatusID.RadiantFinale, StatusID.RagingStrikes)
			&& !HasHawksEye && Repertoire != 3 && BarragePvE.CanUse(out act))
		{
			return true;
		}

		if (nextGCD.IsTheSameTo(true, StraightShotPvE, VenomousBitePvE, WindbitePvE, IronJawsPvE))
		{
			return base.EmergencyAbility(nextGCD, out act);
		}
		else if (!RagingStrikesPvE.EnoughLevel || HasRagingStrikes)
		{
			if ((EmpyrealArrowPvE.Cooldown.IsCoolingDown || !EmpyrealArrowPvE.Info.EnoughLevelAndQuest()) && Repertoire != 3)
			{
				if (!StatusHelper.PlayerHasStatus(true, StatusID.HawksEye_3861) && BarragePvE.CanUse(out act))
				{
					return true;
				}
			}
		}

		return base.EmergencyAbility(nextGCD, out act);
	}

	[RotationDesc(ActionID.TheWardensPaeanPvE)]
	protected override bool DispelAbility(IAction nextGCD, out IAction? action)
	{
		if (BRDEsuna && TheWardensPaeanPvE.CanUse(out action))
		{
			return true;
		}
		return base.DispelAbility(nextGCD, out action);
	}

	[RotationDesc(ActionID.NaturesMinnePvE)]
	protected override bool HealSingleAbility(IAction nextGCD, out IAction? act)
	{
		if (NaturesMinnePvE.CanUse(out act))
		{
			return true;
		}
		return base.HealSingleAbility(nextGCD, out act);
	}

	[RotationDesc(ActionID.TroubadourPvE)]
	protected override bool DefenseAreaAbility(IAction nextGCD, out IAction? act)
	{
		if ((!BurstDefense || (BurstDefense && !InBurstStatus)) && TroubadourPvE.CanUse(out act))
		{
			return true;
		}
		return base.DefenseAreaAbility(nextGCD, out act);
	}

	private SongTrack GetNextSongTrack(SongTrack currentSong)
	{
		if (currentSong == FirstSong)
		{
			return SecondSong;
		}

		return currentSong == SecondSong ? ThirdSong : FirstSong;
	}

	private static Song SongTrackToSong(SongTrack track)
	{
		return track switch
		{
			SongTrack.WanderersMinuet => Song.WanderersMinuet,
			SongTrack.MagesBallad => Song.MagesBallad,
			SongTrack.ArmysPaeon => Song.ArmysPaeon,
			_ => Song.None,
		};
	}

	private bool TrySongTrackAction(SongTrack track, out IAction? act)
	{
		act = null;
		return track switch
		{
			SongTrack.WanderersMinuet => !WaitForP5Minuet && TheWanderersMinuetPvE.CanUse(out act),
			SongTrack.MagesBallad => MagesBalladPvE.CanUse(out act),
			SongTrack.ArmysPaeon => !ReserveCtPaeon && ArmysPaeonPvE.CanUse(out act),
			_ => false,
		};
	}

	protected override bool GeneralAbility(IAction nextGCD, out IAction? act)
	{
		UpdateCtRecovery();
		if (CurrentTarget is { } target)
		{
			_lastTargetBaseId = target.BaseId;
			_lastTargetHp = target.GetHealthRatio();
		}

		// CT, not the P4 kill: both leave no hostiles, but in CT the pair vanished alive.
		var ctDowntime = DataCenter.IsInFRU && _lastTargetBaseId is 0x45A9 or 0x45AB && _lastTargetHp > 0.05f && DataCenter.AllHostileTargets.Count == 0;
		var returnLeft = StatusHelper.PlayerStatusTime(false, StatusID.Return);
		var stunLeft = StatusHelper.PlayerStatusTime(false, StatusID.Stun_4163);
		var ctReturnIn = CtReturnIn(returnLeft, stunLeft, BMRDowntimeEndIn);
		if (ActionTracer.Enabled && ActionTracer.Verbose && DataCenter.IsInFRU && DataCenter.AllHostileTargets.Count == 0)
		{
			// ponytail: diagnostic for the CT Finale (10-15 21:49: the debuff timing fell back to BossMod); drop once it fires.
			ActionTracer.Note($"CT ct={ctDowntime} last={_lastTargetBaseId:X} hp={_lastTargetHp:F2} return={returnLeft:F2} stun={stunLeft:F2} "
				+ $"bmr={BMRDowntimeEndIn:F2} est={ctReturnIn:F2} codas={CountCodas()} bvCd={BattleVoicePvE.Cooldown.IsCoolingDown} "
				+ $"statuses={FormatPlayerStatuses()}");
		}

		if (InCombat && IsBurst && ShouldUseStandaloneFinale(ctDowntime, ctReturnIn,
				CountCodas(), BattleVoicePvE.Cooldown.IsCoolingDown)
			// No hostiles reads as 0s TTK, under Finale's 10s threshold: without the skip this never fired.
			&& RadiantFinalePvE.CanUse(out act, skipTTKCheck: true))
		{
			// Coda recovery needs Minuet in CT (10-17: Ballad/Paeon there blocked the Finale in both pulls); otherwise a plain
			// Finale as in the 10-16 kill, and CodaGrab refills Codas in the P4->P5 gap.
			_ctFinaleSelected = DefaultCtSongOrder && Song == Song.WanderersMinuet
				&& CanRecoverCtPaeon(ArmysPaeonPvE.Cooldown.RecastTimeRemain, ctReturnIn);
			_ctRecoveryPpDrained = false;
			return true;
		}

		if (InCombat && SongAbility(out act))
		{
			return true;
		}

		return base.GeneralAbility(nextGCD, out act);
	}

	protected override bool AttackAbility(IAction nextGCD, out IAction? act)
	{
		if (InCombat && SongAbility(out act))
		{
			return true;
		}

		if (PaddingFatebreaker)
		{
			act = null;
			return false;
		}

		// Opener: Empyreal right after Minuet, before the buffs (party buffs land ~6-7s anyway). At ~7s its third use fell into
		// FRU P1's untargetable stretch; from ~2s it fits before it (top logs: 6 Empyreals in 0-120s, us 5).
		if (InCombat && CombatTime < 10f && Song == Song.WanderersMinuet && EmpyrealArrowPvE.CanUse(out act))
		{
			return true;
		}

		if (FinalKillDump(out act))
		{
			return true;
		}

		// A song starts the burst; Battle Voice already up commits the remaining buffs even during songless recovery.
		if (IsBurst && (Song != Song.None || HasBattleVoice) && MagesBalladPvE.Info.EnoughLevelAndQuest())
		{
			// DoTs on the target gate Battle Voice only while nobody else is bursting: on FRU's crystals (fresh ~20s adds)
			// waiting for Stormbite+Caustic put it 8s behind Arcane Circle and Battle Litany.
			if (!HoldBurst && ((!RadiantFinalePvE.EnoughLevel && !RagingStrikesPvE.Cooldown.IsCoolingDown)
					|| (RadiantFinalePvE.EnoughLevel && !RadiantFinalePvE.Cooldown.IsCoolingDown && RagingStrikesPvE.EnoughLevel && (!RagingStrikesPvE.Cooldown.IsCoolingDown || RagingStrikesPvE.Cooldown.WillHaveOneCharge(BuffAlignment))))
					&& (DotsReadyForBurst || PartyRaidBuffUp) && BattleVoicePvE.CanUse(out act, skipTTKCheck: BurstSkipsTTK))
			{
				return true;
			}

			// Our Battle Voice is out, so the burst is committed: a TTK reject here would leave it running alone.
			if (StatusHelper.PlayerHasStatus(true, StatusID.BattleVoice) && RadiantFinalePvE.CanUse(out act, skipTTKCheck: true))
			{
				return true;
			}

			// A Finale cast this GCD counts: its status lags the cast ~0.5-1s, and at the 10-17 P5 opener Pitch Perfect took
			// that weave and pushed Raging Strikes 2 GCDs late.
			if (((RadiantFinalePvE.EnoughLevel && (HasRadiantFinale
					|| (RadiantFinalePvE.Cooldown.IsCoolingDown && !RadiantFinalePvE.Cooldown.ElapsedAfter(2.5f))) && HasBattleVoice)
				|| (!RadiantFinalePvE.EnoughLevel && BattleVoicePvE.Info.EnoughLevelAndQuest() && HasBattleVoice)
				|| (!RadiantFinalePvE.EnoughLevel && !BattleVoicePvE.Info.EnoughLevelAndQuest()))
				&& RagingStrikesPvE.CanUse(out act, skipTTKCheck: HasBattleVoice || BurstSkipsTTK))
			{
				return true;
			}
		}
		else if (!MagesBalladPvE.Info.EnoughLevelAndQuest())
		{
			if (!StraightShotPvE.EnoughLevel && RagingStrikesPvE.CanUse(out act))
			{
				return true;
			}

			if (nextGCD.IsTheSameTo(true, StraightShotPvE, WideVolleyPvE, QuickNockPvE) && RagingStrikesPvE.CanUse(out act))
			{
				return true;
			}
		}

		// Reserve an imminent Coda rebuild or Minuet handoff. The shared budget refreshes during long CT downtime;
		// a Minuet still far from ready does not need to suppress the final damage weaves before CT.
		if (ReserveCtCodaWeave || (ReserveCtPaeon && BMRDowntimeIn >= 0f && BMRDowntimeIn <= GCDTime(2)
			&& TheWanderersMinuetPvE.Cooldown.RecastTimeRemain <= GCDTime(2)))
		{
			act = null;
			return false;
		}
		if (ShouldReserveP4BurstWeave(DataCenter.IsInFRU && CurrentTarget is { BaseId: 0x45A9 or 0x45AB },
			IsBurst, HoldBurst, PlannedBurstIn, !BattleVoicePvE.Cooldown.IsCoolingDown && !RadiantFinalePvE.Cooldown.IsCoolingDown))
		{
			act = null;
			return false;
		}
		// One filler may follow the last P1 GCD; leave the second weave for Ballad during downtime.
		// shortcut: last-action tracking excludes manual items; use the confirmed weave count if they disrupt a live pull.
		if (ReserveFruSongWeave && !IActionHelper.IsLastActionGCD())
		{
			act = null;
			return false;
		}
		// Capped Repertoire goes before the buff wait: a song tick during the wait is lost.
		if (Repertoire == 3 && PitchPerfectPvE.CanUse(out act, skipAoeCheck: true, skipComboCheck: true))
		{
			return true;
		}

		// Two-stack PP before Empyreal: its guaranteed stack plus a coincident song tick overflows the cap.
		if (PitchPerfectPvE.CanUse(out act, skipAoeCheck: true, skipComboCheck: true))
		{
			// Last chance only (Minuet ends before the next GCD's weave): the song swap already spends leftover stacks just before
			// switching, so a 3s drain split them into two one-stack PPs around the last song tick (top logs 3-5 one-stack PPs, us 7).
			if (SongEndAfter(0.7f) && Repertoire > 0)
			{
				return true;
			}

			if (TwoStackPPBeforeEmpyreal(Repertoire, EnhancedEmpyrealArrowTrait.EnoughLevel
				&& EmpyrealArrowPvE.IsEnabled && EmpyrealArrowPvE.Info.EnoughLevelAndQuest()
				&& EmpyrealArrowPvE.Cooldown.WillHaveOneChargeGCD()))
			{
				return true;
			}
		}

		// Usable buffs already took priority above; a blocked burst must not hold Empyreal, including songless FRU returns.
		if ((Song != Song.None || InCombat) && EmpyrealArrowPvE.CanUse(out act))
		{
			return true;
		}

		if (SidewinderPvE.EnoughLevel)
		{
			if (!IsBurst || LongPlannedHold || ((BattleVoicePvE.Cooldown.IsCoolingDown && !BattleVoicePvE.Cooldown.WillHaveOneCharge(10))
			&& (!RadiantFinalePvE.EnoughLevel || (RadiantFinalePvE.EnoughLevel && RadiantFinalePvE.Cooldown.IsCoolingDown && !RadiantFinalePvE.Cooldown.WillHaveOneCharge(10)))
			&& RagingStrikesPvE.Cooldown.IsCoolingDown))
			{
				if (SidewinderPvE.CanUse(out act))
				{
					return true;
				}
			}
		}

		// Charges keep recharging through a known downtime (15s each): spend the ones that would sit at the cap in it. If a
		// burst follows, they are back by then anyway. 10-17 clear vs top logs: 146s at the cap (tops 50-76s), mostly P1.
		if (ChargesCapInDowntime && (RainOfDeathPvE.CanUse(out act, usedUp: true)
			|| HeartbreakShotPvE.CanUse(out act, usedUp: true) || BloodletterPvE.CanUse(out act, usedUp: true)))
		{
			return true;
		}

		// Bloodletter Overcap protection
		if (BloodletterPvE.Cooldown.WillHaveXCharges(BloodletterMax, 3f))
		{
			if (RainOfDeathPvE.CanUse(out act, usedUp: true))
			{
				return true;
			}

			if (HeartbreakShotPvE.CanUse(out act, usedUp: true))
			{
				return true;
			}

			if (BloodletterPvE.CanUse(out act, usedUp: true))
			{
				return true;
			}
		}

		// Prevents Bloodletter bumpcapping when MAGE is the song due to Repetoire procs
		if (BloodletterPvE.Cooldown.WillHaveXCharges(BloodletterMax, 7.5f) && Song == Song.MagesBallad)
		{
			if (RainOfDeathPvE.CanUse(out act, usedUp: true))
			{
				return true;
			}

			if (HeartbreakShotPvE.CanUse(out act, usedUp: true))
			{
				return true;
			}

			if (BloodletterPvE.CanUse(out act, usedUp: true))
			{
				return true;
			}
		}

		if (BetterBloodletterLogic(out act))
		{
			return true;
		}

		return base.AttackAbility(nextGCD, out act);
	}
	#endregion

	#region GCD Logic
	protected override bool GeneralGCD(out IAction? act)
	{
		if (PaddingFatebreaker)
		{
			act = null;
			return false;
		}

		TrackDotSnapshots();

		// Iron Jaws' own 35% Hawk's Eye proc overwrites one already up (60 potency). When the Iron Jaws can wait a GCD, spend the
		// proc first: the DoTs still outlast the next GCD, or the burst buffs still cover it. 10-15 kills lost both procs this way.
		// A long Hawk can block IJ's self-status check; only bypass it when the resolved target is actually due.
		if (UptimeForDoT && (CanUseDoT(IronJawsPvE, out act)
			|| (HasHawksEye && CanUseDoT(IronJawsPvE, out act, skipStatusProvideCheck: true,
				refreshWithin: DataCenter.GCDTime(IronJawsPvE.Config.StatusRefreshGcdCount)))))
		{
			var jawsTarget = IronJawsPvE.Target.Target;
			if (HasHawksEye && jawsTarget != null
				&& Math.Min(jawsTarget.StatusTime(true, StatusID.Stormbite, StatusID.Windbite), jawsTarget.StatusTime(true, StatusID.CausticBite, StatusID.VenomousBite)) > DataCenter.GCDTime(1, 0.5f)
				&& (ShadowbitePvE.CanUse(out var proc) || RefulgentArrowPvE.CanUse(out proc, skipComboCheck: true)))
			{
				act = proc;
			}
			return true;
		}

		// No "DoTs end within 30s" gate: an Iron Jaws just before the burst left 38s, which blocked the snapshot in it (10-17 clear:
		// 1 of 9 bursts had Iron Jaws under all four buffs, tops 3-5). BurstEndRefreshPays already weighs the clipped time.
		if (UptimeForDoT && CanUseDoT(IronJawsPvE, out act, skipStatusProvideCheck: true) && IronJawsPvE.Target.Target is { } snapshotTarget
			&& BurstEndRefreshPaysOn(snapshotTarget))
		{
			if (StatusHelper.PlayerHasStatus(true, StatusID.BattleVoice, StatusID.RadiantFinale, StatusID.RagingStrikes) && BurstEndsNextGcd)
			{
				if (HasHawksEye && !StatusHelper.PlayerWillStatusEndGCD(1, 0.3f, true, StatusID.BattleVoice, StatusID.RadiantFinale, StatusID.RagingStrikes)
					&& (ShadowbitePvE.CanUse(out var proc) || RefulgentArrowPvE.CanUse(out proc, skipComboCheck: true)))
				{
					act = proc;
				}
				else if (IsBurst && snapshotTarget.IsTargetable && snapshotTarget.GetTTK() is >= DoTBreakEven and < float.MaxValue
					&& !StatusHelper.PlayerHasStatus(true, StatusID.Barrage, StatusID.ResonantArrowReady, StatusID.RadiantEncoreReady))
				{
					// Optional early refresh must not consume the only remaining GCD for an
					// already-live Blast entitlement. Do not move genuinely due upkeep, the
					// Hawk substitution above, another actor, or unknown/too-short timers.
					// Other observed/pending major GCD payloads retain their existing
					// priority (including unknown or simultaneous expiry); no general reorder.
					var blastLeft = StatusHelper.PlayerStatusTime(true, StatusID.BlastArrowReady);
					if (blastLeft > DataCenter.DefaultGCDRemain + BlastApplicationLeadEstimate
						&& blastLeft < DataCenter.GCDTime(1) && BlastArrowPvE.CanUse(out var blast)
						&& BlastArrowPvE.Target.Target?.GameObjectId == snapshotTarget.GameObjectId)
					{
						act = blast;
					}
				}
				return true;
			}
		}

		// Barrage's Refulgent goes first: Resonant, Apex and Encore keep for 30s (Blast's 10s only starts at Apex), Barrage only 10s.
		// Barraged Refulgent is 840 potency; Shadowbite only wins at three resolved targets (300 each).
		if (HasBarrage && ((ShadowbitePvE.CanUse(out act) && ShadowbitePvE.Target.AffectedTargets.Length >= 3)
			|| RefulgentArrowPvE.CanUse(out act, skipComboCheck: true)))
		{
			return true;
		}

		// Blast Arrow Ready lasts 10s; Resonant, Encore and Apex keep 30s. Waiting on Barrage lost it twice today.
		if (BlastArrowPvE.CanUse(out act))
		{
			return true;
		}

		// Spend Hawk before payloads if Iron Jaws will enter its refresh window next GCD; the P4 pair lost a proc here.
		if (HasHawksEye && UptimeForDoT && CanUseDoT(IronJawsPvE, out _, skipStatusProvideCheck: true,
			refreshWithin: DataCenter.GCDTime((uint)IronJawsPvE.Config.StatusRefreshGcdCount + 1, 0.5f))
			&& IronJawsPvE.Target.Target is { } nextJawsTarget && TargetLivesForDoT(nextJawsTarget))
		{
			var dotLeft = Math.Min(nextJawsTarget.StatusTime(true, StatusID.Stormbite, StatusID.Windbite),
				nextJawsTarget.StatusTime(true, StatusID.CausticBite, StatusID.VenomousBite));
			if (dotLeft > DataCenter.GCDTime(1, 0.5f)
				&& dotLeft <= DataCenter.GCDTime((uint)IronJawsPvE.Config.StatusRefreshGcdCount + 1, 0.5f)
				&& (ShadowbitePvE.CanUse(out act) || RefulgentArrowPvE.CanUse(out act, skipComboCheck: true)))
			{
				return true;
			}
		}

		// A Hawk's Eye proc blocks Barrage (its Refulgent would eat both). In burst, spend the proc first so Barrage lands in buffs:
		// at 8:33 the proc sat behind Apex and Encore and held Barrage 17s, out of the window.
		if (HasRagingStrikes && HasHawksEye && BarragePvE.EnoughLevel && !BarragePvE.Cooldown.IsCoolingDown
			&& (ShadowbitePvE.CanUse(out act) || RefulgentArrowPvE.CanUse(out act, skipComboCheck: true)))
		{
			return true;
		}

		if (RadiantEncorePvE.CanUse(out act, skipComboCheck: true))
		{
			// A standalone Finale (CT) has no Battle Voice coming: Encore on the return's first GCDs, before P4 dies.
			// Spend Encore before the lower-potency payloads, including when the first burst buff has already faded.
			if (InBurstStatus || HasRagingStrikes || (HasRadiantFinale && !HasBattleVoice) || FinalKillIn <= FinalKillDumpWindow
				|| StatusHelper.PlayerWillStatusEndGCD(2, 0, true, StatusID.RadiantEncoreReady))
			{
				return true;
			}
		}

		if (ResonantArrowPvE.CanUse(out act))
		{
			return true;
		}

		if (CanUseApexArrow(out act))
		{
			return true;
		}

		// DoTs before the AoE fillers: with Ladonsbite at 2 targets the P4 pair never got DoTs, and Battle Voice
		// waits for both DoTs on the target, so P4 never burst.
		if (TryApplyDoT(out act))
		{
			return true;
		}

		//aoe
		if (ShadowbitePvE.CanUse(out act))
		{
			return true;
		}

		if (WideVolleyPvE.CanUse(out act))
		{
			return true;
		}

		if (RefulgentArrowPvE.CanUse(out act, skipComboCheck: true))
		{
			return true;
		}

		if (!RefulgentArrowPvE.Info.EnoughLevelAndQuest() && StraightShotPvE.CanUse(out act))
		{
			return true;
		}

		// Proc consumers already took priority; let native status checks decide filler eligibility.
		if (LadonsbitePvE.CanUse(out act))
		{
			return true;
		}

		if (QuickNockPvE.CanUse(out act))
		{
			return true;
		}

		if (BurstShotPvE.CanUse(out act))
		{
			return true;
		}

		if (HeavyShotPvE.CanUse(out act))
		{
			return true;
		}

		return base.GeneralGCD(out act);
	}
	#endregion

	#region Extra Methods
	// Preserve the established burst admission. DOTBoss controls application, not Battle Voice timing;
	// a speculative AoE probe can advance the burst while the selected weaponskill is single-target.
	private bool DotsReadyForBurst => (CurrentTarget?.HasStatus(true, StatusID.Windbite, StatusID.Stormbite) == true && CurrentTarget?.HasStatus(true, StatusID.VenomousBite, StatusID.CausticBite) == true)
		|| DOTBarrage;

	private bool TryApplyDoT(out IAction? act)
	{
		act = null;
		if (!(BMRDowntimeIn >= CausticDoTBreakEven)) return false;
		var openerDots = InCombat && CombatTime <= 7.5f;
		return (StormbitePvE.EnoughLevel && CanUseDoT(StormbitePvE, out act, skipStatusProvideCheck: openerDots))
			|| (CausticBitePvE.EnoughLevel && CanUseDoT(CausticBitePvE, out act, skipStatusProvideCheck: openerDots))
			|| (!StormbitePvE.EnoughLevel && CanUseDoT(WindbitePvE, out act))
			|| (!CausticBitePvE.EnoughLevel && CanUseDoT(VenomousBitePvE, out act));
	}

	private bool CanUseApexArrow(out IAction act)
	{
		if (!ApexArrowPvE.CanUse(out act) || !WantsApexArrow())
		{
			return false;
		}

		// Native adjusted action is evidence of an existing Blast entitlement, not a prediction
		// from a chosen Apex. Do not select Apex again while that entitlement exists.
		var target = ApexArrowPvE.Target.Target;
		return ApexPayloadAdmits(BlastArrowPvEReady, BlastArrowPvE.EnoughLevel, SoulVoice,
			DataCenter.IsInDMU && target is { BaseId: 0x4C30 }, BMRActive, BMRDowntimeIn,
			BMRDowntimeEndIn, DataCenter.DefaultGCDRemain, DataCenter.DefaultGCDTotal);
	}

	private bool WantsApexArrow()
	{
		// Final kill: Apex out-hits a Burst Shot from ~40 Soul Voice; at 80+ fire it while Blast Arrow still fits. Two GCDs, not one:
		// the next GCD is picked ahead of time, so a last-GCD-only window was never hit.
		if (SoulVoice >= 40 && FinalKillIn <= (SoulVoice >= 80 ? GCDTime(3) : GCDTime(2)) + 0.5f)
		{
			return true;
		}

		// Fresh P4 targets must not push the two-GCD Apex/Blast payload out of the active burst.
		if (!InBurstStatus && TryApplyDoT(out _))
		{
			return false;
		}

		// Auto Burst off: Raging Strikes / Battle Voice never go, so the alignment waits below would hold Apex forever.
		if (!IsBurst && SoulVoice >= SoulVoiceConfig)
		{
			return true;
		}

		// Capped gauge in a long planned hold: the buffs it waits for are held, and the gauge refills before the window.
		if (SoulVoice >= 100 && LongPlannedHold)
		{
			// Keep the gauge across imminent jumps: queued Apex, Blast and their damage must fit before downtime.
			var downtimeIn = BMRDowntimeIn;
			var targetLife = ApexArrowPvE.Target.Target?.GetTTK() ?? float.NaN;
			var payloadTime = GCDTime(2) + 0.5f;
			return !(downtimeIn >= 0f && downtimeIn <= payloadTime || targetLife >= 0f && targetLife <= payloadTime);
		}

		// Near Battle Voice takes precedence over the capped-Minuet dump below.
		if (SoulVoice >= SoulVoiceConfig && BattleVoicePvE.Cooldown.WillHaveOneCharge(25))
		{
			return false;
		}

		if (Song == Song.WanderersMinuet && SoulVoice >= 100 && !HasRagingStrikes && !RagingStrikesPvE.Cooldown.WillHaveOneCharge(10))
		{
			return true;
		}

		if (Song == Song.WanderersMinuet && SoulVoice >= 80 && !HasRagingStrikes)
		{
			return false;
		}

		// AoE only after the burst holds: with two P4 bosses this fired Apex 15s before the burst.
		if ((QuickNockPvE.CanUse(out _) || LadonsbitePvE.CanUse(out _)) && SoulVoice >= SoulVoiceConfig)
		{
			return true;
		}

		// The first buff to end sets the deadline, not Raging Strikes: in the 10-17 clear Battle Voice and Finale went 1-4s
		// earlier, so an RS-timed Apex put Blast Arrow after them.
		if (SoulVoice >= 80 && HasRagingStrikes && BurstBuffEndsWithin(10f))
		{
			return true;
		}

		if (SoulVoice >= SoulVoiceConfig && HasRagingStrikes && HasBattleVoice)
		{
			return true;
		}

		if (Song == Song.MagesBallad && SoulVoice >= 80 && SongEndAfter(22))
		{
			return true;
		}

		if (!HasRagingStrikes && SoulVoice >= SoulVoiceConfig)
		{
			return true;
		}

		return false;
	}

	private bool BetterBloodletterLogic(out IAction? act)
	{

		if (RainOfDeathPvE.CanUse(out act, usedUp: true))
		{
			if (InBurstStatus)
			{
				return true;
			}
		}

		if (HeartbreakShotPvE.CanUse(out act, usedUp: true))
		{
			if (InBurstStatus)
			{
				return true;
			}
		}

		if (BloodletterPvE.CanUse(out act, usedUp: true))
		{
			if (InBurstStatus)
			{
				return true;
			}
		}
		return false;
	}
	#endregion
}
