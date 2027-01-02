using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using ECommons.DalamudServices;
using ECommons.GameHelpers;
using ECommons.Logging;
using RotationSolver.Commands;
using RotationSolver.Integrations.IPC;
using RotationSolver.UI.TeachingMode;

namespace RotationSolver.Updaters;

internal static class MajorUpdater
{
	private static TimeSpan _timeSinceUpdate = TimeSpan.Zero;
	private static bool _rotationsLoaded;
	private static bool _bmrDataLive;
	private static bool _wasActivated;
	private static bool _wasStateActive;

	private static readonly List<VfxNewData> _vfxRemaining = [];
	private static readonly List<string> _expiredWarnings = [];

	public static bool IsValid
	{
		get
		{
			if (!Player.Available)
			{
				return false;
			}

			return !Svc.Condition[ConditionFlag.BetweenAreas] && !Svc.Condition[ConditionFlag.BetweenAreas51] && !Svc.Condition[ConditionFlag.LoggingOut];
		}
	}

	private static readonly HashSet<string> _loggedErrors = [];
	private const int MaxLoggedErrors = 256;

	public static void Enable()
	{
		Svc.Framework.Update += OnUpdate;
	}

	private static void OnUpdate(IFramework framework)
	{
		if (!ShouldRunThisCycle(framework, out var isValid))
		{
			return;
		}

		if (Service.Config.TeachingMode)
		{
			Run("HotbarHighlightManager.HotbarIDs.Clear", HotbarHighlightManager.HotbarIDs.Clear);
		}

		if (!isValid)
		{
			Run("RSRInvalidUpdate", InvalidUpdate);
			return;
		}

		// A failed observation stage can have partially modified shared data. Never
		// select, execute, or auto-target from that cycle; retry normally next cycle.
		var frameValid = Run("ActionUpdater.UpdateCombatInfo", ActionUpdater.UpdateCombatInfo)
			&& Run("RotationUpdater.UpdateRotation", RotationUpdater.UpdateRotation);
		var isActivated = false;
		if (frameValid)
		{
			var coreValid = false;
			frameValid = Run("ActivatedCoreUpdate", () =>
			{
				isActivated = DataCenter.IsActivated();
				var isStateActive = DataCenter.IsActivatedIPC();
				coreValid = ActivatedCoreUpdate(isActivated, isStateActive);
			}) && coreValid;
		}
		if (!frameValid)
		{
			InvalidateActionFrame();
		}
		ActivatedHighlightUpdate(isActivated);
		CommonUpdate();
		Run("CleanupUpdate", CleanupUpdate);
		StateUpdate();
		if (!Run("Secondary RSRUpdate", () => MiscAndTargetFreelyUpdate(frameValid)))
			RSCommands.InvalidatePendingTargetDelay();
	}

	private static bool ShouldRunThisCycle(IFramework framework, out bool isValid)
	{
		isValid = false;
		try
		{
			_timeSinceUpdate += framework.UpdateDelta;

			if (Service.Config.MinUpdatingTime > 0f && _timeSinceUpdate < TimeSpan.FromSeconds(Service.Config.MinUpdatingTime))
			{
				return false;
			}

			_timeSinceUpdate = TimeSpan.Zero;
			isValid = IsValid;
			RotationSolverPlugin.ShowFirstStartTutorialIfNeeded();

			if (isValid)
			{
				RotationSolverPlugin.ShowChangelogIfUpdated();

				if (!_rotationsLoaded)
				{
					RotationUpdater.LoadBuiltInRotations();
					_rotationsLoaded = true;
				}
			}

			return true;
		}
		catch (Exception ex)
		{
			LogOnce("GateUpdate Exception", ex);
			InvalidateActionFrame();
			return false;
		}
	}

	private static void InvalidateActionFrame()
	{
		Service.CanMove = true;
		RSCommands.InvalidatePendingTargetDelay();
		ActionUpdater.ClearNextAction();
	}

	private static void InvalidUpdate()
	{
		InvalidateActionFrame();
		if (_wasActivated)
		{
			_wasActivated = false;
			ResetBmrDataIfLive();
		}

		if (_wasStateActive)
		{
			_wasStateActive = false;
			Run("Wrath_IPCSubscriber.Release", Wrath_IPCSubscriber.Release);
		}

		Service.CanMove = true;

		if (Svc.Condition[ConditionFlag.BetweenAreas])
		{
			ActionUpdater.MarkAreaChange();
		}

		RSCommands.UpdateRotationState();
		MiscUpdater.UpdateEntry();
	}

