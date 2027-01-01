using System.Text.Json.Nodes;
using System.Security.Cryptography;
using RotationSolver.Integrations.IPC;
using ECommons.DalamudServices;

int checks = 0;
void Check(string name, bool pass)
{
    if (!pass) throw new Exception(name);
    ++checks;
}
var context = new BmrPlanOccurrenceContext(Guid.NewGuid(), 1, 1, new(0, 3, 8, 15), "BossMod.BossModule", 1);
const long Frequency = 10_000_000;
var budget = TimeSpan.FromSeconds(.25);
var fixturePath = Path.Combine(AppContext.BaseDirectory, "wire-v1");
var fixtureManifest=JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixture-manifest.json")))!;
var manifestFiles=fixtureManifest["files"]!.AsArray();
Check("exact nine frozen producer payload files",manifestFiles.Count==9 && Directory.GetFiles(fixturePath,"*.json").Length==9);
foreach(var item in manifestFiles)
{
    var name=item!["name"]!.GetValue<string>();var hash=item["sha256"]!.GetValue<string>();
    Check("pinned producer wire SHA256 "+name,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(fixturePath,name))))==hash);
}
string Fixture(string name) => File.ReadAllText(Path.Combine(fixturePath, name + ".json"));
var forecast = Fixture("01-forecast");
var active = Fixture("02-active");
var overdue = Fixture("03-overdue");
var late = Fixture("04-late-transition");
var suspended = Fixture("05-suspended");
var noPlan = Fixture("06-no-plan");
var stale = Fixture("07-stale");
var prepull = Fixture("08-prepull");
var legacy = Fixture("00-legacy");

JsonObject Object(string json) => JsonNode.Parse(json)!.AsObject();
string Edit(string json, Action<JsonObject> change) { var o = Object(json); change(o); return o.ToJsonString(); }
long Qpc(string json) => (long)Object(json)["FrameQpc"]!.GetValue<ulong>();
float Horizon(string json) => Object(json)["LookAheadSeconds"]!.GetValue<float>();
BmrPlanOccurrenceResult Read(BmrPlanOccurrenceObservationBoundary b, string? json, long? now = null, long frequency = Frequency,
    BmrPlanOccurrenceContext? c = null, TimeSpan? age = null, float horizon = 150)
    => b.Read(() => c ?? context, _ => json, () => now ?? (json != null && json.StartsWith('{') ? Qpc(json) + 1000 : 40_001_000),
        frequency, age ?? budget, horizon);
BmrPlanOccurrenceResult Independently(string json, BmrPlanOccurrenceContext? c = null, long? now = null, long freq = Frequency,
    TimeSpan? age=null, float horizon=150) => Read(new(),json,now,freq,c,age,horizon);
BmrPlanOccurrenceReceipt Accepted(string name, BmrPlanOccurrenceResult r)
{
    Check(name,r.Failure==BmrPlanReadFailure.None && r.Availability==BmrPlanAvailability.ActiveState && r.Receipt!=null);
    return r.Receipt!;
}
void Rejected(string name, BmrPlanOccurrenceResult r, BmrPlanReadFailure reason, BmrPlanAvailability? availability=null)
{
    Check(name+$" expected={reason}/{availability} actual={r.Failure}/{r.Availability}",r.Receipt==null && r.Failure==reason && (availability==null||r.Availability==availability));
}
BmrObservedPlanOccurrence Entry(BmrPlanOccurrenceReceipt r,int ordinal,int track=0)
    => r.Entries.Single(e=>e.Key.Entry.TrackOrdinal==track && e.Key.Entry.AuthoredEntryOrdinal==ordinal);
bool Close(float actual,float expected)=>Math.Abs(actual-expected)<.001f;

var chain=new BmrPlanOccurrenceObservationBoundary();
var f=Accepted("exact producer forecast",Read(chain,forecast));
Check("observed data never grants owner, target or execution",f.OwnerAuthority==BmrPlanOwnerAuthority.Unnegotiated
    && !f.CanAuthorizeExecution && f.Entries.All(r=>r.Source.TargetAvailability==BmrPlanTargetAvailability.Unknown
        && r.Source.TargetProvenance==BmrPlanTargetProvenance.AuthoredStrategyOnly));
Check("source identity, player and observed context",f.Scope.Context==context && f.Scope.ProviderSession!=Guid.Empty
    && f.Scope.StateMachineIdentity!=Guid.Empty && f.Scope.ExecutionIdentity!=Guid.Empty && f.Scope.ActivationSequence==1
    && f.State.ModulePrimaryActorInstanceID==context.ModulePrimaryActorInstanceID);
Check("nominal entries and later-phase heuristic not actual expiry",Entry(f,1).Stage==BmrPlanEntryStage.NominalForecast
    && Entry(f,4).Stage==BmrPlanEntryStage.LaterPhaseForecast && Entry(f,4).NominalWindow!.Value.LegacyForecastActivationIn < Entry(f,4).NominalWindow!.Value.ActivationIn);
Check("marker is not a native action",Entry(f,0,1).Source.MarkerOnly && Entry(f,0,1).Source.ActionID==0);
Check("distinct authored ordinals, overlapping same action",Entry(f,1).Key!=Entry(f,2).Key && Entry(f,1).Source.ActionID==Entry(f,2).Source.ActionID);
var f2=Accepted("exact identical provider frame repeat",Read(chain,forecast, Qpc(forecast)+2000));
Check("repeat preserves occurrence identity and original captured frame",Entry(f2,2).Key==Entry(f,2).Key && f2.Frame==f.Frame);
Check("superseded receipt not current",!chain.IsCurrent(f,context,f.Scope,Qpc(forecast)+3000,Frequency,budget));
Check("latest receipt is current within age only",chain.IsCurrent(f2,context,f2.Scope,Qpc(forecast)+3000,Frequency,budget));
Check("record clone cannot impersonate latest current receipt",!chain.IsCurrent(f2 with { },context,f2.Scope,Qpc(forecast)+3000,Frequency,budget));
Check("repeat did not renew frame freshness",!chain.IsCurrent(f2,context,f2.Scope,Qpc(forecast)+2_600_000,Frequency,budget));

