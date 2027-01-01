using System.ComponentModel;
using ECommons.DalamudServices;
using RotationSolver.Rotations.Melee.Viper;

namespace RotationSolver.RebornRotations.Melee;

/// <summary>
/// Canonical encounter-aware Viper rotation.
/// Burst scheduling (Reawaken, Serpent's Ire, and Uncoiled Fury) is isolated
/// behind a pure snapshot/decision boundary, matching the MCH Sync+ architecture.
/// </summary>
[Rotation("VPR Sync", CombatType.PvE, GameVersion = "7.55",
	Description = "Encounter-aware Viper burst using BossMod timelines when available, with safe raid-buff synchronization and Reawaken/Serpent Offering pooling.")]
public sealed class VPR_SyncPlus : VPR_Reborn
{
	private const float PartyBurstCycle = 120f;
	private const float ReawakenExecutionWindow = VPRSyncPlusPolicy.MinimumReawakenWindow;

	#region Config
	[RotationConfig(CombatType.PvE, Name = "Burst strategy",
		Section = "Burst", Order = 100,
		Tooltip = "Automatic uses encounter timelines, predicts future raid-buff windows, and reserves burst for the dungeon boss. Trust party buffs waits for a live raid buff instead of a prediction. Personal ignores party buffs entirely.")]
	private VPRSyncPlusPlan SyncPlusBurstPlan { get; set; } = VPRSyncPlusPlan.Automatic;

	[RotationConfig(CombatType.PvE, Name = "Use BossMod Reborn timeline",
		Section = "Burst", Order = 110,
		Tooltip = "Uses predicted downtime and vulnerability windows when the active BossMod module provides them. Falls back safely when timeline data is unavailable.")]
	private bool UseEncounterTimeline { get; set; } = true;

	[RotationConfig(CombatType.PvE, Name = "Use an opener potion",
		Section = "Potions", Order = 200,
		Tooltip = "Drinks in the first 30 seconds, after Serpent's Ire and before the first Reawaken.")]
	private bool UseOpenerMedicine { get; set; } = true;

	[RotationConfig(CombatType.PvE, Name = "Use a second potion",
		Section = "Potions", Order = 210,
		Tooltip = "Allows a later potion when Serpent's Ire burst is ready inside the configured timing window.")]
	private bool UseSecondBurstMedicine { get; set; } = true;

	[Range(300f, 480f, ConfigUnitType.Seconds, 1f)]
	[RotationConfig(CombatType.PvE, Name = "Second potion time", Parent = nameof(UseSecondBurstMedicine),
		Section = "Potions", Order = 220,
		Tooltip = "Earliest encounter time for later potions. The default allows cooldown-ready potions from five minutes; the rotation still waits for an executable burst.")]
	private float SecondMedicineTime { get; set; } = 300f;

	[RotationConfig(CombatType.PvE, Name = "Show advanced settings",
		Section = "Advanced", Order = 400,
		Tooltip = "Reveals optional synchronization, diagnostics, and timing controls. Defaults are recommended for normal use.")]
	private bool AdvancedTiming { get; set; } = false;

	[RotationConfig(CombatType.PvE, Name = "Raid-buff anchor", Parent = nameof(AdvancedTiming),
		Section = "Advanced", Order = 410,
		Tooltip = "Automatic accepts a significant overlap. Selecting a job lets only that job move the learned two-minute anchor; all party buffs are still counted for overlap.")]
	private VPRSyncPlusAnchorJob AnchorJob { get; set; } = VPRSyncPlusAnchorJob.Automatic;

	[RotationConfig(CombatType.PvE, Name = "Enable burst diagnostics", Parent = nameof(AdvancedTiming),
		Section = "Advanced", Order = 420,
		Tooltip = "Logs decision changes during combat and writes a burst summary after the fight. Records confirmed burst casts and decision changes for troubleshooting.")]
	private bool LogBurstReport { get; set; } = true;

	[Range(0f, 45f, ConfigUnitType.Seconds, 1f)]
	[RotationConfig(CombatType.PvE, Name = "Maximum burst hold", Parent = nameof(AdvancedTiming),
		Section = "Advanced", Order = 430,
		Tooltip = "Limits optional waiting from the first eligible Reawaken candidate deferred by strategy. Physical infeasibility can still block entry.")]
	private float MaximumBurstHoldSeconds { get; set; } = 30f;

	[Range(0f, 10f, ConfigUnitType.Seconds, 0.5f)]
	[RotationConfig(CombatType.PvE, Name = "Partial-overlap wait", Parent = nameof(AdvancedTiming),
		Section = "Advanced", Order = 440,
		Tooltip = "Briefly waits for missing tracked raid buffs when the active buffs can still cover the burst payload.")]
	private float OverlapWaitSeconds { get; set; } = 6f;

	[Range(0f, 15f, ConfigUnitType.Seconds, 0.5f)]
	[RotationConfig(CombatType.PvE, Name = "Burst look-ahead", Parent = nameof(AdvancedTiming),
		Section = "Advanced", Order = 450,
		Tooltip = "How far ahead the scheduler considers predicted raid buffs or encounter opportunities.")]
	private float LookAheadSeconds { get; set; } = 8f;
	#endregion

	#region State
	private VPRSyncPlusCadence _partyCadence = VPRSyncPlusCadence.Empty;
	private float _cadenceLastEncounterTime = -1f;
	private readonly HashSet<StatusInfo> _cadenceObservedBuffs = [];
	private float _partyBurstStartedAt = -1f;
	// One optional-wait lease. An eligible candidate rejection is decision evidence, not a native dispatch.
	private float _burstReadyAt = -1f;
	private float _readyLastEncounterTime = -1f;
	private VPRSyncPlusHoldObservation _holdObservation = VPRSyncPlusHoldObservation.Empty;
	private float _lastEncounterTime = -1f;
	private bool _partyBurstWasActive;
	private bool _anchorWasWorthy;
	private bool _burstWasReady;
	private readonly HashSet<StatusInfo> _observedPartyBuffs = [];
	private readonly Dictionary<StatusInfo, VPRSyncPlusObservedWindow> _learnedBuffWindows = [];
	private string? _expectedPartyBuffs;
	private float _lastPartyBuffScanAt = -1f;
	private bool _lastPartyBuffScanInCombat;
	private int _lastPartyBuffScanVersion = -1;
	private ulong _lastPartyBuffScanTarget;
	private readonly SyncDungeonTracker _dungeon = new("[VPR Sync] Dungeon state: ", "Reawaken");
	private int _activePartyBuffs;
	private int _expectedPartyBuffsCount;
	private bool _anchorJobActive;
	private int _activeAnchorJobs;
	private int _expectedAnchorJobs;
	private float _shortestActivePartyBuffRemaining = float.MaxValue;
	private VPRSyncPlusDecision _decision = VPRSyncPlusDecision.Default;
	private float _timingComputedAt = float.MinValue;
	private ulong _timingComputedTarget;
	private int _timingComputedResources;
	private VPRSyncPlusTimingChoice _timingChoice;
	private float _decisionComputedAt = float.MinValue;
	private bool _decisionComputedInCombat;
	private ulong _decisionComputedTarget;
	private readonly List<VPRSyncPlusBurstUse> _burstUses = [];
	private float _totalHeldSeconds;
	private string _lastReportedReasonKey = string.Empty;
	private string _pendingBurstReason = string.Empty;
	private int _pendingBurstActiveBuffs;
	private int _pendingBurstExpectedBuffs;
	#endregion

	private static float EncounterTime => DataCenter.CombatTimeRaw;
	private bool PartyBurstActive => _activePartyBuffs > 0;
	private bool SignificantPartyBurstActive => PartyBurstActive
		&& VPRSyncPlusPolicy.IsSignificantPartyBurst(_activeAnchorJobs, _expectedAnchorJobs);
	private bool FullPartyBurstActive => _expectedPartyBuffsCount > 0
		&& _activePartyBuffs >= _expectedPartyBuffsCount;
	private float SecondsInPartyBurst => _partyBurstStartedAt < 0f ? 0f : EncounterTime - _partyBurstStartedAt;
	private float BurstHeldFor => _burstReadyAt < 0f ? 0f : EncounterTime - _burstReadyAt;
	private IBattleChara? _burstCandidateTarget;
	private VPRSyncPlusDecision? _candidateDecision;
	private IBattleChara? SchedulerTarget => _burstCandidateTarget ?? CurrentTarget ?? HostileTarget;
	private bool IsCurrentTargetBoss => SchedulerTarget?.IsBossFromIcon() == true;
	private bool TargetDying => SchedulerTarget?.IsDying() == true;

	private bool TargetEndsBeforeBurstPayload
	{
		get
		{
			var target = SchedulerTarget;
			var ttk = target?.GetTTK() ?? float.NaN;
			return !float.IsNaN(ttk) && ttk < ReawakenExecutionWindow;
		}
	}

	private bool HasPartyBurstSources
	{
		get
		{
			UpdateExpectedPartyBuffs();
			return _expectedPartyBuffsCount > 0;
		}
	}

	private bool AutomaticDungeon => SyncPlusBurstPlan == VPRSyncPlusPlan.Automatic
		&& DataCenter.Territory?.ContentType == TerritoryContentType.Dungeons;
	private bool SynchronizePartyBurst => SyncPlusBurstPlan != VPRSyncPlusPlan.Personal
		&& !AutomaticDungeon && HasPartyBurstSources;
	private bool TimelineEnabled => UseEncounterTimeline;
	private bool TimelineAvailable => TimelineEnabled && BMRActive;
	private float DowntimeIn => TimelineEnabled ? BMRDowntimeIn : float.MaxValue;
	private bool DowntimeWithin(float seconds) => TimelineEnabled && BMRDowntimeWithin(seconds);

	private bool ProtectNextDungeonBossBurst => AutomaticDungeon
		&& _dungeon.BossCompleted
		&& !_dungeon.BossEncounter
		&& !IsCurrentTargetBoss
		&& SerpentsIrePvE.EnoughLevel
		&& SerpentsIrePvE.Cooldown.WillHaveOneCharge(30f);

	private bool ReserveBurst
	{
		get
		{
			UpdateDungeonTracker();
			return VPRSyncPlusPolicy.ShouldReserve(
				IsBurst,
				AutomaticDungeon && _dungeon.BankBurst,
				ProtectNextDungeonBossBurst,
				_dungeon.BossEncounter || IsCurrentTargetBoss);
		}
	}

