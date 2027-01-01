using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RotationSolver.Engine.Helpers;

int pass = 0, fail = 0;
void Check(string name, bool condition)
{
    if (condition) { pass++; Console.WriteLine("PASS " + name); }
    else { fail++; Console.Error.WriteLine("FAIL " + name); }
}
bool Throws<T>(Action act) where T : Exception
{
    try { act(); return false; }
    catch (T) { return true; }
}
static ShadowValue<T> V<T>(T value) where T:struct => ShadowValue<T>.Observed(value);
static bool Is<T>(ShadowValue<T> value, T expected) where T:struct
    => value.TryGetObserved(out var actual) && EqualityComparer<T>.Default.Equals(actual, expected);
static bool Missing<T>(ShadowValue<T> value) where T:struct => value.Validity == ShadowValueValidity.NotSampled && !value.Raw.HasValue;
static ShadowEffectTargetRow Row(int i, ulong raw) => new(V(i), V(raw));

Check("default bool not sampled is distinct from observed false", Missing(default(ShadowValue<bool>)) && Is(V(false), false));
Check("native unavailable and invalid raw value preserve separate provenance", ShadowValue<float>.Unavailable() is {Validity:ShadowValueValidity.Unavailable,Raw:null}
    && ShadowValue<float>.Invalid(float.NaN) is {Validity:ShadowValueValidity.Invalid,Raw:float.NaN}
    && !ShadowValue<float>.Invalid(float.NaN).TryGetObserved(out _));
Check("observed zero ushort and uint remain raw values, never unknown", Is(V((ushort)0),(ushort)0) && Is(V(0u),0u));
var nativeArgs = ShadowNativeArguments.Action(1, 100, 0xE0000000, 7, 2, -1);
Check("native raw arguments preserved, including sentinel target and mode/param", Is(nativeArgs.NativeKind,1u) && Is(nativeArgs.RawNativeId,100u)
    && Is(nativeArgs.NativeTargetRaw,0xE0000000ul) && Is(nativeArgs.Parameter,7u) && Is(nativeArgs.UseMode,2u) && Is(nativeArgs.Pvp,-1)
    && Missing(nativeArgs.ComboRoute));
Check("native raw hook ID is not guessed selected base or conditional pre-adjusted ID", Missing(nativeArgs.SelectionBaseId)
    && Missing(nativeArgs.AdjustedBefore));
var zeroArgs = ShadowNativeArguments.Action(0,0,0,0,0,0);
Check("zero native kind/id/target from actual argument retained rather than guessed",Is(zeroArgs.NativeKind,0u)
    &&Is(zeroArgs.RawNativeId,0u)&&Is(zeroArgs.NativeTargetRaw,0ul));
var adjustedArgs = ShadowNativeArguments.Action(1, 300, 0xA001, 0, 0, 0, V(301u));
Check("conditional existing pre-adjusted sample distinct from raw hook and unknown base", Is(adjustedArgs.RawNativeId,300u)
    && Is(adjustedArgs.AdjustedBefore,301u) && Missing(adjustedArgs.SelectionBaseId));
var explicitBase = ShadowNativeArguments.Action(1, 300, 0xA001, 0, 0, 0, V(301u), V(250u));
Check("separately supplied selected base identity preserved separately", Is(explicitBase.SelectionBaseId,250u)
    && Is(explicitBase.RawNativeId,300u) && Is(explicitBase.AdjustedBefore,301u));
var location = ShadowNativeArguments.Location(1, 200, 0xC003, 9, 3);
Check("location native mode/pvp and coordinates are not fabricated", location.Route==ShadowNativeRoute.UseActionLocation
    && Is(location.NativeTargetRaw,0xC003ul) && Is(location.Parameter,9u) && Is(location.ComboRoute,(byte)3)
    && Missing(location.UseMode) && Missing(location.Pvp) && Missing(location.AdjustedBefore)
    && location.LocationCoordinateValidity==ShadowValueValidity.Unavailable);

var beforeOriginal=ShadowInvocationObservation.BeforeOriginalFault(default,default,nativeArgs,V(false));
Check("pre-original fault known not entered, read/result/sequence missing",beforeOriginal.ExceptionStage==ShadowExceptionStage.BeforeOriginal
    && Is(beforeOriginal.OriginalEntered,false)&&Missing(beforeOriginal.SequenceBefore)
    &&Missing(beforeOriginal.SequenceAfter)&&Missing(beforeOriginal.NativeResult));
