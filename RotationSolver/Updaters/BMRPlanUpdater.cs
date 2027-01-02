using System.Diagnostics;
using ECommons.Logging;
using RotationSolver.Integrations.IPC;

namespace RotationSolver.Updaters;

internal static class BMRPlanUpdater
{
	private static bool _subscribed;
	private static volatile bool _dirty = true;
	private static volatile bool _clearQueued;
	private static long _lastPollTimestamp;
	private static long _lastPollAttemptTimestamp;
	private static long _lastPollAttemptGeneration = -1;
	private static bool _pollFailed;
	private static long _snapshotGeneration = -1;

	private static readonly HashSet<uint> _queuedActionIds = [];
	private static readonly HashSet<uint> _conditionalRetryIds = [];
	private static readonly HashSet<uint> _transientlyBlocked = [];
	private static readonly HashSet<uint> _ambiguousRetryIds = [];

	private static readonly HashSet<uint> _activeActionIds = [];
	private static readonly Dictionary<uint, double> _pollFailureRetryDeadlines = [];

	private const double FallbackPollIntervalSeconds = 5.0;

	public static void Enable()
	{
		if (_subscribed)
		{
			return;
		}

		try
		{
			_subscribed = BMRPlan_IPCSubscriber.SubscribeActionsChanged(OnActionsChanged);
		}
		catch (Exception ex)
		{
			PluginLog.Error($"[BMRPlanUpdater] Failed to subscribe to Plan.ActionsChanged: {ex}");
		}
	}

	public static void Reset()
	{
		DataCenter.InvalidateBmrCommands();
		_snapshotGeneration = -1;
		_queuedActionIds.Clear();
		_conditionalRetryIds.Clear();
		_pollFailureRetryDeadlines.Clear();
		_activeActionIds.Clear();
		_dirty = true;
		_clearQueued = false;
		_lastPollTimestamp = 0;
		_lastPollAttemptTimestamp = 0;
		_lastPollAttemptGeneration = -1;
		_pollFailed = false;
		DataCenter.BMRReservedUtilityActions.Clear();
		DataCenter.BMRUtilityGcdHold = false;
		DataCenter.BMRUtilityAbilityHold = false;
	}

	public static void Disable()
	{
		if (!_subscribed)
		{
			return;
		}

		try
		{
			BMRPlan_IPCSubscriber.UnsubscribeActionsChanged();
		}
		catch (Exception ex)
		{
			PluginLog.Error($"[BMRPlanUpdater] Failed to unsubscribe from Plan.ActionsChanged: {ex}");
		}
		finally
		{
			_subscribed = false;
			Reset();
		}
	}

	private static void OnActionsChanged()
	{
		DataCenter.InvalidateBmrCommands();
		_dirty = true;
		_clearQueued = true;
	}