	private float? SecondsUntilExpectedPartyBurst
		=> _partyCadence.ExpectedIn(EncounterTime, PartyBurstCycle, MaximumBurstHoldSeconds);

	private bool ReawakenReady => HasReadyToReawaken || (SerpentsLineageTrait.EnoughLevel && SerpentOffering >= 50);
	private float PlannedBurstWindow => TimingChoice.Advance && TimingChoice.Count > 0
		? TimingChoice.Count * ReawakenCycle - OuroborosPvE.Cooldown.RecastTimeOneChargeRaw
		: VPRSyncPlusPolicy.PlannedBurstWindow(HasReadyToReawaken, SerpentOffering, ReawakenExecutionWindow, GCDTime(1));
	private float ReawakenPayload => ReawakenPvE.Cooldown.RecastTimeOneChargeRaw
		+ 4f * FirstGenerationPvE.Cooldown.RecastTimeOneChargeRaw;
	private float ReawakenCycle => ReawakenPayload + OuroborosPvE.Cooldown.RecastTimeOneChargeRaw;
	private float ReawakenAdmission => Math.Max(ReawakenExecutionWindow, Math.Max(ReawakenPayload, ReawakenPvE.Config.TimeToKill));
	// Actor death is terminal only in verified final-phase encounter contexts. Unknown contexts preserve pooling.
	private float CandidateFinalKillIn => SchedulerTarget?.GameObjectId == HostileTarget?.GameObjectId
		&& VPRSyncPlusTiming.IsFinalContext(DataCenter.TerritoryID, SchedulerTarget?.BaseId ?? 0) ? FinalKillIn : float.NaN;
	private bool NormalComboPending => IsLastComboAction(ActionID.SteelFangsPvE, ActionID.ReavingFangsPvE,
		ActionID.HuntersStingPvE, ActionID.SwiftskinsStingPvE, ActionID.SteelMawPvE, ActionID.ReavingMawPvE,
		ActionID.HuntersBitePvE, ActionID.SwiftskinsBitePvE);
	private VPRSyncPlusTimingChoice TimingChoice
	{
		get
		{
			if (!IsBurst || ReserveBurst || NormalComboPending || !NODREAD || HasReawakenedActive || AnguineTributeStacks > 0
				|| !SynchronizePartyBurst || SyncPlusBurstPlan == VPRSyncPlusPlan.TrustParty) return default;
			var target = SchedulerTarget?.GameObjectId ?? 0;
			var resources = HashCode.Combine(SerpentOffering, RattlingCoilStacks, HasReadyToReawaken, NoAbilityReady,
				StatusHelper.PlayerStatusTime(true, StatusID.Medicated), StatusHelper.PlayerStatusTime(true, StatusID.ReadyToReawaken),
				NormalComboRemaining, GCDTime(1));
			if (_timingComputedAt == EncounterTime && _timingComputedTarget == target && _timingComputedResources == resources)
				return _timingChoice;
			_timingComputedAt = EncounterTime;
			_timingComputedTarget = target;
			_timingComputedResources = resources;
			return _timingChoice = CalculateTimingChoice();
		}
	}
	private VPRSyncPlusTimingChoice CalculateTimingChoice()
	{
		if (!IsBurst || ReserveBurst || NormalComboPending || !NODREAD || HasReawakenedActive || AnguineTributeStacks > 0 || !SynchronizePartyBurst || SyncPlusBurstPlan == VPRSyncPlusPlan.TrustParty
			|| !OuroborosPvE.EnoughLevel || !FourthLegacyPvE.EnoughLevel || ReawakenCycle <= 0f) return default;
		var windows = LearnedBurstWindows();
		if (windows.Length == 0) return default;
		var vulnerableIn = BMRVulnerableIn;
		var vulnerableEnd = BMRVulnerableEndIn;
		var vulnerabilityOpen = vulnerableEnd is > 0f and < float.MaxValue
			&& (!(vulnerableIn is > 0f and < float.MaxValue) || vulnerableEnd <= vulnerableIn);
		if (TimelineAvailable && (vulnerabilityOpen || vulnerableIn is > 0f && vulnerableIn <= LookAheadSeconds)) return default;
		var legacyWindow = VPRSyncPlusPolicy.PlannedBurstWindow(HasReadyToReawaken, SerpentOffering, ReawakenExecutionWindow, GCDTime(1));
		var legacyDecision = VPRSyncPlusScheduler.Evaluate(BuildSnapshot(legacyWindow));
		if (legacyDecision.ForceRelease || legacyDecision.Downtime != VPRSyncPlusDowntimeAction.None
			|| VPRSyncPlusPolicy.StableDecisionReason(legacyDecision.Reason) == "vulnerability window") return default;
		if (legacyDecision.PaidGaugePool) return default;
		var wait = legacyDecision.Burst == VPRSyncPlusBurstGate.Commit || (!HasReadyToReawaken && SerpentOffering == 100)
			? 0f
			: PartyBurstActive
				? FullPartyBurstActive ? 0f : Math.Max(0f, VPRSyncPlusPolicy.EffectiveOverlapWait(
					_shortestActivePartyBuffRemaining, legacyWindow, OverlapWaitSeconds) - SecondsInPartyBurst)
				: SecondsUntilExpectedPartyBurst ?? float.NaN;
		var ireIn = SerpentsIrePvE.EnoughLevel && SerpentsIrePvE.IsEnabled && RattlingCoilStacks < MaxRattling
			? SerpentsIrePvE.Cooldown.RecastTimeRemainOneCharge : float.MaxValue;
		var funded = Math.Clamp(SerpentOffering / 50, 0, 2) + (HasReadyToReawaken ? 1 : 0);
		if (!HasReadyToReawaken && funded > 0 && ireIn <= ReawakenCycle) funded++;
		var entryWait = HasReadyToReawaken
			? Math.Min(wait, Math.Max(0f, StatusHelper.PlayerStatusTime(true, StatusID.ReadyToReawaken) - GCDTime(2))) : wait;
		var latestEntry = Math.Max(entryWait, Math.Max(UncoiledFuryPvE.Cooldown.RecastTimeOneChargeRaw,
			3f * HuntersCoilPvE.Cooldown.RecastTimeOneChargeRaw)) + Math.Max(0, funded - 1) * ReawakenCycle;
		// Do not credit future upkeep refreshes or entries the native user timers would reject.
		if (SwiftTime <= latestEntry + Math.Max(SwiftTimer, ReawakenPayload)
			|| HuntersTime <= latestEntry + Math.Max(HuntersTimer, ReawakenPayload)) return default;
		return VPRSyncPlusTiming.Choose(HasReadyToReawaken, SerpentOffering,
			ireIn, wait,
			StatusHelper.PlayerStatusTime(true, StatusID.ReadyToReawaken),
			TimelineAvailable ? DowntimeIn : float.MaxValue, CandidateFinalKillIn,
			ReawakenPvE.Cooldown.RecastTimeOneChargeRaw, FirstGenerationPvE.Cooldown.RecastTimeOneChargeRaw,
			OuroborosPvE.Cooldown.RecastTimeOneChargeRaw,
			float.MaxValue, 0f,
			RattlingCoilStacks > 1 && NoAbilityReady && !WillSwiftEnd && !WillHunterEnd,
			UncoiledFuryPvE.Cooldown.RecastTimeOneChargeRaw, GCDTime(2), windows,
			HasReadyToReawaken && VicewinderPvE.EnoughLevel && VicewinderPvE.IsEnabled
				&& VicewinderPvE.Cooldown.CurrentCharges > 0 && SerpentOffering <= 90 && SerpentOffering % 50 < 40
				&& RattlingCoilStacks < MaxRattling && NoAbilityReady && !WillSwiftEnd && !WillHunterEnd,
			HuntersCoilPvE.Cooldown.RecastTimeOneChargeRaw, ReawakenAdmission);
	}

	private VPRSyncPlusBuffWindow[] LearnedBurstWindows()
	{
		// A disputed epoch must not leak a second speculative forecast through learned per-buff windows.
		if (_partyCadence.IsDisputed) return [];
		var result = new List<VPRSyncPlusBuffWindow>();
		foreach (var buff in Buffs)
		{
			if (!VPRSyncPlusPolicy.ShouldExpectPartyBuff(EncounterTime, _observedPartyBuffs.Contains(buff))) continue;
			if (!_learnedBuffWindows.TryGetValue(buff, out var observed)) return [];
			if (buff.Type == StatusType.Debuff && observed.Target != (SchedulerTarget?.GameObjectId ?? 0)) return [];
			if (SyncPartyBuffs.Remaining(buff, SchedulerTarget, Player != null) is > 0f and float remaining)
				result.Add(new(0f, remaining));
			else
			{
				var start = observed.Start + PartyBurstCycle - EncounterTime;
				while (start < -MaximumBurstHoldSeconds) start += PartyBurstCycle;
				if (start < 0f) return [];
				result.Add(new(start, start + observed.Duration));
			}
		}
		if (StatusHelper.PlayerStatusTime(true, StatusID.Medicated) is > 0f and float medicine)
			result.Add(new(0f, medicine));
		return result.ToArray();
	}
	private float NormalComboRemaining
	{
		get
		{
			var single = IsLastComboAction(ActionID.SteelFangsPvE, ActionID.ReavingFangsPvE,
				ActionID.HuntersStingPvE, ActionID.SwiftskinsStingPvE);
			var aoe = IsLastComboAction(ActionID.SteelMawPvE, ActionID.ReavingMawPvE,
				ActionID.HuntersBitePvE, ActionID.SwiftskinsBitePvE);
			var venom = single ? StatusHelper.PlayerStatusTime(true, StatusID.HindsbaneVenom,
				StatusID.HindstungVenom, StatusID.FlanksbaneVenom, StatusID.FlankstungVenom)
				: aoe ? StatusHelper.PlayerStatusTime(true, StatusID.GrimhuntersVenom, StatusID.GrimskinsVenom) : 0f;
			return VPRSyncPlusPolicy.ComboDeadline(LiveComboTime, venom);
		}
	}
	private bool FinishNormalCombo => VPRSyncPlusPolicy.ShouldFinishNormalCombo(
		NormalComboPending, NormalComboRemaining, PlannedBurstWindow, GCDTime(1));