var entry = ShadowInvocationObservation.Entry(V(1L),V(0L),nativeArgs,V((ushort)123),V(true));
Check("entry has no guessed post sequence/result/adjusted ID", entry.Moment==ShadowInvocationMoment.Entry
    && Is(entry.SequenceBefore,(ushort)123) && Missing(entry.SequenceAfter) && Missing(entry.NativeResult) && Missing(entry.AdjustedAfter)
    && entry.ExceptionStage==null && Is(entry.OriginalEntered,true) && Is(entry.LocalInvocationSerial,1L) && Is(entry.LocalParentSerial,0L));
var queuedTrue = ShadowInvocationObservation.Return(V(1L),V(0L),nativeArgs,V((ushort)123),V((ushort)123),V(true));
Check("native true with unchanged sequence retained as raw return only", Is(queuedTrue.NativeResult,true)
    && Is(queuedTrue.SequenceBefore,(ushort)123)&&Is(queuedTrue.SequenceAfter,(ushort)123) && Missing(queuedTrue.AdjustedAfter));
var contradiction = ShadowInvocationObservation.Return(V(2L),default,nativeArgs,V((ushort)123),V((ushort)124),V(false));
Check("native false with changed sequence remains contradictory raw observations", Is(contradiction.NativeResult,false)
    && Is(contradiction.SequenceAfter,(ushort)124) && Missing(contradiction.LocalParentSerial));
var returnMissing = ShadowInvocationObservation.Return(V(3L),default,nativeArgs,V((ushort)124),default,V(true));
Check("reported true does not imply a post sequence was sampled", Is(returnMissing.NativeResult,true)&&Missing(returnMissing.SequenceAfter));
var returnedAdjusted = ShadowInvocationObservation.Return(V(4L),default,adjustedArgs,V((ushort)124),V((ushort)125),V(true),V(777u));
Check("post-original adjusted sample separate from before/raw", Is(returnedAdjusted.Arguments.RawNativeId,300u)
    && Is(returnedAdjusted.Arguments.AdjustedBefore,301u) && Is(returnedAdjusted.AdjustedAfter,777u));
var originalFault = ShadowInvocationObservation.OriginalFault(V(5L),default,nativeArgs,V((ushort)125));
Check("original throw no result or invented post sequence", originalFault.ExceptionStage==ShadowExceptionStage.Original
    && Missing(originalFault.NativeResult)&&Missing(originalFault.SequenceAfter)&&Missing(originalFault.AdjustedAfter));
var postFault = ShadowInvocationObservation.PostOriginalFault(V(6L),default,nativeArgs,V((ushort)125),V(true));
Check("post-original bookkeeping failure preserves real true without guessed post sequence", postFault.ExceptionStage==ShadowExceptionStage.PostOriginalBookkeeping
    && Is(postFault.NativeResult,true)&&Missing(postFault.SequenceAfter));
var postObservedFault = ShadowInvocationObservation.PostOriginalFault(V(7L),default,nativeArgs,V((ushort)125),V(false),V((ushort)126),V(778u));
Check("post-fault observation preserves explicitly supplied false/post seq/adjusted raw data", Is(postObservedFault.NativeResult,false)
    && Is(postObservedFault.SequenceAfter,(ushort)126)&&Is(postObservedFault.AdjustedAfter,778u));

var unknownRows=ShadowEffectRows.Copy(V(0),null);
Check("missing target row list is not known-empty even if count says zero", unknownRows.Coverage==ShadowRowCoverage.Unknown
    && !unknownRows.RowListSupplied && unknownRows.SuppliedRowCount==null && unknownRows.OmittedSuppliedRowCount==null && unknownRows.Rows.IsEmpty && Is(unknownRows.ReportedRowCount,0));
var knownEmpty=ShadowEffectRows.Copy(V(0),Array.Empty<ShadowEffectTargetRow>());
Check("supplied known zero row list distinguishes complete empty copy", knownEmpty.Coverage==ShadowRowCoverage.Complete&&knownEmpty.RowListSupplied);
var copiedInput=new List<ShadowEffectTargetRow> {Row(0,0xA001ul),Row(1,0ul),Row(2,0xE0000000ul)};
var copied=ShadowEffectRows.Copy(V(3),copiedInput);
copiedInput[0]=Row(0,0xB002ul);copiedInput.Clear();
Check("raw target rows ordered immutable copies, observed zero/sentinel not normalized", copied.Coverage==ShadowRowCoverage.Complete
    && copied.Rows.Length==3 && Is(copied.Rows[0].RowOrdinal,0) && Is(copied.Rows[0].TargetRawId,0xA001ul)
    && Is(copied.Rows[1].TargetRawId,0ul) && Is(copied.Rows[2].TargetRawId,0xE0000000ul));