var budgetB=new BmrPlanOccurrenceObservationBoundary();
var budgetOriginal=Accepted("seed original short frame budget",Read(budgetB,forecast));
var budgetRepeat=Accepted("widening caller request cannot widen existing frame budget",Read(budgetB,forecast,Qpc(forecast)+2000,age:TimeSpan.FromSeconds(1)));
Check("latest receipt still retains original short freshness",budgetRepeat.FreshnessBudget==budgetOriginal.FreshnessBudget);
Rejected("same originally expired frame remains expired with wider caller budget",Read(budgetB,forecast,Qpc(forecast)+3_000_000,age:TimeSpan.FromSeconds(1)),BmrPlanReadFailure.StaleOrClockMismatch);

var a=Accepted("exact active fixture",Read(chain,active));
Check("forecast to selected same occurrence, multiple same ID not collapsed",Entry(a,2).Key==Entry(f,2).Key
    && Entry(a,2).Stage==BmrPlanEntryStage.SelectedActive && Entry(a,1).Stage==BmrPlanEntryStage.CurrentWindowNotSelected
    && Entry(a,3).Stage==BmrPlanEntryStage.CurrentWindowConditionNotMet);
Check("routing policy explicitly unnegotiated and target override authored only",a.RoutingPolicy is { NativeRangedPolicy:true, GenericBossModPolicy:false }
    && a.ConfiguredExecutor==BmrPlanConfiguredExecutor.Automatic && Entry(a,2).Source.AuthoredTarget==1
    && Entry(a,2).Source.AuthoredTargetParam==3 && !a.CanAuthorizeExecution);
var o=Accepted("real plan overrun fixture",Read(chain,overdue));
Check("nominal plan clamp does not imply expiry/target evidence",o.State.CurrentStateOverdue==true && o.State.ObservedElapsedSeconds==22
    && o.PlanClockClamped && Close(o.VirtualTimeSeconds,7) && Close(Entry(o,2).NominalWindow!.Value.WindowEndIn,.5f)
    && Entry(o,2).Key==Entry(a,2).Key && !o.CanAuthorizeExecution);
var l=Accepted("real late observed transition fixture",Read(chain,late));
Check("ordinary state transition and late cast preserve exact occurrence",l.State.TransitionSequence==o.State.TransitionSequence+1
    && l.State.StateID!=o.State.StateID && Entry(l,2).Key==Entry(o,2).Key && l.Scope==o.Scope
    && Close(Entry(l,2).NominalWindow!.Value.WindowEndIn,.5f));

Rejected("exact suspended payload no receipt",Read(chain,suspended),BmrPlanReadFailure.Unavailable,BmrPlanAvailability.Suspended);
Check("failure invalidates latest receipt",!chain.IsCurrent(l,context,l.Scope,Qpc(late)+1000,Frequency,budget));
Rejected("old active frame cannot resume after suspension",Read(chain,late,Qpc(suspended)+1000,age:TimeSpan.FromSeconds(1)),BmrPlanReadFailure.OutOfOrder);
Rejected("exact no-plan typed absence",Independently(noPlan,horizon:Horizon(noPlan)),BmrPlanReadFailure.Unavailable,BmrPlanAvailability.NoSelectedPlan);
Rejected("exact stale-state typed availability",Independently(stale),BmrPlanReadFailure.Unavailable,BmrPlanAvailability.StateTimingUnavailable);
Rejected("exact prepull is not active evidence",Independently(prepull,horizon:Horizon(prepull)),BmrPlanReadFailure.Unavailable,BmrPlanAvailability.Prepull);
Rejected("legacy array cannot masquerade as typed observation",Read(new(),legacy,now:40_001_000),BmrPlanReadFailure.Malformed);
Rejected("older missing IPC distinct from typed absence",Read(new(),null),BmrPlanReadFailure.TransportUnavailable);

// All mutations use complete exact producer fixtures, not hand-written idealized DTOs.
void Bad(string name, Action<JsonObject> mutate, BmrPlanReadFailure reason=BmrPlanReadFailure.Malformed)
    => Rejected(name,Independently(Edit(active,mutate),now:Qpc(active)+1000),reason);
