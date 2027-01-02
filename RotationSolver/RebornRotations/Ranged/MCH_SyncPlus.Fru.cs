using System.ComponentModel;
using ECommons.DalamudServices;
using RotationSolver.Rotations.Ranged.Machinist;

namespace RotationSolver.RebornRotations.Ranged;

// Encounter-specific FRU rules. Shared scheduling and action-priority entry points remain in MCH_SyncPlus.cs;
// the encounter's downtime ability override keeps its original generic fallback and evaluation order.
public partial class MCH_SyncPlus
{

	private bool PaddingFatebreaker => PadFatebreaker && FRUPad.Padding(CurrentTarget, CombatTime);
	// Admit a payload only if the existing P1 padding rule is not expected to interrupt it.
	private bool FatebreakerPaddingWithin(float seconds) => PadFatebreaker && FRUPad.Padding(CurrentTarget, CombatTime, seconds);

	/// <summary>P2 opened inside a burst that started before it, with too little of it left for a Wildfire payload.</summary>
	private bool P2OpeningBuffTail => DataCenter.IsInFRU && SchedulerTarget is { BaseId: 0x459F }
		&& PartyBurstActive && _partyBurstStartedAt >= 0f && _partyBurstStartedAt < _lastAttackableQueenPhaseStartedAt
		&& _shortestActivePartyBuffRemaining < WildfirePayloadWindow;
	private float PreparedBarrelPayloadIn => WildfirePayloadWindow + Math.Max(
		PartyBurstActive ? 0f : Math.Max(0f, BarrelPreparationIn ?? 0f),
		WildfirePvE.IsEnabled ? Math.Max(0f, WildfirePvE.Cooldown.RecastTimeRemain) : 0f);
	private bool PrepareBarrelForBurst => IsBurst && DataCenter.IsInFRU && HasHostilesInRange && SchedulerTarget is { } && !HasWildfire
		&& !ReserveBurst && !ObjectiveBanked && !ShouldHoldBarrel && !DowntimeWithin(PreparedBarrelPayloadIn)
		&& TargetTimeLeft >= PreparedBarrelPayloadIn
		// Pandora's opener: Barrel with the party's first buff, not ahead of it.
		&& (SchedulerTarget is { BaseId: 0x45AF } ? PartyBurstActive
			: PartyBurstActive || BarrelPreparationIn is >= 0f and <= 20f);

	// A ready Barrel before UR's short Stun moves P4/CT forward too; its tokens must cover the return.
	private bool PrepareBarrelBeforeRelativity => IsBurst && DataCenter.IsInFRU
		&& SchedulerTarget is { BaseId: 0x45A7 } && !ObjectiveBanked && !TargetDying
		&& TimelineAvailable && DowntimeIn is > 0f and <= WildfirePayloadWindow
		&& BMRDowntimeEndIn is > 0f and <= 20f && SecondsUntilExpectedPartyBurst is > 0f and <= 25f;
	protected override bool CanPrepareBarrelBeforeDowntime => PrepareBarrelBeforeRelativity;

	/// <summary>
	/// FRU P3/P4: Barrel goes on cooldown ahead of the buffs so it is back for the CT downtime Barrel (top MCH logs: P3 ~8:10,
	/// P4 ~10:10-10:22, CT 12:10-12:22, ten Barrels to nine Wildfires; buff-gated it came back 12:43, after the CT return).
	/// Its Full Metal Field and Hypercharged still wait for a burst within their 30s, else go as an unclaimed Barrel.
	/// Wildfire still waits for live buffs.
	/// </summary>
	protected override bool ShouldUseBarrelOnCooldown => IsBurst && DataCenter.IsInFRU
		&& SchedulerTarget is { } target && MCHSyncPlusPolicy.BarrelOnCooldownPhase(target.BaseId)
		// P4's first boss can return over 30s before the pair burst. Do not expire FMF while waiting for it.
		&& (BarrelPreparationIn is null or <= 20f or >= 110f)
		&& !ObjectiveBanked && (!DowntimeWithin(WildfirePayloadWindow) || PrepareBarrelBeforeRelativity)
		// Final kill: Barrel without waiting for a Wildfire commit, while Full Metal Field still lands.
		|| IsBurst && FinalKillIn >= GCDTime(1) && FinalKillWithin(FinalKillDumpWindow);