Check("reported row-count mismatch not complete", ShadowEffectRows.Copy(V(3),new[]{Row(0,0xA001ul)}).Coverage==ShadowRowCoverage.Partial);
Check("unknown reported count never complete",ShadowEffectRows.Copy(default,new[]{Row(0,0xA001ul)}).Coverage==ShadowRowCoverage.Partial);
Check("missing raw row ID is partial, not zero-valued target",ShadowEffectRows.Copy(V(1),new[]{new ShadowEffectTargetRow(V(0),default)}).Coverage==ShadowRowCoverage.Partial);
Check("invalid count retained but not complete",ShadowEffectRows.Copy(ShadowValue<int>.Invalid(-1),Array.Empty<ShadowEffectTargetRow>()).Coverage==ShadowRowCoverage.Partial);
var many=ShadowEffectRows.Copy(V(140),Enumerable.Range(0,140).Select(i=>Row(i,(ulong)i)).ToArray());
Check("bounded target copies expose omitted supplied count, never claim completeness",many.Coverage==ShadowRowCoverage.Partial
    && many.Rows.Length==ShadowEffectRows.MaximumCopiedRows && many.SuppliedRowCount==140 && many.OmittedSuppliedRowCount==12
    && Is(many.Rows[^1].RowOrdinal,127));
var sparse=ShadowEffectRows.Copy(V(4),new[]{Row(0,0xA001),Row(3,0xB002)});
Check("sparse raw row ordinals preserved, not renumbered",sparse.Coverage==ShadowRowCoverage.Partial
    &&Is(sparse.Rows[1].RowOrdinal,3)&&Is(sparse.Rows[1].TargetRawId,0xB002ul));
Check("missing native row ordinal is partial even with known ID",ShadowEffectRows.Copy(V(1),
    new[]{new ShadowEffectTargetRow(default,V(0xA001ul))}).Coverage==ShadowRowCoverage.Partial);
Check("same-length reordered/duplicate row indices cannot claim complete copy",ShadowEffectRows.Copy(V(2),
    new[]{Row(1,0xA001),Row(1,0xB002)}).Coverage==ShadowRowCoverage.Partial);
var effect0=new ShadowEffectObservation(V(0xC003ul),V((byte)1),V(0u),V((ushort)0),V(0u),default,copied);
Check("effect raw zero ID/sequence/counter retained and resolved animation target missing", Is(effect0.RawActionId,0u)
    && Is(effect0.RawSourceSequence,(ushort)0) && Is(effect0.RawGlobalEffectCounter,0u) && Missing(effect0.ResolvedSetTargetId));
var effect1=new ShadowEffectObservation(V(0xC003ul),V((byte)1),V(100u),V((ushort)123),V(555u),V(0xA001ul),copied,V(.5f));
Check("header animation-lock sample stays raw distinct from unobserved header field", Is(effect1.HeaderAnimationLockTime,.5f)
    && Missing(effect0.HeaderAnimationLockTime));
var rejection=new ShadowActorControlObservation(V(123u),V(0x2BCu),V(90u),V(1u),V(100u),default,default,default,default,default,V(0xE0000000ul),V((byte)0));
var cancel=new ShadowActorControlObservation(V(123u),V(15u),default,default,default,default,default,default,default,default,default,default);
Check("ActorControl category/rejection parameters remain raw, missing not made zero",Is(rejection.Category,0x2BCu)&&Is(rejection.P2,1u)
    &&Is(rejection.P3,100u)&&Missing(rejection.P4)&&Is(cancel.Category,15u)&&Missing(cancel.P3));
var emptySample=new ShadowNativeStateObservation(default,default,default,default,default,default,default,default);
Check("absent queue/cast/recast/legality sample is not false or zero", Missing(emptySample.Queue.ActionQueued)
    && Missing(emptySample.Cast.IsCasting)&&Missing(emptySample.Recast.CurrentCharges)&&Missing(emptySample.ExistingLegalityCheck)
    && Missing(emptySample.DefaultGcdElapsed));
