using System.Collections.Immutable;

namespace RotationSolver.Engine.Helpers;

// Immutable diagnostic data only. No producer, native calls, selectors, receipt matching,
// owner inference, physical progression reduction, or authorization.
internal enum ShadowValueValidity : byte { NotSampled, Observed, Unavailable, Invalid }

internal readonly record struct ShadowValue<T> where T : struct
{
    internal ShadowValueValidity Validity { get; }
    internal T? Raw { get; }

    private ShadowValue(ShadowValueValidity validity, T? raw) { Validity = validity; Raw = raw; }

    internal static ShadowValue<T> Observed(T raw) => new(ShadowValueValidity.Observed, raw);
    internal static ShadowValue<T> Unavailable() => new(ShadowValueValidity.Unavailable, null);
    internal static ShadowValue<T> Invalid(T raw) => new(ShadowValueValidity.Invalid, raw);
    internal bool TryGetObserved(out T raw)
    {
        raw = Raw.GetValueOrDefault();
        return Validity == ShadowValueValidity.Observed && Raw.HasValue;
    }
    // Observed describes the read, not the semantic validity of a native ID, action or state.
    // For example an observed zero sequence or sentinel target remains exactly that raw value.
}

internal enum ShadowObservationSource : byte
{
    Unknown, ActionQueueUseAction, ActionQueueUseActionLocation, WatcherSelfEffect, WatcherActorControl,
    ActionUpdaterFrame, ActionManagerUpdate, CancelCastFrame, ActionCooldownRead, SelectorProbe,
    LocalLifecycle, CaptureStream,
}

internal enum ShadowObservationStage : byte
{
    Unknown, BeforeOriginalFault, OriginalEntry, OriginalReturn, OriginalFault, PostOriginalFault,
    BeforeEffectNormalization, AfterActorControlOriginal,
    PreNativeUpdate, PostNativeUpdate, PreSelection, CandidateCheck, PreviewSelection, FinalSelection, PreDispatch,
    CastSample, CooldownSample, ContextBoundary, CaptureGap,
}

internal readonly record struct ShadowCaptureStamp(
    long LocalContextGeneration,
    ShadowValue<long> CaptureOrdinal, ShadowValue<long> LocalMonotonicMs, ShadowValue<int> ManagedThreadId,
    ShadowObservationSource Source, ShadowObservationStage Stage);

// Local generation is an observation fence, never a wire/transport generation.
internal readonly record struct ShadowContextFacts(
    ShadowValue<ulong> ActorGameObjectId, ShadowValue<uint> ActorEntityId, ShadowValue<int> ActorObjectIndex,
    ShadowValue<uint> TerritoryId, ShadowValue<uint> ContentId, ShadowValue<uint> ClassJob,
    ShadowValue<int> SyncedLevel, ShadowValue<long> RotationGeneration,
    ShadowValue<bool> InCombat, ShadowValue<bool> Alive);

internal enum ShadowContextReason : byte
{
    Unknown, Initial, PlayerChanged, TerritoryChanged, JobOrSyncChanged, RotationChanged,
    DeathOrRevive, CombatChanged, ObserverRestart, Discontinuity, Unload,
}

internal enum ShadowNativeRoute : byte { Unknown, UseAction, UseActionLocation }

internal readonly record struct ShadowNativeArguments(
    ShadowNativeRoute Route,
    ShadowValue<uint> NativeKind, ShadowValue<uint> RawNativeId, ShadowValue<ulong> NativeTargetRaw,
    ShadowValue<uint> Parameter, ShadowValue<uint> UseMode, ShadowValue<int> Pvp,
    ShadowValue<byte> ComboRoute,
    ShadowValue<uint> SelectionBaseId, ShadowValue<uint> AdjustedBefore)
{
    internal ShadowValueValidity LocationCoordinateValidity => Route == ShadowNativeRoute.UseActionLocation
        ? ShadowValueValidity.Unavailable : ShadowValueValidity.NotSampled;
    // Current source has these raw original arguments. The conditional interception adjustment
    // can be explicitly supplied if read; neither that read nor a selected base ID is inferred.
    internal static ShadowNativeArguments Action(uint kind, uint raw, ulong target, uint param, uint mode, int pvp,
        ShadowValue<uint> adjustedBefore = default, ShadowValue<uint> selectionBaseId = default)
        => new(ShadowNativeRoute.UseAction, ShadowValue<uint>.Observed(kind), ShadowValue<uint>.Observed(raw),
            ShadowValue<ulong>.Observed(target), ShadowValue<uint>.Observed(param), ShadowValue<uint>.Observed(mode),
            ShadowValue<int>.Observed(pvp), default, selectionBaseId, adjustedBefore);

    internal static ShadowNativeArguments Location(uint kind, uint raw, ulong target, uint param, byte comboRoute)
        => new(ShadowNativeRoute.UseActionLocation, ShadowValue<uint>.Observed(kind), ShadowValue<uint>.Observed(raw),
            ShadowValue<ulong>.Observed(target), ShadowValue<uint>.Observed(param), default, default,
            ShadowValue<byte>.Observed(comboRoute), default, default);
}