	private static bool ActivatedCoreUpdate(bool isActivated, bool isStateActive)
	{
		var autoOnEnabled = Service.Config.AutoOnYes && (Service.Config.StartOnAllianceIsInCombat2
			|| Service.Config.StartOnAttackedBySomeone2
			|| Service.Config.StartOnFieldOpInCombat2
			|| Service.Config.StartOnPartyIsInCombat2) && !DataCenter.IsInDutyReplay();

		if (isActivated)
		{
			if (!Run("(RSRActivatedCore): TargetUpdater.UpdateTargets", TargetUpdater.UpdateTargets))
				return false;
		}
		else if (autoOnEnabled)
		{
			if (!Run("(RSRActivatedCore): TargetUpdater.UpdateTargetsForAutoOn", TargetUpdater.UpdateTargetsForAutoOn))
				return false;
		}

		if (!isActivated)
		{
			RSCommands.InvalidatePendingTargetDelay();
			if (_wasActivated)
			{
				_wasActivated = false;
				ActionUpdater.ClearNextAction();
			}

			if (_wasStateActive)
			{
				_wasStateActive = false;
				Service.CanMove = true;
				Run("(RSRActivatedCore): Wrath_IPCSubscriber.Release", Wrath_IPCSubscriber.Release);
			}

			ResetBmrDataIfLive();
			return true;
		}

		_wasActivated = true;

		if (DataCenter.BMREnabled)
		{
			_bmrDataLive = true;
			if (!Run("(RSRActivatedCore): BossModUpdater.Update", BossModUpdater.Update)
				|| !Run("(RSRActivatedCore): BMRPlanUpdater.Update", BMRPlanUpdater.Update))
				return false;
		}
		else
		{
			ResetBmrDataIfLive();
		}

		if (!Run("(RSRActivatedCore): StateUpdater.UpdateState", StateUpdater.UpdateState))
			return false;
		var rotationFrameValid = false;
		if (!Run("(RSRActivatedCore): RotationUpdater.UpdateRotationFrame", () =>
			rotationFrameValid = RotationUpdater.UpdateRotationFrame()) || !rotationFrameValid)
			return false;
		var recommendationValid = false;
		if (!Run("(RSRActivatedCore): ActionUpdater.UpdateNextAction", () =>
			recommendationValid = ActionUpdater.UpdateNextAction()) || !recommendationValid)
			return false;

		if (isStateActive)
		{
			_wasStateActive = true;
			Run("(RSRActivatedCore): AutoAttackUpdater.Update", AutoAttackUpdater.Update);

			var canDoAction = false;
			try
			{
				canDoAction = ActionUpdater.CanDoAction();
			}
			catch (Exception ex)
			{
				LogOnce("(RSRActivatedCore): ActionUpdater.CanDoAction Exception", ex);
				return false;
			}

			try
			{
				MovingUpdater.UpdateCanMove(canDoAction);
			}
			catch (Exception ex)
			{
				LogOnce("(RSRActivatedCore): MovingUpdater.UpdateCanMove Exception", ex);
				return false;
			}

			// A throwing dispatch may already have reached the native action manager.
			// Never retry it here, and do not issue another optional target update.
			var dispatchValid = !canDoAction
				|| Run("(RSRActivatedCore): RSCommands.DoAction", RSCommands.DoAction);
			if (dispatchValid && DataCenter.IsTargetOnly)
			{
				dispatchValid = Run("(RSRActivatedCore): RSCommands.UpdateTargetFromNextAction (TargetOnly)", RSCommands.UpdateTargetFromNextAction);
			}

			Run("(RSRActivatedCore): Wrath_IPCSubscriber.DisableAutoRotation", Wrath_IPCSubscriber.DisableAutoRotation);
			if (!dispatchValid)
				return false;
		}
		else if (_wasStateActive)
		{
			_wasStateActive = false;
			Service.CanMove = true;
			Run("(RSRActivatedCore): Wrath_IPCSubscriber.Release", Wrath_IPCSubscriber.Release);
		}

		if (!DataCenter.IsTargetOnly && Service.Config.TeachingMode && Service.Config.TeachingModeAutoTarget && DataCenter.InCombat)
		{
			if (!Run("(RSRActivatedCore): RSCommands.UpdateTargetFromNextAction (TeachingMode)", RSCommands.UpdateTargetFromNextAction))
				return false;
		}
		return true;
	}

	private static void ResetBmrDataIfLive()
	{
		if (!_bmrDataLive)
		{
			return;
		}

		_bmrDataLive = false;
		DataCenter.ResetBmrData();
		DataCenter.ResetBmrPlanData();
		BMRPlanUpdater.Reset();
	}

	private static void ActivatedHighlightUpdate(bool isActivated)
	{
		if (!isActivated)
		{
			Run("Hotbar Highlight Clear", HotbarHighlightManager.ClearElements);

			if (HotbarDisabledColor.HasTint)
			{
				Run("Hotbar Disabled Redden", HotbarDisabledColor.Reset);
			}
			return;
		}

		if (Service.Config.TeachingMode && ActionUpdater.NextAction is not null)
		{
			Run("Hotbar Highlighting", () =>
			{
				var hotbar = HotbarAddonHelper.GetHotbarID(ActionUpdater.NextAction);
				if (hotbar.HasValue)
				{
					_ = HotbarHighlightManager.HotbarIDs.Add(hotbar.Value);
				}
			});

			Run("Hotbar Highlight Update", HotbarHighlightManager.UpdateElements);
		}
		else
		{
			Run("Hotbar Highlight Clear", HotbarHighlightManager.ClearElements);
		}

		if (Service.Config.ReddenDisabledHotbarActions || HotbarDisabledColor.HasTint)
		{
			Run("Hotbar Disabled Redden", HotbarDisabledColor.ApplyFrame);
		}
	}

