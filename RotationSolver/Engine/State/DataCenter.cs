using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Config;
using ECommons;
using ECommons.DalamudServices;
using ECommons.GameHelpers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using System.Collections.Concurrent;
using Action = Lumina.Excel.Sheets.Action;

namespace RotationSolver.Engine.State;

internal static partial class DataCenter
{
	public static List<IBattleChara> PartyMembers { get; set; } = [];

	public static List<IBattleChara> AllianceMembers { get; set; } = [];

	public static List<IBattleChara> AllHostileTargets { get; set; } = [];

	internal static HashSet<ulong> AllHostileTargetIds { get; } = [];

	public static IBattleChara? InterruptTarget { get; set; }

	public static IBattleChara? ProvokeTarget { get; set; }

	public static IBattleChara? DeathTarget { get; set; }

	public static IBattleChara? DispelTarget { get; set; }

	public static List<IBattleChara> AllTargets { get; set; } = [];
	public static Dictionary<float, List<IBattleChara>> TargetsByRange { get; set; } = [];

	public static IAction? CurrentInterceptedAction { get; set; }

	public static bool IsInDutyReplay()
	{
		if (!PlayerAvailable())
		{
			return false;
		}

		return Svc.Condition[ConditionFlag.DutyRecorderPlayback];
	}


	private static ulong _hostileTargetId = 0;
	private static bool _hasCastScythe = false;
	private static bool _hasCastAxe = false;
	private static bool _wasCastingCharyb = false;
	private static bool _tyrantShouldStopHealing = false;

	public static bool ResetActionConfigs { get; set; } = false;

	public static int PlayerSyncedLevel()
	{
		if (Player.IsLevelSynced)
		{
			return Player.SyncedLevel;
		}

		if (PlayerCurrentLevel < PlayerMaxLevel)
		{
			return PlayerCurrentLevel;
		}

		return PlayerMaxLevel;
	}

	public unsafe static int PlayerCurrentLevel
	{
		get
		{
			var playerState = PlayerState.Instance();
			return playerState == null ? 0 : playerState->CurrentLevel;
		}
	}

	public static int PlayerMaxLevel => Player.MaxLevel;

	public static bool IsActivated()
	{
		return Player.Available && (State || IsManual || Service.Config.TeachingMode) && !PvPAutomationBlocked;
	}

	public static bool IsActivatedIPC()
	{
		return Player.Available && (State || IsManual) && !PvPAutomationBlocked;
	}

	public static bool PlayerAvailable()
	{
		return Player.Available && Player.Object != null;
	}

	public static bool DalamudStagingEnabled = false;
	public static bool IsOnStaging()
	{
		try
		{
			var v = Svc.PluginInterface.GetDalamudVersion();
			if (v.BetaTrack != null && v.BetaTrack.Equals("release", StringComparison.CurrentCultureIgnoreCase))
			{
				DalamudStagingEnabled = false;
				return false;
			}
			else
			{
				DalamudStagingEnabled = true;
				return true;
			}
		}
		catch (Exception ex)
		{
			ex.Log("Probably CN or something");
			DalamudStagingEnabled = false;
			return false;
		}
	}

	public static bool AutoFaceTargetOnActionSetting()
	{
		return Svc.GameConfig.UiControl.GetBool(UiControlOption.AutoFaceTargetOnAction.ToString());
	}

	public static uint MoveModeSetting()
	{
		return Svc.GameConfig.UiControl.GetUInt(UiControlOption.MoveMode.ToString());
	}

	private static int _hostileTargetIndex = -1;

	internal static IBattleChara? HostileTarget
	{
		get
		{
			if (_hostileTargetId == 0)
			{
				return null;
			}

			if (_hostileTargetIndex >= 0 && Svc.Objects[_hostileTargetIndex] is IBattleChara inSlot && inSlot.GameObjectId == _hostileTargetId)
			{
				return inSlot;
			}

			var target = Svc.Objects.SearchById(_hostileTargetId) as IBattleChara;
			_hostileTargetIndex = target?.ObjectIndex ?? -1;
			return target;
		}
		set
		{
			_hostileTargetId = value?.GameObjectId ?? 0;
			_hostileTargetIndex = -1;
		}
	}

	internal static List<uint> PrioritizedNameIds { get; set; } = [];
	internal static List<uint> BlacklistedNameIds { get; set; } = [];
	internal static readonly Lock _nameIdLock = new();