internal abstract record ShadowPhysicalPayload;

internal enum ShadowInvocationMoment : byte { BeforeOriginalFault, Entry, Return, OriginalFault, PostOriginalFault }
internal enum ShadowExceptionStage : byte { Unknown, BeforeOriginal, Original, PostOriginalBookkeeping }

internal sealed record ShadowInvocationObservation : ShadowPhysicalPayload
{
    internal ShadowInvocationMoment Moment { get; }
    // Observation serials describe instrumentation nesting, not native causal identity or command ownership.
    // A parent serial of zero can be an explicitly observed root; default means not sampled.
    internal ShadowValue<long> LocalInvocationSerial { get; }
    internal ShadowValue<long> LocalParentSerial { get; }
    internal ShadowNativeArguments Arguments { get; }
    internal ShadowValue<bool> OriginalEntered { get; }
    internal ShadowValue<ushort> SequenceBefore { get; }
    internal ShadowValue<ushort> SequenceAfter { get; }
    internal ShadowValue<uint> AdjustedAfter { get; }
    internal ShadowValue<bool> NativeResult { get; }
    internal ShadowExceptionStage? ExceptionStage { get; }

    private ShadowInvocationObservation(ShadowInvocationMoment moment, ShadowValue<long> serial, ShadowValue<long> parent,
        ShadowNativeArguments arguments, ShadowValue<bool> originalEntered, ShadowValue<ushort> before, ShadowValue<ushort> after,
        ShadowValue<uint> adjustedAfter, ShadowValue<bool> nativeResult, ShadowExceptionStage? exception)
    {
        Moment = moment; LocalInvocationSerial = serial; LocalParentSerial = parent; Arguments = arguments;
        OriginalEntered = originalEntered; SequenceBefore = before; SequenceAfter = after; AdjustedAfter = adjustedAfter; NativeResult = nativeResult;
        ExceptionStage = exception;
    }

    // Interceptor/pre-call failure is not an original invocation. The native sequence-before
    // read may not have occurred either; preserve only the originalEntered observation if supplied.
    internal static ShadowInvocationObservation BeforeOriginalFault(ShadowValue<long> serial, ShadowValue<long> parent,
        ShadowNativeArguments arguments, ShadowValue<bool> originalEntered = default,
        ShadowValue<ushort> sequenceBefore = default)
        => new(ShadowInvocationMoment.BeforeOriginalFault, serial, parent, arguments, originalEntered, sequenceBefore,
            default, default, default, ShadowExceptionStage.BeforeOriginal);

    internal static ShadowInvocationObservation Entry(ShadowValue<long> serial, ShadowValue<long> parent,
        ShadowNativeArguments arguments, ShadowValue<ushort> sequenceBefore, ShadowValue<bool> originalEntered = default)
        => new(ShadowInvocationMoment.Entry, serial, parent, arguments, originalEntered, sequenceBefore, default, default, default, null);

    // Nullable/unknown result and post sequence remain representable if observation was incomplete.
    // Caller supplies only reads that actually happened; no arithmetic or alias reconstruction here.
    internal static ShadowInvocationObservation Return(ShadowValue<long> serial, ShadowValue<long> parent,
        ShadowNativeArguments arguments, ShadowValue<ushort> sequenceBefore, ShadowValue<ushort> sequenceAfter,
        ShadowValue<bool> result, ShadowValue<uint> adjustedAfter = default, ShadowValue<bool> originalEntered = default)
        => new(ShadowInvocationMoment.Return, serial, parent, arguments, originalEntered, sequenceBefore, sequenceAfter, adjustedAfter, result, null);