Bad("bad schema version",x=>x["SchemaVersion"]=2,BmrPlanReadFailure.UnsupportedSchema);
Bad("missing version",x=>x.Remove("SchemaVersion"));
Bad("numeric enum spoof",x=>x["Availability"]="0");
Bad("unknown top-level key",x=>x["AuthorizesAction"]=true);
Bad("wrong case field",x=>{x["frameQpc"]=x["FrameQpc"]!.DeepClone();x.Remove("FrameQpc");});
Rejected("duplicate top-level field",Independently(active.Replace("\"SchemaVersion\":1","\"SchemaVersion\":1,\"SchemaVersion\":1"),now:Qpc(active)+1000),BmrPlanReadFailure.Malformed);
Rejected("duplicate nested identity field",Independently(active.Replace("\"AuthoredEntryOrdinal\":1","\"AuthoredEntryOrdinal\":1,\"AuthoredEntryOrdinal\":1"),now:Qpc(active)+1000),BmrPlanReadFailure.Malformed);
Bad("required player spawn index absent",x=>x["Player"]!.AsObject().Remove("SpawnIndex"));
Bad("required entry ordinal absent",x=>x["Entries"]![0]!["Key"]!.AsObject().Remove("AuthoredEntryOrdinal"));
Bad("required nullable source field absent",x=>x["Entries"]![0]!.AsObject().Remove("SourceOffsetSeconds"));
Bad("required nullable target field absent",x=>x["Entries"]![0]!.AsObject().Remove("AuthoredTargetOffset1"));
Bad("required plan clock field absent",x=>x["Plan"]!.AsObject().Remove("PlanClockClamped"));
Bad("explicitly null array",x=>x["Entries"]=null);
Bad("explicit null row",x=>x["Entries"]![0]=null);
Bad("explicit null key",x=>x["Entries"]![0]!["Key"]=null);
Bad("duplicate identical occurrence row",x=>x["Entries"]!.AsArray().Add(x["Entries"]![0]!.DeepClone()));
Bad("duplicate ordinal with changed action",x=>{var y=x["Entries"]![0]!.DeepClone();y["ActionID"]=987;x["Entries"]!.AsArray().Add(y);});
Bad("invalid ordinal",x=>x["Entries"]![0]!["Key"]!["TrackOrdinal"]=-1);
Bad("unknown stage",x=>x["Entries"]![0]!["Stage"]="PretendActive");
Bad("NaN timing cannot become legal",x=>x["Entries"]![0]!["NominalActivationIn"]="NaN");
Bad("inverted window",x=>x["Entries"]![0]!["NominalWindowEndIn"]=-20);
Bad("current nominal/legacy projection contradictory",x=>x["Entries"]![0]!["LegacyForecastWindowEndIn"]=12);
Bad("two selected current rows in same track",x=>x["Entries"]![0]!["Stage"]="SelectedActive");
Bad("nominal forecast masquerades as active",x=>x["Entries"]![3]!["Stage"]="SelectedActive");
Bad("marker fabricated as action",x=>x["Entries"]![4]!["ActionID"]=333);
Bad("unnegotiated owner cannot be forged",x=>x["Plan"]!["OwnerAuthority"]="BossMod");
Bad("unknown target cannot be forged as known eligible",x=>x["Entries"]![0]!["TargetAvailability"]="KnownAvailable");
Bad("target strategy provenance not native selection",x=>x["Entries"]![0]!["TargetProvenance"]="NativeResolved");
Bad("policy stale generation mismatch",x=>x["Plan"]!["ObservedRoutingPolicy"]!["ExecutionIdentity"]=Guid.NewGuid().ToString());
Bad("policy wrong actor",x=>x["Plan"]!["ObservedRoutingPolicy"]!["PlayerInstanceID"]=99);
Bad("policy frame mismatch",x=>x["Plan"]!["ObservedRoutingPolicy"]!["FrameQpc"]=1);
Bad("policy contradictory declared owner",x=>x["Plan"]!["ObservedRoutingPolicy"]!["NativeRangedPolicy"]=false);
Bad("state frame alignment contradiction",x=>x["State"]!["StateFrameAligned"]=false);
Bad("elapsed not consistent with observed timestamps",x=>x["State"]!["ObservedElapsedSeconds"]=100);
Bad("overdue contradictory",x=>x["State"]!["CurrentStateOverdue"]=true);
Bad("empty plan ID",x=>x["Plan"]!["ExecutionIdentity"]=Guid.Empty.ToString());
Bad("empty machine ID",x=>x["State"]!["StateMachineIdentity"]=Guid.Empty.ToString());
Bad("missing activation identity",x=>x["State"]!["ActivationSequence"]=0);
Bad("wrong territory",x=>x["TerritoryID"]=2,BmrPlanReadFailure.EncounterMismatch);
Bad("wrong content",x=>x["ContentID"]=2,BmrPlanReadFailure.EncounterMismatch);
Bad("wrong player spawn",x=>x["Player"]!["SpawnIndex"]=9,BmrPlanReadFailure.ActorMismatch);
Bad("wrong player slot",x=>x["Player"]!["Slot"]=1,BmrPlanReadFailure.ActorMismatch);
Bad("wrong local actor instance",x=>x["Player"]!["InstanceID"]=4,BmrPlanReadFailure.ActorMismatch);
Bad("wrong primary actor context",x=>x["State"]!["ModulePrimaryActorInstanceID"]=123,BmrPlanReadFailure.ActorMismatch);
Bad("wrong module context",x=>x["State"]!["ModuleType"]="Wrong",BmrPlanReadFailure.ActorMismatch);
Rejected("caller must provide real actor spawn identity",Independently(active,c:context with { Player=context.Player with { SpawnIndex=-1 } }),BmrPlanReadFailure.InvalidRequest);
Rejected("caller cannot give 10-hour freshness",Independently(active,age:TimeSpan.FromHours(10)),BmrPlanReadFailure.InvalidRequest);
Rejected("caller horizon exceeds protocol",Independently(active,horizon:151),BmrPlanReadFailure.InvalidRequest);
Rejected("requested horizon must match response",Independently(active,horizon:120),BmrPlanReadFailure.Malformed);
Rejected("expired provider frame",Independently(active,now:Qpc(active)+3_000_000),BmrPlanReadFailure.StaleOrClockMismatch);
Rejected("future producer frame",Independently(active,now:Qpc(active)-1),BmrPlanReadFailure.StaleOrClockMismatch);
Rejected("clock frequency mismatch",Independently(active,freq:Frequency+1),BmrPlanReadFailure.StaleOrClockMismatch);
Rejected("oversize payload",Read(new(),new string('x',1_048_577),now:Qpc(active)),BmrPlanReadFailure.Malformed);