	private VPRSyncPlusDecision Decision
	{
		get
		{
			if (_candidateDecision.HasValue) return _candidateDecision.Value;
			var now = EncounterTime;
			var inCombat = InCombat;
			var targetId = SchedulerTarget?.GameObjectId ?? 0;
			if (now == _decisionComputedAt && inCombat == _decisionComputedInCombat
				&& targetId == _decisionComputedTarget) return _decision;

			_decisionComputedAt = now;
			_decisionComputedInCombat = inCombat;
			_decisionComputedTarget = targetId;
			UpdateBurstTracker();
			UpdateDungeonTracker();

			_decision = EvaluateBurstDecision();

			if (_decision.Burst == VPRSyncPlusBurstGate.Commit && ReawakenReady)
			{
				_pendingBurstReason = _decision.Reason;
				_pendingBurstActiveBuffs = _activePartyBuffs;
				_pendingBurstExpectedBuffs = _expectedPartyBuffsCount;
			}

			var reasonKey = VPRSyncPlusPolicy.StableDecisionReason(_decision.Reason);
			if (LogBurstReport && reasonKey != _lastReportedReasonKey && InCombat)
			{
				_lastReportedReasonKey = reasonKey;
				Svc.Log.Info($"[VPR Sync] {now:F1}s {_decision.Burst}/{_decision.Resources}: {_decision.Reason} (buffs {_activePartyBuffs}/{_expectedPartyBuffsCount}, Gauge {SerpentOffering}, Anguine {AnguineTributeStacks})");
			}

			RecordBurstCasts();
			LogRotationState();
			return _decision;
		}
	}

	private VPRSyncPlusSnapshot BuildSnapshot(float plannedWindow)
		=> new VPRSyncPlusSnapshot(
				IsBurst,
				ReserveBurst,
				SynchronizePartyBurst,
				SyncPlusBurstPlan == VPRSyncPlusPlan.TrustParty,
				ReawakenReady,
				ReawakenReady || (SerpentsIrePvE.Cooldown.WillHaveOneCharge(LookAheadSeconds)),
				BurstHeldFor,
				TimelineAvailable,
				DowntimeIn,
				TimelineEnabled ? BMRVulnerableIn : float.MaxValue,
				TimelineEnabled ? BMRVulnerableEndIn : float.MaxValue,
				PartyBurstActive,
				FullPartyBurstActive,
				SecondsInPartyBurst,
				SecondsUntilExpectedPartyBurst,
				ReawakenExecutionWindow,
				MaximumBurstHoldSeconds,
				VPRSyncPlusPolicy.EffectiveOverlapWait(
					_shortestActivePartyBuffRemaining,
					plannedWindow,
					OverlapWaitSeconds),
				LookAheadSeconds,
				HasReadyToReawaken,
				SerpentOffering,
				SerpentsIrePvE.EnoughLevel && SerpentsIrePvE.IsEnabled && SerpentsIrePvE.Cooldown.ElapsedAfter(ReawakenDelayTimer),
				HasReadyToReawaken && StatusHelper.PlayerWillStatusEnd(GCDTime(2), true, StatusID.ReadyToReawaken));

	private VPRSyncPlusDecision EvaluateBurstDecision()
	{
		var decision = VPRSyncPlusScheduler.Evaluate(BuildSnapshot(PlannedBurstWindow));
		if (IsBurst && !ReserveBurst && ReawakenReady && decision.Downtime == VPRSyncPlusDowntimeAction.None
			&& SyncPlusBurstPlan != VPRSyncPlusPlan.TrustParty
			&& !PartyBurstActive && VPRSyncPlusPolicy.StableDecisionReason(decision.Reason) != "vulnerability window"
			&& PackageRelease)
			return new(VPRSyncPlusBurstGate.Commit, VPRSyncPlusResourcePlan.Spend,
				"paid Reawaken fits potion before the next raid-buff window", ForceRelease: true);
		if (IsBurst && !ReserveBurst && ReawakenReady && decision.Downtime == VPRSyncPlusDowntimeAction.None
			&& SyncPlusBurstPlan != VPRSyncPlusPlan.TrustParty
			&& VPRSyncPlusPolicy.StableDecisionReason(decision.Reason) != "vulnerability window"
			&& (TimingChoice.Advance || (!PartyBurstActive && VPRSyncPlusTiming.FinalPackageWins(HasReadyToReawaken, SerpentOffering,
				SerpentsIrePvE.EnoughLevel && SerpentsIrePvE.IsEnabled && RattlingCoilStacks < MaxRattling ? SerpentsIrePvE.Cooldown.RecastTimeRemainOneCharge : float.MaxValue,
				SecondsUntilExpectedPartyBurst, CandidateFinalKillIn, ReawakenPayload, ReawakenCycle, ReawakenAdmission))))
			return new(VPRSyncPlusBurstGate.Commit, VPRSyncPlusResourcePlan.Spend,
				"complete hit schedule improves learned windows or the final kill", ForceRelease: true);
		return decision;
	}

	private bool PackageRelease => VPRSyncPlusPolicy.ShouldReleasePotion(
		HasReadyToReawaken, SerpentOffering,
		SynchronizePartyBurst && !PartyBurstActive ? SecondsUntilExpectedPartyBurst : null,
		StatusHelper.PlayerStatusTime(true, StatusID.Medicated),
		SchedulerTarget?.GetTTK() ?? float.NaN,
		TimelineAvailable ? DowntimeIn : float.MaxValue, ReawakenExecutionWindow);

	private bool EarnedIreCoilLoss => !NormalComboPending && EarnedIreCoilLossAt(GCDTime(1));
	private bool EarnedIreCoilLossAt(float fundingTime) => !HasReadyToReawaken && NoAbilityReady && NODREAD
		&& !HasReawakenedActive && AnguineTributeStacks == 0 && HasHostilesInRange
		&& SerpentsIrePvE.EnoughLevel && SerpentsIrePvE.IsEnabled && ReawakenPvE.EnoughLevel && ReawakenPvE.IsEnabled
		&& SwiftTime > fundingTime + Math.Max(SwiftTimer, ReawakenPayload)
		&& HuntersTime > fundingTime + Math.Max(HuntersTimer, ReawakenPayload)
		&& (!TimelineAvailable || DowntimeIn >= fundingTime + ReawakenAdmission)
		&& VPRSyncPlusTiming.EarnsCoilLoss(true, SerpentOffering, CandidateFinalKillIn,
			fundingTime, UncoiledFuryPvE.Cooldown.RecastTimeOneChargeRaw, ReawakenPayload, minimumAdmission: ReawakenAdmission);
	private bool EarnedViceCoilLoss => !HasReadyToReawaken && NoAbilityReady && NODREAD
		&& !HasReawakenedActive && AnguineTributeStacks == 0 && HasHostilesInRange
		&& ReawakenPvE.EnoughLevel && ReawakenPvE.IsEnabled && VicewinderPvE.IsEnabled
		&& (!TimelineAvailable || DowntimeIn >= 3f * HuntersCoilPvE.Cooldown.RecastTimeOneChargeRaw + ReawakenAdmission)
		&& VPRSyncPlusTiming.EarnsCoilLoss(false, SerpentOffering, CandidateFinalKillIn,
			3f * HuntersCoilPvE.Cooldown.RecastTimeOneChargeRaw,
			UncoiledFuryPvE.Cooldown.RecastTimeOneChargeRaw, ReawakenPayload,
			(IsLastComboAction(ActionID.HuntersStingPvE, ActionID.SwiftskinsStingPvE, ActionID.HuntersBitePvE, ActionID.SwiftskinsBitePvE) ? 1f
				: IsLastComboAction(ActionID.SteelFangsPvE, ActionID.ReavingFangsPvE, ActionID.SteelMawPvE, ActionID.ReavingMawPvE) ? 2f : 3f) * GCDTime(1), ReawakenAdmission);

	private bool PrioritizeEarnedGenerator => IsBurst && NoAbilityReady && !ReserveBurst
		&& ((EarnedIreCoilLoss && SerpentsIrePvE.CanUse(out _))
			|| (EarnedViceCoilLoss && LiveComboTime > GCDTime(3) && IsSwift && !FinishNormalCombo
				&& VicewinderPvE.CanUse(out _, usedUp: true)
				&& CandidateAllowsBurst(VicewinderPvE, () => EarnedViceCoilLoss)));

	#region Burst & Action Hooks
	private bool ShouldCommitPersonalBurst => Decision.Burst == VPRSyncPlusBurstGate.Commit;
	private bool ShouldHoldFlexibleResources => Decision.Resources == VPRSyncPlusResourcePlan.Bank;

	private bool ShouldUseReawaken => Decision.WantsReawaken && ReawakenEntryFeasible;

	private bool ReawakenEntryFeasible
		=> VPRSyncPlusPolicy.ShouldUseReawaken(
			true,
			ReawakenReady,
			SwiftTime > SwiftTimer,
			HuntersTime > HuntersTimer,
			TargetEndsBeforeBurstPayload,
			!TargetDying || (float.IsFinite(CandidateFinalKillIn) && CandidateFinalKillIn >= ReawakenAdmission),
			TimelineAvailable,
			DowntimeWithin(ReawakenExecutionWindow));

	private bool ShouldDelayIreToken
	{
		get
		{
			// A verified final kill can still spend Ire's coil. Otherwise save an unusable token for the next boss.
			if (!SerpentsLineageTrait.EnoughLevel || !ReawakenPvE.EnoughLevel || !IsCurrentTargetBoss
				|| float.IsFinite(CandidateFinalKillIn)) return false;
			var life = SchedulerTarget?.GetTTK() ?? float.NaN;
			if (!(life >= 0f && life <= Math.Max(0f, WeaponRemain) + ReawakenAdmission)) return false;
			var returnsIn = BMRDowntimeEndIn;
			return !(TimelineAvailable && DowntimeIn is > 0f and < float.MaxValue
				&& returnsIn >= DowntimeIn && returnsIn + GCDTime(1) < 30f);
		}
	}

	private bool ShouldUseSerpentsIre
		=> !ShouldDelayIreToken && VPRSyncPlusPolicy.ShouldUseSerpentsIre(
			IsBurst && !ReserveBurst,
			(RattlingCoilStacks < MaxRattling || EarnedIreCoilLoss),
			SerpentsIrePvE.Cooldown.HasOneCharge);

	protected override bool AllowSerpentsIre => ShouldUseSerpentsIre;
	protected override bool AllowReawaken => IsBurst && !FinishNormalCombo && ShouldUseReawaken;

