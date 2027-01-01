using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
if (!args.Contains("--fixtures") || !args.Contains("--output")) throw new ArgumentException("--fixtures and --output are required; use --source-directory for the preserved baseline");
var sourceIndex = Array.IndexOf(args, "--source-directory");
if (sourceIndex >= 0 && sourceIndex + 1 >= args.Length) throw new ArgumentException("--source-directory requires a directory containing VPR_Reborn.cs and VPR_SyncPlus.cs");
var sourceDirectory = sourceIndex >= 0 ? Path.GetFullPath(args[sourceIndex + 1]) : null;
string SourcePath(string file) => sourceDirectory == null ? Path.Combine(root, file) : Path.Combine(sourceDirectory, Path.GetFileName(file));
string Read(string file) => File.ReadAllText(SourcePath(file));
string Members(string file, params string[] names)
{
    var syntax = CSharpSyntaxTree.ParseText(Read(file)).GetRoot();
    return string.Join("\n", names.Select(name => {
        var member = syntax.DescendantNodes().OfType<ClassDeclarationSyntax>().First().Members
            .SingleOrDefault(m => m is MethodDeclarationSyntax d && d.Identifier.Text == name || m is PropertyDeclarationSyntax p && p.Identifier.Text == name || m is FieldDeclarationSyntax f && f.Declaration.Variables.Any(v => v.Identifier.Text == name));
        return member?.ToString() ?? (name is "_followupHeldThisSelection" or "SelectGcdWithoutPendingHold" ? "" : new[] { "UpdateInfo", "ObservePartyCadence", "FindDebuffCarrier", "IsPartyBuffActive", "PartyBuffRemaining", "PackageRelease", "AllocateBeforeFree", "AllocateViceBeforeFree", "TimingChoice", "ReawakenPayload", "ReawakenCycle", "CandidateFinalKillIn", "LearnedBurstWindows", "NormalComboRemaining", "EarnedIreCoilLoss", "EarnedViceCoilLoss", "PrioritizeEarnedGenerator", "CalculateTimingChoice", "ReawakenAdmission", "TryUseViceCombo", "AttackAbility", "NormalComboPending", "EarnedIreCoilLossAt", "BuildSnapshot", "ReserveWeaveForIre", "ShouldDelayIreToken", "ViceReserveForIre", "ShouldUseOpenerBurstMedicine", "HoldFuryForIre", "HoldViceForIre", "IreDueWithin", "ShouldUseIreWhileAway", "GeneralAbility" }.Contains(name) ? "" : throw new Exception("Missing production member " + name));
    }));
}
const string dir = "RotationSolver/RebornRotations/Melee/";
const string rebornPath = "RotationSolver/Rotations/Melee/Viper/VPR_Reborn.cs";
const string nativeFile = "RotationSolver/Rotations/Melee/Viper/ViperRotation.cs";
var nativeSyntax = CSharpSyntaxTree.ParseText(Read(nativeFile)).GetRoot();
var finalKill = CSharpSyntaxTree.ParseText(Read("RotationSolver/Rotations/Core/CustomRotation_BMRTimeline.cs")).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.Text=="FinalKill").ToString().Replace("internal static float FinalKill(","public static float ReplayFinalKill(");
string NativeCheck(string action) {
    var method = nativeSyntax.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.Text=="Modify"+action);
    var lambda = method.DescendantNodes().OfType<AssignmentExpressionSyntax>().Single(a=>a.Left.ToString()=="setting.ActionCheck").Right as ParenthesizedLambdaExpressionSyntax;
    return "public bool Replay"+action+"Check()=>"+lambda!.ExpressionBody!.ToString()+";";
}
var fingerprints = new[]{rebornPath,dir+"VPR_SyncPlus.cs",nativeFile,"RotationSolver/Rotations/Core/CustomRotation_BMRTimeline.cs"}
    .Concat(Read(dir+"VPR_SyncPlus.cs").Contains("SyncPartyBuffs") ? ["RotationSolver/RebornRotations/Shared/SyncTracking.cs"] : Array.Empty<string>()).ToDictionary(p=>Path.GetFileName(p)!,p=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(SourcePath(p)))));
foreach(var pair in fingerprints) Console.WriteLine(pair.Key+" SHA256 "+pair.Value);
var hasProjection = Read(dir + "VPR_SyncPlus.cs").Contains("SyncPartyBuffFrame");
// The archived replay has a fixed raid/non-dungeon and synchronization boundary.
// Import the new projection/mutable observation family as a unit; none of these
// members are optional for a source snapshot which declares that contract.
var observationMembers = hasProjection ? Members(dir + "VPR_SyncPlus.cs",
    "ActualSchedulerTarget", "SchedulerTarget", "CurrentBuffScan", "PartyBurstActive", "FullPartyBurstActive",
    "_partyBuffFrame", "_candidateBuffScan", "_candidateTimingChoice", "RefreshDecision",
    "_dungeon", "UpdateDungeonTracker", "AutomaticDungeon", "ProtectNextDungeonBossBurst", "ReserveBossContext", "ReserveBurst") : "";
