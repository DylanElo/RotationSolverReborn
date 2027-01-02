using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using ECommons.Logging;
using RotationSolver.Updaters;
using System.Threading;

namespace RotationSolver.Commands
{
	public static partial class RSCommands
	{
		private static DateTime _lastClickTime = DateTime.MinValue;
		private static TimeSpan _clickDelay = TimeSpan.Zero;
		private static bool _lastState;
		private static bool started = false;
		internal static long _lastUsedTick = long.MinValue;
		internal static uint _lastActionID;
		internal static bool _lastActionIsBaseAction;
		private static float _lastCountdownTime = 0;
		private static long _lastCountdownTick;
		private static Job _previousJob = Job.ADV;
		private static readonly Random random = Random.Shared;
		private static readonly List<MiscUpdater.ActionBarSlotRef> _pulseSlots = [];

		internal static IBaseAction? CurrentAction { get; set; } = null;

		public static void IncrementState()
		{
			if (!DataCenter.State)
			{ DoStateCommandType(StateCommandType.Auto); return; }
			if (DataCenter.State && !DataCenter.IsManual && DataCenter.TargetingType == TargetingType.Big)
			{ DoStateCommandType(StateCommandType.Auto); return; }
			if (DataCenter.State && !DataCenter.IsManual)
			{ DoStateCommandType(StateCommandType.Manual); return; }
			if (DataCenter.State && DataCenter.IsManual)
			{ DoStateCommandType(StateCommandType.Off); return; }
		}

		internal static bool CanDoAnAction(bool isGCD)
		{
			var currentState = DataCenter.State;

			if (!_lastState || !currentState)
			{
				_lastState = currentState;
				return false;
			}
			_lastState = currentState;

			// Native GCD queuing must not wait for the ability press cadence.
			if (ActionUpdater.NextAction is IBaseAction nextGcd
				&& nextGcd.Info.IsRealGCD
				&& nextGcd is not BaseAction { Setting.IsMudra: true })
			{
				return isGCD;
			}

			if (DateTime.Now - _lastClickTime < _clickDelay)
			{
				return false;
			}

			if (!isGCD && DataCenter.DefaultGCDRemain <= 0.5f && DataCenter.DefaultGCDRemain > 0f)
			{
				return false;
			}

			return isGCD || ActionUpdater.NextAction is not IBaseAction nextAction
				|| !nextAction.Info.IsRealGCD || nextAction is BaseAction { Setting.IsMudra: true };
		}

		public static void DoAction()
		{
			var nextAction = ActionUpdater.NextAction;
			if (nextAction == null)
			{
				return;
			}

			DataCenter.RefreshWeaveBudget(ActionUpdater.NextGCDAction != null);

			if (DataCenter.IsBlockedByWeaveLimit(nextAction))
			{
				return;
			}

			if (DataCenter.AnimationLock > 0f && !ActionUpdater.CanQueueGcd(nextAction))
			{
				return;
			}

			if (nextAction is BaseAction baseAct)
			{
				if (baseAct.Info.IsAbility && !baseAct.Setting.IsMudra && DataCenter.DefaultGCDRemain <= 0.5f && DataCenter.DefaultGCDRemain > 0f)
				{
					return;
				}
			}

			var player = Player.Object;
			if (player != null && !DataCenter.IsPvP
				&& NoCastingStatusHelper.PlayerHasNoCastingStatus(out var minStatusTime))
			{
				var remainingCastTime = player.TotalCastTime - player.CurrentCastTime;
				if (minStatusTime > remainingCastTime && minStatusTime < NoCastingStatusHelper.ResolveWindow)
				{
					return;
				}
			}

			if (DataCenter.BMRSpecialModeType == SpecialMode.Pyretic)
			{
				PluginLog.Verbose("Player has Pyretic special mode active, skipping action use to avoid potential issues.");
				return;
			}

			if (StatusHelper.PlayerHasStatus(false, StatusID.MotionTracker))
			{
				PluginLog.Verbose("Player has Motion Tracker status, skipping action use to avoid potential issues.");
				return;
			}

			if (StatusHelper.PlayerHasStatus(false, StatusID.Transcendent))
			{
				return;
			}

			if (StatusHelper.PlayerHasStatus(false, StatusID.WaningNocturne))
			{
				return;
			}

#if DEBUG
			// if (nextAction is BaseAction debugAct)
			//     PluginLog.Debug($"Will Do {debugAct}");
#endif

			SwitchTargetForAction(nextAction);

			try
			{
				CurrentAction = nextAction as IBaseAction;

				var pulse = CapturePulseSlots(nextAction);

				if (DataCenter.TryUseWithinWeaveLimit(nextAction))
				{
					// Rejected submissions must not postpone the next eligible attempt.
					_lastClickTime = DateTime.Now;
					_clickDelay = RandomSeconds(Service.Config.ClickingDelay.X, Service.Config.ClickingDelay.Y);
					_lastActionID = nextAction.AdjustedID;
					_lastActionIsBaseAction = nextAction is IBaseAction;
					_lastUsedTick = Environment.TickCount64;

					try
					{
						if (DataCenter.CurrentInterceptedAction != null && DataCenter.CurrentInterceptedAction.AdjustedID == nextAction.AdjustedID)
						{
							DataCenter.CurrentInterceptedAction = null;
							DoSpecialCommandType(SpecialCommandType.EndSpecial, false);
						}
					}
					catch (Exception ex)
					{
						PluginLog.Warning($"Failed to clear CurrentInterceptedAction after execution: {ex}");
					}

					if (nextAction is BaseAction finalAct)
					{
						if (Service.Config.EnableClickingCount)
						{
							OtherConfiguration.RotationSolverRecord.ClickingCount++;
						}

						if (pulse)
						{
							PulseSimulation();
						}

						if (finalAct.Setting.EndSpecial)
						{
							ResetSpecial();
						}
					}
				}
				else if (Service.Config.InDebug)
				{
					PluginLog.Verbose($"Failed to use the action {nextAction} ({nextAction.AdjustedID})");
				}
			}
			finally
			{
				CurrentAction = null;
			}
		}

