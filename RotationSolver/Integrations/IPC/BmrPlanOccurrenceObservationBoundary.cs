using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using JsonException = System.Text.Json.JsonException;

namespace RotationSolver.Integrations.IPC;

// This is a read-only contract. None of the types below can grant an executor, target, weave or reservation.
internal readonly record struct BmrPlanPlayerKey(int Slot, ulong InstanceID, int SpawnIndex, uint ClassJob);
internal readonly record struct BmrPlanOccurrenceContext(Guid ConsumerEpoch, ushort TerritoryID, ushort ContentID,
	BmrPlanPlayerKey Player, string ModuleType, ulong ModulePrimaryActorInstanceID);
internal readonly record struct BmrPlanOccurrenceScope(BmrPlanOccurrenceContext Context, Guid ProviderSession,
	Guid ExecutionIdentity, Guid StateMachineIdentity, ulong ActivationSequence);
internal readonly record struct BmrPlanEntryIndex(int ModuleOrdinal, int TrackOrdinal, int AuthoredEntryOrdinal);
internal readonly record struct BmrPlanOccurrenceKey(BmrPlanOccurrenceScope Scope, BmrPlanEntryIndex Entry);
internal readonly record struct BmrPlanObservedFrame(uint ObservationTick, ulong FrameQpc, ulong QpcFrequency, long WorldFrameTimestampTicks);
internal enum BmrPlanAvailability
{
	ActiveState, Prepull, NoActiveModule, NoSelectedPlan, PlanModuleMismatch, Suspended, NoObservedPlayer,
	PlanPlayerClassMismatch, ClockUnavailable, InactiveStateMachine, StateTimingUnavailable, PlanTimingUnavailable,
}
internal enum BmrPlanReadFailure
{
	None, InvalidRequest, ContextChanged, ConcurrentRead, TransportUnavailable, Malformed, UnsupportedSchema,
	Unavailable, Truncated, EncounterMismatch, ActorMismatch, StaleOrClockMismatch, ProviderGenerationChanged,
	OutOfOrder, ConflictingFrame, ConflictingOccurrence, CapacityExceeded,
}
internal enum BmrPlanEntryStage
{
	SelectedActive, SelectedPrepull, NominalForecast, LaterPhaseForecast, CurrentWindowNotSelected, CurrentWindowConditionNotMet, UnknownTiming,
}
internal enum BmrPlanConfiguredExecutor { Automatic, BossMod, RotationSolver }
internal enum BmrPlanCondition { None, AssignedRole }
internal enum BmrPlanOwnerAuthority { Unnegotiated }
internal enum BmrPlanTargetAvailability { Unknown }
internal enum BmrPlanTargetProvenance { AuthoredStrategyOnly }

internal sealed record BmrPlanObservedState(string ModuleType, ulong ModulePrimaryActorInstanceID, bool PrimaryActorPresentInWorld,
	Guid StateMachineIdentity, ulong ActivationSequence, ulong TransitionSequence, long StateMachineUpdatedAtTicks, long StateEnteredAtTicks,
	bool StateFrameAligned, int PhaseIndex, uint? StateID, float? ObservedElapsedSeconds, float? AuthoredStateDurationSeconds, bool? CurrentStateOverdue);
internal sealed record BmrPlanObservedRoutingPolicy(bool DutyRecorder, bool GenericBossModPolicy, bool NativeRangedPolicy);
internal sealed record BmrPlanEntrySource(uint SourceStateID, float? SourceOffsetSeconds, float? SourceWindowSeconds,
	string ModuleType, string TrackName, string OptionName, uint ActionType, uint ActionID, bool MarkerOnly, bool RangedUtilityModule,
	BmrPlanCondition Condition, int AuthoredConditionParam, int AuthoredTarget, int AuthoredTargetParam,
	float? AuthoredTargetOffset1, float? AuthoredTargetOffset2)
{
	internal BmrPlanTargetAvailability TargetAvailability => BmrPlanTargetAvailability.Unknown;
	internal BmrPlanTargetProvenance TargetProvenance => BmrPlanTargetProvenance.AuthoredStrategyOnly;
}
// All relative values are authored/legacy plan estimates, not observed expiry or actor readiness.
internal readonly record struct BmrPlanNominalWindow(float ActivationIn, float WindowEndIn, float LegacyForecastActivationIn, float LegacyForecastWindowEndIn);
internal sealed record BmrObservedPlanOccurrence(BmrPlanOccurrenceKey Key, BmrPlanEntrySource Source, BmrPlanEntryStage Stage,
	bool ConditionMatchesAtObservation, BmrPlanNominalWindow? NominalWindow, bool LaterPhaseEstimate);