var sampledState=new ShadowNativeStateObservation(V(true),
    new(V(false),default,default,default), new(V(false),default,default,default,default,default),
    V(0f),V(2.5f),V(2.5f),new(V(100u),V(57),default,V(false),default,default,V((ushort)0),V((ushort)1),V(70)),V(false));
Check("observed queue/cast false and zero charge/lock distinct from absent IDs",Is(sampledState.Queue.ActionQueued,false)
    && Missing(sampledState.Queue.QueuedRawId)&&Missing(sampledState.Queue.QueuedTargetRaw)&&Is(sampledState.Cast.IsCasting,false)
    && Is(sampledState.Recast.CurrentCharges,(ushort)0)&&Is(sampledState.ExistingLegalityCheck,false)&&Is(sampledState.AnimationLock,0f));
var previewState=sampledState with {ExistingLegalityCheck=V(true), CandidateBaseId=V(100u), CandidateAdjustedId=V(101u),
    CandidateResolvedTargetRaw=V(0xA001ul), GcdTimingSource=ShadowGcdTimingSource.ClampedDataCenterGetter,
    Recast=sampledState.Recast with {SheetCooldownGroup=V((byte)12), CurrentChargesSource=ShadowChargeSampleSource.SyncedSingleChargeDerived}};
var skippedState=emptySample with {CheckNotSampledReason=ShadowGapReason.CaptureSkipped};
Check("skip reason retained separately from observed false and no candidate inferred",
    skippedState.CheckNotSampledReason==ShadowGapReason.CaptureSkipped&&Missing(skippedState.ExistingLegalityCheck)&&Missing(skippedState.CandidateBaseId));
Check("candidate ID/target and clamped/derived numeric source provenance are distinct",
    Is(previewState.CandidateBaseId,100u)&&Is(previewState.CandidateAdjustedId,101u)&&Is(previewState.CandidateResolvedTargetRaw,0xA001ul)
    &&previewState.GcdTimingSource==ShadowGcdTimingSource.ClampedDataCenterGetter
    &&previewState.Recast.CurrentChargesSource==ShadowChargeSampleSource.SyncedSingleChargeDerived
    &&Is(previewState.Recast.SheetCooldownGroup,(byte)12)&&Is(previewState.Recast.PrimaryRecastGroup,57));
Check("actual existing check result sample distinguishes observed true from unknown",Is(previewState.ExistingLegalityCheck,true)
    &&Missing(emptySample.ExistingLegalityCheck));

ShadowCaptureStamp Stamp(long generation,long ordinal,ShadowObservationSource source,ShadowObservationStage stage,int thread=1)
    => new(generation,V(ordinal),V(1000L+ordinal),V(thread),source,stage);
var faultRing=new PhysicalShadowObservationRing(5);
faultRing.Append(Stamp(1,1,ShadowObservationSource.ActionQueueUseAction,ShadowObservationStage.BeforeOriginalFault),beforeOriginal);
faultRing.Append(Stamp(1,2,ShadowObservationSource.ActionQueueUseAction,ShadowObservationStage.OriginalFault),originalFault);
faultRing.Append(Stamp(1,3,ShadowObservationSource.ActionQueueUseAction,ShadowObservationStage.PostOriginalFault),postFault);
faultRing.Append(Stamp(1,4,ShadowObservationSource.WatcherActorControl,ShadowObservationStage.AfterActorControlOriginal),rejection);
faultRing.Append(Stamp(1,5,ShadowObservationSource.WatcherActorControl,ShadowObservationStage.BeforeEffectNormalization),cancel);
var faultSnapshot=faultRing.Snapshot();
Check("original fault, post-original fault and actor control after-original have distinct source-stage combinations",
    faultSnapshot.Observations.Take(4).All(o=>o.StageRelation==ShadowStageRelation.Consistent)
    &&faultSnapshot.Observations[^1].StageRelation==ShadowStageRelation.Mismatch);
Check("old raw sequence retained in faults and no ownership or wrapper false inferred",
    Missing(((ShadowInvocationObservation)faultSnapshot.Observations[1].Payload).NativeResult)
    &&Is(((ShadowInvocationObservation)faultSnapshot.Observations[2].Payload).NativeResult,true));