	/// <summary>FRU Crystals of Light/Darkness (0x45A3) with the Queen ready to go: she outranks the burst weaves.</summary>
	private bool CrystalQueenFirst => DataCenter.IsInFRU && IsBurst && Battery >= 80 && !IsRobotActive
		// The special first-weave path bypasses the ordinary Queen target guard and native TTK.
		// A retained hard target is not evidence that the crystal is still attackable.
		&& SchedulerTarget is { BaseId: 0x45A3, IsTargetable: true } crystal && ContainsHostileId(crystal.GameObjectId)
		&& crystal.GetHealthRatio() >= 0.9f
		&& (float.IsNaN(crystal.GetTTK()) || crystal.GetTTK() >= RequiredQueenLifetime) && !DowntimeWithin(RequiredQueenLifetime);

	// Keep the pre-Stun CT Barrel's next payload together when it fits inside the remaining P5 buffs.
	private bool WaitForPandoraBarrel => IsBurst && DataCenter.IsInFRU && SchedulerTarget is { BaseId: 0x45AF }
		&& PartyBurstActive && !HasWildfire && !HasFullMetalMachinist && BarrelStabilizerPvE.IsEnabled
		&& BarrelStabilizerPvE.Cooldown.IsCoolingDown && BarrelStabilizerPvE.Cooldown.RecastTimeRemain is > 0f and <= 5f
		&& !FinalKillDumping && TargetTimeLeft >= BarrelStabilizerPvE.Cooldown.RecastTimeRemain + WildfirePayloadWindow
		&& _shortestActivePartyBuffRemaining >= BarrelStabilizerPvE.Cooldown.RecastTimeRemain + WildfirePayloadWindow;

	// A late CT Barrel can leave Pandora's live buffs without FMF; reserve the existing recovery Wildfire's late weave.
	private bool PendingPandoraFallbackWildfire => DataCenter.IsInFRU && SchedulerTarget is { BaseId: 0x45AF }
		&& PartyBurstActive && ShouldCommitPersonalBurst && FullMetalFieldPvE.EnoughLevel
		&& !HasWildfire && !HasFullMetalMachinist && !IsOverheated
		&& !TargetDying && !TargetEndsBeforeWildfirePayload
		&& BarrelStabilizerPvE.Cooldown.ElapsedAfter(5f);

	/// <summary>
	/// MCH Sync blocks every Hypercharge while Full Metal Machinist is held, and ToolChargeSoon
	/// early-returns on that, which defeats the Heat == 100 overcap escape in the base rotation.
	/// Heat cap now always wins; imminent downtime outranks it until the scheduler's hold ceiling.
	/// PendingWildfireAroundFullMetal
	/// outranks everything here, including the Heat cap escape: every Hypercharge path in
	/// MCH_Reborn.EmergencyAbility nests inside this one property, so it is the only choke point
	/// that can hold all of them off long enough for the Wildfire weave to get its legal slot.
	/// </summary>
	// Preserve available CT Heat for P5 Wildfire without spending a paid Hypercharge before that handoff.
	private bool ReserveHeatForPandora
		=> IsBurst && DataCenter.IsInFRU && _reserveHeatForPandora
			&& WildfirePvE.IsEnabled && WildfirePvE.EnoughLevel && !HasWildfire && !HasHypercharged
			&& (Heat < 100 || (PartyBurstActive && WildfirePvE.Cooldown.HasOneCharge));

	/// <summary>
	/// FRU Ice Veil takes half damage and its intermission ends on a timer: a paid Hypercharge there is worth half
	/// what it is on Oracle (10-21: 397.8 into the Veil; top MCH carry the Heat into P3, 4 Hypercharges there to our 3).
	/// </summary>
	private bool HoldHeatOnIceVeil => DataCenter.IsInFRU && SchedulerTarget is { BaseId: 0x45A5 }
		&& !HasWildfire && !HasHypercharged && Heat < 100;

	private bool FinalPandoraFieldBeforeOverheatEnds
	{
		get
		{
			if (!DataCenter.IsInFRU || SchedulerTarget is not { BaseId: 0x45AF } target
				|| !FinalKillDumping || !HasFullMetalMachinist || !HasWildfire || !IsOverheated) return false;
			var remaining = FinalKillIn;
			var recent = RecentObjectiveInOf(target);
			if (recent is >= 0f and < float.MaxValue) remaining = Math.Min(remaining, recent);
			// Preserve FMF when finishing the remaining Blazing Shots would put its next slot after the kill.
			return remaining > WeaponRemain
				&& remaining <= WeaponRemain + OverheatedStacks * BlazingShotPvE.Cooldown.RecastTimeOneChargeRaw;
		}
	}