		private static TimeSpan RandomSeconds(float min, float max)
		{
			return TimeSpan.FromSeconds(Math.Min(min, max) + (random.NextDouble() * Math.Abs(max - min)));
		}

		private static bool CapturePulseSlots(IAction action)
		{
			if (!Service.Config.KeyboardNoise || started || action is not BaseAction)
			{
				return false;
			}

			try
			{
				MiscUpdater.FindActionBarSlots(action.AdjustedID, _pulseSlots);
				return _pulseSlots.Count > 0;
			}
			catch (Exception ex)
			{
				PluginLog.Warning($"Pulse Failed!: {ex.Message}");
				return false;
			}
		}

		private static void PulseSimulation()
		{
			started = true;
			PulseAction(random.Next(2, 4));
		}

		private static void PulseAction(int remainingPulses)
		{
			if (!_commandsEnabled || remainingPulses <= 0)
			{
				started = false;
				return;
			}

			try
			{
				MiscUpdater.PulseActionBarSlots(_pulseSlots);
				_ = Svc.Framework.RunOnTick(() =>
					{
						if (_commandsEnabled)
						{
							PulseAction(remainingPulses - 1);
						}
						else
						{
							started = false;
						}
					},
					RandomSeconds(Service.Config.ClickingDelay.X, Service.Config.ClickingDelay.Y));
			}
			catch (Exception ex)
			{
				started = false;
				PluginLog.Warning($"Pulse Failed!: {ex.Message}");
				BasicWarningHelper.AddSystemWarning($"Action bar failed to pulse because: {ex.Message}");
			}
		}

		internal static void ResetSpecial()
		{
			DoSpecialCommandType(SpecialCommandType.EndSpecial, false);
		}

		internal static void CancelState()
		{
			DataCenter.ResetAllRecords();
			DataCenter.IpcOverrides = null;
			if (DataCenter.State)
			{
				DoStateCommandType(StateCommandType.Off);
			}
		}

		// A delayed free-target request owns only its own completion. Invalidating it
		// never cancels native actions, and an old callback cannot release a new request.
		private sealed record PendingTargetDelay(uint Territory, ulong PlayerId, nint PlayerAddress,
			ulong CandidateId, nint CandidateAddress, bool IsManual, bool IsTargetOnly);
		private static PendingTargetDelay? _pendingTargetDelay;

		internal static void InvalidatePendingTargetDelay()
			=> Interlocked.Exchange(ref _pendingTargetDelay, null);

		private static bool CanIssueDelayedFreeTarget()
			=> _commandsEnabled && MajorUpdater.IsValid && DataCenter.TargetFreelyEnabled
				&& Service.Config.TargetDelayEnable && !DataCenter.IsPvP && DataCenter.State
				&& DataCenter.InCombat && Svc.Condition[ConditionFlag.InCombat]
				&& ActionUpdater.NextAction == null && Svc.Targets.Target == null
				&& Player.Object is { CurrentHp: > 0 };