// Valid unknown row remains diagnostic, not an eligibility claim.
var unknown=Edit(active,x=>{
    var e=x["Entries"]![0]!;
    e["Stage"]="UnknownTiming";e["SourceOffsetSeconds"]=null;e["NominalActivationIn"]=null;e["NominalWindowEndIn"]=null;
    e["LegacyForecastActivationIn"]=null;e["LegacyForecastWindowEndIn"]=null;
});
var u=Accepted("valid explicit unknown timing decoded",Independently(unknown));
Check("unknown row not assigned invented deadline",Entry(u,1).Stage==BmrPlanEntryStage.UnknownTiming && Entry(u,1).NominalWindow==null && !u.CanAuthorizeExecution);

// Exact bounded producer shape; truncation can never authorize.
var many=Edit(forecast,x=>{
    var row=x["Entries"]![0]!.DeepClone();
    var arr=new JsonArray();
    for(int i=0;i<512;i++){var r=row.DeepClone();r["Key"]!["TrackOrdinal"]=i;arr.Add(r);}
    x["Entries"]=arr;x["Truncated"]=true;x["Coverage"]="Truncated";
});
Rejected("typed truncation fails closed",Independently(many),BmrPlanReadFailure.Truncated,BmrPlanAvailability.ActiveState);
Rejected("truncation requires consistent count/coverage",Independently(Edit(many,x=>x["Entries"]!.AsArray().RemoveAt(0))),BmrPlanReadFailure.Malformed);
Bad("truncated flag cannot be empty plan",x=>x["Truncated"]=true);
var empty=Accepted("valid complete empty horizon distinct from no plan",Independently(Edit(active,x=>x["Entries"]=new JsonArray())));
Check("valid complete empty receipt is not execution",empty.Entries.Length==0 && !empty.CanAuthorizeExecution);

// Advance the synthetic observed frame consistently without touching nominal values. In an
// already-overrunning cast-start state this is exactly the observed producer behavior.
string NewFrame(string json,long delta=100_000) => Edit(json,x=>{
    x["ObservationTick"]=x["ObservationTick"]!.GetValue<uint>()+1;
    x["FrameQpc"]=x["FrameQpc"]!.GetValue<ulong>()+(ulong)delta;
    long time=x["WorldFrameTimestampTicks"]!.GetValue<long>()+delta; x["WorldFrameTimestampTicks"]=time;
    var st=x["State"]!; st["StateMachineUpdatedAtTicks"]=time;
    float elapsed=(float)((time-st["StateEnteredAtTicks"]!.GetValue<long>())/(double)TimeSpan.TicksPerSecond);
    st["ObservedElapsedSeconds"]=elapsed; st["CurrentStateOverdue"]=elapsed>=st["AuthoredStateDurationSeconds"]!.GetValue<float>();
    if(x["Plan"]!["ObservedRoutingPolicy"] is { } pol){
        pol["ObservationTick"]=x["ObservationTick"]!.DeepClone();pol["FrameQpc"]=x["FrameQpc"]!.DeepClone();pol["WorldFrameTimestampTicks"]=time;
    }
});
var suspendResume=new BmrPlanOccurrenceObservationBoundary();
var beforeSuspension=Accepted("seed genuine suspension control",Read(suspendResume,overdue));
var freshSuspended=Edit(NewFrame(overdue),x=>{
    x["Availability"]="Suspended";x["Coverage"]="Unavailable";x["Entries"]=new JsonArray();
    x["Plan"]!["VirtualTimeSeconds"]=null;x["Plan"]!["PlanClockClamped"]=null;
    x["Plan"]!["ObservedRoutingPolicy"]=null;x["Plan"]!["OwnerPolicyStatus"]="NotObservedCurrentFrame";
});
Rejected("provider suspension revokes only current receipt",Read(suspendResume,freshSuspended),BmrPlanReadFailure.Unavailable,BmrPlanAvailability.Suspended);
var afterSuspension=Accepted("fresh same-execution resume",Read(suspendResume,NewFrame(NewFrame(overdue))));
Check("resume preserves actual occurrence key",Entry(afterSuspension,2).Key==Entry(beforeSuspension,2).Key && !afterSuspension.CanAuthorizeExecution);
var noModule=Edit(noPlan,x=>{x["Availability"]="NoActiveModule";x["State"]=null;});
Rejected("explicit absence of module is typed",Independently(noModule,horizon:Horizon(noModule)),BmrPlanReadFailure.Unavailable,BmrPlanAvailability.NoActiveModule);
var noClock=Edit(freshSuspended,x=>{x["Availability"]="ClockUnavailable";x["QpcFrequency"]=0;});
Rejected("provider clock unavailable distinct from missing endpoint",Independently(noClock),BmrPlanReadFailure.StaleOrClockMismatch,BmrPlanAvailability.ClockUnavailable);

var b=new BmrPlanOccurrenceObservationBoundary();
var original=Accepted("seed observed scope",Read(b,overdue));
var gone=Edit(NewFrame(overdue),x=>x["Entries"]=new JsonArray());
Accepted("transient complete empty row set",Read(b,gone));
var again=NewFrame(NewFrame(overdue));
var againR=Accepted("same row reappears with fresh observation",Read(b,again));
Check("reappearance retained same key, no authority",Entry(againR,2).Key==Entry(original,2).Key && !againR.CanAuthorizeExecution);
var changed=Edit(NewFrame(again),x=>x["Entries"]![1]!["AuthoredTargetParam"]=999);
Rejected("same key changed authored payload after refresh",Read(b,changed),BmrPlanReadFailure.ConflictingOccurrence);
Rejected("contradictory source invalidates generation until explicit new epoch",Read(b,NewFrame(NewFrame(again))),BmrPlanReadFailure.ProviderGenerationChanged);

