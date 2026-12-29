using Dalamud.Plugin.Ipc;
using ECommons.DalamudServices;
using ECommons.EzIpcManager;
using ECommons.Logging;

#pragma warning disable CS0649

namespace RotationSolver.Integrations.IPC;

internal static class BMRPlan_IPCSubscriber
{
	private static readonly EzIPCDisposalToken[] _disposalTokens =
		EzIPC.Init(typeof(BMRPlan_IPCSubscriber), "BossModReborn", SafeWrapper.AnyException);

	internal static bool IsEnabled => IPCSubscriber_Common.IsReady("BossModReborn");

	[EzIPC("Plan.GetUpcomingActions", true)]
	internal static readonly Func<float, string>? GetUpcomingActions;

	[EzIPC("Plan.MchWeaveHandoffVersion", true)]
	internal static readonly Func<int>? MchWeaveHandoffVersion;

	internal static bool HasNativeMchWeaveOwner
	{
		get
		{
			try { return Updaters.PlannedMchUtilityWeave.HasNativeOwner(IsEnabled, MchWeaveHandoffVersion?.Invoke() ?? 0); }
			catch { return false; } // Older or unloaded BMR retains the legacy planner path.
		}
	}

	internal static bool HasNativeBrdWeaveOwner
	{
		get
		{
			try { return Updaters.PlannedMchUtilityWeave.HasNativeBrdOwner(IsEnabled, MchWeaveHandoffVersion?.Invoke() ?? 0); }
			catch { return false; }
		}
	}

	/// <summary>Longer than the longest mitigation recast this is asked about.</summary>
	private const float CooldownLookAhead = 150f;
	private static List<BMRPlannedAction> _cooldownPlan = [];
	private static long _cooldownPlanAt = long.MinValue;

	/// <summary>
	/// True when the plan will use this action again before a use now would have recharged. Only a plan that something
	/// will press counts: RSR with "Use BMR plan" on, or BossMod itself. A manual defence command is never held.
	/// The plan is read at most once a second.
	/// </summary>
	internal static bool PlanNeedsSoon(uint actionId, float recast, bool singleCommandCounts)
	{
		var manual = singleCommandCounts ? AutoStatus.DefenseArea | AutoStatus.DefenseSingle : AutoStatus.DefenseArea;
		if ((DataCenter.CommandStatus & manual) != 0
			|| !IsEnabled || !DataCenter.InCombat || !(Service.Config.UseBmrPlan || HasNativeMchWeaveOwner))
			return false;

		var now = Environment.TickCount64;
		if (_cooldownPlanAt == long.MinValue || now - _cooldownPlanAt >= 1000)
		{
			_cooldownPlanAt = now;
			_cooldownPlan = GetUpcomingPlannedActions(CooldownLookAhead) ?? [];
		}

		return Updaters.PlannedMchUtilityWeave.IsNeededByPlan(_cooldownPlan, actionId, recast);
	}

	private static ICallGateSubscriber<object>? _actionsChangedSubscriber;
	private static Action? _actionsChangedCallback;

	internal static bool SubscribeActionsChanged(Action callback)
	{
		UnsubscribeActionsChanged();

		try
		{
			_actionsChangedCallback = callback;
			_actionsChangedSubscriber = Svc.PluginInterface.GetIpcSubscriber<object>("BossModReborn.Plan.ActionsChanged");
			_actionsChangedSubscriber.Subscribe(OnActionsChanged);
			return true;
		}
		catch (Exception ex)
		{
			PluginLog.LogDebug($"[BMRPlan_IPCSubscriber] Failed to subscribe to Plan.ActionsChanged: {ex}");
			_actionsChangedSubscriber = null;
			_actionsChangedCallback = null;
			return false;
		}
	}

	internal static void UnsubscribeActionsChanged()
	{
		if (_actionsChangedSubscriber != null)
		{
			try
			{
				_actionsChangedSubscriber.Unsubscribe(OnActionsChanged);
			}
			catch (Exception ex)
			{
				PluginLog.LogDebug($"[BMRPlan_IPCSubscriber] Failed to unsubscribe from Plan.ActionsChanged: {ex}");
			}
			finally
			{
				_actionsChangedSubscriber = null;
			}
		}

		_actionsChangedCallback = null;
	}

	/// <summary>Bumped when BossMod swaps the active plan or module; BRD/MCH Plan drop their plan latch on a change.</summary>
	internal static int PlanVersion { get; private set; }

	private static void OnActionsChanged()
	{
		PlanVersion++;
		_actionsChangedCallback?.Invoke();
	}

	/// <summary>The planned actions ahead, or null when BossMod gave no readable answer. An empty list is an answer.</summary>
	internal static List<BMRPlannedAction>? GetUpcomingPlannedActions(float lookAheadSeconds)
	{
		var func = GetUpcomingActions;
		if (func == null)
		{
			PluginLog.LogDebug("[BMRPlan_IPCSubscriber] GetUpcomingActions IPC func is not bound (BossModReborn.Plan.GetUpcomingActions endpoint not found).");
			return null;
		}

		try
		{
			var json = func(lookAheadSeconds);
			PluginLog.LogDebug($"[BMRPlan_IPCSubscriber] Plan.GetUpcomingActions({lookAheadSeconds}) raw result: {json}");
			if (string.IsNullOrEmpty(json))
			{
				return null;
			}

			var result = System.Text.Json.JsonSerializer.Deserialize<List<BMRPlannedAction>>(json);
			PluginLog.LogDebug($"[BMRPlan_IPCSubscriber] Deserialized {result?.Count} planned action(s).");
			return result;
		}
		catch (Exception ex)
		{
			PluginLog.LogDebug($"[BMRPlan_IPCSubscriber] Failed to deserialize Plan.GetUpcomingActions result: {ex}");
			return null;
		}
	}

	internal static void Dispose()
	{
		UnsubscribeActionsChanged();
		IPCSubscriber_Common.DisposeAll(_disposalTokens);
	}
}