	// Offensive banking margins are below the actual P2/P3 pass threshold and cannot prove an unfinished phase.
	private bool CanPreSummonQueenInPhase
		=> DataCenter.IsInFRU && (_lastAttackableQueenPhase is 0x459F or 0x45A7 ? 0.20f
			: MCHSyncPlusPolicy.PhaseObjective(_lastAttackableQueenPhase)) is float goal
			&& _lastAttackableQueenPhaseHp > goal
			// Clearing the hard target during CT does not remove the boss from the object table.
			&& Svc.Objects.SearchById(_lastAttackableQueenPhaseObjectId) is IBattleChara target
			&& target.GameObjectId == _lastAttackableQueenPhaseObjectId
			&& target.BaseId == _lastAttackableQueenPhase && target.GetHealthRatio() > goal;

	private bool CanPreSummonShiva
		=> DataCenter.IsInFRU && _lastAttackableQueenPhase == 0x459B
			&& Svc.Objects.SearchById(_lastAttackableQueenPhaseObjectId) is IBattleChara fatebreaker
			&& fatebreaker.GameObjectId == _lastAttackableQueenPhaseObjectId
			&& fatebreaker.BaseId == 0x459B && fatebreaker.GetHealthRatio() == 0f
			&& HasShivaSpawned();

	private static bool HasShivaSpawned()
	{
		foreach (var obj in Svc.Objects)
			if (obj is IBattleChara t && t.BaseId == 0x459F && t.GetHealthRatio() >= 0.99f)
				return true;
		return false;
	}

	/// <summary>
	/// Boss-gone actions from the top FRU logs (3/3 kills, P4 downtime ~11:35-12:26): Barrel before the boss
	/// returns when the next burst is a full Barrel cycle away (it is back for P5's opener, one extra Barrel per
	/// kill). Queen may prepare a known return within the same unfinished phase. Wildfire stays buffs-only.
	/// AttackAbility never runs without a target in range, so these live here.
	/// </summary>
	protected override bool GeneralAbility(IAction nextGCD, out IAction? act)
	{
		_ = Decision;
		var uptimeIn = BMRDowntimeEndIn;
		var p4Downtime = DataCenter.IsInFRU && _lastAttackableQueenPhase is 0x45A9 or 0x45AB;
		if (InCombat && !HasHostilesInRange && TimelineAvailable)
		{
			// CT Barrel ~12:18, before Return's action lock, so it is back for P5 (the P5 window is hidden until the P4 kill).
			// BMR's CT end reads ~5.5s early, so 20s here is ~25s real: inside the 30s tokens.
			var prepareCtBarrel = p4Downtime && _lastAttackableQueenPhaseHp > 0.05f
				&& uptimeIn is > 0f and <= 20f && SecondsUntilExpectedPartyBurst is >= 110f;
			// A skipped P1 burst belongs to P2's raid buffs, not its short unbuffed entry.
			var leavingFatebreaker = DataCenter.IsInFRU && _lastAttackableQueenPhase == 0x459B && _lastAttackableQueenPhaseHp <= 0.05f;
			// Deep Freeze ends before the crystals become targetable; Barrel needs no hostile target.
			var prepareCrystalBarrel = DataCenter.IsInFRU && _lastAttackableQueenPhase == 0x459F
				&& _crystalReturnAt - EncounterTime is > 0f and <= 20f && BarrelPreparationIn is >= 0f and <= 20f;
			if (IsBurst && !leavingFatebreaker && (prepareCtBarrel || prepareCrystalBarrel || !p4Downtime && MCHSyncPlusPolicy.ShouldUseDowntimeBarrel(uptimeIn, SecondsUntilExpectedPartyBurst))
				&& BarrelStabilizerPvE.CanUse(out act))
			{
				return true;
			}

			var crystalReturnIn = _crystalReturnAt - EncounterTime;
			var crystalReturnKnown = _lastAttackableQueenPhase == 0x459F && crystalReturnIn is > 0f and <= 4.5f
				&& Svc.Objects.SearchById(_lastAttackableQueenPhaseObjectId) is IBattleChara shiva
				&& shiva.BaseId == 0x459F && shiva.GameObjectId == _lastAttackableQueenPhaseObjectId
				&& shiva.GetHealthRatio() is > 0f and <= 0.20f;
			var queenUptimeIn = crystalReturnKnown ? crystalReturnIn : uptimeIn;
			var battery = Battery;
			var toolsBy = queenUptimeIn + GCDTime(3);
			var returnGain = MCHSyncPlusPolicy.ReturnBatteryGain(
				AirAnchorPvE.EnoughLevel && AirAnchorPvE.Cooldown.WillHaveOneCharge(toolsBy),
				ChainSawPvE.EnoughLevel && ChainSawPvE.Cooldown.WillHaveOneCharge(toolsBy),
				HasExcavatorReady && !StatusHelper.PlayerWillStatusEnd(toolsBy, true, StatusID.ExcavatorReady));
			// A completed HP check means this forecast may describe the departing phase, not an actual return.
			if ((CanPreSummonQueenInPhase || CanPreSummonShiva || crystalReturnKnown)
				&& MCHSyncPlusPolicy.ShouldPreSummonQueen(queenUptimeIn, battery, IsRobotActive)
				&& !ShouldHoldQueen && !ShouldHardHoldQueen(returnGain)
				&& AutomatonQueenPvE.CanUse(out act, skipTTKCheck: true))
			{
				OnQueenDeployed(battery);
				return true;
			}
		}

		return base.GeneralAbility(nextGCD, out act);
	}
	private bool _reserveHeatForPandora;
	private float _absoluteZeroCastEnd = -1f;
	private float _crystalReturnAt = -1f;
	private uint _lastAttackableQueenPhase;
	private float _lastAttackableQueenPhaseStartedAt = -1f;
	private ulong _lastAttackableQueenPhaseObjectId;
	private float _lastAttackableQueenPhaseHp = float.NaN;