	// Coil and Uncoiled Fury follow-ups fill both weave slots, so hold new ones back when Serpent's Ire is about to come up.
	private bool IreDueWithin(float window) => IsBurst && !ReserveBurst && !HasReadyToReawaken && !ShouldDelayIreToken
		&& HasHostilesInRange && RattlingCoilStacks < MaxRattling
		&& SerpentsLineageTrait.EnoughLevel && SerpentsIrePvE.EnoughLevel && SerpentsIrePvE.IsEnabled
		&& ReawakenPvE.EnoughLevel && ReawakenPvE.IsEnabled
		&& SerpentsIrePvE.Cooldown.RecastTimeRemainOneCharge is >= 0f and var ireIn && ireIn <= window
		&& (!SerpentsIrePvE.Cooldown.HasOneCharge || SerpentsIrePvE.CanUse(out _));

	// A pending Coil pair cannot be put off, so Fury waits until both it and Ire are out.
	private bool HoldFuryForIre => IreDueWithin(UncoiledFuryPvE.Cooldown.RecastTimeOneChargeRaw
		+ (DreadActive ? 2f * HuntersCoilPvE.Cooldown.RecastTimeOneChargeRaw : 0f));
	// Vicewinder commits to two Coils, so it has to be done well before Ire.
	private bool HoldViceForIre => IreDueWithin(GCDTime(1) + 2f * HuntersCoilPvE.Cooldown.RecastTimeOneChargeRaw);

	protected override bool AllowViceCombo => !HoldViceForIre && !ViceReserveForIre && (RattlingCoilStacks < MaxRattling || EarnedViceCoilLoss)
		&& !FinishNormalCombo && (TimingChoice.ViceBefore || !VPRSyncPlusPolicy.ShouldDelayViceCombo(
		SynchronizePartyBurst, ReawakenReady, PartyBurstActive, SecondsUntilExpectedPartyBurst,
		GCDTime(3) + 1f,
		SwiftTime > Math.Max(SwiftTimer, GCDTime(3) + 1f)
			&& HuntersTime > Math.Max(HuntersTimer, GCDTime(3) + 1f), ShouldHoldFlexibleResources));
	// Fury needs both weave slots. Reserve them only with room for both a native Vice fallback and imminent Ire.
	private bool ReserveWeaveForIre => ViceReserveForIre && !ShouldCommitPersonalBurst && !Decision.ForceRelease;
	private bool ViceReserveForIre => IsBurst && !ReserveBurst && !HasReadyToReawaken
		&& NoAbilityReady && NODREAD && !HasReawakenedActive && AnguineTributeStacks == 0
		&& RattlingCoilStacks + 1 < MaxRattling && HasHostilesInRange && !TargetDying
		&& SerpentsLineageTrait.EnoughLevel && SerpentsIrePvE.EnoughLevel && SerpentsIrePvE.IsEnabled
		&& ReawakenPvE.EnoughLevel && ReawakenPvE.IsEnabled
		&& SerpentsIrePvE.Cooldown.RecastTimeRemainOneCharge is >= 0f and var ireIn && ireIn <= GCDTime(1)
		&& (!SerpentsIrePvE.Cooldown.HasOneCharge || SerpentsIrePvE.CanUse(out _))
		&& SwiftTime > GCDTime(1) + Math.Max(SwiftTimer, ReawakenPayload)
		&& HuntersTime > GCDTime(1) + Math.Max(HuntersTimer, ReawakenPayload)
		&& (SchedulerTarget?.GetTTK() ?? 0f) > GCDTime(1) + ReawakenAdmission
		&& (!TimelineAvailable || DowntimeIn > GCDTime(1) + ReawakenAdmission)
		&& Decision.Downtime == VPRSyncPlusDowntimeAction.None && !TimingChoice.FuryBefore;

	protected override bool AllowUncoiledFury => !HoldFuryForIre && !ReserveWeaveForIre && !PrioritizeEarnedGenerator && (!FinishNormalCombo || !HasHostilesInRange)
		&& VPRSyncPlusPolicy.ShouldSpendUncoiledFury(
		ShouldHoldFlexibleResources, PartyBurstActive, RattlingCoilStacks, MaxRattling,
		HasHostilesInRange, TimingChoice.FuryBefore || TargetDying || (MedicineUncoiledFury && StatusHelper.PlayerHasStatus(true, StatusID.Medicated)));
	protected override bool PreferUncoiledFury => PartyBurstActive || SpendFuryBeforeFreeReawaken;
	// A free token held across a jump must not prevent spending coils before it.
	protected override bool SpendFuryBeforeFreeReawaken => HasReadyToReawaken && (Decision.Downtime != VPRSyncPlusDowntimeAction.None || TimingChoice.FuryBefore);
	protected override bool AllowBurstMedicine => ShouldCommitPersonalBurst && !ReserveBurst;

	protected override bool TryUseReawaken(out IAction? act)
	{
		var deferred = false;
		var preview = IBaseAction.ActionPreview;
		if (IsBurst && ReawakenPvE.CanUse(out act, skipComboCheck: true))
		{
			var admitted = CandidateAllowsBurst(ReawakenPvE, () =>
			{
				var allowed = AllowReawaken;
				deferred = !allowed && Decision.VoluntaryHold && !FinishNormalCombo && ReawakenEntryFeasible;
				return allowed;
			});
			// Observe after restoring the native candidate scope. A provisional
			// decision never commits the clock, and alternate admitted candidates
			// invalidate candidate-only rejection evidence in this invocation.
			_holdObservation = _holdObservation.Note(EncounterTime, preview, admitted, deferred);
			if (admitted) return true;
		}
		act = null;
		return false;
	}

	protected override bool TryUseUncoiledFury(out IAction? act, bool preferred = false)
	{
		if (UncoiledFuryPvE.CanUse(out act, usedUp: true)
			&& CandidateAllowsBurst(UncoiledFuryPvE, () => (!preferred || PreferUncoiledFury) && AllowUncoiledFury)) return true;
		act = null;
		return false;
	}

	protected override bool TryUseViceCombo(bool aoe, out IAction? act)
	{
		var action = aoe ? VicepitPvE : VicewinderPvE;
		if (action.CanUse(out act, usedUp: true)
			&& CandidateAllowsBurst(action, () => AllowViceCombo)) return true;
		act = null;
		return false;
	}

	protected override bool AttackAbility(IAction nextGCD, out IAction? act)
	{
		IAction? selectedAction = null;
		var allowed = nextGCD is IBaseAction selected && CandidateAllowsBurst(selected, () =>
		{
			if (ShouldDelayIreToken) return false;
			if (RattlingCoilStacks < MaxRattling) return base.AttackAbility(nextGCD, out selectedAction);
			return IsBurst && !ReserveBurst && EarnedIreCoilLossAt(Math.Max(.1f, WeaponRemain))
				&& SerpentsIrePvE.CanUse(out selectedAction);
		});
		act = selectedAction;
		return allowed;
	}

	private bool CandidateAllowsBurst(IBaseAction action, Func<bool> allowed)
	{
		var candidate = action.Target.Target;
		// Self-centred attacks value a hostile they actually affect, rather than the player target.
		if (candidate?.GameObjectId == Player?.GameObjectId)
		{
			IBattleChara? first = null;
			candidate = null;
			foreach (var t in action.Target.AffectedTargets)
			{
				first ??= t;
				if (t.GameObjectId == SchedulerTarget?.GameObjectId)
				{
					candidate = t;
					break;
				}
			}
			candidate ??= first;
		}
		if (candidate == null) return false;

		var previousTarget = _burstCandidateTarget;
		var previousDecision = _candidateDecision;
		try
		{
			_burstCandidateTarget = candidate;
			UpdateExpectedPartyBuffs();
			_candidateDecision = EvaluateBurstDecision();
			return allowed();
		}
		finally
		{
			_burstCandidateTarget = previousTarget;
			_candidateDecision = previousDecision;
			UpdateExpectedPartyBuffs();
		}
	}

	protected override bool GeneralGCD(out IAction? act)
	{
		_ = Decision;
		if (NoAbilityReady && !FinishNormalCombo && TimingChoice.ViceBefore
			&& TryUseViceCombo(false, out act)
			&& CandidateAllowsBurst(VicewinderPvE, () => TimingChoice.ViceBefore)) return true;
		if (NoAbilityReady && !FinishNormalCombo && TimingChoice.FuryBefore
			&& TryUseUncoiledFury(out act, preferred: true)
			&& CandidateAllowsBurst(UncoiledFuryPvE, () => TimingChoice.FuryBefore)) return true;
		return base.GeneralGCD(out act);
	}

	protected override bool EmergencyAbility(IAction nextGCD, out IAction? act)
	{
		_ = Decision;
		if (NoAbilityReady && ShouldUseOpenerBurstMedicine(nextGCD) && UseBurstMedicine(out act)) return true;
		// Keep Legacy/Twinfang/Twinblood ahead of potion use.
		// A selected Reawaken has passed CanUse, including its target and action checks.
		if (NoAbilityReady && nextGCD.IsTheSameTo(false, ReawakenPvE)
			&& CandidateAllowsBurst(ReawakenPvE, ShouldUseSelectedBurstMedicine)
			&& UseBurstMedicine(out act)) return true;
		return base.EmergencyAbility(nextGCD, out act);
	}

	// Attack abilities only run with a hostile in range. Serpent's Ire needs none, so take it while the boss is
	// away if the free Reawaken will still be there on the return.
	protected override bool GeneralAbility(IAction nextGCD, out IAction? act)
	{
		if (ShouldUseIreWhileAway && SerpentsIrePvE.CanUse(out act)) return true;
		return base.GeneralAbility(nextGCD, out act);
	}

	private bool ShouldUseIreWhileAway => IsBurst && !ReserveBurst && InCombat && !HasHostilesInRange && !HasReadyToReawaken
		&& TimelineAvailable && RattlingCoilStacks < MaxRattling
		&& SerpentsLineageTrait.EnoughLevel && ReawakenPvE.EnoughLevel && ReawakenPvE.IsEnabled
		// An end that comes before the next start means the downtime is running now.
		&& BMRDowntimeEndIn < DowntimeIn && BMRDowntimeEndIn + GCDTime(1) < 30f;

	private bool ShouldUseOpenerBurstMedicine(IAction nextGCD)
		=> IsBurst && !ReserveBurst && VPRSyncPlusPolicy.ShouldUseOpenerMedicine(
			UseOpenerMedicine, InCombat, EncounterTime,
			!SerpentsIrePvE.EnoughLevel || SerpentsIrePvE.Cooldown.IsCoolingDown,
			nextGCD.IsTheSameTo(false, ReawakenPvE));