		internal static void SetTargetWithDelay(IBattleChara? candidate)
		{
			if (candidate == null || !CanIssueDelayedFreeTarget())
			{
				InvalidatePendingTargetDelay();
				return;
			}

			var player = Player.Object;
			if (player == null || candidate.GameObjectId == 0 || candidate.Address == nint.Zero
				|| !candidate.IsTargetable || !candidate.IsEnemy())
			{
				InvalidatePendingTargetDelay();
				return;
			}

			var min = Service.Config.TargetDelay.X;
			var max = Service.Config.TargetDelay.Y;
			var delay = Math.Max(0, min + (random.NextDouble() * Math.Max(0, max - min)));
			if (delay <= 0)
			{
				InvalidatePendingTargetDelay();
				Svc.Targets.Target = candidate;
				return;
			}

			var request = new PendingTargetDelay(DataCenter.TerritoryID, player.GameObjectId, player.Address,
				candidate.GameObjectId, candidate.Address, DataCenter.IsManual, DataCenter.IsTargetOnly);
			// Preserve the delay while the same candidate remains eligible, but restart
			// when a different actor or target is observed.
			if (Volatile.Read(ref _pendingTargetDelay) == request)
				return;

			Interlocked.Exchange(ref _pendingTargetDelay, request);
			try
			{
				_ = Svc.Framework.RunOnTick(() =>
				{
					// Claim only this request; value-equal replacement tickets are not interchangeable.
					if (!ReferenceEquals(Interlocked.CompareExchange(ref _pendingTargetDelay, null, request), request))
						return;
					try
					{
						if (!CanIssueDelayedFreeTarget() || DataCenter.TerritoryID != request.Territory
							|| DataCenter.IsManual != request.IsManual || DataCenter.IsTargetOnly != request.IsTargetOnly
							|| Player.Object is not { } currentPlayer || currentPlayer.GameObjectId != request.PlayerId
							|| currentPlayer.Address != request.PlayerAddress)
							return;

						if (Svc.Objects.SearchById(request.CandidateId) is IBattleChara { IsTargetable: true } cand
							&& cand.Address == request.CandidateAddress && cand.IsEnemy())
						{
							Svc.Targets.Target = cand;
						}
					}
					catch
					{
						// Candidate may have despawned; never retry a failed targeting side effect.
					}
				}, TimeSpan.FromSeconds(delay));
			}
			catch
			{
				// A failed scheduling attempt must not block later valid requests.
				Interlocked.CompareExchange(ref _pendingTargetDelay, null, request);
				throw;
			}
		}

		public static void UpdateTargetFromNextAction()
		{
			if (Player.Object == null)
			{
				return;
			}

			SwitchTargetForAction(ActionUpdater.NextAction);
		}

		private static void SwitchTargetForAction(IAction? action)
		{
			if (action is not BaseAction baseAct || baseAct.Target.Target is not IBattleChara target)
			{
				return;
			}

			var isEnemy = target.IsEnemy();
			if (target.GameObjectId == Player.Object?.GameObjectId || !(Service.Config.SwitchTargetFriendly2 || isEnemy))
			{
				return;
			}

			if (isEnemy)
			{
				DataCenter.HostileTarget = target;
			}

			if (!DataCenter.IsManual &&
				(Service.Config.SwitchTargetFriendly2
				|| (Svc.Targets.Target?.IsEnemy() ?? true)
				|| Svc.Targets.Target?.GetObjectKind() == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Treasure))
			{
				Svc.Targets.Target = target;
			}
		}

		internal static void UpdateRotationState()
		{
			try
			{
				var isPvPMatchStartCondition = Service.Config.AutoOnPvPMatchStart
					&& Svc.Condition[ConditionFlag.BetweenAreas]
					&& Svc.Condition[ConditionFlag.BoundByDuty]
					&& (DataCenter.Territory?.IsPvP ?? false);

				if (Svc.Condition[ConditionFlag.LoggingOut] ||
					(Service.Config.AutoOffBetweenArea && !DataCenter.IsAutoDuty && !isPvPMatchStartCondition && (Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51])))
				{
					if (DataCenter.State)
					{
						CancelState();
					}

					ActionUpdater.AutoCancelTick = 0;
					return;
				}

				if (Player.Object == null)
				{
					return;
				}

				if (ActionUpdater.AutoCancelTick != 0 &&
					(!DataCenter.State || DataCenter.InCombat))
				{
					ActionUpdater.AutoCancelTick = 0;
				}

				var currentJob = Player.Job;
				var jobChanged = currentJob != _previousJob;
				_previousJob = currentJob;

				if ((Service.Config.AutoOffWhenDead && DataCenter.Territory != null && !DataCenter.Territory.IsPvP && Player.Object.CurrentHp == 0) ||
					(Service.Config.AutoOffWhenDeadPvP && DataCenter.Territory != null && DataCenter.Territory.IsPvP && Player.Object.CurrentHp == 0) ||
					(Service.Config.AutoOffPvPMatchEnd && Svc.Condition[ConditionFlag.PvPDisplayActive]) ||
					(Service.Config.AutoOffCutScene && !DataCenter.IsAutoDuty && Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent]) ||
					(Service.Config.AutoOffSwitchClass && jobChanged) ||
					(Service.Config.CancelStateOnCombatBeforeCountdown && Service.CountDownTime > 0.2f && DataCenter.InCombat) ||
					(ActionUpdater.AutoCancelTick != 0 && Environment.TickCount64 > ActionUpdater.AutoCancelTick))
				{
					if (DataCenter.State)
					{
						CancelState();
					}

					ActionUpdater.AutoCancelTick = 0;
					return;
				}