	internal static void CopyBlacklistedNameIds(HashSet<uint> destination)
	{
		lock (_nameIdLock)
		{
			if (BlacklistedNameIds == null)
			{
				return;
			}

			for (var i = 0; i < BlacklistedNameIds.Count; i++)
			{
				_ = destination.Add(BlacklistedNameIds[i]);
			}
		}
	}

	internal static List<uint> RestrictedDotNameIds { get; set; } =
	[
		9214,
	];

	internal static List<uint> RestrictedActionNameIds { get; set; } =
	[
		14301, 14499,
	];

	internal static ConcurrentQueue<VfxNewData> VfxDataQueue { get; } = new();

	internal static List<ulong> TankbusterTargetIds { get; } = [];

	private static readonly Lock _tankbusterLock = new();
	internal static readonly Lock _attackedTargetsLock = new();
	private static readonly Lock _nextActsLock = new();

	internal static void CopyTankbusterTargetIds(List<ulong> destination)
	{
		destination.Clear();
		lock (_tankbusterLock)
		{
			destination.AddRange(TankbusterTargetIds);
		}
	}

	public static ICustomRotation? CurrentRotation { get; internal set; }
	public static DutyRotation? CurrentDutyRotation { get; internal set; }

	public static Dictionary<string, DateTime> SystemWarnings { get; set; } = [];
	public static bool HoldingRestore = false;

	internal static bool NoPoslock => Svc.Condition[ConditionFlag.OccupiedInEvent]
									  || !Service.Config.PoslockCasting
									  || Svc.KeyState[Service.Config.PoslockModifier.ToVirtual()]
									  || Svc.GamepadState.Raw(Dalamud.Game.ClientState.GamePad.GamepadButtons.R1) >=
									  0.5f
									  || (Service.Config.PosLockMouse && InputManager.IsLeftMouseDown() && InputManager.IsRightMouseDown());

	private static long _effectEndTick = long.MinValue;

	internal static void StartEffectTime(float seconds)
	{
		_effectEndTick = Environment.TickCount64 + (long)(seconds * 1000);
	}

	internal static int AttackedTargetsCount { get; set; } = 48;
	internal static Queue<(ulong id, DateTime time)> AttackedTargets { get; } = new(AttackedTargetsCount);

	internal static Queue<MacroItem> Macros { get; } = new Queue<MacroItem>();

	internal static bool InEffectTime => Environment.TickCount64 <= _effectEndTick;
	internal static Dictionary<ulong, uint> HealHP { get; set; } = [];
	internal static Dictionary<ulong, uint> ApplyStatus { get; set; } = [];
	internal static uint MPGain { get; set; }

	public static AutoStatus MergedStatus => AutoStatus | CommandStatus;
	public static AutoStatus AutoStatus { get; set; } = AutoStatus.None;
	public static AutoStatus CommandStatus { get; set; } = AutoStatus.None;

	private static readonly OwnedCommandQueue<IAction, CommandTarget?> CommandIntents = new();
	private static double CommandClock => Environment.TickCount64 / 1000d;

	public static IAction? CommandNextAction
	{
		get
		{
			lock (_nextActsLock)
			{
				var next = CommandIntents.Peek(CommandClock);
				while (next != null && IActionHelper.IsLastAction(false, next.Action))
				{
					CommandIntents.Remove(next);
					next = CommandIntents.Peek(CommandClock);
				}
				return next?.Action;
			}
		}
	}

	internal static CommandTarget? GetCommandTarget(IAction act)
	{
		lock (_nextActsLock)
			return CommandIntents.GetTarget(act.ID, CommandClock);
	}

	internal static void AddCommandAction(IAction act, double time, CommandTarget? target = null)
	{
		lock (_nextActsLock)
			CommandIntents.AddManual(act.ID, act, target, CommandClock + time);
	}

	internal static long BmrCommandGeneration
	{
		get { lock (_nextActsLock) return CommandIntents.Generation; }
	}

	internal static void InvalidateBmrCommands()
	{
		lock (_nextActsLock) CommandIntents.InvalidatePlans();
	}

	internal static bool AddBmrCommandAction(long generation, uint plannedActionId, IAction act, double deadline)
	{
		lock (_nextActsLock)
			return CommandIntents.AddPlan(generation, plannedActionId, act.ID, act, null, deadline);
	}