	private bool ShouldUseSelectedBurstMedicine()
		=> VPRSyncPlusPolicy.ShouldUseSecondMedicine(
			UseSecondBurstMedicine, EncounterTime, SecondMedicineTime,
			AllowBurstMedicine, AllowReawaken, true);

	private static bool IsTrackedBurstAction(ActionID id) => id is ActionID.SerpentsIrePvE
		or ActionID.ReawakenPvE or ActionID.OuroborosPvE or ActionID.UncoiledFuryPvE;
	#endregion

	#region Tracking and Diagnostics
	private void ResetPartyBurstAnchor()
	{
		_timingComputedAt = float.MinValue;
		_partyCadence = VPRSyncPlusCadence.Empty;
		_cadenceLastEncounterTime = -1f;
		_cadenceObservedBuffs.Clear();
		_anchorWasWorthy = false;
		_lastPartyBuffScanAt = -1f;
		_lastPartyBuffScanVersion = -1;
	}

	public override void OnTerritoryChanged()
	{
		base.OnTerritoryChanged();
		ResetPartyBurstAnchor();
		_burstReadyAt = _readyLastEncounterTime = -1f;
		_holdObservation = VPRSyncPlusHoldObservation.Empty;
		_lastEncounterTime = float.MaxValue;
		_decisionComputedAt = float.MinValue;
	}

	protected override void UpdateInfo()
	{
		base.UpdateInfo();
		ObservePartyCadence();
		ObserveReadyEpisode();
	}

	// TryInvoke calls UpdateInfo before UpdatePreview or action selection. Keep this
	// observation independent of the Decision getter and speculative target evaluation.
	private void ObservePartyCadence()
	{
		var encounterTime = EncounterTime;
		if (VPRSyncPlusPolicy.ShouldResetEncounter(_cadenceLastEncounterTime, encounterTime, InCombat))
			ResetPartyBurstAnchor();
		_cadenceLastEncounterTime = InCombat ? encounterTime : 0f;
		if (!InCombat) return;

		StatusList();
		// Separate observation set: target-specific previews cannot alter how many jobs
		// are expected for the authoritative cadence edge observation.
		var scan = SyncPartyBuffs.Scan(Buffs, null, null, null, Player != null, true,
			AnchorJob == VPRSyncPlusAnchorJob.Automatic ? null : AnchorJob.ToString(), _cadenceObservedBuffs,
			observed => VPRSyncPlusPolicy.ShouldExpectPartyBuff(encounterTime, observed), scanAllObservedHostiles: true);
		var anchorWorthy = IsAnchorWorthy(scan.AnchorJobActive, scan.ActiveAnchorJobs, scan.ExpectedAnchorJobs);
		if (anchorWorthy && !_anchorWasWorthy)
		{
			var next = _partyCadence.Observe(encounterTime, true, PartyBurstCycle);
			if (next != _partyCadence)
			{
				_partyCadence = next;
				_timingComputedAt = float.MinValue;
				_decisionComputedAt = float.MinValue;
			}
		}
		_anchorWasWorthy = anchorWorthy;
	}

	// Before previews: consume prior invocation's selection evidence once. This
	// preserves candidate-order independence and never treats a recommendation as a cast.
	private void ObserveReadyEpisode()
	{
		var now = EncounterTime;
		var prior = _burstReadyAt;
		var reset = VPRSyncPlusPolicy.ShouldResetEncounter(_readyLastEncounterTime, now, InCombat);
		_readyLastEncounterTime = InCombat ? now : 0f;
		var ready = InCombat && IsBurst && ReawakenReady && !HasReawakenedActive
			&& AnguineTributeStacks == 0 && ReawakenPvE.EnoughLevel && ReawakenPvE.IsEnabled;
		var previous = reset ? VPRSyncPlusHoldObservation.Empty : _holdObservation;
		_burstReadyAt = previous.AdvanceLease(reset ? -1f : prior, now, ready);
		_holdObservation = VPRSyncPlusHoldObservation.Empty;
		if (_burstReadyAt != prior)
		{
			_decisionComputedAt = float.MinValue;
			_timingComputedAt = float.MinValue;
		}
	}

	private void UpdateBurstTracker()
	{
		var encounterTime = EncounterTime;
		var elapsed = _lastEncounterTime < 0f ? 0f : Math.Max(0f, encounterTime - _lastEncounterTime);
		if (VPRSyncPlusPolicy.ShouldResetEncounter(_lastEncounterTime, encounterTime, InCombat))
		{
			ReportFight();
			// Cadence has its own observation-clock reset in UpdateInfo. Do not erase a new opener edge here.
			_timingComputedAt = float.MinValue;
			_lastPartyBuffScanAt = -1f;
			_lastPartyBuffScanVersion = -1;
			_lastEncounterTime = -1f;
			_partyBurstStartedAt = -1f;
			_lastRotationState = string.Empty;
			_partyBurstWasActive = false;
			_burstWasReady = false;
			_pendingBurstReason = string.Empty;
			_pendingBurstActiveBuffs = 0;
			_pendingBurstExpectedBuffs = 0;
			_lastReportedReasonKey = string.Empty;
			_observedPartyBuffs.Clear();
			_learnedBuffWindows.Clear();
		}

		_lastEncounterTime = InCombat ? encounterTime : 0f;
		UpdateExpectedPartyBuffs();
		if (!InCombat) return;

		if (_burstWasReady && _decision.VoluntaryHold)
		{
			_totalHeldSeconds += elapsed;
		}

		// The overlap wait follows observed party cadence even if this action resolves another enemy.
		var partyBurstActive = _activeAnchorJobs > 0;
		if (partyBurstActive && !_partyBurstWasActive)
		{
			_partyBurstStartedAt = encounterTime;
		}
		else if (!partyBurstActive)
		{
			_partyBurstStartedAt = -1f;
		}
		_partyBurstWasActive = partyBurstActive;


		var burstReady = ReawakenReady && !HasReawakenedActive;
		_burstWasReady = burstReady;
	}

	private DateTime _lastReportedCastAt;
	private ActionID _lastSeenAction;
	private double _lastSeenActionAge = double.MaxValue;
	private void RecordBurstCasts()
	{
		if (!LogBurstReport) return;
		var age = TimeSinceLastAction.TotalSeconds;
		var changed = _lastSeenAction != DataCenter.LastAction || age < _lastSeenActionAge;
		_lastSeenActionAge = age;
		_lastSeenAction = DataCenter.LastAction;
		if (!changed) return;
		var recordActions = DataCenter.RecordActions;
		for (var i = recordActions.Length - 1; i >= 0; i--)
		{
			var cast = recordActions[i];
			if (cast.UsedTime <= _lastReportedCastAt) continue;
			_lastReportedCastAt = cast.UsedTime;
			if (!IsTrackedBurstAction((ActionID)cast.Action.RowId)) continue;
			_burstUses.Add(new(EncounterTime, _activePartyBuffs, _expectedPartyBuffsCount,
				_decision.Reason, false, DowntimeIn));
			Svc.Log.Info($"[VPR Sync] {EncounterTime:F1}s CONFIRMED {cast.Action.Name}; observed buffs {_activePartyBuffs}/{_expectedPartyBuffsCount}; {_decision.Reason} (buff sample at observation, not damage snapshot)");
		}
	}

	private void ReportFight()
	{
		if (!LogBurstReport || _burstUses.Count == 0)
		{
			_burstUses.Clear();
			_totalHeldSeconds = 0f;
			return;
		}

		Svc.Log.Info($"[VPR Sync] Fight report: {_burstUses.Count} burst uses, {_totalHeldSeconds:F1}s sampled strategic defer time (not native executable time).");
		_burstUses.Clear();
		_totalHeldSeconds = 0f;
	}

	private void UpdateExpectedPartyBuffs()
	{
		StatusList();
		var encounterTime = EncounterTime;
		var buffsVersion = PartyBuffsVersion;
		var targetId = SchedulerTarget?.GameObjectId ?? 0;
		if (encounterTime == _lastPartyBuffScanAt
			&& InCombat == _lastPartyBuffScanInCombat
			&& buffsVersion == _lastPartyBuffScanVersion
			&& targetId == _lastPartyBuffScanTarget)
		{
			return;
		}

		_lastPartyBuffScanAt = encounterTime;
		_lastPartyBuffScanInCombat = InCombat;
		_lastPartyBuffScanVersion = buffsVersion;
		_lastPartyBuffScanTarget = targetId;
		var scan = SyncPartyBuffs.Scan(Buffs, SchedulerTarget, CurrentTarget, HostileTarget, Player != null, InCombat,
			AnchorJob == VPRSyncPlusAnchorJob.Automatic ? null : AnchorJob.ToString(), _observedPartyBuffs,
			observed => VPRSyncPlusPolicy.ShouldExpectPartyBuff(encounterTime, observed),
			(buff, remaining) =>
			{
			if (InCombat && remaining > 0f)
			{
				if (!_learnedBuffWindows.TryGetValue(buff, out var learned)
					|| encounterTime > learned.Start + learned.Duration + 1f
					|| (buff.Type == StatusType.Debuff && learned.Target != targetId))
					_learnedBuffWindows[buff] = new(encounterTime, remaining, buff.Type == StatusType.Buff ? 0 : targetId);
				else
					_learnedBuffWindows[buff] = learned with { Duration = Math.Max(learned.Duration, encounterTime - learned.Start + remaining) };
			}
			});

		_activePartyBuffs = scan.Active;
		_expectedPartyBuffsCount = scan.Expected;
		_anchorJobActive = scan.AnchorJobActive;
		_activeAnchorJobs = scan.ActiveAnchorJobs;
		_expectedAnchorJobs = scan.ExpectedAnchorJobs;
		_shortestActivePartyBuffRemaining = scan.ShortestActiveRemaining;

		// The scan-cache guard above only skips redundant work; whether to log is decided here,
		// by comparing the actual result, not a proxy for it.
		var expectedNames = scan.ExpectedNames;
		if (expectedNames == _expectedPartyBuffs) return;

		_expectedPartyBuffs = expectedNames;
		Svc.Log.Info($"[VPR Sync] Watching party buffs: {(expectedNames.Length == 0 ? "none; personal burst" : expectedNames)}");
	}