var gap=new BmrPlanOccurrenceObservationBoundary();
var g=Accepted("seed gap control",Read(gap,overdue));
Rejected("transport failure invalidates receipt",Read(gap,null),BmrPlanReadFailure.TransportUnavailable);
Check("previous receipt no longer current after failure",!gap.IsCurrent(g,context,g.Scope,Qpc(overdue)+1000,Frequency,budget));
Rejected("same pre-failure provider frame cannot be revived",Read(gap,overdue),BmrPlanReadFailure.OutOfOrder);
var resumed=Accepted("new frame after missing sample",Read(gap,NewFrame(overdue)));
Check("gap never reassigns occurrence scope",Entry(resumed,2).Key==Entry(g,2).Key);
var conflicting=Edit(NewFrame(overdue),x=>x["Plan"]!["Level"]=99);
Rejected("conflicting same-frame payload",Read(gap,conflicting),BmrPlanReadFailure.ConflictingFrame);

var metadataB=new BmrPlanOccurrenceObservationBoundary(); Accepted("seed authored plan metadata",Read(metadataB,overdue));
Rejected("same execution level contradiction",Read(metadataB,Edit(NewFrame(overdue),x=>x["Plan"]!["Level"]=99)),BmrPlanReadFailure.ConflictingOccurrence);

var order=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed ordering",Read(order,overdue));
Accepted("normal next transition",Read(order,late));
Rejected("older but still age-fresh provider frame",Read(order,overdue,now:Qpc(late)+1000),BmrPlanReadFailure.OutOfOrder);
var newerLate=NewFrame(late);
var backwards=Edit(newerLate,x=>{
    x["State"]!["TransitionSequence"]=1;
    x["Plan"]!["ObservedRoutingPolicy"]!["TransitionSequence"]=1;
});
Rejected("new frame with regressed transition sequence",Read(order,backwards),BmrPlanReadFailure.OutOfOrder);

var scopeB=new BmrPlanOccurrenceObservationBoundary();
var old=Accepted("seed generation",Read(scopeB,overdue));
var replace=Edit(NewFrame(overdue),x=>{
    var id=Guid.NewGuid().ToString(); x["Plan"]!["ExecutionIdentity"]=id;x["Plan"]!["ObservedRoutingPolicy"]!["ExecutionIdentity"]=id;
});
Rejected("new plan identity under old caller epoch",Read(scopeB,replace),BmrPlanReadFailure.ProviderGenerationChanged);
Rejected("old plan cannot reappear after observed generation replacement",Read(scopeB,NewFrame(NewFrame(overdue))),BmrPlanReadFailure.ProviderGenerationChanged);
var newContext=context with { ConsumerEpoch=Guid.NewGuid() };
var replacement=Accepted("explicit caller epoch can read genuinely new scope",Read(scopeB,replace,c:newContext));
Check("replacement creates new occurrence key",Entry(replacement,2).Key!=Entry(old,2).Key);
Rejected("retired epoch cannot be reused",Read(scopeB,NewFrame(overdue),c:context),BmrPlanReadFailure.ContextChanged);
var providerB=new BmrPlanOccurrenceObservationBoundary(); Accepted("seed provider",Read(providerB,overdue));
Rejected("provider session change needs new epoch",Read(providerB,Edit(NewFrame(overdue),x=>x["ProviderSession"]=Guid.NewGuid().ToString())),BmrPlanReadFailure.ProviderGenerationChanged);
var pullB=new BmrPlanOccurrenceObservationBoundary(); Accepted("seed activation",Read(pullB,overdue));
Rejected("same machine/plan with actual new activation requires new scope",Read(pullB,Edit(NewFrame(overdue),x=>{
    x["State"]!["ActivationSequence"]=2;x["Plan"]!["ObservedRoutingPolicy"]!["ActivationSequence"]=2;
})),BmrPlanReadFailure.ProviderGenerationChanged);
var absentB=new BmrPlanOccurrenceObservationBoundary(); Accepted("seed plan presence",Read(absentB,late));
Rejected("actual provider observed no selected plan",Read(absentB,noPlan,horizon:Horizon(noPlan)),BmrPlanReadFailure.Unavailable,BmrPlanAvailability.NoSelectedPlan);
Rejected("no-plan loss cannot bridge to old generation",Read(absentB,NewFrame(NewFrame(late))),BmrPlanReadFailure.ProviderGenerationChanged);

var contextB=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed caller context",Read(contextB,active));
Rejected("same epoch cannot silently change local actor",Read(contextB,active,c:context with { Player=context.Player with { SpawnIndex=9 } }),BmrPlanReadFailure.ContextChanged);
var changing=context;
var mid=new BmrPlanOccurrenceObservationBoundary();
Rejected("local context changes during transport",mid.Read(()=>changing,_=>{changing=newContext;return active;},()=>Qpc(active)+1000,Frequency,budget,150),BmrPlanReadFailure.ContextChanged);
var concurrent=new BmrPlanOccurrenceObservationBoundary();
var outer=concurrent.Read(()=>context,_=>{
    Rejected("concurrent request blocked",Read(concurrent,active),BmrPlanReadFailure.ConcurrentRead);
    return active;
},()=>Qpc(active)+1000,Frequency,budget,150);
Accepted("original request unaffected by concurrent rejection",outer);

Check("optional reader has no binding or poll at construction",Svc.PluginInterface.Bindings==0);
var reader=new BmrPlanOccurrenceObservationReader();
Check("optional reader still dormant",Svc.PluginInterface.Bindings==0);
Rejected("explicit old peer missing function",reader.Read(()=>context,budget,150),BmrPlanReadFailure.TransportUnavailable);
Check("old peer no invoke or fallback",Svc.PluginInterface.Bindings==1 && Svc.PluginInterface.Subscriber.Invocations==0
    && Svc.PluginInterface.Endpoint=="BossModReborn.Plan.GetOccurrenceObservationV1");