				if (isPvPMatchStartCondition && !DataCenter.State)
				{
					DoStateCommandType(StateCommandType.Auto);
					return;
				}

				if (Service.Config.AutoOnYes && !DataCenter.State && TargetUpdater.UpdatedThisFrame)
				{
					HashSet<ulong>? targetedIds = null;

					if (Service.Config.StartOnPartyIsInCombat2 && DataCenter.PartyMembers.Count > 1)
					{
						targetedIds ??= CollectHostileTargetObjectIds();
						if (AnyInCombatOrTargeted(DataCenter.PartyMembers, targetedIds))
						{
							DoStateCommandType(StateCommandType.Auto);
							return;
						}
					}

					var inFieldOp = DataCenter.IsInBozjanFieldOp || DataCenter.IsInBozjanFieldOpCE || DataCenter.IsInOccultCrescentOp;

					if (Service.Config.StartOnAllianceIsInCombat2 && DataCenter.AllianceMembers.Count > 1 && !inFieldOp)
					{
						targetedIds ??= CollectHostileTargetObjectIds();
						if (AnyInCombatOrTargeted(DataCenter.AllianceMembers, targetedIds))
						{
							DoStateCommandType(StateCommandType.Auto);
							return;
						}
					}

					if (Service.Config.StartOnFieldOpInCombat2 && inFieldOp)
					{
						targetedIds ??= CollectHostileTargetObjectIds();

						var targets = TargetHelper.GetTargetsByRange(30f);
						for (var i = 0; i < targets.Count; i++)
						{
							var t = targets[i];
							if (t == null || (DataCenter.AllHostileTargetIds.Contains(t.GameObjectId) && !ObjectHelper.IsDummy(t)))
							{
								continue;
							}

							if (t.InCombat() || targetedIds.Contains(t.GameObjectId))
							{
								DoStateCommandType(StateCommandType.Auto);
								return;
							}
						}
					}

					if (Service.Config.StartOnAttackedBySomeone2)
					{
						IBattleChara? target = null;
						var playerId = Player.Object.GameObjectId;
						for (var i = 0; i < DataCenter.AllHostileTargets.Count; i++)
						{
							var battleChara = DataCenter.AllHostileTargets[i];

							if (battleChara == null || !battleChara.IsValid() || battleChara.Address == nint.Zero)
							{
								continue;
							}

							if (battleChara.TargetObjectId == playerId)
							{
								target = battleChara;
								break;
							}
						}

						if (target != null && !ObjectHelper.IsDummy(target))
						{
							DoStateCommandType(StateCommandType.Manual);
						}
					}
				}

				if (Service.Config.StartOnCountdown && !DataCenter.IsInDutyReplay())
				{
					if (Service.CountDownTime > 0)
					{
						_lastCountdownTime = Service.CountDownTime;
						_lastCountdownTick = Environment.TickCount64;
						if (!DataCenter.State)
						{
							DoStateCommandType(Service.Config.CountdownStartsManualMode
								? StateCommandType.Manual
								: StateCommandType.Auto);
						}
						return;
					}
					else if (Service.CountDownTime == 0 && _lastCountdownTime > 0f)
					{
						var cancelled = CountdownEnd.WasCancelled(_lastCountdownTime,
							(Environment.TickCount64 - _lastCountdownTick) / 1000f, DataCenter.InCombat);
						_lastCountdownTime = 0;
						if (cancelled)
						{
							CancelState();
							return;
						}
					}
				}
			}
			catch (Exception ex)
			{
				PluginLog.Error($"Exception in UpdateRotationState: {ex.Message}");
			}
		}

		private static readonly HashSet<ulong> _targetedIds = [];

		private static HashSet<ulong> CollectHostileTargetObjectIds()
		{
			_targetedIds.Clear();
			foreach (var hostile in DataCenter.AllHostileTargets)
			{

				if (hostile == null || !hostile.IsValid() || hostile.Address == nint.Zero)
				{
					continue;
				}

				if (hostile.TargetObjectId != 0)
				{
					_ = _targetedIds.Add(hostile.TargetObjectId);
				}
			}
			return _targetedIds;
		}

		private static bool AnyInCombatOrTargeted(List<IBattleChara> members, HashSet<ulong> targetedIds)
		{
			foreach (var member in members)
			{
				if (member != null && (member.InCombat() || targetedIds.Contains(member.GameObjectId)))
				{
					return true;
				}
			}
			return false;
		}
	}
}