	/// <summary>
	/// True when the live buffs look like a raid burst rather than one job using a cooldown off cycle; only such a
	/// window may move the anchor. Reads what <see cref="UpdateExpectedPartyBuffs"/> last found.
	/// </summary>
	private bool IsAnchorWorthy(bool anchorJobActive, int activeJobs, int expectedJobs)
		=> AnchorJob != VPRSyncPlusAnchorJob.Automatic
			? anchorJobActive
			: VPRSyncPlusPolicy.IsSignificantPartyBurst(activeJobs, expectedJobs);

	private void UpdateDungeonTracker()
		=> _dungeon.Update(AutomaticDungeon, DataCenter.TerritoryID, InCombat, IsCurrentTargetBoss, EncounterTime);

	private string _lastRotationState = string.Empty;
	private void LogRotationState()
	{
		if (!LogBurstReport) return;

		var state =
			$"burst:[reawaken:{(AllowReawaken ? 1 : 0)} ire:{(ShouldUseSerpentsIre ? 1 : 0)}] "
			+ $"res[bank:{(ShouldHoldFlexibleResources ? 1 : 0)}] "
			+ $"gauge[serpent:{SerpentOffering} anguine:{AnguineTributeStacks} uncoiled:{RattlingCoilStacks}] "
			+ $"plan[{_decision.Burst}/{_decision.Resources}: {VPRSyncPlusPolicy.StableDecisionReason(_decision.Reason)}] "
			+ $"entry[{(Decision.UrgentEntry ? "urgent" : Decision.WantsReawaken ? "attempt" : Decision.VoluntaryHold ? "defer" : "unavailable/reserved")}] "
			+ $"buffs[{_activePartyBuffs}/{_expectedPartyBuffsCount}] "
			+ $"cadence[{(_partyCadence.IsDisputed ? "uncertain" : _partyCadence.StableAt < 0f ? "learning" : "learned")}]";
		// Log individual vetoes only while a ready burst is blocked. Boolean transitions
		// keep this bounded; continuous countdown values would produce a line every frame.
		if (ReawakenReady && !HasReawakenedActive && !AllowReawaken)
			state += $" veto[auto:{!IsBurst} combo:{FinishNormalCombo} swift:{!(SwiftTime > SwiftTimer)}"
				+ $" hunter:{!(HuntersTime > HuntersTimer)} dying:{TargetDying} short:{TargetEndsBeforeBurstPayload}"
				+ $" downtime:{DowntimeWithin(ReawakenExecutionWindow)} commit:{!ShouldCommitPersonalBurst}"
				+ $" pool:{Decision.PaidGaugePool} entry:{Decision.WantsReawaken}"
				+ $" target:{SchedulerTarget?.GameObjectId:X}]";

		if (state == _lastRotationState) return;
		_lastRotationState = state;
		Svc.Log.Info($"[VPR Sync] {EncounterTime:F1}s {state}");
	}
	#endregion

	public override void DisplayRotationStatus()
	{
		base.DisplayRotationStatus();
		var decision = Decision;

		ImGui.Text($"VPR Sync: {decision.Burst} - {decision.Reason}");
		ImGui.Text("Buff timing: Reawaken and Uncoiled Fury; Ire uses its cooldown.");
		ImGui.Text($"Resources: {(decision.Resources == VPRSyncPlusResourcePlan.Bank ? "banking" : "spending")}");
		var plan = SyncPlusBurstPlan switch
		{
			VPRSyncPlusPlan.Automatic => "Automatic (timeline + dungeons)",
			VPRSyncPlusPlan.TrustParty => "Trust party buffs",
			_ => "Solo / ignore party buffs",
		};
		ImGui.Text($"Plan: {plan}");
		ImGui.Text($"Scheduler: {(TimelineAvailable ? $"BossMod timeline ({DataCenter.BMRActiveModuleName ?? "active"})" : "party-buff prediction (no timeline)")}");
		ImGui.Text($"Watching: {(_expectedPartyBuffs?.Length > 0 ? _expectedPartyBuffs : "no party buffs")} ({_activePartyBuffs}/{_expectedPartyBuffsCount} live)");

		if (TimelineAvailable)
		{
			ImGui.Text($"Next downtime: {Describe(DowntimeIn)}   Next vulnerability: {Describe(BMRVulnerableIn)}");
		}
		else
		{
			var expected = SecondsUntilExpectedPartyBurst;
			ImGui.Text(expected.HasValue
				? $"Predicted party burst in: {expected.Value:F1}s"
				: _partyCadence.IsDisputed ? "Predicted party burst: uncertain cadence" : "Predicted party burst in: learning first window");
		}
	}

	private static string Describe(float seconds)
		=> seconds is <= 0f or float.MaxValue ? "unknown" : $"{seconds:F1}s";
}

#region Types
internal enum VPRSyncPlusPlan
{
	[Description("Automatic (timeline + dungeons)")]
	Automatic,

	[Description("Trust party buffs")]
	TrustParty,

	[Description("Solo / ignore party buffs")]
	Personal,
}

internal enum VPRSyncPlusAnchorJob
{
	[Description("Automatic (significant overlap)")]
	Automatic,

	AST,
	BRD,
	DNC,
	DRG,
	MNK,
	NIN,
	PCT,
	RDM,
	RPR,
	SCH,
	SMN,
}

internal enum VPRSyncPlusBurstGate
{
	Free,
	Hold,
	Commit,
}

internal enum VPRSyncPlusResourcePlan
{
	Spend,
	Bank,
}

internal enum VPRSyncPlusDowntimeAction
{
	None,
	Dump,
	HoldCeiling,
}

internal readonly record struct VPRSyncPlusDecision(
	VPRSyncPlusBurstGate Burst,
	VPRSyncPlusResourcePlan Resources,
	string Reason,
	VPRSyncPlusDowntimeAction Downtime = VPRSyncPlusDowntimeAction.None,
	bool ForceRelease = false,
	bool PaidGaugePool = false,
	bool UrgentEntry = false,
	bool ReservedHold = false)
{
	// The resource strategy and effective entry intent are explicit. An expiring
	// token or capped gauge can request entry without authorizing unrelated resources.
	internal bool WantsReawaken => Burst == VPRSyncPlusBurstGate.Commit || UrgentEntry;
	internal bool VoluntaryHold => Burst == VPRSyncPlusBurstGate.Hold && !WantsReawaken
		&& Downtime == VPRSyncPlusDowntimeAction.None && !ReservedHold;
	internal static VPRSyncPlusDecision Default
		=> new(VPRSyncPlusBurstGate.Free, VPRSyncPlusResourcePlan.Spend, "starting up");
}

internal readonly record struct VPRSyncPlusBurstUse(
	float At,
	int ActiveBuffs,
	int ExpectedBuffs,
	string Reason,
	bool InVulnerabilityWindow,
	float DowntimeIn);

internal readonly record struct VPRSyncPlusSnapshot(
	bool AutoBurst,
	bool Reserved,
	bool SynchronizeParty,
	bool RequireLiveParty,
	bool BurstReady,
	bool BurstReadySoon,
	float BurstHeldFor,
	bool TimelineActive,
	float DowntimeIn,
	float VulnerableIn,
	float VulnerableEndIn,
	bool PartyBurstActive,
	bool FullPartyBurstActive,
	float SecondsInPartyBurst,
	float? PredictedPartyBurstIn,
	float PayloadWindow,
	float MaximumHold,
	float OverlapWait,
	float LookAhead,
	bool FreeReawaken,
	int SerpentOffering = 0,
	bool IrePoolSoon = false,
	bool FreeTokenExpiring = false);
#endregion

// Per-invocation decision evidence. A native CanUse result followed by an optional
// policy denial is not a dispatch receipt. A later admitted recommendation cancels
// only provisional denial evidence, never an already-started funded episode.
internal readonly record struct VPRSyncPlusHoldObservation(float FirstDeferredAt, bool EntryRecommended)
{
	internal static VPRSyncPlusHoldObservation Empty => new(-1f, false);

	internal VPRSyncPlusHoldObservation Note(float now, bool preview, bool admitted, bool deferred)
	{
		if (preview || !float.IsFinite(now) || now < 0f) return this;
		if (admitted) return this with { EntryRecommended = true };
		if (!deferred) return this;
		return this with { FirstDeferredAt = FirstDeferredAt < 0f ? now : Math.Min(FirstDeferredAt, now) };
	}

	internal float AdvanceLease(float startedAt, float now, bool ready)
	{
		if (!ready || !float.IsFinite(now) || now < 0f) return -1f;
		if (startedAt >= 0f && startedAt <= now) return startedAt;
		return !EntryRecommended && FirstDeferredAt >= 0f && FirstDeferredAt <= now ? FirstDeferredAt : -1f;
	}
}

// Immutable observation state. The previous anchor is a reference for a conflicting
// onset, not a usable forecast while disputed. A missed cycle alone does not invalidate it.
internal readonly record struct VPRSyncPlusCadence(float StableAt, float CandidateAt, float LastOnsetAt, int Cycle)
{
	internal static VPRSyncPlusCadence Empty => new(-1f, -1f, -1f, 0);
	internal bool IsDisputed => CandidateAt >= 0f;

	internal VPRSyncPlusCadence Observe(float onset, bool significant, float cycle)
	{
		if (!significant || !float.IsFinite(onset) || onset < 0f || onset <= LastOnsetAt || !float.IsFinite(cycle) || !(cycle > 0f)) return this;
		if (StableAt < 0f) return new(onset, -1f, onset, 1);
		// A recurrence of the original epoch (also after a skipped cycle) wins over an
		// unconfirmed candidate. This is a new real observation, not extrapolation.
		if (VPRSyncPlusPolicy.ShouldObservePartyBurst(StableAt, onset, cycle))
			return new(onset, -1f, onset, VPRSyncPlusPolicy.AdvancePartyBurstCycle(Cycle, StableAt, onset, cycle));

		var tolerance = VPRSyncPlusPolicy.PartyBurstRecurrenceTolerance;
		if (onset - LastOnsetAt <= tolerance) return this; // same burst cluster / duplicate status edges
		if (IsDisputed)
		{
			var elapsed = onset - CandidateAt;
			// Retain the first conflicting onset through early off-cycle noise.
			if (elapsed < cycle - tolerance) return this;
			if (elapsed <= cycle + tolerance)
				return new(onset, -1f, onset, VPRSyncPlusPolicy.AdvancePartyBurstCycle(Cycle, StableAt, onset, cycle));
			// Candidate expired without corroboration. The old anchor is still disputed;
			// start a new candidate, never resurrect an unconfirmed projection.
		}
		return this with { CandidateAt = onset, LastOnsetAt = onset };
	}

	internal float? ExpectedIn(float now, float cycle, float hold)
	{
		if (StableAt < 0f || IsDisputed || !float.IsFinite(now) || !float.IsFinite(cycle) || !(cycle > 0f) || !float.IsFinite(hold) || hold < 0f) return null;
		var next = StableAt + cycle;
		while (next < now - hold)
			next += cycle;
		return next - now;
	}
}