	public static void Update()
	{
		if (!Service.Config.UseBmrPlan)
		{
			DataCenter.BMRReservedUtilityActions.Clear();
			DataCenter.BMRUtilityGcdHold = false;
			DataCenter.BMRUtilityAbilityHold = false;
			if (DataCenter.BMRPlannedActions.Count > 0 || _queuedActionIds.Count > 0)
			{
				DataCenter.ResetBmrPlanData();
				Reset();
			}

			return;
		}

		Enable();

		if (!BMRPlan_IPCSubscriber.IsEnabled)
		{
			DataCenter.ResetBmrPlanData();
			Reset();
			return;
		}

		if (_clearQueued)
		{
			_clearQueued = false;
			_queuedActionIds.Clear();
			_conditionalRetryIds.Clear();
			_pollFailureRetryDeadlines.Clear();
		}

		var now = Stopwatch.GetTimestamp();
		var pollInterval = DataCenter.InCombat && DataCenter.Job is ECommons.ExcelServices.Job.BRD or ECommons.ExcelServices.Job.MCH
			? .25 : FallbackPollIntervalSeconds;
		var generation = DataCenter.BmrCommandGeneration;
		if (_snapshotGeneration != generation)
		{
			_queuedActionIds.Clear();
			_conditionalRetryIds.Clear();
			_pollFailureRetryDeadlines.Clear();
		}
		// Retry a failed read at the usual cadence, not every frame. A plan-change event or
		// changed generation overrides this retry delay because it revokes prior authority.
		if (_pollFailed && !_dirty && _lastPollAttemptGeneration == generation
			&& _lastPollAttemptTimestamp != 0
			&& Stopwatch.GetElapsedTime(_lastPollAttemptTimestamp, now).TotalSeconds < pollInterval)
			return;

		if (_pollFailed || _dirty || _snapshotGeneration != generation || _lastPollTimestamp == 0 || Stopwatch.GetElapsedTime(_lastPollTimestamp, now).TotalSeconds >= pollInterval)
		{
			_lastPollAttemptTimestamp = now;
			_lastPollAttemptGeneration = generation;
			try
			{
				var snapshot = BMRPlan_IPCSubscriber.GetUpcomingPlannedActions(Service.Config.BMRPlanLookAheadSeconds);
				if (snapshot == null)
				{
					OnPollFailure(generation);
					return;
				}
				DataCenter.BMRPlannedActions = snapshot;
				_lastPollTimestamp = now;
				_snapshotGeneration = generation;
				_dirty = false;
				_pollFailed = false;
			}
			catch (Exception ex)
			{
				OnPollFailure(generation);
				PluginLog.Error($"[BMRPlanUpdater] Failed to poll Plan.GetUpcomingActions: {ex}");
				return;
			}
		}

		if (_snapshotGeneration != DataCenter.BmrCommandGeneration)
		{
			DataCenter.ResetBmrPlanData();
			Reset();
			return;
		}
		QueueActiveActions(now, generation);
	}

	// A read failure does not grant authority to execute stale entries, nor prove that
	// an admitted entry was never selected. Keep admission evidence for this generation.
	private static void OnPollFailure(long generation)
	{
		if (generation != DataCenter.BmrCommandGeneration)
		{
			DataCenter.ResetBmrPlanData();
			Reset();
			return;
		}

		_pollFailed = true;
		_dirty = false;
		DataCenter.BMRPlannedActions = [];
		DataCenter.BMRReservedUtilityActions.Clear();
		DataCenter.BMRUtilityGcdHold = false;
		DataCenter.BMRUtilityAbilityHold = false;

		// A conditional retry from an earlier status/ownership transition without an
		// original deadline cannot safely survive an unreadable snapshot.
		foreach (var id in new List<uint>(_conditionalRetryIds))
			if (!_pollFailureRetryDeadlines.ContainsKey(id)) AbandonConditionalRetry(id);

		// Revoke executable leases and carry their original monotonic deadline, not
		// a fresh relative forecast that could renew an old occurrence after a failure.
		foreach (var (id, deadline) in DataCenter.SuspendBmrCommands(generation))
		{
			_pollFailureRetryDeadlines[id] = _pollFailureRetryDeadlines.TryGetValue(id, out var prior)
				? Math.Min(prior, deadline) : deadline;
			_queuedActionIds.Remove(id);
			_conditionalRetryIds.Add(id);
		}
	}