    // Current catch path doesn't read a post-fault sequence or produce a native return. Do not
    // substitute the wrapper's fallback false or sequence-before as the native outcome.
    internal static ShadowInvocationObservation OriginalFault(ShadowValue<long> serial, ShadowValue<long> parent,
        ShadowNativeArguments arguments, ShadowValue<ushort> sequenceBefore, ShadowValue<bool> originalEntered = default)
        => new(ShadowInvocationMoment.OriginalFault, serial, parent, arguments, originalEntered, sequenceBefore, default, default, default,
            ShadowExceptionStage.Original);

    // A real native bool may have returned before observer/bookkeeping failure; preserve it.
    // Only previously observed post-sequence/adjustment may be supplied; defaults remain NotSampled.
    internal static ShadowInvocationObservation PostOriginalFault(ShadowValue<long> serial, ShadowValue<long> parent,
        ShadowNativeArguments arguments, ShadowValue<ushort> sequenceBefore, ShadowValue<bool> result,
        ShadowValue<ushort> sequenceAfter = default, ShadowValue<uint> adjustedAfter = default, ShadowValue<bool> originalEntered = default)
        => new(ShadowInvocationMoment.PostOriginalFault, serial, parent, arguments, originalEntered, sequenceBefore, sequenceAfter,
            adjustedAfter, result, ShadowExceptionStage.PostOriginalBookkeeping);
}

internal enum ShadowRowCoverage : byte { Unknown, Partial, Complete }
internal readonly record struct ShadowEffectTargetRow(ShadowValue<int> RowOrdinal, ShadowValue<ulong> TargetRawId);

// Completeness is coverage of the copied target row list, never transport completeness,
// actual hit, target ownership or indication of which row is the intended actor.
internal sealed record ShadowEffectRows
{
    internal const int MaximumCopiedRows = 128;
    internal ShadowValue<int> ReportedRowCount { get; }
    internal bool RowListSupplied { get; }
    internal ImmutableArray<ShadowEffectTargetRow> Rows { get; }
    internal int? SuppliedRowCount { get; }
    internal int? OmittedSuppliedRowCount { get; }
    internal ShadowRowCoverage Coverage { get; }

    private ShadowEffectRows(ShadowValue<int> reportedRowCount, bool supplied, int? suppliedCount, int? omitted,
        ImmutableArray<ShadowEffectTargetRow> rows, ShadowRowCoverage coverage)
    {
        ReportedRowCount = reportedRowCount; RowListSupplied = supplied; SuppliedRowCount = suppliedCount;
        OmittedSuppliedRowCount = omitted; Rows = rows; Coverage = coverage;
    }

    // All input rows and indices are explicit copies; no native pointers accepted. A null list is not
    // a known empty list. Sparse/reordered/unknown indices remain raw and cannot claim complete coverage.
    internal static ShadowEffectRows Copy(ShadowValue<int> reportedRowCount, IReadOnlyList<ShadowEffectTargetRow>? suppliedRows)
    {
        if (suppliedRows == null)
            return new(reportedRowCount, false, null, null, [], ShadowRowCoverage.Unknown);

        var count = suppliedRows.Count;
        var kept = Math.Min(count, MaximumCopiedRows);
        var builder = ImmutableArray.CreateBuilder<ShadowEffectTargetRow>(kept);
        bool allObserved = true;
        for (var i = 0; i < kept; i++)
        {
            var row = suppliedRows[i];
            if (!row.TargetRawId.TryGetObserved(out _) || !row.RowOrdinal.TryGetObserved(out var index) || index != i)
                allObserved = false;
            builder.Add(row);
        }
        var complete = reportedRowCount.TryGetObserved(out var expected) && expected >= 0
            && expected == count && kept == count && allObserved;
        return new(reportedRowCount, true, count, count - kept, builder.MoveToImmutable(),
            complete ? ShadowRowCoverage.Complete : ShadowRowCoverage.Partial);
    }
}

internal sealed record ShadowEffectObservation(
    ShadowValue<ulong> SourceGameObjectId,
    ShadowValue<byte> RawActionType, ShadowValue<uint> RawActionId,
    ShadowValue<ushort> RawSourceSequence, ShadowValue<uint> RawGlobalEffectCounter,
    ShadowValue<ulong> ResolvedSetTargetId, ShadowEffectRows TargetRows,
    ShadowValue<float> HeaderAnimationLockTime = default) : ShadowPhysicalPayload;