var ring = new PhysicalShadowObservationRing(8);
var gen=ring.ActiveContextGeneration;
ring.Append(Stamp(gen,1,ShadowObservationSource.ActionQueueUseAction,ShadowObservationStage.OriginalEntry,100),entry);
var nested=ShadowInvocationObservation.Entry(V(2L),V(1L),location,V((ushort)123));
ring.Append(Stamp(gen,2,ShadowObservationSource.ActionQueueUseActionLocation,ShadowObservationStage.OriginalEntry,101),nested);
ring.Append(Stamp(gen,3,ShadowObservationSource.ActionQueueUseAction,ShadowObservationStage.OriginalReturn,102),queuedTrue);
ring.Append(Stamp(gen,4,ShadowObservationSource.WatcherSelfEffect,ShadowObservationStage.BeforeEffectNormalization),effect1);
ring.Append(Stamp(gen,4,ShadowObservationSource.WatcherSelfEffect,ShadowObservationStage.BeforeEffectNormalization),effect1);
ring.Append(Stamp(gen,2,ShadowObservationSource.WatcherSelfEffect,ShadowObservationStage.BeforeEffectNormalization),effect1);
ring.Append(Stamp(gen,5,ShadowObservationSource.SelectorProbe,ShadowObservationStage.PreviewSelection),previewState);
ring.Append(new(gen,default,default,default,ShadowObservationSource.Unknown,ShadowObservationStage.Unknown),emptySample);
var observed=ring.Snapshot();
Check("nested parent/thread/serial are distinct local observations retained without dedup",observed.Observations.Length==8
    && Is(((ShadowInvocationObservation)observed.Observations[1].Payload).LocalParentSerial,1L)
    && Is(observed.Observations[1].Capture.ManagedThreadId,101) && Is(observed.Observations[2].Capture.ManagedThreadId,102));
Check("repeated same raw wire effect preserved, duplicate and earlier local capture ordinal labeled, no reordering",
    observed.Observations[3].DeliveryOrder==ShadowDeliveryOrder.FirstOrIncreasing
    && observed.Observations[4].DeliveryOrder==ShadowDeliveryOrder.DuplicateOrdinal
    && observed.Observations[5].DeliveryOrder==ShadowDeliveryOrder.EarlierOrdinal
    && observed.Observations.Select(e=>e.AppendOrdinal).SequenceEqual(Enumerable.Range(1,8).Select(i=>(long)i)));
Check("stage/source retained and preview check not confused with final or unknown",
    observed.Observations[6].StageRelation==ShadowStageRelation.Consistent
    &&observed.Observations[6].Capture.Stage==ShadowObservationStage.PreviewSelection
    &&observed.Observations[7].StageRelation==ShadowStageRelation.Unknown
    &&observed.Observations[7].DeliveryOrder==ShadowDeliveryOrder.Unknown);
var context = new ShadowContextFacts(V(0xC003ul),V(123u),V(4),V(1363u),default,V(31u),V(100),V(8L),V(true),V(true));
var newGen=ring.InvalidateContext(context,ShadowContextReason.TerritoryChanged,V(1L),V(1500L),V(1));
ring.Append(Stamp(gen,10,ShadowObservationSource.WatcherSelfEffect,ShadowObservationStage.BeforeEffectNormalization),effect1);
ring.Append(Stamp(newGen,2,ShadowObservationSource.WatcherSelfEffect,ShadowObservationStage.BeforeEffectNormalization),effect1);
ring.Append(Stamp(newGen+1,3,ShadowObservationSource.WatcherActorControl,ShadowObservationStage.AfterActorControlOriginal),rejection);
ring.Append(Stamp(0,4,ShadowObservationSource.WatcherActorControl,ShadowObservationStage.AfterActorControlOriginal),cancel);
var after=ring.Snapshot();
Check("context fence retained and new scope does not erase raw sequence reuse observations",
    after.ActiveContextGeneration==newGen&&newGen==gen+1&&after.ActiveContext==context&&after.LatestContextFenceOrdinal==9
    &&after.ActiveContextReason==ShadowContextReason.TerritoryChanged
    && after.Observations.Any(e=>e.Payload is ShadowLocalContextFence f&&f.PreviousGeneration==gen&&f.NewGeneration==newGen)
    && after.Observations.Any(e=>e.AppendOrdinal==10&&e.ContextAtAppend==ShadowContextRelation.PriorAtAppend)
    && after.Observations.Any(e=>e.AppendOrdinal==11&&e.ContextAtAppend==ShadowContextRelation.CurrentAtAppend
        && e.Payload is ShadowEffectObservation f&&Is(f.RawSourceSequence,(ushort)123)));