	private static void QueueActiveActions(long now, long generation)
	{
		var actions = DataCenter.BMRPlannedActions;
		var elapsedSincePoll = _lastPollTimestamp == 0 ? 0f : (float)Stopwatch.GetElapsedTime(_lastPollTimestamp, now).TotalSeconds;
		var rotationActions = RotationUpdater.CurrentRotationActions ?? [];
		var dutyActions = DataCenter.CurrentDutyRotation?.AllActions ?? [];
		var nativeBrdWeaveOwner = BMRPlan_IPCSubscriber.HasNativeBrdWeaveOwner;
		var nativeMchWeaveOwner = BMRPlan_IPCSubscriber.HasNativeMchWeaveOwner;
		var reservationHorizon = ActionUpdater.NextGCDAction == null ? DataCenter.DefaultGCDTotal : DataCenter.DefaultGCDRemain;
		DataCenter.BMRReservedUtilityActions.Clear();
		DataCenter.BMRUtilityGcdHold = false;
		DataCenter.BMRUtilityAbilityHold = false;
		if (DataCenter.InCombat && DataCenter.Job is ECommons.ExcelServices.Job.BRD or ECommons.ExcelServices.Job.MCH)
		{
			var isBrd = DataCenter.Job == ECommons.ExcelServices.Job.BRD;
			var rangeMitActive = StatusHelper.PlayerHasStatus(false, StatusHelper.RangePhysicalDefense);
			foreach (var planned in actions)
			{
				// Lookahead cannot resolve dispel/target conditions; reserve only native self utilities.
				var canReserve = isBrd
					? PlannedMchUtilityWeave.CanReserveBrdUtility(nativeBrdWeaveOwner, planned.ActionId,
						planned.Target, planned.TargetParam, planned.OptionName, rangeMitActive)
					: PlannedMchUtilityWeave.CanReserveMchUtility(nativeMchWeaveOwner, planned.ActionId,
						planned.Target, planned.TargetParam, planned.OptionName, rangeMitActive);
				if (!canReserve
					|| !PlannedMchUtilityWeave.ShouldReserveUtilityWindow(planned.ActivationIn - elapsedSincePoll,
						planned.WindowEndIn - elapsedSincePoll, reservationHorizon)) continue;
				var utility = ((ActionID)planned.ActionId).GetActionFromID(false, rotationActions, dutyActions);
				if (utility != null && utility.EnoughLevel && utility.Cooldown.CurrentCharges > 0)
				{
					DataCenter.BMRReservedUtilityActions.Add(planned.ActionId);
					DataCenter.BMRUtilityAbilityHold |= PlannedMchUtilityWeave.ShouldHoldAbilityForUtility(planned.WindowEndIn - elapsedSincePoll);
					// A GCD just before a narrow mitigation window would lock it out entirely.
					DataCenter.BMRUtilityGcdHold |= !DataCenter.WeaveLimitReached && PlannedMchUtilityWeave.ShouldHoldGcdForUtility(
						planned.ActivationIn - elapsedSincePoll, planned.WindowEndIn - elapsedSincePoll, DataCenter.DefaultGCDRemain);
				}
			}
		}

		_activeActionIds.Clear();
		_transientlyBlocked.Clear();
		_ambiguousRetryIds.Clear();
		foreach (var planned in actions)
		{
			if (IsActive(planned, elapsedSincePoll, out _))
			{
				_ = _activeActionIds.Add(planned.ActionId);
				if (HasNativeOwner(planned.ActionId, nativeMchWeaveOwner, nativeBrdWeaveOwner)
					|| planned.Target != 0 || planned.TargetParam != 0)
					_ambiguousRetryIds.Add(planned.ActionId);
			}
		}

		_queuedActionIds.IntersectWith(_activeActionIds);
		_conditionalRetryIds.IntersectWith(_activeActionIds);
		foreach (var id in new List<uint>(_pollFailureRetryDeadlines.Keys))
			if (!_activeActionIds.Contains(id)) _pollFailureRetryDeadlines.Remove(id);
		foreach (var id in _ambiguousRetryIds) AbandonConditionalRetry(id);

		var delegatedDeadlines = new Dictionary<uint, double>();
		if (_activeActionIds.Count == 0)
		{
			DataCenter.RetainBmrCommands(generation, delegatedDeadlines);
			return;
		}

		foreach (var planned in actions)
		{
			if (!IsActive(planned, elapsedSincePoll, out var windowEndIn))
			{
				continue;
			}

			// Native BMR resolves these entries every frame and consults the shared weave gate.
			// Keep prediction data, but never create a second executor for the same mitigation.
			if (HasNativeOwner(planned.ActionId, nativeMchWeaveOwner, nativeBrdWeaveOwner))
				continue;

			// The command queue cannot carry BMR target overrides; native BMR must execute these entries.
			if (planned.Target != 0 || planned.TargetParam != 0)
			{
				continue;
			}

			var commandNow = Environment.TickCount64 / 1000d;
			var deadline = commandNow + windowEndIn;
			if (_pollFailureRetryDeadlines.TryGetValue(planned.ActionId, out var originalDeadline))
			{
				deadline = Math.Min(originalDeadline, deadline);
				// A later shorter observation also bounds the retry, including when
				// cooldown/status prevents us from creating an executable lease.
				_pollFailureRetryDeadlines[planned.ActionId] = deadline;
				if (deadline <= commandNow || _ambiguousRetryIds.Contains(planned.ActionId))
				{
					// Same ID does not prove a new occurrence or equivalent target.
					// Revoke even an already restored lease on new ambiguity.
					AbandonConditionalRetry(planned.ActionId);
					continue;
				}
			}

			if (planned.TrackName is "Tactician" or "Troubadour"
				&& planned.OptionName.EndsWith("IfNotActive", StringComparison.Ordinal)
				&& StatusHelper.PlayerHasStatus(false, StatusHelper.RangePhysicalDefense))
			{
				if (!_ambiguousRetryIds.Contains(planned.ActionId)) _transientlyBlocked.Add(planned.ActionId);
				continue;
			}
			delegatedDeadlines[planned.ActionId] = delegatedDeadlines.TryGetValue(planned.ActionId, out var priorDeadline)
				? Math.Min(priorDeadline, deadline) : deadline;
			if (_queuedActionIds.Contains(planned.ActionId))
			{
				continue;
			}

			var matchingAction = ((ActionID)planned.ActionId).GetActionFromID(false, rotationActions, dutyActions);
			if (matchingAction == null)
			{
				var adjustedId = Service.GetAdjustedActionId(planned.ActionId);
				if (adjustedId != 0 && adjustedId != planned.ActionId)
				{
					matchingAction = ((ActionID)adjustedId).GetActionFromID(false, rotationActions, dutyActions);
				}
			}

			if (matchingAction == null)
			{
				continue;
			}

			if (_conditionalRetryIds.Contains(planned.ActionId)
				&& (!matchingAction.EnoughLevel || matchingAction.Cooldown.CurrentCharges <= 0))
				continue;

			if (!DataCenter.AddBmrCommandAction(generation, planned.ActionId, matchingAction, deadline)) continue;
			_conditionalRetryIds.Remove(planned.ActionId);
			_ = _queuedActionIds.Add(planned.ActionId);
			PluginLog.Debug($"[BMRPlanUpdater] Queued BMR planned action: {matchingAction.Name} (ActionId: {planned.ActionId}) for {windowEndIn:F1}s");
		}
		foreach (var id in DataCenter.RetainBmrCommands(generation, delegatedDeadlines, _transientlyBlocked))
		{
			_queuedActionIds.Remove(id);
			_conditionalRetryIds.Add(id);
		}
	}

	private static bool HasNativeOwner(uint actionId, bool nativeMch, bool nativeBrd)
		=> (actionId is (uint)ActionID.TacticianPvE or (uint)ActionID.DismantlePvE && nativeMch)
			|| (actionId is (uint)ActionID.TroubadourPvE or (uint)ActionID.NaturesMinnePvE or (uint)ActionID.TheWardensPaeanPvE && nativeBrd);

	private static void AbandonConditionalRetry(uint actionId)
	{
		// A native owner or changed target may already have fulfilled the action.
		if (_conditionalRetryIds.Remove(actionId)) _queuedActionIds.Add(actionId);
	}

	private static bool IsActive(in BMRPlannedAction planned, float elapsedSincePoll, out float windowEndIn)
	{
		windowEndIn = planned.WindowEndIn - elapsedSincePoll;

		return planned.ActionType == 1
			&& planned.ActionId != 0
			&& planned.ActivationIn - elapsedSincePoll <= 0f
			&& windowEndIn > 0f;
	}
}
