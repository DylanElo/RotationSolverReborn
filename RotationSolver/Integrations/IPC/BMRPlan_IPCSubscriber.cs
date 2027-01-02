using Dalamud.Plugin.Ipc;
using ECommons.DalamudServices;
using ECommons.EzIpcManager;
using ECommons.Logging;
using System.Threading;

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
	private sealed record class CooldownPlanCache(int Version, long Timestamp, List<BMRPlannedAction> Actions);
	private static CooldownPlanCache? _cooldownPlanCache;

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
		var version = PlanVersion;
		var cache = Volatile.Read(ref _cooldownPlanCache);
		if (cache == null || cache.Version != version || now - cache.Timestamp >= 1000)
		{
			var snapshot = GetUpcomingPlannedActions(CooldownLookAhead);
			// A change/revocation received during this IPC call may refer to a
			// different provider state. Never publish that snapshot under its
			// new generation, even if the scalar reply parsed successfully.
			if (version != PlanVersion)
				return false;
			cache = new(version, now, snapshot ?? []);
			Volatile.Write(ref _cooldownPlanCache, cache);
		}

		var needed = Updaters.PlannedMchUtilityWeave.IsNeededByPlan(cache.Actions, actionId, recast);
		return cache.Version == PlanVersion && needed;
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
	private static int _planVersion;
	internal static int PlanVersion => Volatile.Read(ref _planVersion);

	private static void OnActionsChanged()
	{
		Interlocked.Increment(ref _planVersion);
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