	// The general burst tracker calls these at the original reset and update points.
	// Keep FRU phase state lifecycle separate from raid-buff/Queen observation.
	private void ResetFruPhaseTracking()
	{
		_reserveHeatForPandora = false;
		_absoluteZeroCastEnd = -1f;
		_crystalReturnAt = -1f;
		_lastAttackableQueenPhase = 0;
		_lastAttackableQueenPhaseStartedAt = -1f;
		_lastAttackableQueenPhaseObjectId = 0;
		_lastAttackableQueenPhaseHp = float.NaN;
	}

	private void UpdateFruPhaseTracking(float encounterTime)
	{
		if (DataCenter.IsInFRU && IsBurst && !HasHostilesInRange && HasHypercharged
			&& TimelineAvailable && BMRDowntimeEndIn is > 0f and <= 15f
			&& _lastAttackableQueenPhase is 0x45A9 or 0x45AB)
			_reserveHeatForPandora = true;
		if (DataCenter.IsInFRU && !IsDead && QueenTarget is { } phaseTarget)
		{
			if (phaseTarget.BaseId != _lastAttackableQueenPhase) _queenGeneratorHoldStartedAt = -1f;
			if (phaseTarget.BaseId != _lastAttackableQueenPhase || phaseTarget.GameObjectId != _lastAttackableQueenPhaseObjectId)
			{
				_lastAttackableQueenPhaseStartedAt = encounterTime;
				_absoluteZeroCastEnd = -1f;
				_crystalReturnAt = -1f;
			}
			_lastAttackableQueenPhase = phaseTarget.BaseId;
			_lastAttackableQueenPhaseObjectId = phaseTarget.GameObjectId;
			_lastAttackableQueenPhaseHp = phaseTarget.GetHealthRatio();
			if (phaseTarget.BaseId == 0x45AF && HasWildfire) _reserveHeatForPandora = false;
			else if (IsBurst && phaseTarget.BaseId is 0x45A9 or 0x45AB && QueenObjectiveIn == 0f)
				_reserveHeatForPandora = true;
		}

		if (_lastAttackableQueenPhase == 0x459F
			&& Svc.Objects.SearchById(_lastAttackableQueenPhaseObjectId) is IBattleChara shiva
			&& shiva.BaseId == 0x459F && shiva.GameObjectId == _lastAttackableQueenPhaseObjectId)
		{
			if (shiva.IsCasting && shiva.CastActionId == 40224 && shiva.TotalCastTime > 0f)
			{
				_absoluteZeroCastEnd = encounterTime + Math.Max(0f, shiva.TotalCastTime - shiva.CurrentCastTime);
				_crystalReturnAt = -1f;
			}
			else if (_absoluteZeroCastEnd >= 0f)
			{
				// Native FRU: raidwide 0.9s, knockback 2.3s, then crystals 18.9s after the observed cast finishes.
				_crystalReturnAt = encounterTime >= _absoluteZeroCastEnd && shiva.GetHealthRatio() is > 0f and <= 0.20f
					? encounterTime + 22.1f : -1f;
				_absoluteZeroCastEnd = -1f;
			}
			else if (_crystalReturnAt >= 0f && shiva.GetHealthRatio() is not (> 0f and <= 0.20f))
				_crystalReturnAt = -1f;
		}
		else if (_absoluteZeroCastEnd >= 0f || _crystalReturnAt >= 0f)
		{
			_absoluteZeroCastEnd = -1f;
			_crystalReturnAt = -1f;
		}
		if (_crystalReturnAt >= 0f && encounterTime >= _crystalReturnAt) _crystalReturnAt = -1f;
	}
}