// Copy existing ActorControl callback metadata AFTER original. Category codes/params are raw,
// not exact reject/cancel attribution or evidence of a command's completion.
internal sealed record ShadowActorControlObservation(
    ShadowValue<uint> EntityId, ShadowValue<uint> Category,
    ShadowValue<uint> P1, ShadowValue<uint> P2, ShadowValue<uint> P3, ShadowValue<uint> P4,
    ShadowValue<uint> P5, ShadowValue<uint> P6, ShadowValue<uint> P7, ShadowValue<uint> P8,
    ShadowValue<ulong> TargetRawId, ShadowValue<byte> Replaying) : ShadowPhysicalPayload;

internal readonly record struct ShadowQueueSample(
    ShadowValue<bool> ActionQueued, ShadowValue<uint> QueuedKind, ShadowValue<uint> QueuedRawId,
    ShadowValue<ulong> QueuedTargetRaw);

internal readonly record struct ShadowCastSample(
    ShadowValue<bool> IsCasting, ShadowValue<byte> CastKind, ShadowValue<uint> CastRawId,
    ShadowValue<ulong> CastTargetRaw, ShadowValue<float> CurrentCastTime, ShadowValue<float> TotalCastTime);

internal enum ShadowChargeSampleSource : byte { Unknown, NativeCurrentCharges, SyncedSingleChargeDerived }
internal enum ShadowGcdTimingSource : byte { Unknown, ClampedDataCenterGetter, NativeRecastDetail }

internal readonly record struct ShadowRecastSample(
    ShadowValue<uint> ObservedAdjustedId, ShadowValue<int> PrimaryRecastGroup, ShadowValue<int> AdditionalRecastGroup,
    ShadowValue<bool> DetailActive, ShadowValue<float> DetailTotal, ShadowValue<float> DetailElapsed,
    ShadowValue<ushort> CurrentCharges, ShadowValue<ushort> MaxSyncedCharges, ShadowValue<int> SyncedLevel,
    ShadowValue<byte> SheetCooldownGroup = default, ShadowChargeSampleSource CurrentChargesSource = ShadowChargeSampleSource.Unknown);

// Values distinguish missing, invalid, observed false and observed zero. Existing check
// result is just a sample of that check/stage (including preview), not a readiness decision.
internal sealed record ShadowNativeStateObservation(
    ShadowValue<bool> ManagerAvailable, ShadowQueueSample Queue, ShadowCastSample Cast,
    ShadowValue<float> AnimationLock, ShadowValue<float> DefaultGcdTotal, ShadowValue<float> DefaultGcdElapsed,
    ShadowRecastSample Recast, ShadowValue<bool> ExistingLegalityCheck,
    ShadowGcdTimingSource GcdTimingSource = ShadowGcdTimingSource.Unknown,
    ShadowValue<uint> CandidateBaseId = default, ShadowValue<uint> CandidateAdjustedId = default,
    ShadowValue<ulong> CandidateResolvedTargetRaw = default,
    ShadowGapReason CheckNotSampledReason = ShadowGapReason.Unknown) : ShadowPhysicalPayload;

internal enum ShadowGapReason : byte
{
    Unknown, NotSampled, NativeBoundaryUnavailable, ContextChanged, ProducerOverflow, CaptureSkipped,
    InvalidSample, CallbackCoverageUnknown,
}
internal sealed record ShadowCaptureGap(ShadowGapReason Reason, ShadowValue<long> ReportedOmittedCount)
    : ShadowPhysicalPayload;

internal sealed record ShadowLocalContextFence(long PreviousGeneration, long NewGeneration,
    ShadowContextReason Reason, ShadowContextFacts NewContext) : ShadowPhysicalPayload;

internal enum ShadowContextRelation : byte { Unknown, CurrentAtAppend, PriorAtAppend, AheadUnverified }
// Equality/earlier refers only to the local current-context capture high-water mark.
// It does not deduplicate raw events or establish native packet/invocation order.
internal enum ShadowDeliveryOrder : byte { Unknown, FirstOrIncreasing, DuplicateOrdinal, EarlierOrdinal }
internal enum ShadowStageRelation : byte { Unknown, Consistent, Mismatch }

internal sealed record ShadowObservationEnvelope(
    long AppendOrdinal, ShadowCaptureStamp Capture,
    ShadowContextRelation ContextAtAppend, ShadowDeliveryOrder DeliveryOrder,
    ShadowStageRelation StageRelation, ShadowPhysicalPayload Payload);

