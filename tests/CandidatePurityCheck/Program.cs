using System.Runtime.Loader;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var root=Path.GetFullPath(args.Length == 1 ? args[0] : Path.Combine(AppContext.BaseDirectory,"../../../../../"));
const string rel="RotationSolver/RebornRotations/Melee/";
const string sharedPath="RotationSolver/RebornRotations/Shared/SyncTracking.cs";
string Read(string path) {
    var file=Path.Combine(root,path);
    Console.WriteLine($"{path} SHA256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}");
    return File.ReadAllText(file);
}
var shared=string.Join("\n",CSharpSyntaxTree.ParseText(Read(sharedPath)).GetRoot()
    .DescendantNodes().OfType<TypeDeclarationSyntax>());
var common=new[]{
    "EncounterTime","SchedulerTarget","IsCurrentTargetBoss","_burstCandidateTarget","_candidateDecision",
    "AutomaticDungeon","SynchronizePartyBurst","HasPartyBurstSources","ProtectNextDungeonBossBurst","ReserveBurst",
    "PartyBurstActive","FullPartyBurstActive","SecondsInPartyBurst","_partyBurstStartedAt",
    "TimelineEnabled","TimelineAvailable","DowntimeIn","SecondsUntilExpectedPartyBurst","SyncPlusBurstPlan",
    "AnchorJob","UseEncounterTimeline","MaximumBurstHoldSeconds","OverlapWaitSeconds","LookAheadSeconds",
    "UpdateDungeonTracker","UpdateExpectedPartyBuffs","CandidateAllowsBurst","EvaluateBurstDecision", "Decision", "UpdateBurstTracker", "ResetPartyBurstAnchor", "OnTerritoryChanged", "IsAnchorWorthy", "_decision","_decisionComputedAt","_decisionComputedInCombat","_decisionComputedTarget","_pendingBurstReason","_pendingBurstActiveBuffs","_pendingBurstExpectedBuffs","_lastReportedReasonKey","_lastEncounterTime","_totalHeldSeconds","_partyBurstWasActive","_anchorWasWorthy","_lastRotationState",
    "_dungeon","_observedPartyBuffs","_expectedPartyBuffs","_lastPartyBuffScanAt","_lastPartyBuffScanInCombat",
    "_lastPartyBuffScanVersion","_lastPartyBuffScanTarget","_activePartyBuffs","_expectedPartyBuffsCount",
    "_anchorJobActive","_activeAnchorJobs","_expectedAnchorJobs","_shortestActivePartyBuffRemaining","PartyBurstCycle", "ActualSchedulerTarget","CurrentBuffScan","ReserveBossContext","_partyBuffFrame","_candidateBuffScan","RefreshDecision"
};
string Members(string file,string prefix,string[] extra,string wrappers) {
    var tree=CSharpSyntaxTree.ParseText(Read(file)).GetRoot();
    var cls=tree.DescendantNodes().OfType<ClassDeclarationSyntax>().First();
    string Extract(string name) {
        var member=cls.Members.SingleOrDefault(m=>m is MethodDeclarationSyntax d&&d.Identifier.Text==name
            ||m is PropertyDeclarationSyntax p&&p.Identifier.Text==name
            ||m is FieldDeclarationSyntax f&&f.Declaration.Variables.Any(v=>v.Identifier.Text==name));
        if(member==null&&new[]{"UpdateInfo","ActualSchedulerTarget","CurrentBuffScan","ReserveBossContext","_partyBuffFrame","_candidateBuffScan","RefreshDecision","_decisionComputedAt","_decisionComputedInCombat","_decisionComputedTarget","_lastPartyBuffScanAt","_lastPartyBuffScanInCombat","_lastPartyBuffScanVersion","_lastPartyBuffScanTarget","_timingComputedAt","_timingComputedTarget","_timingComputedResources","_candidateTimingChoice"}.Contains(name)) return ""; // nominated architecture-specific extraction; other members must exist.
        if (member==null) throw new Exception($"Missing exact production member: {prefix}.{name}");
        // Remove only UI/config attributes from the isolated compilation. No production body edited.
        return member switch {
            MethodDeclarationSyntax m=>m.WithAttributeLists(default).ToString(),
            PropertyDeclarationSyntax p=>p.WithAttributeLists(default).ToString(),
            FieldDeclarationSyntax f=>f.WithAttributeLists(default).ToString(),
            _=>throw new Exception($"Unexpected member shape: {name}")
        };
    }
    var members=string.Join("\n",common.Concat(extra).Distinct().Select(Extract));
    var types=string.Join("\n",tree.DescendantNodes().OfType<MemberDeclarationSyntax>()
        .Where(m=>m is TypeDeclarationSyntax t&&t.Identifier.Text.StartsWith(prefix)
            ||m is EnumDeclarationSyntax e&&e.Identifier.Text.StartsWith(prefix)));
    return $"class {prefix}Fixture:Boundary{{{members}{wrappers}}}\n{types}";
}
string Wrappers(string prefix)=>$@"
    public void Mode(bool automatic)=>SyncPlusBurstPlan=automatic?{prefix}Plan.Automatic:{prefix}Plan.TrustParty;
    public void Observe()=>UpdateDungeonTracker();
    public void Frame(){{if(Enabled)UpdateInfo();}}
    public void TerritoryChanged()=>OnTerritoryChanged();
    public string ReadDecision()=>Decision.Burst.ToString();
    public string CurrentDecisionText()=>Decision.ToString();
    public float? ExpectedIn()=>SecondsUntilExpectedPartyBurst;
    public string EvaluatedDecisionText()=>EvaluateBurstDecision().ToString();
    public string ObservedText()=>string.Join("","", _observedPartyBuffs.Select(x=>x.Name).OrderBy(x=>x));
    public (int Active,int Expected) Overlap=>(_activePartyBuffs,_expectedPartyBuffsCount);
    public void Scan()=>UpdateExpectedPartyBuffs();
    public bool ReadReserve()=>ReserveBurst;
    public string ReadGate()=>EvaluateBurstDecision().Burst.ToString();
    public (bool Boss,bool Bank,bool Completed) DungeonState=>(_dungeon.BossEncounter,_dungeon.BankBurst,_dungeon.BossCompleted);
    public ulong TargetId=>SchedulerTarget?.GameObjectId??0;
    public bool ContextRestored=>_burstCandidateTarget==null&&_candidateDecision==null;
    public bool Probe(IBaseAction action,Func<bool> allowed)=>CandidateAllowsBurst(action,allowed);