var production = "class Reborn : Boundary {" + Members(rebornPath, "GeneralGCD", "_followupHeldThisSelection", "SelectGcdWithoutPendingHold", "AllowReawaken", "AllowViceCombo", "AllowUncoiledFury", "PreferUncoiledFury", "SpendFuryBeforeFreeReawaken", "TryUseReawaken", "TryUseUncoiledFury", "AllowSerpentsIre", "AttackAbility", "EmergencyAbility", "TryUseViceCombo") + "}\n"
    + "class Sync : Reborn {" + Members(dir + "VPR_SyncPlus.cs", "AllowReawaken", "PackageRelease", "AllocateBeforeFree", "AllocateViceBeforeFree", "ShouldUseReawaken", "TargetDying", "TargetEndsBeforeBurstPayload", "IsCurrentTargetBoss", "PlannedBurstWindow", "AllowViceCombo", "AllowUncoiledFury", "PreferUncoiledFury", "SpendFuryBeforeFreeReawaken", "HoldFuryForIre", "HoldViceForIre", "IreDueWithin", "ShouldUseIreWhileAway", "GeneralAbility", "UpdateExpectedPartyBuffs", "FindDebuffCarrier", "IsPartyBuffActive", "PartyBuffRemaining", "IsAnchorWorthy", "TryUseReawaken", "TryUseUncoiledFury", "CandidateAllowsBurst", "EvaluateBurstDecision", "Decision", "ShouldCommitPersonalBurst", "ShouldHoldFlexibleResources", "GeneralGCD", "UpdateInfo", "ObservePartyCadence", "UpdateBurstTracker", "ResetPartyBurstAnchor", "SecondsInPartyBurst", "BurstHeldFor", "EmergencyAbility", "ShouldUseSelectedBurstMedicine", "ShouldUseOpenerBurstMedicine", "AllowBurstMedicine", "AllowSerpentsIre", "ShouldUseSerpentsIre", "FinishNormalCombo", "SecondsUntilExpectedPartyBurst", "ReawakenReady", "TimingChoice", "ReawakenPayload", "ReawakenCycle", "CandidateFinalKillIn", "LearnedBurstWindows", "NormalComboRemaining", "EarnedIreCoilLoss", "EarnedViceCoilLoss", "PrioritizeEarnedGenerator", "CalculateTimingChoice", "ReawakenAdmission", "TryUseViceCombo", "AttackAbility", "NormalComboPending", "EarnedIreCoilLossAt", "BuildSnapshot", "ReserveWeaveForIre", "ShouldDelayIreToken", "ViceReserveForIre") + observationMembers + "}\n";
var tree = CSharpSyntaxTree.ParseText(Read(dir + "VPR_SyncPlus.cs")).GetRoot();
production += string.Join('\n', tree.DescendantNodes().OfType<MemberDeclarationSyntax>().Where(m => m is TypeDeclarationSyntax t && t.Identifier.Text.StartsWith("VPRSyncPlus") || m is EnumDeclarationSyntax e && e.Identifier.Text.StartsWith("VPRSyncPlus")).Select(m => m.ToString()));
if (!production.Contains("VPRSyncPlusObservedWindow")) production += "readonly record struct VPRSyncPlusObservedWindow(float Start,float Duration,ulong Target);";
if (!production.Contains("VPRSyncPlusTimingChoice")) production += "readonly record struct VPRSyncPlusTimingChoice(bool Advance,int Count,bool FuryBefore);";
var hasCadence = production.Contains("record struct VPRSyncPlusCadence");
if (!hasCadence) production += "readonly record struct VPRSyncPlusCadence(float StableAt,float CandidateAt,float LastOnsetAt,int Cycle){ public static VPRSyncPlusCadence Empty=>new(-1,-1,-1,0); public bool IsDisputed=>false; }";
// Newer snapshots share the raid buff scan with the other Sync rotations. A --source-directory
// for one of those needs its SyncTracking.cs alongside the VPR files.
if (Read(dir + "VPR_SyncPlus.cs").Contains("SyncPartyBuffs"))
    production += string.Join('\n', CSharpSyntaxTree.ParseText(Read("RotationSolver/RebornRotations/Shared/SyncTracking.cs")).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>());
var actions = Regex.Matches(production, @"\b\w+PvE\b").Select(m => m.Value).Distinct().ToArray();
var statuses = Regex.Matches(production, @"StatusID\.(\w+)").Select(m => m.Groups[1].Value).Append("Debuff").Append("Buff").Concat(Enumerable.Range(0,20).Select(i=>"External"+i)).Distinct();
var source = "using System; using System.Linq; using System.Collections.Generic; using System.ComponentModel; using System.Text.Json; using System.IO;\n"
    + "enum ActionID{None," + string.Join(',', actions) + "} enum StatusID{" + string.Join(',', statuses) + "}\n"
    + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Boundary.cs.txt")).Replace("// NATIVE CHECKS",NativeCheck("VicewinderPvE")+NativeCheck("SerpentsIrePvE")+finalKill).Replace("// HAS CADENCE", "public static bool HasCadenceContract = "+(hasCadence?"true":"false")+"; public static bool HasProjectionContract = "+(hasProjection?"true":"false")+";").Replace("// ACTIONS", string.Join('\n', actions.Select(a => $"public FakeAction {a}=new(ActionID.{a});")))
    + production + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios.cs.txt"));
var compilation = CSharpCompilation.Create("VprSelection", [CSharpSyntaxTree.ParseText(source)],
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
using var stream = new MemoryStream();
var result = compilation.Emit(stream);
if (!result.Success) { File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"generated.cs"),source); foreach(var d in result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)) Console.Error.WriteLine(d); return 2; }
stream.Position=0;
var exitCode=(int)AssemblyLoadContext.Default.LoadFromStream(stream).GetType("Scenarios")!.GetMethod("Run")!.Invoke(null,[args])!;
File.WriteAllText(Path.Combine(args[Array.IndexOf(args,"--output")+1],"source-hashes.json"),System.Text.Json.JsonSerializer.Serialize(fingerprints,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
return exitCode;