Svc.PluginInterface.Subscriber.HasFunction=true;
Rejected("throwing endpoint no fallback",reader.Read(()=>context,budget,150),BmrPlanReadFailure.TransportUnavailable);
Check("one explicit call only",Svc.PluginInterface.Bindings==2 && Svc.PluginInterface.Subscriber.Invocations==1);

// Post-parse acceptance and monotonic diagnostic evidence regressions. Keep all red
// counterexamples visible in one baseline run, rather than stopping at the first.
var hardeningFailures=new List<string>();
void Harden(string name,bool pass)
{
    if(pass){++checks;return;}
    hardeningFailures.Add(name);
    Console.WriteLine("HARDENING RED "+name);
}
var finalContextReads=0;
var finalContextChange=new BmrPlanOccurrenceObservationBoundary().Read(
    ()=>++finalContextReads>=3?newContext:context,
    _=>active,()=>Qpc(active)+1000,Frequency,budget,150);
Harden("caller context checked after parse/validation before publication",
    finalContextChange.Receipt==null && finalContextChange.Failure==BmrPlanReadFailure.ContextChanged && finalContextReads>=3);
var finalSampleReads=0;
var finalClock=new BmrPlanOccurrenceObservationBoundary().Read(
    ()=>{++finalSampleReads;return context;},_=>active,
    ()=>Qpc(active)+(finalSampleReads>=3?3_000_000:1000),Frequency,budget,150);
Harden("final accepted clock includes parse/validation delay, not just preparse receive",
    finalClock.Receipt==null && finalClock.Failure==BmrPlanReadFailure.StaleOrClockMismatch && finalSampleReads>=3);

string SuspendFrame(string json)=>Edit(json,x=>{
    x["Availability"]="Suspended";x["Coverage"]="Unavailable";x["Entries"]=new JsonArray();
    x["Plan"]!["VirtualTimeSeconds"]=null;x["Plan"]!["PlanClockClamped"]=null;
    x["Plan"]!["ObservedRoutingPolicy"]=null;x["Plan"]!["OwnerPolicyStatus"]="NotObservedCurrentFrame";
});
var diagnosticTransition=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed active before diagnostic transition",Read(diagnosticTransition,overdue));
Rejected("fresh suspension contains newer observed transition",Read(diagnosticTransition,SuspendFrame(late)),
    BmrPlanReadFailure.Unavailable,BmrPlanAvailability.Suspended);
var stateRegression=NewFrame(NewFrame(overdue,1_500_000),1_500_000);
var stateRegressionResult=Read(diagnosticTransition,stateRegression);
Harden("transition/state high-water advances through valid suspended frame",
    stateRegressionResult.Receipt==null && stateRegressionResult.Failure==BmrPlanReadFailure.OutOfOrder);

var diagnosticFrame=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed active before diagnostic newer frame",Read(diagnosticFrame,overdue));
Rejected("fresh suspended frame recorded",Read(diagnosticFrame,suspended),BmrPlanReadFailure.Unavailable,BmrPlanAvailability.Suspended);
var tickRegression=Edit(NewFrame(late,8_000_000),x=>{
    // Higher QPC/time, but old indexed frame; both provider and routing policy repeat old tick.
    x["ObservationTick"]=5;x["Plan"]!["ObservedRoutingPolicy"]!["ObservationTick"]=5;
});
var tickRegressionResult=Read(diagnosticFrame,tickRegression);
Harden("indexed frame high-water advances through valid suspended frame",
    tickRegressionResult.Receipt==null && tickRegressionResult.Failure==BmrPlanReadFailure.OutOfOrder);

var freshDiagnostic=new BmrPlanOccurrenceObservationBoundary();
var firstDiagnostic=SuspendFrame(late);
Rejected("valid first unavailable frame pins provider/context",Read(freshDiagnostic,firstDiagnostic),
    BmrPlanReadFailure.Unavailable,BmrPlanAvailability.Suspended);
Rejected("repeat identical unavailable frame remains unavailable",Read(freshDiagnostic,firstDiagnostic),
    BmrPlanReadFailure.Unavailable,BmrPlanAvailability.Suspended);
var newProviderResetTick=Edit(NewFrame(late),x=>{
    x["ProviderSession"]=Guid.NewGuid().ToString();x["ObservationTick"]=0;
    x["Plan"]!["ObservedRoutingPolicy"]!["ObservationTick"]=0;
});
var replacementFromDiagnostic=Read(freshDiagnostic,newProviderResetTick);
Harden("fresh provider replacement with reset indexed frame still revokes observed generation",
    replacementFromDiagnostic.Receipt==null && replacementFromDiagnostic.Failure==BmrPlanReadFailure.ProviderGenerationChanged);
Rejected("old provider cannot resume after fresh replaced diagnostic context",Read(freshDiagnostic,NewFrame(NewFrame(late))),
    BmrPlanReadFailure.ProviderGenerationChanged);

var horizonB=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed frame for different valid horizon",Read(horizonB,forecast));
var differentHorizon=Edit(forecast,x=>{
    x["LookAheadSeconds"]=1;
    var array=x["Entries"]!.AsArray();
    for(int i=array.Count-1;i>=0;--i)
        if(array[i]!["LegacyForecastActivationIn"]!.GetValue<float>()>1)array.RemoveAt(i);
});
var horizonConflict=Read(horizonB,differentHorizon,horizon:1);
Harden("same captured frame with differing valid horizon rejected as safe conflict",
    horizonConflict.Receipt==null && horizonConflict.Failure==BmrPlanReadFailure.ConflictingFrame);