	internal static void MarkBmrCommandSelection(IAction action)
	{
		lock (_nextActsLock) CommandIntents.MarkPotentialSelection(action.ID, CommandClock);
	}

	internal static IReadOnlyList<uint> RetainBmrCommands(long generation, IReadOnlyDictionary<uint, double> deadlines,
		IReadOnlySet<uint>? transientlyBlocked = null)
	{
		lock (_nextActsLock) return CommandIntents.RetainPlans(generation, deadlines, transientlyBlocked, CommandClock);
	}


	public static IpcStateOverrides? IpcOverrides { get; set; }

	public static IpcStateOverrides? ActiveIpcOverrides => State ? IpcOverrides : null;

	public static TargetHostileType CurrentTargetToHostileType => ActiveIpcOverrides?.HostileType ?? Service.Config.HostileType;

	public static bool TargetFreelyEnabled => ActiveIpcOverrides?.TargetFreely ?? (Service.Config.TargetFreely || TargetFreelyOverride);

	public static bool AutoOffAfterCombatEnabled => ActiveIpcOverrides?.AutoOffAfterCombat ?? Service.Config.AutoOffAfterCombat;

	public static bool FriendlyPartyNpcHealRaiseEnabled => ActiveIpcOverrides?.FriendlyPartyNpcHealRaise ?? Service.Config.FriendlyPartyNpcHealRaise3;

	public static TargetingType? TargetingTypeOverride { get; set; }

	public static TargetingType TargetingType
	{
		get
		{
			if (TargetingTypeOverride.HasValue)
			{
				return TargetingTypeOverride.Value;
			}

			if (Service.Config.TargetingTypes.Count == 0)
			{
				Service.Config.TargetingTypes.Add(TargetingType.LowHP);
				Service.Config.TargetingTypes.Add(TargetingType.HighHP);
				Service.Config.TargetingTypes.Add(TargetingType.Small);
				Service.Config.TargetingTypes.Add(TargetingType.Big);
				Service.Config.Save();
			}

			var types = Service.Config.TargetingTypes;
			return types[((Service.Config.TargetingIndex % types.Count) + types.Count) % types.Count];
		}
	}

	public static TinctureUseType CurrentTinctureUseType => Service.Config.TinctureType;

	private static uint _comboRawId = uint.MaxValue;
	private static ActionID _comboAction = ActionID.None;

	public static unsafe ActionID LastComboAction
	{
		get
		{
			var manager = ActionManager.Instance();
			if (manager == null || manager->Combo.Timer <= 0)
			{
				return ActionID.None;
			}

			var id = manager->Combo.Action;
			if (id != _comboRawId)
			{
				var action = Svc.Data.GetExcelSheet<Action>()?.GetRowOrDefault(id);
				var cate = action?.GetActionCate() ?? ActionCate.None;
				_comboAction = cate is ActionCate.Weaponskill or ActionCate.Spell ? (ActionID)id : ActionID.None;
				_comboRawId = id;
			}

			return _comboAction;
		}
	}

	public static unsafe float ComboTime
	{
		get
		{
			var manager = ActionManager.Instance();
			return manager == null ? 0f : manager->Combo.Timer;
		}
	}

	public static bool IsMoving => Player.IsMoving || BMRIsMoving;

	internal static float StopMovingRaw { get; set; }

	internal static float MovingRaw { get; set; }
	internal static float DeadTimeRaw { get; set; }
	internal static float AliveTimeRaw { get; set; }

	public static uint[] BluSlots { get; internal set; } = new uint[24];

	public static uint[] DutyActions { get; internal set; } = new uint[5];

	private static long _specialStateStartTimestamp;
	private static double SpecialTimeElapsed => _specialStateStartTimestamp == 0 ? double.MaxValue : System.Diagnostics.Stopwatch.GetElapsedTime(_specialStateStartTimestamp).TotalSeconds;
	internal static double? SpecialDurationOverride { get; private set; } = null;
	public static double SpecialTimeLeft => (SpecialDurationOverride ?? Service.Config.SpecialDuration) - SpecialTimeElapsed;

	internal static Action<SpecialCommandType>? OnSpecialTypeChanged { get; set; }

	private static SpecialCommandType _specialType = SpecialCommandType.EndSpecial;