Check("ahead or unknown context not current; old-context arrival doesn't contaminate new ordinal watermark",
    after.Observations[^2].ContextAtAppend==ShadowContextRelation.AheadUnverified&&after.Observations[^1].ContextAtAppend==ShadowContextRelation.Unknown
    && after.Observations.Single(e=>e.AppendOrdinal==11).DeliveryOrder==ShadowDeliveryOrder.FirstOrIncreasing);
Check("ring eviction explicit and old snapshot immutable",after.EvictedCount==5&&after.EvictedThroughAppendOrdinal==5
    &&after.LastAppendOrdinal==13&&after.Observations.First().AppendOrdinal==6
    &&observed.EvictedCount==0&&observed.Observations.First().AppendOrdinal==1&&observed.ActiveContextGeneration==gen);
ring.Append(Stamp(newGen,3,ShadowObservationSource.WatcherSelfEffect,ShadowObservationStage.OriginalReturn),effect0);
ring.Append(Stamp(newGen,4,ShadowObservationSource.CaptureStream,ShadowObservationStage.CaptureGap),new ShadowCaptureGap(ShadowGapReason.ProducerOverflow,V(4L)));
ring.Append(Stamp(newGen,5,ShadowObservationSource.CaptureStream,ShadowObservationStage.CaptureGap),new ShadowCaptureGap(ShadowGapReason.NotSampled,default));
ring.Append(Stamp(newGen,6,ShadowObservationSource.CaptureStream,ShadowObservationStage.CaptureGap),new ShadowCaptureGap(ShadowGapReason.InvalidSample,ShadowValue<long>.Invalid(-1)));
ring.Append(Stamp(newGen,7,ShadowObservationSource.CaptureStream,ShadowObservationStage.CaptureGap),new ShadowCaptureGap(ShadowGapReason.CaptureSkipped,V(0L)));
var gap=ring.Snapshot();
Check("stage-shape mismatch retained diagnostic, not silently accepted as correct stage",
    gap.Observations.Any(e=>e.AppendOrdinal==14&&e.StageRelation==ShadowStageRelation.Mismatch));
Check("producer gap markers and reported count separate from eviction and unknown counts",
    gap.GapMarkers==4&&gap.ReportedGapCountSum==4&&gap.UnknownGapCounts==2&&gap.EvictedCount==10);
Check("reason and fence ordinal remain explicit even after fence evicted",gap.ActiveContextReason==ShadowContextReason.TerritoryChanged
    &&gap.LatestContextFenceOrdinal==9&&!gap.Observations.Any(e=>e.Payload is ShadowLocalContextFence));
Check("caller cannot fabricate context fence by appending a payload",
    Throws<ArgumentException>(()=>ring.Append(Stamp(newGen,8,ShadowObservationSource.LocalLifecycle,ShadowObservationStage.ContextBoundary),
        new ShadowLocalContextFence(newGen,newGen+1,ShadowContextReason.Unknown,default))) && ring.ActiveContextGeneration==newGen);
Check("ring capacity is explicitly bounded",Throws<ArgumentOutOfRangeException>(()=>new PhysicalShadowObservationRing(0))
    &&Throws<ArgumentOutOfRangeException>(()=>new PhysicalShadowObservationRing(PhysicalShadowObservationRing.MaximumCapacity+1)));
var concurrent=new PhysicalShadowObservationRing(32);
Parallel.For(0,200,i=>concurrent.Append(Stamp(1,i+1L,ShadowObservationSource.WatcherSelfEffect,ShadowObservationStage.BeforeEffectNormalization),effect1));
var concurrency=concurrent.Snapshot();
Check("concurrent arrivals use unique bounded append order, not forced capture order",concurrency.LastAppendOrdinal==200
    &&concurrency.Observations.Length==32&&concurrency.EvictedCount==168&&concurrency.EvictedThroughAppendOrdinal==168
    &&concurrency.Observations.Select(e=>e.AppendOrdinal).SequenceEqual(Enumerable.Range(169,32).Select(i=>(long)i)));

// Freeze structural source-boundary constraints; these check actual pinned production methods/
// field expressions without executing native code. No source assertion is a native timing proof.
string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
string Read(string relative)
{
    string s=File.ReadAllText(Path.Combine(root,relative));
    Console.WriteLine($"SOURCE {relative} {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))}");
    return s;
}
string Method(string source,string name)=>CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
    .OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.ValueText==name).ToString();