";
var sam=Members(rel+"SAM_SyncPlus.cs","SAMSyncPlus",
    ["BurstPayloadWindow","_ikishotenReadyAt","IkishotenHeldFor","_lastObservedPartyBurstAt","_ikishotenWasReady","_anchorWorthyStartedAt","_observedPartyBurstCycle","UpdateInfo"],
    Wrappers("SAMSyncPlus"));
var vpr=Members(rel+"VPR_SyncPlus.cs","VPRSyncPlus",
    ["ReawakenExecutionWindow","_partyCadence","_burstReadyAt","BurstHeldFor","ReawakenReady","_learnedBuffWindows",
    "PlannedBurstWindow","ReawakenPayload","ReawakenCycle","ReawakenAdmission","CandidateFinalKillIn","NormalComboPending",
    "TimingChoice","CalculateTimingChoice","LearnedBurstWindows","NormalComboRemaining","PackageRelease","BuildSnapshot",
    "_timingComputedAt","_timingComputedTarget","_timingComputedResources","_timingChoice","_candidateTimingChoice","_decisionSampleValid","_burstWasReady","_cadenceLastEncounterTime","_cadenceObservedBuffs","UpdateInfo","ObservePartyCadence"],
    Wrappers("VPRSyncPlus")+@"
    public VPRSyncPlusObservedWindow Learned(StatusInfo buff)=>_learnedBuffWindows[buff];
    public VPRSyncPlusBuffWindow[] Forecast()=>LearnedBurstWindows();
    public string LearnedText()=>string.Join("","", _learnedBuffWindows.OrderBy(p=>p.Key.Name).Select(p=>p.Key.Name+"":""+p.Value));
");
var production=shared+sam+vpr;
var actions=Regex.Matches(production,@"\b\w+PvE\b").Select(m=>m.Value).Distinct().ToArray();
var statuses=Regex.Matches(production,@"StatusID\.(\w+)").Select(m=>m.Groups[1].Value).Concat(new[]{"Debuff","OtherDebuff","PartyBuff","OtherPartyBuff"}).Distinct().ToArray();
var boundary=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Boundary.cs.txt"))
    .Replace("// ACTIONS",string.Join('\n',actions.Select(a=>$"public FakeAction {a}=new(ActionID.{a});")));
var source="using System;using System.Linq;using System.Collections.Generic;using System.ComponentModel;enum ActionID{None,"
    +string.Join(',',actions)+"}enum StatusID{"+string.Join(',',statuses)+"}"
    +boundary+production+File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Scenarios.cs.txt"));
var compilation=CSharpCompilation.Create("CandidatePurity",[CSharpSyntaxTree.ParseText(source)],
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p=>MetadataReference.CreateFromFile(p)),
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
using var stream=new MemoryStream();
var result=compilation.Emit(stream);
if(!result.Success){
    File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"candidate-purity-generated.cs"),source);
    foreach(var d in result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)) Console.WriteLine(d);
    return 2;
}
stream.Position=0;
return (int)AssemblyLoadContext.Default.LoadFromStream(stream).GetType("Scenarios")!.GetMethod("Run")!.Invoke(null,null)!;