	private static void CommonUpdate()
	{
		Run("MacroUpdater.UpdateMacro", MacroUpdater.UpdateMacro);

		Run("CommonUpdate", RotationSolverPlugin.UpdateDisplayWindow);

		Run("HotbarKeybindHelper.Update", HotbarKeybindHelper.Update);
	}

	private static void CleanupUpdate()
	{
		if (DataCenter.SystemWarnings.Count > 0)
		{
			var expiry = DateTime.Now - TimeSpan.FromMinutes(10);
			_expiredWarnings.Clear();
			foreach (var kvp in DataCenter.SystemWarnings)
			{
				if (kvp.Value < expiry)
				{
					_expiredWarnings.Add(kvp.Key);
				}
			}
			foreach (var key in _expiredWarnings)
			{
				_ = DataCenter.SystemWarnings.Remove(key);
			}
		}

		if (DataCenter.VfxDataQueue.IsEmpty)
		{
			return;
		}

		_vfxRemaining.Clear();
		while (DataCenter.VfxDataQueue.TryDequeue(out var vfx))
		{
			try
			{
				var keepFor = vfx.Duration >= 0.5f ? vfx.Duration : 5.0;
				if (vfx.TimeDuration.TotalSeconds <= keepFor)
				{
					_vfxRemaining.Add(vfx);
				}
			}
			catch
			{
				_vfxRemaining.Add(vfx);
			}
		}

		foreach (var item in _vfxRemaining)
		{
			DataCenter.VfxDataQueue.Enqueue(item);
		}
	}

	private static void StateUpdate()
	{
		Run("RotationAndStateUpdate", RSCommands.UpdateRotationState);

		if (Service.Config.TeachingMode)
		{
			Run("HotbarHighlightManager.UpdateSettings", HotbarHighlightManager.UpdateSettings);
		}
	}

	private static void MiscAndTargetFreelyUpdate(bool frameValid)
	{
		MiscUpdater.UpdateMisc();

		if (!frameValid || !DataCenter.TargetFreelyEnabled || DataCenter.IsPvP || !DataCenter.State || !DataCenter.InCombat
			|| ActionUpdater.NextAction != null || Player.Object == null || Svc.Targets.Target != null)
		{
			RSCommands.InvalidatePendingTargetDelay();
			return;
		}

		IBattleChara? closestEnemy = null;
		var minDistance = float.MaxValue;

		foreach (var enemy in DataCenter.AllHostileTargets)
		{
			if (enemy == null || !enemy.IsEnemy() || enemy == Player.Object)
			{
				continue;
			}

			var distance = Vector3.Distance(Player.Object.Position, enemy.Position);
			if (distance < minDistance)
			{
				minDistance = distance;
				closestEnemy = enemy;
			}
		}

		if (closestEnemy == null)
		{
			RSCommands.InvalidatePendingTargetDelay();
			return;
		}

		if (!Service.Config.TargetDelayEnable)
		{
			RSCommands.InvalidatePendingTargetDelay();
			Svc.Targets.Target = closestEnemy;
		}
		else
		{
			RSCommands.SetTargetWithDelay(closestEnemy);
		}
	}

	private static bool Run(string context, Action action)
	{
		try
		{
			action();
			return true;
		}
		catch (Exception ex)
		{
			LogOnce(context + " Exception", ex);
			return false;
		}
	}

	private static void LogOnce(string context, Exception ex)
	{
		// Error reporting is best effort. A broken logger or warning sink must
		// never prevent the caller from returning failure and invalidating the frame.
		try
		{
			var key = $"{context}|{ex.GetType().FullName}|{ex.Message}";
			if (_loggedErrors.Count >= MaxLoggedErrors)
			{
				_loggedErrors.Clear();
			}

			if (!_loggedErrors.Add(key))
			{
				return;
			}

			PluginLog.Error($"{context}: {ex}");
			if (Service.Config.InDebug)
			{
				_ = BasicWarningHelper.AddSystemWarning(context);
			}
		}
		catch
		{
			// No second logging attempt: it could be the same broken sink.
		}
	}

	public static void Dispose()
	{
		Svc.Framework.Update -= OnUpdate;

		Service.CanMove = true;
		try
		{
			Wrath_IPCSubscriber.Release();
		}
		catch (Exception ex)
		{
			LogOnce("Wrath_IPCSubscriber.Release Exception", ex);
		}

		BMRPlanUpdater.Disable();
		DataCenter.CurrentDutyRotation?.Dispose();
		DataCenter.CurrentDutyRotation = null;
		MacroUpdater.Clear();
		_wasActivated = false;
		_wasStateActive = false;

		MiscUpdater.Dispose();
		ActionUpdater.ClearNextAction();
		AutoAttackUpdater.Disable();
	}
}
