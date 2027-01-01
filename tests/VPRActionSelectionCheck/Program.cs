using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
if (!SerpentReadinessCheck.Run(root)) return 1;
if (args.Contains("--serpent-readiness-only")) return 0;
var sourceIndex = Array.IndexOf(args, "--source-directory");
if (sourceIndex >= 0 && sourceIndex + 1 >= args.Length) throw new ArgumentException("--source-directory requires a directory containing VPR_Reborn.cs and VPR_SyncPlus.cs");
var sourceDirectory = sourceIndex >= 0 ? Path.GetFullPath(args[sourceIndex + 1]) : args.Contains("--before") ? Path.Combine(root, "artifacts/elite-intent-20261017/before") : null;
string SourcePath(string file) => sourceDirectory == null ? Path.Combine(root, file) : Path.Combine(sourceDirectory, Path.GetFileName(file));
string Read(string file) => File.ReadAllText(SourcePath(file));
// Snapshots from before the shared tracker have these in the rotation itself; newer ones do not.
string[] SharedHelpers = ["FindDebuffCarrier", "IsPartyBuffActive", "PartyBuffRemaining"];
string Members(string file, params string[] names)
{
    var syntax = CSharpSyntaxTree.ParseText(Read(file)).GetRoot();
    return string.Join("\n", names.Select(name => {
        var member = syntax.DescendantNodes().OfType<ClassDeclarationSyntax>().First().Members
            .SingleOrDefault(m => m is MethodDeclarationSyntax d && d.Identifier.Text == name || m is PropertyDeclarationSyntax p && p.Identifier.Text == name || m is FieldDeclarationSyntax f && f.Declaration.Variables.Any(v => v.Identifier.Text == name));
        return member?.ToString() ?? (name is "_followupHeldThisSelection" or "SelectGcdWithoutPendingHold" or "ActualSchedulerTarget" or "CurrentBuffScan" or "_partyBuffFrame" or "_candidateBuffScan" or "_candidateTimingChoice" or "RefreshDecision" or "_dungeon" or "PartyBurstActive" or "FullPartyBurstActive" or "SchedulerTarget" ? "" : SharedHelpers.Contains(name) || sourceDirectory != null && new[] { "UpdateInfo", "ObservePartyCadence", "SpendFuryBeforeFreeReawaken", "TryUseReawaken", "TryUseUncoiledFury", "CandidateAllowsBurst", "EvaluateBurstDecision", "BuildSnapshot", "ShouldUseSelectedBurstMedicine", "ShouldUseOpenerBurstMedicine" }.Contains(name) ? "" : throw new Exception("Missing production member " + name));
    }));
}
const string dir = "RotationSolver/RebornRotations/Melee/";
const string rebornPath = "RotationSolver/Rotations/Melee/Viper/VPR_Reborn.cs";
foreach (var file in new[] { rebornPath, dir + "VPR_SyncPlus.cs" }) Console.WriteLine(Path.GetFileName(file) + " SHA256 " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(SourcePath(file)))));
var production = "class Reborn : Boundary {" + Members(rebornPath, "GeneralGCD", "_followupHeldThisSelection", "SelectGcdWithoutPendingHold", "AttackAbility", "TryUseViceCombo", "AllowSerpentsIre", "AllowReawaken", "AllowViceCombo", "AllowUncoiledFury", "PreferUncoiledFury", "SpendFuryBeforeFreeReawaken", "TryUseReawaken", "TryUseUncoiledFury") + "}\n"
    + "class Sync : Reborn {" + Members(dir + "VPR_SyncPlus.cs", "AllowReawaken", "PackageRelease", "TimingChoice", "CalculateTimingChoice", "ReawakenAdmission", "ReawakenPayload", "ReawakenCycle", "CandidateFinalKillIn", "LearnedBurstWindows", "NormalComboRemaining", "NormalComboPending", "EarnedIreCoilLoss", "EarnedIreCoilLossAt", "EarnedViceCoilLoss", "PrioritizeEarnedGenerator", "ReserveWeaveForIre", "ViceReserveForIre", "HoldFuryForIre", "HoldViceForIre", "IreDueWithin", "ShouldUseIreWhileAway", "GeneralAbility", "ShouldDelayIreToken", "AllowSerpentsIre", "ShouldUseSerpentsIre", "AttackAbility", "TryUseViceCombo", "ShouldUseReawaken", "TargetDying", "TargetEndsBeforeBurstPayload", "IsCurrentTargetBoss", "PlannedBurstWindow", "AllowViceCombo", "AllowUncoiledFury", "PreferUncoiledFury", "SpendFuryBeforeFreeReawaken", "UpdateExpectedPartyBuffs", "FindDebuffCarrier", "IsPartyBuffActive", "PartyBuffRemaining", "IsAnchorWorthy", "TryUseReawaken", "TryUseUncoiledFury", "CandidateAllowsBurst", "EvaluateBurstDecision", "BuildSnapshot", "Decision", "ShouldCommitPersonalBurst", "ShouldHoldFlexibleResources", "GeneralGCD", "UpdateInfo", "ObservePartyCadence", "UpdateBurstTracker", "ResetPartyBurstAnchor", "SecondsInPartyBurst", "BurstHeldFor", "EmergencyAbility", "ShouldUseSelectedBurstMedicine", "ShouldUseOpenerBurstMedicine", "AllowBurstMedicine", "ActualSchedulerTarget","SchedulerTarget","CurrentBuffScan","_partyBuffFrame","_candidateBuffScan","_candidateTimingChoice","RefreshDecision","_dungeon","PartyBurstActive","FullPartyBurstActive") + "}\n";