	internal static SpecialCommandType SpecialType
	{
		get => _specialType == SpecialCommandType.EndSpecial || SpecialTimeLeft < 0 ? SpecialCommandType.EndSpecial : _specialType;
		set
		{
			_specialType = value;
			if (value == SpecialCommandType.EndSpecial)
			{
				SpecialDurationOverride = null;
				_specialStateStartTimestamp = 0;
			}
			else
			{
				SpecialDurationOverride = null;
				_specialStateStartTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
			}
			OnSpecialTypeChanged?.Invoke(value);
		}
	}

	internal static void SetSpecialTypeWithDuration(SpecialCommandType value, double duration)
	{
		_specialType = value;
		if (value == SpecialCommandType.EndSpecial)
		{
			SpecialDurationOverride = null;
			_specialStateStartTimestamp = 0;
		}
		else
		{
			SpecialDurationOverride = duration;
			_specialStateStartTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
		}
		OnSpecialTypeChanged?.Invoke(value);
	}

	public static bool State { get; set; } = false;

	public static bool IsManual { get; set; } = false;

	public static bool IsAutoDuty { get; set; } = false;

	public static bool IsHenched { get; set; } = false;

	public static bool IsPvPStateEnabled { get; set; } = false;

	public static bool IsTargetOnly { get; set; } = false;

	public static bool InCombat { get; set; } = false;

	internal static WeaveBudget Weaves { get; } = new();
	internal static double WeaveObservationTime => Environment.TickCount64 / 1000d;
	// No hostiles means no GCD to clip, and the cap only reopens on a GCD: in FRU CT it swallowed the Finale behind BMR's
	// Troubadour + Arm's Length (10-17).
	// PvP is exempt: its survival oGCDs (Recuperate, Guard, Purify) sat behind the 2-slot cap while no GCD was resetting it.
	private static bool WeaveCapActive => InCombat && !IsPvP && AllHostileTargets.Count > 0;
	internal static bool WeaveLimitReached => WeaveCapActive && Weaves.Exhausted;
	internal static HashSet<uint> BMRReservedUtilityActions { get; } = [];
	internal static bool BMRUtilityGcdHold { get; set; }
	internal static bool BMRUtilityAbilityHold { get; set; }
	private static int ReservedBmrUtilitySlots => BMRUtilityAbilityHold ? 2 : BMRReservedUtilityActions.Count;

	internal static bool IsBlockedByWeaveLimit(IAction action)
		=> WeaveCapActive && ((BMRUtilityGcdHold && !Weaves.Exhausted && action is IBaseAction held && held.Info.IsRealGCD)
			|| Weaves.ShouldBlock(action is IBaseAction gcd && gcd.Info.IsRealGCD,
			action is IBaseAction mudra && mudra.Setting.IsMudra,
			ReservedBmrUtilitySlots, BMRReservedUtilityActions.Contains(action.AdjustedID)));

	internal static bool TryUseWithinWeaveLimit(IAction action)
		=> !IsBlockedByWeaveLimit(action) && Weaves.TryUse(WeaveCapActive, action is IBaseAction gcd && gcd.Info.IsRealGCD,
			action is IBaseAction mudra && mudra.Setting.IsMudra, action.AdjustedID,
			() => UseSelectedWithOwnershipObservation(action),
			ReservedBmrUtilitySlots, BMRReservedUtilityActions.Contains(action.AdjustedID), Environment.TickCount64 / 1000d);