static bool Has(string source,params string[] parts)=>parts.All(source.Contains);
static bool Ordered(string source,params string[] parts)
{
    int at=-1;
    foreach(var part in parts){var next=source.IndexOf(part,at+1,StringComparison.Ordinal);if(next<=at)return false;at=next;}
    return true;
}
var queueSource=Read("RotationSolver/Updaters/ActionQueueManager.cs");
var nativeEntry=Method(queueSource,"UseOriginal");
var nativeObserve=Method(queueSource,"ObserveAccepted");
var detour=Method(queueSource,"UseActionDetour");
var nativeLoc=Method(queueSource,"UseActionLocationDetour");
Check("source: raw original arguments, pre-sequence and observed return before observer",Has(nativeEntry,"uint actionType","uint actionID","ulong targetObjectID","uint param","uint useType","int pvp")
    &&Ordered(nativeEntry,"var before = actionManager->LastUsedActionSequence","originalEntered = true","var used = original(","originalResult = used","ObserveAccepted("));
Check("source: conditional pre-adjusted read only in interception route",Ordered(detour,"if (Player.Available && Service.Config.InterceptAction3","var adjustedActionId = Service.GetAdjustedActionId(actionID)","UseOriginal("));
Check("source: post-sequence observer gated by true/incombat/changed sequence; no post sequence in native catch",
    Ordered(nativeObserve,"var sequence = actionManager->LastUsedActionSequence","if (!used || !DataCenter.InCombat || before == sequence) return;","id = Service.GetAdjustedActionId(actionID)")
    &&!nativeEntry.Substring(nativeEntry.IndexOf("catch",StringComparison.Ordinal)).Contains("LastUsedActionSequence"));
Check("source: location passes raw pointer/route parameter but no copied coordinate observation",
    Has(nativeLoc,"Vector3* location","byte a7","Original(actionManager, actionType, actionID, targetObjectID, location, param, a7)")
    &&Ordered(nativeLoc,"var before = actionManager->LastUsedActionSequence","originalResult = used","ObserveAccepted(")
    &&!nativeLoc.Contains("*location",StringComparison.Ordinal));
var watcher=Read("RotationSolver/Engine/Watcher.cs");
var selfEffect=Method(watcher,"ActionFromSelf");
Check("source: self actor check and raw header markers before normalized weave records",Ordered(selfEffect,
    "set.Source.GameObjectId != playerObject.GameObjectId","DataCenter.Weaves.Record(")
    &&Has(selfEffect,"set.Header.ActionType","set.Header.ActionID","set.Header.SourceSequence","set.Header.GlobalEffectCounter","set.Target?.GameObjectId","set.Header.AnimationLockTime"));
var actorControl=Method(watcher,"ActorControlDetour");
Check("source: ActorControl raw callback after original, category/params not occurrence-bound",
    Ordered(actorControl,"_actorControlHook!.Original(","category == CancelAbilityCategory","category == ActionRejectedCategory")
    &&Has(actorControl,"entityId == Player.Object?.EntityId","p2 == 1","DataCenter.AddActionRejected(p3)","ulong targetId","byte replaying"));
var producer=Read("RotationSolver/Engine/Helpers/StatusEffectObservationProducer.cs");
Check("source: target row raw numeric copy available before status-specific normalization",
    Has(producer,"set.TargetEffects.Length","target.TargetID","set.Header.ActionTypeByte","set.Header.SourceSequence","set.Header.GlobalEffectCounter")
    &&Has(producer,"ApplyStatusEffectTarget","ApplyStatusEffectSource","if (kind == 0 || entry.value == 0) continue;"));
var timing=Read("RotationSolver/Engine/Helpers/ActionManagerEx.cs");
var actionUpdater=Read("RotationSolver/Updaters/ActionUpdater.cs");
var state=Read("RotationSolver/Engine/State/DataCenter.cs");
Check("source: queue type/id/active fields already read, same-ID queue not proof of new occurrence",
    Has(Method(timing,"UpdateDetour"),"self->ActionQueued","self->QueuedActionType","self->QueuedActionId")
    && Has(Method(actionUpdater,"IsPlayerOccupied"),"am->ActionQueued","am->QueuedActionId != NextAction.AdjustedID"));