internal sealed record ShadowObservationSnapshot(
    long ActiveContextGeneration, ShadowContextFacts ActiveContext,
    ShadowContextReason ActiveContextReason, long LatestContextFenceOrdinal,
    long LastAppendOrdinal, long EvictedCount, long EvictedThroughAppendOrdinal,
    long GapMarkers, long ReportedGapCountSum, long UnknownGapCounts,
    ImmutableArray<ShadowObservationEnvelope> Observations);

// A bounded immutable diagnostic ring. Append order is local delivery order, not native order.
// Context fence segregates late samples without erasing their diagnostic history. Snapshot
// metadata explicitly indicates eviction. No dedup/ownership/readiness/receipt reduction.
internal sealed class PhysicalShadowObservationRing
{
    internal const int DefaultCapacity = 256;
    internal const int MaximumCapacity = 4096;
    private readonly object _gate = new();
    private readonly ShadowObservationEnvelope?[] _ring;
    private int _head, _count;
    private long _generation = 1, _appendOrdinal, _evicted, _evictedThrough, _maxCaptureOrdinal;
    private long _latestFence, _gapMarkers, _gapReportedSum, _gapUnknown;
    private ShadowContextFacts _context;
    private ShadowContextReason _contextReason = ShadowContextReason.Initial;

    internal PhysicalShadowObservationRing(int capacity = DefaultCapacity, ShadowContextFacts initial = default)
    {
        if (capacity < 1 || capacity > MaximumCapacity) throw new ArgumentOutOfRangeException(nameof(capacity));
        _ring = new ShadowObservationEnvelope?[capacity]; _context = initial;
    }

    internal long ActiveContextGeneration { get { lock (_gate) return _generation; } }

    internal long Append(ShadowCaptureStamp stamp, ShadowPhysicalPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        // Only InvalidateContext may publish a context fence. This avoids a diagnostic
        // payload that appears to change context without the ring's actual fence.
        if (payload is ShadowLocalContextFence) throw new ArgumentException("Use InvalidateContext", nameof(payload));
        if (payload is not (ShadowInvocationObservation or ShadowEffectObservation or ShadowActorControlObservation
            or ShadowNativeStateObservation or ShadowCaptureGap) || payload is ShadowEffectObservation { TargetRows: null })
            throw new ArgumentException("Unsupported observation payload", nameof(payload));
        lock (_gate) return AppendLocked(stamp, payload);
    }

    internal long InvalidateContext(ShadowContextFacts newContext, ShadowContextReason reason,
        ShadowValue<long> captureOrdinal = default, ShadowValue<long> localMonotonicMs = default,
        ShadowValue<int> managedThread = default)
    {
        lock (_gate)
        {
            var prior = _generation;
            _generation = checked(_generation + 1); _context = newContext; _contextReason = reason;
            _maxCaptureOrdinal = 0;
            _latestFence = AppendLocked(new(_generation, captureOrdinal, localMonotonicMs, managedThread,
                ShadowObservationSource.LocalLifecycle, ShadowObservationStage.ContextBoundary),
                new ShadowLocalContextFence(prior, _generation, reason, newContext));
            return _generation;
        }
    }

    private long AppendLocked(ShadowCaptureStamp stamp, ShadowPhysicalPayload payload)
    {
        var relation = stamp.LocalContextGeneration switch
        {
            <= 0 => ShadowContextRelation.Unknown,
            var g when g == _generation => ShadowContextRelation.CurrentAtAppend,
            var g when g < _generation => ShadowContextRelation.PriorAtAppend,
            _ => ShadowContextRelation.AheadUnverified,
        };
        var order = ShadowDeliveryOrder.Unknown;
        if (relation == ShadowContextRelation.CurrentAtAppend && stamp.CaptureOrdinal.TryGetObserved(out var ordinal) && ordinal > 0)
        {
            order = ordinal > _maxCaptureOrdinal ? ShadowDeliveryOrder.FirstOrIncreasing
                : ordinal == _maxCaptureOrdinal ? ShadowDeliveryOrder.DuplicateOrdinal : ShadowDeliveryOrder.EarlierOrdinal;
            _maxCaptureOrdinal = Math.Max(_maxCaptureOrdinal, ordinal);
        }
        if (payload is ShadowCaptureGap gap)
        {
            _gapMarkers = SaturatingAdd(_gapMarkers, 1);
            // Sum of reported counts only; producers may overlap, so not actual missing event count.
            if (gap.ReportedOmittedCount.TryGetObserved(out var count) && count >= 0)
                _gapReportedSum = SaturatingAdd(_gapReportedSum, count);
            else _gapUnknown = SaturatingAdd(_gapUnknown, 1);
        }
        var append = checked(++_appendOrdinal);
        if (_count == _ring.Length)
        {
            _evicted = checked(_evicted + 1);
            _evictedThrough = _ring[_head]!.AppendOrdinal;
        }
        else _count++;
        _ring[_head] = new(append, stamp, relation, order, StageRelation(stamp, payload), payload);
        _head = (_head + 1) % _ring.Length;
        return append;
    }