	private static unsafe bool UseSelectedWithOwnershipObservation(IAction action)
	{
		var rotation = CurrentRotation;
		// Narrow first consumer of observation: these are the two ordinary targeted native
		// calls whose paired-plan ownership is unresolved. No job policy consumes the proof.
		if (!InCombat || action is not BaseAction || (ActionID)action.ID is not (ActionID.WildfirePvE or ActionID.BarrelStabilizerPvE))
			return rotation is CustomRotation ordinary ? ordinary.TryUseAction(action) : action.Use();

		NativeDispatchOwnership.Scope? begun = null;
		try
		{
			begun = NativeDispatchOwnership.Begin(action, action.ID, Player.Object?.GameObjectId ?? 0,
				TerritoryID, Weaves.SessionGeneration, WeaveObservationTime);
		}
		catch (Exception)
		{
			// Lack of ownership context is not a native action rejection.
		}
		using var scope = begun;
		var used = rotation is CustomRotation custom ? custom.TryUseAction(action) : action.Use();
		// Observation must never turn an actually accepted native return into a failure.
		if (scope != null)
		{
			try
			{
				var manager = ActionManager.Instance();
				if (!InCombat || !ReferenceEquals(rotation, CurrentRotation) || manager == null)
					scope.Invalidate("selected-dispatch-context-lost");
				if (manager != null
					&& scope.Finish(used, (nuint)manager, manager->LastUsedActionSequence, Player.Object?.GameObjectId ?? 0,
						TerritoryID, Weaves.SessionGeneration, WeaveObservationTime) is { } proof)
				{
					if (Weaves.AttachDispatchProof(proof)) ActionTracer.ActionOwnerObserved(proof);
					else ActionTracer.ActionOwnerUnavailable(action.ID, "accepted-receipt-mismatch");
				}
				else ActionTracer.ActionOwnerUnavailable(action.ID, scope.Disposition);
			}
			catch (Exception)
			{
				// Ownership is diagnostic only. Unknown is safer than modifying native execution.
			}
		}
		return used;
	}

	internal static unsafe void RefreshWeaveBudget(bool hasGcd)
	{
		if (!InCombat) return;
		var manager = ActionManager.Instance();
		var nativeIdle = manager != null && !manager->ActionQueued && AnimationLock <= 0 && Player.Object?.IsCasting == false;
		Weaves.RefreshIdleWindow(hasGcd, DefaultGCDTotal, Environment.TickCount64 / 1000d, nativeIdle);
	}

	public static bool DrawingActions { get; set; } = false;

	private static RandomDelay _notInCombatDelay = new(() => Service.Config.NotInCombatDelay);

	public static bool NotInCombatDelay => _notInCombatDelay.Delay(!InCombat);

	internal static float CombatTimeRaw { get; set; }

	private static DateTime _startRaidTime = DateTime.MinValue;

	internal static float RaidTimeRaw
	{
		get
		{
			if (_startRaidTime == DateTime.MinValue)
			{
				return 0;
			}

			return (float)(DateTime.Now - _startRaidTime).TotalSeconds;
		}
		set
		{
			if (value < 0)
			{
				_startRaidTime = DateTime.MinValue;
			}
			else
			{
				_startRaidTime = DateTime.Now - TimeSpan.FromSeconds(value);
			}
		}
	}

	private static float _cachedJobRange = -1f;
	private static int _cachedTargetCount = 0;
	private static int _lastTargetFrame = -1;

	public static bool MobsTime
	{
		get
		{
			var currentFrame = Environment.TickCount;
			if (_lastTargetFrame != currentFrame)
			{
				_cachedJobRange = JobRange;
				_cachedTargetCount = 0;
				var targets = AllHostileTargets;
				for (int i = 0, n = targets.Count; i < n; i++)
				{
					var o = targets[i];
					if (o.DistanceToPlayer() < _cachedJobRange && o.CanSee())
					{
						_cachedTargetCount++;
					}
				}
				_lastTargetFrame = currentFrame;
			}
			return _cachedTargetCount >= Service.Config.AutoDefenseNumber;
		}
	}

	private static float _avgTTK = 0f;
	private static bool _avgTTKKnown;
	private static long _avgTTKCacheTick = long.MinValue;
	private const long AverageTtkTtlMs = 15;

	public static float AverageTTK
	{
		get
		{
			var now = Environment.TickCount64;
			if (_avgTTKCacheTick != long.MinValue && now - _avgTTKCacheTick < AverageTtkTtlMs)
			{
				return _avgTTK;
			}

			var total = 0f;
			var count = 0;
			var targets = AllHostileTargets;
			for (int i = 0, n = targets.Count; i < n; i++)
			{
				var ttk = targets[i].GetTTK();
				if (!float.IsNaN(ttk))
				{
					total += ttk;
					count++;
				}
			}
			_avgTTKKnown = count > 0;
			_avgTTK = _avgTTKKnown ? total / count : 0f;
			_avgTTKCacheTick = now;
			return _avgTTK;
		}
	}

	public static bool IsAverageTTKKnown
	{
		get
		{
			_ = AverageTTK;
			return _avgTTKKnown;
		}
	}
}