internal readonly record struct VPRSyncPlusObservedWindow(float Start, float Duration, ulong Target);
internal readonly record struct VPRSyncPlusBuffWindow(float Start, float End);
internal readonly record struct VPRSyncPlusTimingChoice(bool Advance, int Count, bool FuryBefore, bool ViceBefore = false);

internal static class VPRSyncPlusTiming
{
	// Native territory / BossMod module OID identities; earlier phases and unverified duties are not final kills.
	internal static bool IsFinalContext(uint territory, uint baseId) => (territory, baseId) is
		(1232, 0x43AE) or // Wicked Thunder P2
		(1263, 0x472E) or // Howling Blade P2
		(1321, 0x4ADF) or // Vamp Fatale
		(1323, 0x4B57) or (1323, 0x4B58) or // Red Hot and Deep Blue
		(1325, 0x4AEC) or // The Tyrant
		(1327, 0x4B02) or // Lindwurm P2
		(1238, 0x45AF) or // Pandora
		(1363, 0x4C37);   // Kefka P5

	internal static bool EarnsCoilLoss(bool ire, int gauge, float finalKill, float fundingTime, float furyGcd, float payload, float alternativeFundingTime = float.MaxValue, float minimumAdmission = VPRSyncPlusPolicy.MinimumReawakenWindow)
	{
		// Only a proven extra complete final-kill Reawaken earns sacrificing a 1,020-potency coil.
		var funded = ire ? gauge < 40 : gauge is >= 40 and < 50;
		var admission = Math.Max(payload, minimumAdmission);
		return funded && fundingTime > 0f && furyGcd > 0f && payload > 0f
			&& finalKill >= fundingTime + admission && finalKill < furyGcd + Math.Min(fundingTime, alternativeFundingTime) + admission;
	}

	internal static bool FinalPackageWins(bool free, int gauge, float ireIn, float? predicted,
		float finalKill, float payload, float cycle, float minimumAdmission = VPRSyncPlusPolicy.MinimumReawakenWindow)
	{
		var admission = Math.Max(payload, minimumAdmission);
		if (!float.IsFinite(finalKill) || !(finalKill >= admission) || !(cycle > 0f) || predicted is not > 0f) return false;
		var count = Math.Clamp(gauge / 50, 0, 2) + (free ? 1 : 0);
		if (!free && count > 0 && ireIn <= cycle) count++;
		int Fits(float delay) => Math.Min(count, Math.Max(0, 1 + (int)MathF.Floor((finalKill - delay - admission) / cycle)));
		return Fits(0f) > Fits(predicted.Value);
	}

	internal static VPRSyncPlusTimingChoice Choose(bool free, int gauge, float ireIn, float predicted,
		float tokenRemaining, float downtime, float finalKill, float entryGcd, float generationGcd, float recoveryGcd,
		float comboRemaining, float comboRecovery, bool spareFury, float furyGcd, float tokenMargin, VPRSyncPlusBuffWindow[] windows, bool spareVice = false, float coilGcd = 0f, float minimumAdmission = VPRSyncPlusPolicy.MinimumReawakenWindow)
	{
		var payload = entryGcd + 4f * generationGcd;
		var cycle = payload + recoveryGcd;
		if (!(entryGcd > 0f) || !(generationGcd > 0f) || !(recoveryGcd > 0f)
			|| !(predicted >= 0f) || windows.Length == 0) return default;
		var count = Math.Clamp(gauge / 50, 0, 2) + (free ? 1 : 0);
		if (!free && count > 0 && ireIn <= cycle) count++;
		if (count == 0) return default;
		var available = Math.Min(downtime, finalKill >= 0f ? finalKill : float.MaxValue);
		var baselineWait = free ? Math.Min(predicted, Math.Max(0f, tokenRemaining - tokenMargin)) : predicted;
		var baselineCount = Math.Min(count, 2);
		var baseline = Scores(baselineWait, baselineCount, 0);
		if (baseline == null) return default;
		var best = baseline;
		VPRSyncPlusTimingChoice chosen = default;
		for (var prefix = 0; prefix <= 2; prefix++)
		for (var front = 1; front <= count; front++)
		{
			if (prefix == 1 && !(free && spareFury && furyGcd > 0f)) continue;
			if (prefix == 2 && !(free && spareVice && coilGcd > 0f)) continue;
			var prefixDuration = prefix == 1 ? furyGcd : prefix == 2 ? 3f * coilGcd : 0f;
			var start = prefix == 0 ? 0f : baselineWait;
			if (prefix > 0 && tokenRemaining <= Math.Max(start, prefixDuration) + .7f) continue;
			var scores = Scores(start, front, prefix);
			if (scores == null || !Dominates(scores, best)) continue;
			best = scores;
			chosen = new(prefix == 0, comboRecovery > 0f ? front : (int)(scores[^3] / 5900f), prefix == 1, prefix == 2);
		}
		return chosen;

		float[]? Scores(float start, int front, int prefix)
		{
			var result = new float[windows.Length * 3 + 3];
			var prefixDuration = prefix == 1 ? furyGcd : prefix == 2 ? 3f * coilGcd : 0f;
			var first = Math.Max(start, prefixDuration);
			if (free && first >= tokenRemaining - .3f) return null;
			var pause = comboRecovery > 0f && front < count ? comboRecovery : 0f;
			// A normal combo can finish during the hold, or between complete Reawaken sequences.
			if (comboRecovery > 0f && first + front * cycle + comboRecovery >= comboRemaining)
			{
				if (front == baselineCount && prefix == 0 && start == baselineWait)
				{
					first = Math.Max(first, comboRecovery);
					pause = 0f;
				}
				else return null;
			}
			for (var i = 0; i < count; i++)
			{
				var at = first + i * cycle + (i >= front ? pause : 0f);
				if (at + Math.Max(payload, minimumAdmission) > available) continue;
				result[^3] += 5900f;
				Hit(at, 750f, 0);
				for (var g = 0; g < 4; g++)
				{
					var generation = at + entryGcd + g * generationGcd;
					Hit(generation, 680f, 0);
					Hit(generation + .7f, 320f, 0);
				}
				Hit(at + payload, 1150f, 0);
			}
			if (spareFury)
			{
				var at = prefix == 1 ? 0f : first + count * cycle + pause;
				if (at + 1.4f <= available) result[^2] += 1020f;
				Hit(at, 680f, 1); Hit(at + .7f, 170f, 1); Hit(at + 1.4f, 170f, 1);
			}
			if (spareVice)
			{
				var at = prefix == 2 ? 0f : first + count * cycle + pause + (spareFury && prefix != 1 ? furyGcd : 0f);
				if (at + 2f * coilGcd + 1.4f <= available) result[^1] += 2480f;
				Hit(at, 540f, 2);
				for (var c = 1; c <= 2; c++)
				{
					Hit(at + c * coilGcd, 630f, 2);
					Hit(at + c * coilGcd + .7f, 170f, 2);
					Hit(at + c * coilGcd + 1.4f, 170f, 2);
				}
			}
			return result;
			void Hit(float at, float potency, int family)
			{
				if (at > available) return;
				for (var w = 0; w < windows.Length; w++)
					if (at >= windows[w].Start && at < windows[w].End) result[w * 3 + family] += potency;
			}
		}
	}

	private static bool Dominates(float[] candidate, float[] incumbent)
	{
		var improves = false;
		for (var i = 0; i < candidate.Length; i++)
		{
			if (candidate[i] < incumbent[i]) return false;
			improves |= candidate[i] > incumbent[i];
		}
		return improves;
	}
}

internal static class VPRSyncPlusScheduler
{
	internal const string DowntimeDumpReason = "downtime too close for a full window; spending resources";
	internal const string PaidGaugeHoldReason = "banking paid Reawaken gauge for Ire or predicted raid buffs";

	private static bool Known(float seconds) => seconds is > 0f and < float.MaxValue;

	internal static VPRSyncPlusDecision Evaluate(VPRSyncPlusSnapshot s)
	{
		var d = EvaluateStrategy(s);
		// One authority: turn the legacy paid-only veto into an explicit bounded hold.
		// Keep the old flexible-resource Spend plan when only paid gauge was banked.
		var paid = VPRSyncPlusPolicy.ShouldPoolGauge(s.SynchronizeParty, s.PartyBurstActive,
			s.FreeReawaken, s.SerpentOffering, s.IrePoolSoon, s.PredictedPartyBurstIn, d.ForceRelease);
		if (paid && s.BurstReady && s.SerpentOffering >= 50 && d.Burst == VPRSyncPlusBurstGate.Commit)
			d = d with { Burst = VPRSyncPlusBurstGate.Hold, Reason = PaidGaugeHoldReason };
		var urgent = s.AutoBurst && s.BurstReady && d.Burst == VPRSyncPlusBurstGate.Hold
			&& d.Downtime == VPRSyncPlusDowntimeAction.None
			&& (s.FreeReawaken ? s.FreeTokenExpiring : s.SerpentOffering >= 100);
		return d with { PaidGaugePool = paid, UrgentEntry = urgent, ReservedHold = s.Reserved };
	}