Check("source: current native-idle check is accounting only, no cast identity",
    Has(Method(state,"RefreshWeaveBudget"),"!manager->ActionQueued","AnimationLock <= 0","Player.Object?.IsCasting == false","Weaves.RefreshIdleWindow"));
Check("source: GCD queue window limited by native legality and animation",Has(Method(actionUpdater,"CanQueueGcd"),"Info.IsRealGCD: true","TargetInfo.IsTargetArea: false","ActionHelper.CanUseGCD","Math.Min(0.5f, DataCenter.CalculatedActionAhead)"));
var caster=Read("RotationSolver/Updaters/CancelCastUpdater.cs");
var timeline=Read("RotationSolver/Integrations/ActionTimeline/ActionTimelineManager.cs");
Check("source: cast target/id in cancel updater, type/elapsed/total observed by timeline",
    Has(Method(caster,"UpdateCancelCast"),"player.IsCasting","player.CastActionId","player.CastTargetObjectId")
    &&Has(Method(timeline,"UpdateCasting"),"player.IsCasting","player.CastActionId","player.CastActionType","player.CurrentCastTime","player.TotalCastTime"));
var cooldown=Read("RotationSolver/Engine/Actions/ActionCooldownInfo.cs");
var gcd=Read("RotationSolver/Engine/State/DataCenter.JobAndGcd.cs");
Check("source: recast and synced charge observations are current existing reads",
    Has(cooldown,"CoolDownDetail->Total","CoolDownDetail->Elapsed","GetCurrentCharges(_action.Info.AdjustedID)","PlayerSyncedLevel()")
    &&Has(gcd,"Player.AnimationLock","ActionManagerHelper.GetDefaultRecastTime()","ActionManagerHelper.GetDefaultRecastTimeElapsed()"));
var weave=Read("RotationSolver/Engine/Helpers/WeaveBudget.cs");
Check("source: accounting GCD counter also increments in Reset and zero-seq effect advances GCD branch",
    Has(Method(weave,"Reset"),"_gcdReceiptBoundary++","_receipts.Clear()")
    &&Ordered(Method(weave,"Record"),"sourceSequence == 0","if (isGcd)","_gcdReceiptBoundary++"));
var baseAction=Read("RotationSolver/Engine/Actions/BaseAction.cs");
Check("source: CanUse not a pure probe (sets PreviewTarget/Target); Use captures actual adjusted/target",
    Has(Method(baseAction,"CanUse"),"PreviewTarget = TargetInfo.FindTarget","Target = PreviewTarget.Value")
    &&Has(Method(baseAction,"Use"),"var adjustId = AdjustedID","var targetId = target.Target?.GameObjectId ?? Player.Object.GameObjectId"));
var plan=Read("RotationSolver/Integrations/IPC/BmrPlanOccurrenceObservationBoundary.cs");
Check("source: optional plan evidence has no authority/target proof",Has(plan,"CanAuthorizeExecution => false","BmrPlanOwnerAuthority.Unnegotiated","BmrPlanTargetAvailability.Unknown"));
var schemaPath=Path.GetFullPath(Path.Combine(root,"RotationSolver/Engine/Helpers/PhysicalShadowObservationSchema.cs"));
var schemaSource=Read("RotationSolver/Engine/Helpers/PhysicalShadowObservationSchema.cs");
var schemaSyntax=CSharpSyntaxTree.ParseText(schemaSource).GetRoot();
var names=schemaSyntax.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Select(t=>t.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
Check("schema itself has no native calls, readiness/authority/settlement operation",!Has(schemaSource,"ActionManager.Instance()")
    &&!Has(schemaSource,"CanExecute(")&&!Has(schemaSource,"UseAction(")&&!Has(schemaSource,"Settle(")&&!Has(schemaSource,"CanUse(")
    &&!Has(schemaSource,"unsafe "));
Check("no active production caller references new schema at pinned fork",Directory.EnumerateFiles(Path.Combine(root,"RotationSolver"),"*.cs",SearchOption.AllDirectories)
    .Where(f=>!string.Equals(Path.GetFullPath(f),schemaPath,StringComparison.OrdinalIgnoreCase)&&!f.Contains(Path.DirectorySeparatorChar+"obj"+Path.DirectorySeparatorChar))
    .All(f=>!CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot().DescendantTokens()
        .Any(t=>names.Contains(t.ValueText))));
Console.WriteLine($"Physical shadow schema: {pass} passed, {fail} failed (source-linked schema and source constraints, no native execution)");
return fail==0?0:1;