var tree = CSharpSyntaxTree.ParseText(Read(dir + "VPR_SyncPlus.cs")).GetRoot();
production += string.Join('\n', tree.DescendantNodes().OfType<MemberDeclarationSyntax>().Where(m => m is TypeDeclarationSyntax t && t.Identifier.Text.StartsWith("VPRSyncPlus") || m is EnumDeclarationSyntax e && e.Identifier.Text.StartsWith("VPRSyncPlus")).Select(m => m.ToString()));
production += File.ReadAllText(Path.Combine(root, "RotationSolver/Engine/Helpers/WeaveBudget.cs")).Replace("namespace RotationSolver.Engine.Helpers;", "");
var weaveProperty = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "RotationSolver/Engine/State/DataCenter.cs"))).GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.Text == "NonUtilityWeaveBlocked").ToString();
var hasCadence = production.Contains("record struct VPRSyncPlusCadence");
if (!hasCadence) production += "readonly record struct VPRSyncPlusCadence(float StableAt,float CandidateAt,float LastOnsetAt,int Cycle){ public static VPRSyncPlusCadence Empty=>new(-1,-1,-1,0); public bool IsDisputed=>false; }";
// Newer snapshots share the raid buff scan with the other Sync rotations. A --source-directory
// for one of those needs its SyncTracking.cs alongside the VPR files.
if (Read(dir + "VPR_SyncPlus.cs").Contains("SyncPartyBuffs"))
    production += string.Join('\n', CSharpSyntaxTree.ParseText(Read("RotationSolver/RebornRotations/Shared/SyncTracking.cs")).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>());
var actions = Regex.Matches(production, @"\b\w+PvE\b").Select(m => m.Value).Distinct().ToArray();
var statuses = Regex.Matches(production, @"StatusID\.(\w+)").Select(m => m.Groups[1].Value).Append("Debuff").Append("Buff").Append("Buff2").Distinct();
var source = "using System; using System.Linq; using System.Collections.Generic; using System.ComponentModel;\n"
    + "enum ActionID{None," + string.Join(',', actions) + "} enum StatusID{" + string.Join(',', statuses) + "}\n"
    + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Boundary.cs.txt")).Replace("/* WEAVE_PROPERTY */", weaveProperty).Replace("// HAS CADENCE", "public static bool HasCadenceContract = "+(hasCadence?"true":"false")+";").Replace("// ACTIONS", string.Join('\n', actions.Select(a => $"public FakeAction {a}=new(ActionID.{a});")))
    + production + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios.cs.txt"));
var compilation = CSharpCompilation.Create("VprSelection", [CSharpSyntaxTree.ParseText(source)],
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
using var stream = new MemoryStream();
var result = compilation.Emit(stream);
if (!result.Success) { File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"generated.cs"),source); foreach(var d in result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)) Console.Error.WriteLine(d); return 2; }
stream.Position=0;
return (int)AssemblyLoadContext.Default.LoadFromStream(stream).GetType("Scenarios")!.GetMethod("Run")!.Invoke(null,null)!;