var forgedMarker=Independently(Edit(active,x=>{
    var row=x["Entries"]![4]!;row["MarkerOnly"]=false;row["ActionType"]=1;row["ActionID"]=2887;
}));
Harden("ranged Burst track cannot be forged as executable action",forgedMarker.Receipt==null && forgedMarker.Failure==BmrPlanReadFailure.Malformed);
var forgedModule=Independently(Edit(active,x=>x["Entries"]![0]!["ModuleType"]="Other.ForgedUtility"));
Harden("ranged utility declaration must match exact producer module class labels",forgedModule.Receipt==null && forgedModule.Failure==BmrPlanReadFailure.Malformed);
var falseRanged=Independently(Edit(active,x=>x["Entries"]![0]!["RangedUtilityModule"]=false));
Harden("known ranged module cannot be relabelled generic",falseRanged.Receipt==null && falseRanged.Failure==BmrPlanReadFailure.Malformed);
var conflictingTrack=Independently(Edit(active,x=>x["Entries"]![0]!["TrackName"]="DifferentName"));
Harden("same module/track ordinal cannot name divergent tracks within one frame",conflictingTrack.Receipt==null && conflictingTrack.Failure==BmrPlanReadFailure.Malformed);

var moduleHistory=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed known module and track ordinals",Read(moduleHistory,overdue));
var changedModule=Edit(NewFrame(overdue),x=>{
    var e=x["Entries"]![1]!.DeepClone();e["Key"]!["AuthoredEntryOrdinal"]=99;
    e["ModuleType"]="Other.GenericUtility";e["RangedUtilityModule"]=false;
    x["Entries"]=new JsonArray(e);
});
var changedModuleResult=Read(moduleHistory,changedModule);
Harden("different authored entry cannot replace known module ordinal across frames",
    changedModuleResult.Receipt==null && changedModuleResult.Failure==BmrPlanReadFailure.ConflictingOccurrence);

var retired=new BmrPlanOccurrenceObservationBoundary();
for(int i=0;i<129;i++)
    if(Read(retired,active,c:context with {ConsumerEpoch=Guid.NewGuid()}).Receipt==null)
        throw new Exception("fresh retirement capacity seed failed "+i);
var capacity=Read(retired,active,c:context with {ConsumerEpoch=Guid.NewGuid()});
Harden("retired epoch capacity explicit, never silently reset/evict",capacity.Receipt==null && capacity.Failure==BmrPlanReadFailure.CapacityExceeded);
// A coherent identity/loss observation may occur within the same provider frame;
// it cannot be adopted as a receipt, but must invalidate the old scope.
void RequireRevoked(string name,string replacement)
{
    var probe=new BmrPlanOccurrenceObservationBoundary();
    Accepted("seed prior scope "+name,Read(probe,overdue));
    var signal=Read(probe,replacement);
    Check("replacement/loss never publishes receipt "+name,signal.Receipt==null);
    var oldAgain=Read(probe,NewFrame(NewFrame(overdue)));
    Harden(name,oldAgain.Receipt==null && oldAgain.Failure==BmrPlanReadFailure.ProviderGenerationChanged);
}
RequireRevoked("equal-QPC same-frame provider replacement revokes old scope",Edit(overdue,x=>x["ProviderSession"]=Guid.NewGuid().ToString()));
RequireRevoked("equal-QPC same-frame execution replacement revokes old scope",Edit(overdue,x=>{
    var id=Guid.NewGuid().ToString();x["Plan"]!["ExecutionIdentity"]=id;x["Plan"]!["ObservedRoutingPolicy"]!["ExecutionIdentity"]=id;
}));
RequireRevoked("equal-QPC same-frame state machine replacement revokes old scope",Edit(overdue,x=>{
    var id=Guid.NewGuid().ToString();x["State"]!["StateMachineIdentity"]=id;x["Plan"]!["ObservedRoutingPolicy"]!["StateMachineIdentity"]=id;
}));
RequireRevoked("equal-QPC same-frame activation replacement revokes old scope",Edit(overdue,x=>{
    x["State"]!["ActivationSequence"]=2;x["Plan"]!["ObservedRoutingPolicy"]!["ActivationSequence"]=2;
}));
RequireRevoked("equal-QPC changed provider with reset tick revokes old scope",Edit(overdue,x=>{
    x["ProviderSession"]=Guid.NewGuid().ToString();x["ObservationTick"]=0;x["Plan"]!["ObservedRoutingPolicy"]!["ObservationTick"]=0;
}));
string LostPlan(string json)=>Edit(json,x=>{
    x["Availability"]="NoSelectedPlan";x["Coverage"]="Unavailable";x["Entries"]=new JsonArray();x["Plan"]=null;
});
string LostModule(string json)=>Edit(json,x=>{
    x["Availability"]="NoActiveModule";x["Coverage"]="Unavailable";x["Entries"]=new JsonArray();x["Plan"]=null;x["State"]=null;
});
RequireRevoked("equal-QPC explicit no-plan revokes old scope",LostPlan(overdue));
RequireRevoked("equal-QPC explicit no-module revokes old scope",LostModule(overdue));
RequireRevoked("equal-QPC explicit inactive state revokes old scope",Edit(overdue,x=>{
    x["Availability"]="InactiveStateMachine";x["Coverage"]="Unavailable";x["Entries"]=new JsonArray();
    x["Plan"]!["VirtualTimeSeconds"]=null;x["Plan"]!["PlanClockClamped"]=null;
    x["Plan"]!["ObservedRoutingPolicy"]=null;x["Plan"]!["OwnerPolicyStatus"]="NotObservedCurrentFrame";
    var st=x["State"]!;st["StateID"]=null;st["ObservedElapsedSeconds"]=null;st["AuthoredStateDurationSeconds"]=null;
    st["CurrentStateOverdue"]=null;st["PhaseIndex"]=-1;st["TransitionSequence"]=2;
    st["StateEnteredAtTicks"]=x["WorldFrameTimestampTicks"]!.DeepClone();
}));
var wallRegression=Edit(NewFrame(overdue),x=>{
    x["ProviderSession"]=Guid.NewGuid().ToString();
    long time=Object(overdue)["WorldFrameTimestampTicks"]!.GetValue<long>()-100_000;
    x["WorldFrameTimestampTicks"]=time;
    var st=x["State"]!;st["StateMachineUpdatedAtTicks"]=time;
    st["ObservedElapsedSeconds"]=(float)((time-st["StateEnteredAtTicks"]!.GetValue<long>())/(double)TimeSpan.TicksPerSecond);
    x["Plan"]!["ObservedRoutingPolicy"]!["WorldFrameTimestampTicks"]=time;
});
RequireRevoked("newer-QPC provider replacement with regressed wall timestamp revokes old scope",wallRegression);