    private static long SaturatingAdd(long value, long add) => add > long.MaxValue - value ? long.MaxValue : value + add;

    // Structural source/moment consistency only. It conveys no trust in observations or
    // native physical progression. Unknown/mismatched captures stay diagnostic.
    private static ShadowStageRelation StageRelation(ShadowCaptureStamp stamp, ShadowPhysicalPayload payload)
    {
        if (stamp.Source == ShadowObservationSource.Unknown || stamp.Stage == ShadowObservationStage.Unknown)
            return ShadowStageRelation.Unknown;
        bool consistent = payload switch
        {
            ShadowInvocationObservation i => (i.Arguments.Route switch
            {
                ShadowNativeRoute.UseAction => stamp.Source == ShadowObservationSource.ActionQueueUseAction,
                ShadowNativeRoute.UseActionLocation => stamp.Source == ShadowObservationSource.ActionQueueUseActionLocation,
                _ => false,
            }) && stamp.Stage == (i.Moment switch
            {
                ShadowInvocationMoment.BeforeOriginalFault => ShadowObservationStage.BeforeOriginalFault,
                ShadowInvocationMoment.Entry => ShadowObservationStage.OriginalEntry,
                ShadowInvocationMoment.Return => ShadowObservationStage.OriginalReturn,
                ShadowInvocationMoment.OriginalFault => ShadowObservationStage.OriginalFault,
                _ => ShadowObservationStage.PostOriginalFault,
            }),
            ShadowEffectObservation => stamp.Source == ShadowObservationSource.WatcherSelfEffect
                && stamp.Stage == ShadowObservationStage.BeforeEffectNormalization,
            ShadowActorControlObservation => stamp.Source == ShadowObservationSource.WatcherActorControl
                && stamp.Stage == ShadowObservationStage.AfterActorControlOriginal,
            ShadowNativeStateObservation => (stamp.Source, stamp.Stage) switch
            {
                (ShadowObservationSource.ActionManagerUpdate, ShadowObservationStage.PreNativeUpdate or ShadowObservationStage.PostNativeUpdate) => true,
                (ShadowObservationSource.ActionUpdaterFrame, ShadowObservationStage.PreSelection or ShadowObservationStage.FinalSelection or ShadowObservationStage.PreDispatch) => true,
                (ShadowObservationSource.SelectorProbe, ShadowObservationStage.CandidateCheck or ShadowObservationStage.PreviewSelection) => true,
                (ShadowObservationSource.CancelCastFrame, ShadowObservationStage.CastSample) => true,
                (ShadowObservationSource.ActionCooldownRead, ShadowObservationStage.CooldownSample) => true,
                _ => false,
            },
            ShadowCaptureGap => stamp.Source == ShadowObservationSource.CaptureStream && stamp.Stage == ShadowObservationStage.CaptureGap,
            ShadowLocalContextFence => stamp.Source == ShadowObservationSource.LocalLifecycle && stamp.Stage == ShadowObservationStage.ContextBoundary,
            _ => false,
        };
        return consistent ? ShadowStageRelation.Consistent : ShadowStageRelation.Mismatch;
    }

    internal ShadowObservationSnapshot Snapshot()
    {
        lock (_gate)
        {
            var builder = ImmutableArray.CreateBuilder<ShadowObservationEnvelope>(_count);
            var start = (_head - _count + _ring.Length) % _ring.Length;
            for (var i = 0; i < _count; i++) builder.Add(_ring[(start + i) % _ring.Length]!);
            return new(_generation, _context, _contextReason, _latestFence, _appendOrdinal, _evicted, _evictedThrough,
                _gapMarkers, _gapReportedSum, _gapUnknown, builder.MoveToImmutable());
        }
    }
}