	private static VPRSyncPlusDecision EvaluateStrategy(VPRSyncPlusSnapshot s)
	{
		if (!s.AutoBurst)
		{
			return new(VPRSyncPlusBurstGate.Free, VPRSyncPlusResourcePlan.Spend, "burst is off");
		}
		if (s.Reserved)
		{
			return new(VPRSyncPlusBurstGate.Hold, VPRSyncPlusResourcePlan.Bank, "reserved for the next boss");
		}

		var canHold = s.BurstHeldFor < s.MaximumHold;
		VPRSyncPlusDecision Hold(string reason, VPRSyncPlusResourcePlan resources)
			=> canHold
				? new(VPRSyncPlusBurstGate.Hold, resources, reason)
				: new(VPRSyncPlusBurstGate.Commit, VPRSyncPlusResourcePlan.Spend, "hold ceiling reached", ForceRelease: true);

		// 1. Downtime feasibility
		if (s.TimelineActive && Known(s.DowntimeIn))
		{
			if (s.DowntimeIn < s.PayloadWindow)
			{
				// A strategic deadline cannot make an unavailable window long enough.
				return new(VPRSyncPlusBurstGate.Hold, VPRSyncPlusResourcePlan.Spend, DowntimeDumpReason,
					VPRSyncPlusDowntimeAction.Dump);
			}
			if (s.BurstReady && s.DowntimeIn <= s.PayloadWindow + s.LookAhead)
			{
				var betterWindowFits = Known(s.VulnerableIn)
					&& s.VulnerableIn > 0f
					&& s.VulnerableIn <= s.DowntimeIn - s.PayloadWindow;
				var remainingOverlapWait = Math.Max(0f, s.OverlapWait - s.SecondsInPartyBurst);
				var partyWindowFits = s.SynchronizeParty && s.PartyBurstActive
					&& (s.FullPartyBurstActive
						|| s.OverlapWait <= 0f
						|| remainingOverlapWait + s.PayloadWindow <= s.DowntimeIn);
				var predictedWindowFits = s.SynchronizeParty
					&& s.PredictedPartyBurstIn is > 0f and float predicted
					&& predicted + s.PayloadWindow <= s.DowntimeIn;

				if (!betterWindowFits && !partyWindowFits && !predictedWindowFits)
				{
					return new(VPRSyncPlusBurstGate.Commit, VPRSyncPlusResourcePlan.Spend,
						"last full window before downtime", ForceRelease: true);
				}
			}
		}

		// 2. Vulnerability windows
		if (s.TimelineActive)
		{
			var insideWindow = Known(s.VulnerableEndIn)
				&& (!Known(s.VulnerableIn) || s.VulnerableEndIn <= s.VulnerableIn);

			if (insideWindow && s.BurstReady && s.VulnerableEndIn >= s.PayloadWindow * 0.5f)
			{
				return new(VPRSyncPlusBurstGate.Commit, VPRSyncPlusResourcePlan.Spend,
					"vulnerability window open", ForceRelease: true);
			}

			if (!insideWindow && Known(s.VulnerableIn))
			{
				var windowLength = Known(s.VulnerableEndIn)
					? s.VulnerableEndIn - s.VulnerableIn
					: float.MaxValue;
				var windowIsUseful = windowLength >= s.PayloadWindow * 0.5f;
				if (windowIsUseful && s.VulnerableIn <= s.LookAhead)
				{
					if (!s.PartyBurstActive)
					{
						return Hold($"vulnerability window in {s.VulnerableIn:F1}s", VPRSyncPlusResourcePlan.Bank);
					}
				}
			}
		}

		// 3. Raid buff overlap
		if (s.SynchronizeParty && s.PartyBurstActive)
		{
			if (s.FullPartyBurstActive || s.OverlapWait <= 0f || s.SecondsInPartyBurst >= s.OverlapWait)
			{
				return new(VPRSyncPlusBurstGate.Commit, VPRSyncPlusResourcePlan.Spend, "raid buffs are up");
			}
			return Hold("waiting for the rest of the raid buffs", VPRSyncPlusResourcePlan.Bank);
		}

		if (!s.SynchronizeParty)
		{
			return new(VPRSyncPlusBurstGate.Commit, VPRSyncPlusResourcePlan.Spend, "no party sync; personal burst");
		}

		// 4. Fallback prediction
		if (s.RequireLiveParty && s.BurstReadySoon)
		{
			return Hold("waiting for a live raid buff", VPRSyncPlusResourcePlan.Bank);
		}
		if (s.BurstReadySoon && s.PredictedPartyBurstIn.HasValue)
		{
			var predicted = s.PredictedPartyBurstIn.Value;
			// Once Ire supplies a free use, protect it for the known party window.
			// The existing hold ceiling and token-expiry action gate still release it.
			var predictionHorizon = s.FreeReawaken ? Math.Max(s.LookAhead, s.MaximumHold) : s.LookAhead;
			if (predicted <= predictionHorizon && predicted >= -s.MaximumHold)
			{
				return Hold($"raid buffs predicted in {predicted:F1}s", VPRSyncPlusResourcePlan.Bank);
			}
		}

		return new(VPRSyncPlusBurstGate.Commit, VPRSyncPlusResourcePlan.Spend, "no reason to wait", ForceRelease: !canHold);
	}
}

internal static class VPRSyncPlusPolicy
{
	internal const float MinimumReawakenWindow = 9.5f;
	internal static bool ShouldUseSecondMedicine(bool enabled, float now, float earliest,
		bool medicineAllowed, bool reawakenAllowed, bool nextIsReawaken)
		=> enabled && now >= earliest && medicineAllowed && reawakenAllowed && nextIsReawaken;

	// Around the third GCD, or earlier if the first Reawaken comes first, so the 30s potion covers it.
	internal static bool ShouldUseOpenerMedicine(bool enabled, bool inCombat, float now,
		bool ireUsed, bool nextIsReawaken)
		=> enabled && inCombat && now < 30f && ireUsed && (now >= 6f || nextIsReawaken);

	internal const float PartyBurstRecurrenceTolerance = 30f;

	internal static bool ShouldResetEncounter(float previous, float now, bool inCombat)
		=> previous >= 0f && (now < previous || (!inCombat && previous > 0f));

	internal static bool IsSignificantPartyBurst(int activeJobs, int expectedJobs)
		=> activeJobs > 0 && activeJobs * 2 >= expectedJobs;

	internal static bool ShouldReserve(
		bool autoBurst,
		bool bankDungeonBurst,
		bool protectNextBossBurst,
		bool bossEncounter)
		=> !autoBurst || ((bankDungeonBurst || protectNextBossBurst) && !bossEncounter);

	internal static bool ShouldUseReawaken(
		bool commitBurst,
		bool reawakenReady,
		bool swiftValid,
		bool hunterValid,
		bool targetEndsBeforePayload,
		bool targetAlive,
		bool timelineActive,
		bool downtimeImminent)
	{
		if (!reawakenReady || !targetAlive) return false;

		// Buff maintenance check: do not enter Reawaken if Swiftscaled or Hunter's Instinct would drop mid-burst
		if (!swiftValid || !hunterValid) return false;

		// Downtime check: do not start Reawaken if boss jumps in < 9.5s
		if (timelineActive && downtimeImminent) return false;

		if (targetEndsBeforePayload) return false;

		return commitBurst;
	}

	internal static bool ShouldUseSerpentsIre(
		bool burstAllowed,
		bool coilCapacity,
		bool ireReady)
		=> burstAllowed && coilCapacity && ireReady;

	internal static bool ShouldPoolGauge(bool synchronize, bool liveBuffs, bool freeReawaken,
		int gauge, bool ireSoon, float? predicted, bool forceRelease)
		=> !forceRelease && synchronize && !liveBuffs && !freeReawaken && gauge < 100
			&& (ireSoon || predicted is >= 0f and <= 45f);

	internal static bool ShouldSpendUncoiledFury(bool banking, bool liveBuffs, int coils,
		int capacity, bool inMelee, bool mustSpend)
		=> !banking || liveBuffs || coils >= capacity || !inMelee || mustSpend;

	internal static bool ShouldReleasePotion(bool freeReawaken, int gauge, float? predicted,
		float medicineRemaining, float targetLifetime, float downtimeIn, float payload)
	{
		// Spend a paid use only when the complete potion window precedes the learned raid window.
		// Overlapping windows need hit-by-hit valuation; completion counts alone can lose buffed Generations/Legacies.
		return !freeReawaken && gauge >= 50 && medicineRemaining >= payload
			&& predicted is float until && until >= medicineRemaining
			&& (!float.IsFinite(targetLifetime) || targetLifetime >= payload) && downtimeIn >= payload;
	}

	internal static float EffectiveOverlapWait(
		float shortestActiveBuffRemaining,
		float payloadWindow,
		float overlapWait)
		=> shortestActiveBuffRemaining <= payloadWindow + 1f ? 0f : overlapWait;

	// A second sequence needs the first Ouroboros recovery GCD as well as its own payload.
	internal static float PlannedBurstWindow(bool freeReawaken, int gauge, float singleWindow, float gcd)
		=> singleWindow + ((freeReawaken && gauge >= 50) || gauge >= 100 ? singleWindow + gcd : 0f);

	internal static bool ShouldFinishNormalCombo(bool pending, float remaining, float burstWindow, float gcd)
		=> pending && remaining > 0f && remaining <= burstWindow + gcd;

	internal static float ComboDeadline(float comboRemaining, float venomRemaining)
		=> venomRemaining > 0f ? Math.Min(comboRemaining, venomRemaining) : comboRemaining;

	internal static bool ShouldDelayViceCombo(bool synchronize, bool burstReady, bool liveBuffs,
		float? predicted, float viceWindow, bool upkeepSafe, bool holding)
		=> synchronize && burstReady && upkeepSafe
			&& (liveBuffs || predicted is float until && until <= viceWindow && (until >= 0f || holding));

	internal static string StableDecisionReason(string reason)
		=> reason.StartsWith("raid buffs predicted in ", StringComparison.Ordinal)
			? "raid buffs predicted"
			: reason.StartsWith("vulnerability window in ", StringComparison.Ordinal)
				? "vulnerability window"
				: reason;

	internal static bool ShouldExpectPartyBuff(float encounterTime, bool observedThisFight)
		=> encounterTime <= 30f || observedThisFight;

	internal static bool ShouldObservePartyBurst(
		float lastObservedAt, float observedAt, float cycle)
	{
		if (lastObservedAt < 0f) return true;
		var elapsed = observedAt - lastObservedAt;
		var cycles = MathF.Round(elapsed / cycle);
		return cycles >= 1f
			&& MathF.Abs(elapsed - cycles * cycle) <= PartyBurstRecurrenceTolerance;
	}

	internal static int AdvancePartyBurstCycle(
		int currentCycle,
		float lastObservedAt,
		float observedAt,
		float cycle)
	{
		if (lastObservedAt < 0f) return 1;
		var elapsedCycles = Math.Max(1, (int)MathF.Round((observedAt - lastObservedAt) / cycle));
		return currentCycle + elapsedCycles;
	}
}