var harmlessConflict=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed horizon-only same-frame conflict",Read(harmlessConflict,forecast));
Rejected("same-frame differing valid horizon not accepted",Read(harmlessConflict,differentHorizon,horizon:1),BmrPlanReadFailure.ConflictingFrame);
Harden("horizon-only conflict does not revoke unchanged generation",
    Read(harmlessConflict,active).Receipt!=null);

foreach(var spoof in new[]{Edit(overdue,x=>x["ProviderSession"]=Guid.NewGuid().ToString()),LostPlan(overdue),LostModule(overdue)})
{
    var probe=new BmrPlanOccurrenceObservationBoundary();
    Accepted("seed newer observed frame before older stale spoof",Read(probe,late));
    var rejected=Read(probe,spoof,now:Qpc(late)+1000);
    Harden("older stale spoof neither accepts nor revokes",rejected.Failure==BmrPlanReadFailure.OutOfOrder && rejected.Receipt==null
        && Read(probe,NewFrame(late)).Receipt!=null);
}
var oldAgeProbe=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed original short age before stale equal-QPC spoof",Read(oldAgeProbe,overdue));
var equalQpcSpoof=Edit(overdue,x=>x["ProviderSession"]=Guid.NewGuid().ToString());
var staleSignal=Read(oldAgeProbe,equalQpcSpoof,now:Qpc(overdue)+3_000_000,age:TimeSpan.FromSeconds(1));
Harden("equal-QPC scope signal must keep original frame age before revocation",staleSignal.Failure==BmrPlanReadFailure.StaleOrClockMismatch
    && Read(oldAgeProbe,NewFrame(overdue,4_000_000)).Receipt!=null);
var afterParseProbe=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed prior scope for postparse stale replacement",Read(afterParseProbe,overdue));
var postReads=0;
var afterParseStale=afterParseProbe.Read(()=>{++postReads;return context;},_=>equalQpcSpoof,
    ()=>Qpc(overdue)+(postReads>=3?3_000_000:1000),Frequency,budget,150);
Harden("postparse stale replacement signal cannot revoke prior scope",afterParseStale.Failure==BmrPlanReadFailure.StaleOrClockMismatch
    && Read(afterParseProbe,NewFrame(overdue,4_000_000)).Receipt!=null);
// Both replacement and loss signals need current local context and fresh provider age.
// A stale same-QPC loss cannot revoke the previous scope merely by claiming no plan.
var staleLossProbe=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed prior scope for stale equal-QPC no-plan",Read(staleLossProbe,overdue));
var staleLoss=Read(staleLossProbe,LostPlan(overdue),now:Qpc(overdue)+3_000_000,age:TimeSpan.FromSeconds(1));
Harden("stale same-QPC explicit loss retains scope until genuine fresh evidence",
    staleLoss.Failure==BmrPlanReadFailure.StaleOrClockMismatch && Read(staleLossProbe,NewFrame(overdue,4_000_000)).Receipt!=null);
var changedContextProbe=new BmrPlanOccurrenceObservationBoundary();
Accepted("seed old scope for replacement with changed caller context",Read(changedContextProbe,overdue));
var changedReads=0;
var changedContextSignal=changedContextProbe.Read(()=>++changedReads>=3?newContext:context,
    _=>equalQpcSpoof,()=>Qpc(overdue)+1000,Frequency,budget,150);
Harden("same-QPC replacement still rechecks caller context before interpreting signal",
    changedContextSignal.Failure==BmrPlanReadFailure.ContextChanged && changedContextSignal.Receipt==null);
if(hardeningFailures.Count!=0)
    throw new Exception($"Hardening counterexamples reproduced: {hardeningFailures.Count}");
if(args.Length==2 && args[0]=="--native-wire")
{
    var native=File.ReadAllText(args[1]);
    // Expectations are the independent synthetic bridge constants, not inferred from its JSON.
    var nativeContext=new BmrPlanOccurrenceContext(Guid.NewGuid(),123,456,new(0,0x1000,8,31),
        "BossMod.Dawntrail.Savage.M11STheTyrant.M11STheTyrant",0x100);
    var real=Accepted("native compiled producer Capture wire accepted",Independently(native,c:nativeContext,horizon:60,freq:Frequency));
    Check("native compiled producer read-only",!real.CanAuthorizeExecution && real.Entries.Any(x=>x.Stage==BmrPlanEntryStage.SelectedActive));
}
else if(args.Length==1)
    CompiledReaderCheck.Run(args[0],(pass,name)=>Check(name,pass));
else if(args.Length!=0)
    throw new ArgumentException("Usage: BmrPlanOccurrenceObservationCheck [RotationSolver.dll] or --native-wire captured.json");
Console.WriteLine($"PASS {checks} typed plan occurrence boundary assertions");