internal sealed record BmrPlanOccurrenceReceipt(BmrPlanOccurrenceScope Scope, BmrPlanObservedFrame Frame, BmrPlanObservedState State,
	int PlanLevel, BmrPlanConfiguredExecutor ConfiguredExecutor, BmrPlanObservedRoutingPolicy? RoutingPolicy,
	float VirtualTimeSeconds, bool PlanClockClamped, float LookAheadSeconds, ImmutableArray<BmrObservedPlanOccurrence> Entries,
	long RequestQpc, long ReceiptQpc, long AcceptedQpc, TimeSpan FreshnessBudget)
{
	internal BmrPlanOwnerAuthority OwnerAuthority => BmrPlanOwnerAuthority.Unnegotiated;
	internal bool CanAuthorizeExecution => false;
}
internal readonly record struct BmrPlanOccurrenceResult(BmrPlanOccurrenceReceipt? Receipt, BmrPlanAvailability? Availability, BmrPlanReadFailure Failure);

/// <summary>Optional V1 evidence decoder. No active selector, polling, owner negotiation, or reservation logic.</summary>
internal sealed class BmrPlanOccurrenceObservationBoundary
{
	private sealed record WireSnapshot(int SchemaVersion, Guid ProviderSession, uint ObservationTick, ulong FrameQpc, ulong QpcFrequency,
		long WorldFrameTimestampTicks, ushort TerritoryID, ushort ContentID, string Availability, float LookAheadSeconds,
		bool Truncated, string Coverage, WirePlayer? Player, BmrPlanObservedState? State, WirePlan? Plan, WireEntry[] Entries);
	private sealed record WirePlayer(int Slot, ulong InstanceID, int SpawnIndex, uint ClassJob)
	{
		internal BmrPlanPlayerKey ToKey() => new(Slot, InstanceID, SpawnIndex, ClassJob);
	}
	private sealed record WireIndex(int ModuleOrdinal, int TrackOrdinal, int AuthoredEntryOrdinal)
	{
		internal BmrPlanEntryIndex ToKey() => new(ModuleOrdinal, TrackOrdinal, AuthoredEntryOrdinal);
	}
	private sealed record WirePlan(Guid ExecutionIdentity, uint ClassJob, int Level, string ConfiguredExecutor, string OwnerAuthority,
		string OwnerPolicyStatus, WirePolicy? ObservedRoutingPolicy, float? VirtualTimeSeconds, bool? PlanClockClamped);
	private sealed record WirePolicy(Guid ExecutionIdentity, uint ObservationTick, ulong FrameQpc, long WorldFrameTimestampTicks,
		Guid StateMachineIdentity, ulong ActivationSequence, ulong TransitionSequence, int PlayerSlot, ulong PlayerInstanceID,
		int PlayerSpawnIndex, uint PlayerClassJob, string ConfiguredExecutor, bool Suspended, bool DutyRecorder,
		bool GenericBossModPolicy, bool NativeRangedPolicy);
	private sealed record WireEntry(WireIndex Key, uint SourceStateID, float? SourceOffsetSeconds, float? SourceWindowSeconds,
		string ModuleType, string TrackName, string OptionName, uint ActionType, uint ActionID, bool MarkerOnly, bool RangedUtilityModule,
		string Stage, string ConditionType, int AuthoredConditionParam, bool ConditionMatchesAtObservation, float? NominalActivationIn,
		float? NominalWindowEndIn, float? LegacyForecastActivationIn, float? LegacyForecastWindowEndIn, bool LaterPhaseEstimate,
		int AuthoredTarget, int AuthoredTargetParam, float? AuthoredTargetOffset1, float? AuthoredTargetOffset2,
		string TargetProvenance, string TargetAvailability);

	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, MaxDepth = 16, PropertyNameCaseInsensitive = false,
		NumberHandling = JsonNumberHandling.Strict, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
	};
	private const int MaxJsonChars = 1_048_576;
	private const int MaxEntries = 512;
	private const int MaxKnownOccurrences = 8192;
	private const int MaxRetiredEpochs = 128;
	private static readonly TimeSpan MaxFreshness = TimeSpan.FromSeconds(2);
	private readonly HashSet<Guid> _retiredEpochs = [];
	private readonly Dictionary<BmrPlanEntryIndex, BmrPlanEntrySource> _knownSources = [];
	private readonly Dictionary<int, string> _knownModuleTypes = [];
	private readonly Dictionary<(int Module, int Track), string> _knownTrackNames = [];
	private BmrPlanOccurrenceContext? _epochContext;
	private Guid? _observedProviderSession;
	private Guid? _observedPlanIdentity;
	private int? _planLevel;
	private BmrPlanObservedFrame? _lastFrame;
	private BmrPlanObservedState? _lastState;
	private string? _lastWire;
	private TimeSpan _lastFrameBudget;
	private ulong _blockedThroughQpc;
	private bool _revoked;
	private BmrPlanOccurrenceReceipt? _latest;
	private int _reading;

	internal BmrPlanOccurrenceResult Read(Func<BmrPlanOccurrenceContext> currentContext, Func<float, string?> fetch,
		Func<long> clock, long qpcFrequency, TimeSpan freshnessBudget, float lookAheadSeconds)
	{
		if (Interlocked.Exchange(ref _reading, 1) != 0)
			return new(null, null, BmrPlanReadFailure.ConcurrentRead);
		_latest = null;
		try
		{
			var before = currentContext();
			if (!ValidContext(before) || qpcFrequency <= 0 || freshnessBudget <= TimeSpan.Zero || freshnessBudget > MaxFreshness
				|| !float.IsFinite(lookAheadSeconds) || lookAheadSeconds is < 0 or > 150)
				return Fail(BmrPlanReadFailure.InvalidRequest);

			if (_epochContext is not { } previous || previous.ConsumerEpoch != before.ConsumerEpoch)
			{
				if (_retiredEpochs.Contains(before.ConsumerEpoch))
					return Fail(BmrPlanReadFailure.ContextChanged);
				if (_retiredEpochs.Count >= MaxRetiredEpochs)
					return Fail(BmrPlanReadFailure.CapacityExceeded);
				if (_epochContext is { } old)
					_retiredEpochs.Add(old.ConsumerEpoch);
				_epochContext = before;
				_observedProviderSession = null;
				_observedPlanIdentity = null;
				_planLevel = null;
				_lastFrame = null;
				_lastState = null;
				_lastWire = null;
				_lastFrameBudget = default;
				_blockedThroughQpc = 0;
				_revoked = false;
				_knownSources.Clear();
				_knownModuleTypes.Clear();
				_knownTrackNames.Clear();
			}
			else if (previous != before)
			{
				_revoked = true;
				return Fail(BmrPlanReadFailure.ContextChanged);
			}

			if (_revoked)
				return Fail(BmrPlanReadFailure.ProviderGenerationChanged);

			var requestAt = clock();
			var json = fetch(lookAheadSeconds);
			var receivedAt = clock();
			var after = currentContext();
			if (before != after)
			{
				_revoked = true;
				return Fail(BmrPlanReadFailure.ContextChanged);
			}
			return Accept(json, before, currentContext, requestAt, receivedAt, clock, qpcFrequency, freshnessBudget, lookAheadSeconds);
		}
		catch
		{
			// Old/missing provider, failed call or context read. Never fall back to legacy rows here.
			return Fail(BmrPlanReadFailure.TransportUnavailable);
		}
		finally { Volatile.Write(ref _reading, 0); }
	}

	internal bool IsCurrent(BmrPlanOccurrenceReceipt receipt, BmrPlanOccurrenceContext context, BmrPlanOccurrenceScope scope,
		long now, long qpcFrequency, TimeSpan freshnessBudget)
		=> Volatile.Read(ref _reading) == 0 && ReferenceEquals(receipt, _latest) && receipt.Scope == scope
			&& receipt.Scope.Context == context && now >= receipt.AcceptedQpc
			&& Fresh(receipt.Frame.FrameQpc, receipt.Frame.QpcFrequency, receipt.RequestQpc, receipt.ReceiptQpc,
				now, qpcFrequency, freshnessBudget < receipt.FreshnessBudget ? freshnessBudget : receipt.FreshnessBudget);

	private BmrPlanOccurrenceResult Fail(BmrPlanReadFailure failure, BmrPlanAvailability? availability = null, ulong? observedQpc = null)
	{
		// Preserve prior identity/source evidence across failures. A fresh new frame, not a cached
		// reappearance, is required after a gap. This barrier is not an execution tombstone/lease.
		if (_lastFrame is { } old)
			_blockedThroughQpc = Math.Max(_blockedThroughQpc, old.FrameQpc);
		if (observedQpc is ulong qpc)
			_blockedThroughQpc = Math.Max(_blockedThroughQpc, qpc);
		return new(null, availability, failure);
	}

	private static bool ValidActorId(ulong id) => id is not 0 and not 0xE0000000;
	private static bool ValidPlayer(BmrPlanPlayerKey p) => p.Slot is >= 0 and < 64 && ValidActorId(p.InstanceID)
		&& p.SpawnIndex >= 0 && p.ClassJob != 0;
	private static bool ValidContext(BmrPlanOccurrenceContext c) => c.ConsumerEpoch != Guid.Empty && c.TerritoryID != 0
		&& ValidPlayer(c.Player) && ValidText(c.ModuleType, 512) && ValidActorId(c.ModulePrimaryActorInstanceID);
	private static bool ValidText(string? value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit;
	private static bool Finite(float? value) => value == null || float.IsFinite(value.Value);
	private static bool ValidTicks(long ticks) => ticks > 0 && ticks <= DateTime.MaxValue.Ticks;
	private static bool Named<T>(string? value, out T parsed) where T : struct, Enum
		=> Enum.TryParse(value, false, out parsed) && Enum.IsDefined(parsed) && value == parsed.ToString();
	private static bool Fresh(ulong frameQpc, ulong frameFrequency, long requestAt, long receivedAt, long now, long localFrequency, TimeSpan budget)
		=> localFrequency > 0 && frameFrequency == (ulong)localFrequency && frameQpc > 0 && frameQpc <= long.MaxValue
			&& requestAt >= 0 && receivedAt >= requestAt && now >= receivedAt && (long)frameQpc <= receivedAt
			&& budget > TimeSpan.Zero && budget <= MaxFreshness
			&& (now - (long)frameQpc) / (double)localFrequency <= budget.TotalSeconds
			&& (now - requestAt) / (double)localFrequency <= budget.TotalSeconds;

	private BmrPlanOccurrenceResult Accept(string? json, BmrPlanOccurrenceContext context, Func<BmrPlanOccurrenceContext> currentContext,
		long requestAt, long receivedAt, Func<long> clock, long frequency, TimeSpan budget, float horizon)
	{
		if (string.IsNullOrWhiteSpace(json)) return Fail(BmrPlanReadFailure.TransportUnavailable);
		if (json.Length > MaxJsonChars) return Fail(BmrPlanReadFailure.Malformed);
		WireSnapshot? s;
		try
		{
			using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
			if (doc.RootElement.ValueKind != JsonValueKind.Object || !NoDuplicateKeys(doc.RootElement)
				|| !doc.RootElement.TryGetProperty("SchemaVersion", out var version) || !version.TryGetInt32(out var v))
				return Fail(BmrPlanReadFailure.Malformed);
			if (v != 1) return Fail(BmrPlanReadFailure.UnsupportedSchema);
			s = doc.RootElement.Deserialize<WireSnapshot>(JsonOptions);
		}
		catch (JsonException) { return Fail(BmrPlanReadFailure.Malformed); }
		catch (InvalidOperationException) { return Fail(BmrPlanReadFailure.Malformed); }

		if (s == null || s.ProviderSession == Guid.Empty || !Named(s.Availability, out BmrPlanAvailability availability)
			|| !float.IsFinite(s.LookAheadSeconds) || s.LookAheadSeconds != horizon || s.Entries == null || s.Entries.Length > MaxEntries
			|| !ValidAvailability(s, availability))
			return Fail(BmrPlanReadFailure.Malformed);

		if (s.TerritoryID != context.TerritoryID || s.ContentID != context.ContentID)
			return Fail(BmrPlanReadFailure.EncounterMismatch, availability);
		// Early cheap age rejection. A successful response must still pass another check at
		// the final acceptance clock, after JSON decoding and all entry/context validation.
		if (!ValidTicks(s.WorldFrameTimestampTicks) || !Fresh(s.FrameQpc, s.QpcFrequency, requestAt, receivedAt, receivedAt, frequency, budget))
			return Fail(BmrPlanReadFailure.StaleOrClockMismatch, availability);
		if (s.Player is { } player && (!ValidPlayer(player.ToKey()) || player.ToKey() != context.Player))
			return Fail(BmrPlanReadFailure.ActorMismatch, availability);
		if (s.State is { } state && (state.ModuleType != context.ModuleType || state.ModulePrimaryActorInstanceID != context.ModulePrimaryActorInstanceID))
			return Fail(BmrPlanReadFailure.ActorMismatch, availability);

		if (!ValidState(s) || !ValidPlan(s, out var configured, out var observedPolicy)
			|| !ValidEntries(s, availability, out var decoded))
			return Fail(BmrPlanReadFailure.Malformed, availability, s.FrameQpc);

		var frame = new BmrPlanObservedFrame(s.ObservationTick, s.FrameQpc, s.QpcFrequency, s.WorldFrameTimestampTicks);
		var acceptedBudget = budget;
		var generationChanged = _observedProviderSession is Guid knownProvider && s.ProviderSession != knownProvider
			|| _observedPlanIdentity is Guid knownPlan && s.Plan is { } p && p.ExecutionIdentity != knownPlan
			|| _lastState is { } priorState && s.State is { } sm
				&& (sm.StateMachineIdentity != priorState.StateMachineIdentity || sm.ActivationSequence != priorState.ActivationSequence);

		// A coherent disappearance or replacement is a revocation signal, not a new
		// occurrence receipt. It can be reported in the same captured QPC/frame.
		// Only genuinely older QPC evidence is discarded before considering revocation.
		var observedLoss = (availability == BmrPlanAvailability.NoActiveModule && _lastState != null)
			|| (availability == BmrPlanAvailability.NoSelectedPlan && _observedPlanIdentity != null)
			|| (s.State is { StateID: null } && _lastState is { StateID: not null });
		if (s.FrameQpc < _blockedThroughQpc || _lastFrame is { } priorFrame && s.FrameQpc < priorFrame.FrameQpc)
			return Fail(BmrPlanReadFailure.OutOfOrder, availability);

		BmrPlanReadFailure? frameFailure = null;
		if (_lastFrame is { } last)
		{
			// The original capture age applies to the same QPC even if another provider
			// or a changed indexed/world frame is reported. Do not widen the age budget.
			if (frame.FrameQpc == last.FrameQpc)
				acceptedBudget = budget < _lastFrameBudget ? budget : _lastFrameBudget;

			if (frame == last)
			{
				// Different horizon/payload in a single captured frame is a conflict.
				// Preserve unchanged scope unless separate fresh identity/loss evidence
				// actually invalidates it. Never adopt the conflicting frame.
				if (!string.Equals(_lastWire, json, StringComparison.Ordinal))
					frameFailure = BmrPlanReadFailure.ConflictingFrame;
			}
			else if (frame.FrameQpc <= last.FrameQpc || frame.WorldFrameTimestampTicks < last.WorldFrameTimestampTicks
				|| !generationChanged && frame.ObservationTick <= last.ObservationTick)
				frameFailure = BmrPlanReadFailure.OutOfOrder;
		}

		if (!generationChanged && _lastState is { } previousState && s.State is { } observedState
			&& !MonotonicState(previousState, observedState))
			frameFailure ??= BmrPlanReadFailure.OutOfOrder;

		var conflict = frameFailure == null && !generationChanged && !observedLoss
			&& _planLevel is int knownLevel && s.Plan is { } observedPlan && knownLevel != observedPlan.Level;
		var newCount = 0;
		if (frameFailure == null && !generationChanged && !observedLoss && !conflict)
		{
			foreach (var row in decoded)
			{
				if ((_knownModuleTypes.TryGetValue(row.Index.ModuleOrdinal, out var moduleType) && moduleType != row.Source.ModuleType)
					|| (_knownTrackNames.TryGetValue((row.Index.ModuleOrdinal, row.Index.TrackOrdinal), out var trackName) && trackName != row.Source.TrackName))
				{
					conflict = true;
					break;
				}
				if (_knownSources.TryGetValue(row.Index, out var source))
				{
					if (source != row.Source)
					{
						conflict = true;
						break;
					}
				}
				else ++newCount;
			}
		}
		if (frameFailure == null && !generationChanged && !observedLoss && !conflict && !s.Truncated && availability == BmrPlanAvailability.ActiveState
			&& newCount > MaxKnownOccurrences - _knownSources.Count)
			return Fail(BmrPlanReadFailure.CapacityExceeded, availability);

		if (availability == BmrPlanAvailability.ActiveState && !s.Truncated && s.FrameQpc <= _blockedThroughQpc)
			frameFailure ??= BmrPlanReadFailure.OutOfOrder;

		// Prepare only local immutable evidence before the final context/clock check.
		// No generation, high-water, metadata, or receipt has been published yet.
		BmrPlanOccurrenceScope? scope = null;
		ImmutableArray<BmrObservedPlanOccurrence> entries = [];
		if (frameFailure == null && !generationChanged && !observedLoss && !conflict && availability == BmrPlanAvailability.ActiveState && !s.Truncated)
		{
			scope = new(context, s.ProviderSession, s.Plan!.ExecutionIdentity, s.State!.StateMachineIdentity, s.State.ActivationSequence);
			var builder = ImmutableArray.CreateBuilder<BmrObservedPlanOccurrence>(decoded.Count);
			foreach (var row in decoded)
				builder.Add(new(new(scope.Value, row.Index), row.Source, row.Stage, row.ConditionMatches, row.Window, row.LaterPhase));
			entries = builder.MoveToImmutable();
		}

		// Re-read the caller's independently established context after all parsing/validation,
		// then sample acceptance time. Never publish a receipt from pre-validation context/age.
		if (currentContext() != context)
		{
			_revoked = true;
			return Fail(BmrPlanReadFailure.ContextChanged, availability);
		}
		var acceptedAt = clock();
		if (!Fresh(s.FrameQpc, s.QpcFrequency, requestAt, receivedAt, acceptedAt, frequency, acceptedBudget))
			return Fail(BmrPlanReadFailure.StaleOrClockMismatch, availability);
		if (generationChanged)
		{
			_revoked = true;
			return Fail(BmrPlanReadFailure.ProviderGenerationChanged, availability, s.FrameQpc);
		}
		if (frameFailure is { } failure)
		{
			// Fresh loss at a nonolder QPC invalidates prior scope even if the
			// frame conflicts. Do not publish/advance any diagnostic watermark.
			if (observedLoss) _revoked = true;
			return Fail(failure, availability);
		}
		if (conflict)
		{
			_revoked = true;
			return Fail(BmrPlanReadFailure.ConflictingOccurrence, availability, s.FrameQpc);
		}

		// The validated frame/context watermark is independent of receipt availability.
		// No plan/module/actor field disappearing in diagnostics resets observed identity.
		_observedProviderSession ??= s.ProviderSession;
		if (s.Plan is { } planEvidence)
		{
			_observedPlanIdentity ??= planEvidence.ExecutionIdentity;
			_planLevel ??= planEvidence.Level;
		}
		_lastFrame = frame;
		if (s.State != null)
			_lastState = s.State;
		_lastWire = json;
		_lastFrameBudget = acceptedBudget;

		if (scope == null)
		{
			if (observedLoss) _revoked = true;
			return Fail(s.Truncated ? BmrPlanReadFailure.Truncated : BmrPlanReadFailure.Unavailable, availability, s.FrameQpc);
		}

		// Only complete accepted active rows contribute source provenance. Incomplete diagnostics
		// cannot introduce new authored identities, nor erase previously observed source evidence.
		foreach (var row in decoded)
		{
			_knownSources.TryAdd(row.Index, row.Source);
			_knownModuleTypes.TryAdd(row.Index.ModuleOrdinal, row.Source.ModuleType);
			_knownTrackNames.TryAdd((row.Index.ModuleOrdinal, row.Index.TrackOrdinal), row.Source.TrackName);
		}
		_latest = new(scope.Value, frame, s.State!, s.Plan!.Level, configured, observedPolicy, s.Plan.VirtualTimeSeconds!.Value,
			s.Plan.PlanClockClamped!.Value, horizon, entries, requestAt, receivedAt, acceptedAt, acceptedBudget);
		return new(_latest, availability, BmrPlanReadFailure.None);
	}

	private static bool MonotonicState(BmrPlanObservedState previous, BmrPlanObservedState current)
		=> current.TransitionSequence >= previous.TransitionSequence
			&& current.StateMachineUpdatedAtTicks >= previous.StateMachineUpdatedAtTicks
			&& current.StateEnteredAtTicks >= previous.StateEnteredAtTicks
			&& (current.PhaseIndex < 0 || previous.PhaseIndex < 0 || current.PhaseIndex >= previous.PhaseIndex)
			&& !(previous.StateID == null && current.StateID != null)
			&& (current.TransitionSequence != previous.TransitionSequence
				|| current.StateID == previous.StateID && current.PhaseIndex == previous.PhaseIndex
					&& current.StateEnteredAtTicks == previous.StateEnteredAtTicks);
	private static bool ValidAvailability(WireSnapshot s, BmrPlanAvailability a)
	{
		var populated = a is BmrPlanAvailability.ActiveState or BmrPlanAvailability.Prepull;
		if (populated)
		{
			if (s.Player == null || s.State == null || s.Plan == null || s.Plan.ClassJob != s.Player.ClassJob
				|| s.Plan.VirtualTimeSeconds == null || !Finite(s.Plan.VirtualTimeSeconds)
				|| s.Truncated != (s.Coverage == "Truncated")
				|| (!s.Truncated && s.Coverage != "ReadableEntriesWithinHorizon")
				|| (s.Truncated && s.Entries.Length != MaxEntries)) return false;
			return a == BmrPlanAvailability.ActiveState
				? s.State.StateID != null && s.Plan.PlanClockClamped != null && s.Plan.VirtualTimeSeconds >= 0
				: s.State.StateID == null && s.Plan.PlanClockClamped == null && s.Plan.VirtualTimeSeconds < 0;
		}
		if (s.Truncated || s.Coverage != "Unavailable" || s.Entries.Length != 0
			|| s.Plan?.VirtualTimeSeconds != null || s.Plan?.PlanClockClamped != null)
			return false;
		return a switch
		{
			BmrPlanAvailability.NoActiveModule => s.State == null,
			BmrPlanAvailability.NoSelectedPlan => s.State != null && s.Plan == null,
			BmrPlanAvailability.PlanModuleMismatch => s.State != null && s.Plan != null,
			BmrPlanAvailability.Suspended => s.State != null && s.Plan != null && s.Plan.ObservedRoutingPolicy == null,
			BmrPlanAvailability.NoObservedPlayer => s.State != null && s.Plan != null && s.Player == null,
			BmrPlanAvailability.PlanPlayerClassMismatch => s.State != null && s.Plan != null && s.Player != null && s.Plan.ClassJob != s.Player.ClassJob,
			BmrPlanAvailability.ClockUnavailable => s.State != null && s.Plan != null && s.Player != null && (s.QpcFrequency == 0 || s.WorldFrameTimestampTicks == 0),
			BmrPlanAvailability.InactiveStateMachine => s.State is { StateID: null } && s.Plan != null && s.Player != null,
			BmrPlanAvailability.StateTimingUnavailable => s.State is { StateID: not null } && s.Plan != null && s.Player != null
				&& !(s.State.StateFrameAligned && s.State.ObservedElapsedSeconds is >= 0 && s.State.AuthoredStateDurationSeconds is >= 0),
			BmrPlanAvailability.PlanTimingUnavailable => s.State != null && s.Plan != null && s.Player != null,
			_ => false,
		};
	}

	private static bool ValidState(WireSnapshot s)
	{
		if (s.State is not { } m) return true;
		if (!ValidText(m.ModuleType, 512) || !ValidActorId(m.ModulePrimaryActorInstanceID) || m.StateMachineIdentity == Guid.Empty
			|| m.StateMachineUpdatedAtTicks < 0 || m.StateMachineUpdatedAtTicks > s.WorldFrameTimestampTicks
			|| m.StateEnteredAtTicks < 0 || m.StateEnteredAtTicks > m.StateMachineUpdatedAtTicks
			|| m.StateFrameAligned != (m.StateMachineUpdatedAtTicks != 0 && m.StateMachineUpdatedAtTicks == s.WorldFrameTimestampTicks)
			|| !Finite(m.ObservedElapsedSeconds) || !Finite(m.AuthoredStateDurationSeconds))
			return false;
		if (m.StateID == null)
			return m.ObservedElapsedSeconds == null && m.AuthoredStateDurationSeconds == null && m.CurrentStateOverdue == null;
		if (m.ActivationSequence == 0 || m.TransitionSequence == 0 || m.PhaseIndex < 0 || !ValidTicks(m.StateEnteredAtTicks))
			return false;
		if (m.ObservedElapsedSeconds is float elapsed
			&& elapsed != (float)((m.StateMachineUpdatedAtTicks - m.StateEnteredAtTicks) / (double)TimeSpan.TicksPerSecond))
			return false;
		bool? overdue = m.ObservedElapsedSeconds >= 0 && m.AuthoredStateDurationSeconds >= 0
			? m.ObservedElapsedSeconds >= m.AuthoredStateDurationSeconds : null;
		return m.CurrentStateOverdue == overdue
			&& (s.Availability != "ActiveState" || m.StateFrameAligned && m.ObservedElapsedSeconds is >= 0 && m.AuthoredStateDurationSeconds is >= 0);
	}

	private static bool ValidPlan(WireSnapshot s, out BmrPlanConfiguredExecutor configured, out BmrPlanObservedRoutingPolicy? observed)
	{
		configured = default;
		observed = null;
		if (s.Plan is not { } p) return true;
		if (p.ExecutionIdentity == Guid.Empty || p.ClassJob == 0 || p.Level <= 0 || !Named(p.ConfiguredExecutor, out configured)
			|| p.OwnerAuthority != "Unnegotiated" || !Finite(p.VirtualTimeSeconds))
			return false;
		if (p.ObservedRoutingPolicy is not { } policy)
			return p.OwnerPolicyStatus == "NotObservedCurrentFrame";
		if (p.OwnerPolicyStatus != "CurrentPlannerPolicySample" || s.Player is not { } player || s.State is not { } state
			|| policy.Suspended || policy.ExecutionIdentity != p.ExecutionIdentity || policy.ConfiguredExecutor != p.ConfiguredExecutor
			|| policy.StateMachineIdentity != state.StateMachineIdentity || policy.ActivationSequence != state.ActivationSequence
			|| policy.TransitionSequence != state.TransitionSequence || policy.ObservationTick != s.ObservationTick
			|| policy.FrameQpc != s.FrameQpc || policy.WorldFrameTimestampTicks != s.WorldFrameTimestampTicks
			|| policy.PlayerSlot != player.Slot || policy.PlayerInstanceID != player.InstanceID
			|| policy.PlayerSpawnIndex != player.SpawnIndex || policy.PlayerClassJob != player.ClassJob
			|| policy.NativeRangedPolicy != (configured != BmrPlanConfiguredExecutor.RotationSolver)
			|| configured == BmrPlanConfiguredExecutor.BossMod && !policy.GenericBossModPolicy
			|| configured == BmrPlanConfiguredExecutor.RotationSolver && policy.GenericBossModPolicy)
			return false;
		observed = new(policy.DutyRecorder, policy.GenericBossModPolicy, policy.NativeRangedPolicy);
		return true;
	}

	private sealed record DecodedEntry(BmrPlanEntryIndex Index, BmrPlanEntrySource Source, BmrPlanEntryStage Stage,
		bool ConditionMatches, BmrPlanNominalWindow? Window, bool LaterPhase);

	private static bool ValidEntries(WireSnapshot s, BmrPlanAvailability availability, out List<DecodedEntry> rows)
	{
		rows = [];
		HashSet<BmrPlanEntryIndex> keys = [];
		Dictionary<int, string> moduleTypes = [];
		Dictionary<(int Module, int Track), string> trackNames = [];
		HashSet<(int Module, int Track)> selected = [];
		foreach (var e in s.Entries)
		{
			if (e == null || e.Key == null || e.Key.ModuleOrdinal < 0 || e.Key.TrackOrdinal < 0 || e.Key.AuthoredEntryOrdinal < 0 || !keys.Add(e.Key.ToKey())
				|| !ValidText(e.ModuleType, 512) || !ValidText(e.TrackName, 256) || !ValidText(e.OptionName, 256)
				|| !Named(e.Stage, out BmrPlanEntryStage stage) || !Named(e.ConditionType, out BmrPlanCondition condition)
				|| (condition == BmrPlanCondition.None && !e.ConditionMatchesAtObservation)
				|| e.TargetProvenance != "AuthoredStrategyOnly" || e.TargetAvailability != "Unknown"
				|| e.AuthoredTarget is < 0 or > 9 || !Finite(e.AuthoredTargetOffset1) || !Finite(e.AuthoredTargetOffset2)
				|| !Finite(e.SourceOffsetSeconds) || !Finite(e.SourceWindowSeconds)
				|| (e.MarkerOnly ? e.ActionID != 0 || e.ActionType != 0 || !e.RangedUtilityModule || e.TrackName != "Burst"
					: e.ActionID == 0 || e.ActionType == 0))
				return false;

			// Producer uses these exact module classes for ranged utility/Burst markers.
			// Class-name agreement constrains the wire schema; it does NOT certify native support.
			var ranged = e.ModuleType is "BossMod.Autorotation.ClassMCHUtility" or "BossMod.Autorotation.ClassBRDUtility";
			if (e.RangedUtilityModule != ranged || e.MarkerOnly != (ranged && e.TrackName == "Burst")
				|| (moduleTypes.TryGetValue(e.Key.ModuleOrdinal, out var moduleType) && moduleType != e.ModuleType)
				|| (trackNames.TryGetValue((e.Key.ModuleOrdinal, e.Key.TrackOrdinal), out var trackName) && trackName != e.TrackName))
				return false;
			moduleTypes.TryAdd(e.Key.ModuleOrdinal, e.ModuleType);
			trackNames.TryAdd((e.Key.ModuleOrdinal, e.Key.TrackOrdinal), e.TrackName);

			BmrPlanNominalWindow? window = null;
			if (stage == BmrPlanEntryStage.UnknownTiming)
			{
				if (e.NominalActivationIn != null || e.NominalWindowEndIn != null
					|| e.LegacyForecastActivationIn != null || e.LegacyForecastWindowEndIn != null) return false;
			}
			else
			{
				if (e.SourceOffsetSeconds == null || e.SourceWindowSeconds is not >= 0
					|| e.NominalActivationIn is not float start || e.NominalWindowEndIn is not float end
					|| e.LegacyForecastActivationIn is not float legacyStart || e.LegacyForecastWindowEndIn is not float legacyEnd
					|| !float.IsFinite(start) || !float.IsFinite(end) || !float.IsFinite(legacyStart) || !float.IsFinite(legacyEnd)
					|| end < start || legacyEnd < legacyStart || legacyStart > s.LookAheadSeconds)
					return false;
				// Allow float rounding at the virtual-clock scale, never a negative/inverted window.
				var tolerance = .01 + Math.Max(Math.Abs(start), Math.Max(Math.Abs(end), Math.Max(Math.Abs(legacyStart), Math.Abs(legacyEnd)))) * 1e-6;
				if (Math.Abs((double)end - start - e.SourceWindowSeconds.Value) > tolerance
					|| Math.Abs((double)legacyEnd - legacyStart - e.SourceWindowSeconds.Value) > tolerance)
					return false;
				if (e.LaterPhaseEstimate != (stage == BmrPlanEntryStage.LaterPhaseForecast)
					|| (!e.LaterPhaseEstimate && (start != legacyStart || end != legacyEnd))
					|| (e.LaterPhaseEstimate && legacyStart < (e.MarkerOnly ? 15 : 5)))
					return false;
				var currentWindow = start <= 0 && end >= 0;
				if (stage is BmrPlanEntryStage.SelectedActive or BmrPlanEntryStage.SelectedPrepull)
				{
					if (!currentWindow || !e.ConditionMatchesAtObservation || !selected.Add((e.Key.ModuleOrdinal,e.Key.TrackOrdinal))
						|| (stage == BmrPlanEntryStage.SelectedActive) != (availability == BmrPlanAvailability.ActiveState))
						return false;
				}
				else if (stage == BmrPlanEntryStage.CurrentWindowNotSelected && (!currentWindow || !e.ConditionMatchesAtObservation)
					|| stage == BmrPlanEntryStage.CurrentWindowConditionNotMet && (!currentWindow || e.ConditionMatchesAtObservation)
					|| stage == BmrPlanEntryStage.NominalForecast && start <= 0)
					return false;
				window = new(start, end, legacyStart, legacyEnd);
			}
			rows.Add(new(e.Key.ToKey(), new(e.SourceStateID, e.SourceOffsetSeconds, e.SourceWindowSeconds, e.ModuleType, e.TrackName,
				e.OptionName, e.ActionType, e.ActionID, e.MarkerOnly, e.RangedUtilityModule, condition, e.AuthoredConditionParam,
				e.AuthoredTarget, e.AuthoredTargetParam, e.AuthoredTargetOffset1, e.AuthoredTargetOffset2), stage, e.ConditionMatchesAtObservation,
				window, e.LaterPhaseEstimate));
		}
		return true;
	}

	private static bool NoDuplicateKeys(JsonElement element)
	{
		if (element.ValueKind == JsonValueKind.Object)
		{
			HashSet<string> keys = new(StringComparer.Ordinal);
			foreach (var property in element.EnumerateObject())
				if (!keys.Add(property.Name) || !NoDuplicateKeys(property.Value)) return false;
		}
		else if (element.ValueKind == JsonValueKind.Array)
			foreach (var item in element.EnumerateArray())
				if (!NoDuplicateKeys(item)) return false;
		return true;
	}
}
