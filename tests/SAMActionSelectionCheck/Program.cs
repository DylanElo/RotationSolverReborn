using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
var horizonDiagnostic=args.Contains("--sam-horizon-diagnostic");
var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
var source=File.ReadAllText(Path.Combine(root,"RotationSolver/RebornRotations/Melee/SAM_SyncPlus.cs"));
var tree=CSharpSyntaxTree.ParseText(source).GetRoot();
var cls=tree.DescendantNodes().OfType<ClassDeclarationSyntax>().First();
var names=new[]{"ShouldCommitPersonalBurst","ShouldHoldFlexibleResources","SchedulerTarget","GeneralGCD","CanUseReadyAction","AllowHiganbana","AllowIaijutsu","AllowOgiNamikiri","ShouldSpendPayload","ShouldDumpKenkiBeforeDowntime","CycleState","DamageBuffCovers","TargetDying","TargetEndsBeforeBurstPayload","IsCurrentTargetBoss","UpdateExpectedPartyBuffs","Decision","EvaluateBurstDecision","CandidateAllowsBurst","TryUseHiganbana"};
var members=string.Join("\n",cls.Members.Where(m=>m is MethodDeclarationSyntax d&&names.Contains(d.Identifier.Text)||m is PropertyDeclarationSyntax pr&&names.Contains(pr.Identifier.Text)));
var types=string.Join("\n",tree.DescendantNodes().OfType<MemberDeclarationSyntax>().Where(m=>m is TypeDeclarationSyntax t&&t.Identifier.Text.StartsWith("SAMSyncPlus")||m is EnumDeclarationSyntax e&&e.Identifier.Text.StartsWith("SAMSyncPlus")));
var cycle=File.ReadAllText(Path.Combine(root,"RotationSolver/RebornRotations/Melee/SAMSyncCycle.cs")).Replace("namespace RotationSolver.RebornRotations.Melee;","");
// The raid buff scan the rotation shares with the other Sync rotations.
var shared=string.Join("\n",CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"RotationSolver/RebornRotations/Shared/SyncTracking.cs"))).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>());
// The combo fallback has its own class so the selection scenarios above keep their stubbed CycleCombo.
var combo=cls.Members.OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.Text=="CycleCombo").ToString();
// Extract the two upstream AoE changes from the actual inherited base GCD method.
var reborn=File.ReadAllText(Path.Combine(root,"RotationSolver/Rotations/Melee/Samurai/SAM_Reborn.cs"));
var baseGcd=CSharpSyntaxTree.ParseText(reborn).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
    .Single(m=>m.Identifier.Text=="GeneralGCD");
var baseBranches=baseGcd.Body!.Statements.OfType<IfStatementSyntax>().ToArray();
var transition=baseBranches.Single(i=>i.Condition.ToString()=="NumberOfHostilesInRange >= 3");
var recovery=baseBranches.Single(i=>i.Condition.ToString()=="!HasFugetsuAndFuka"
    && i.Statement.DescendantTokens().Any(t=>t.ValueText=="MangetsuPvE")
    && i.Statement.DescendantTokens().Any(t=>t.ValueText=="OkaPvE"));
var baseAoe=transition.ToString()+"\n"+recovery.ToString();
var actions=Regex.Matches(members+combo+baseAoe,@"\b\w+PvE\b").Select(m=>m.Value).Distinct().ToArray();
var statuses=Regex.Matches(members,@"StatusID\.(\w+)").Select(m=>m.Groups[1].Value).Append("Debuff").Append("Buff").Append("Tendo").Append("Tsubamegaeshi_4218").Distinct();
var boundary=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Boundary.cs.txt")).Replace("// ACTIONS",string.Join('\n',actions.Select(a=>$"public FakeAction {a}=new(ActionID.{a});"))).Replace("// COMBOACTIONS",string.Join('\n',actions.Select(a=>$"public FakeAction {a}=new(ActionID.{a});")));
var assembled="using System;using System.Linq;using System.Collections.Generic;using System.ComponentModel;enum ActionID{None,"+string.Join(',',actions)+"}enum StatusID{"+string.Join(',',statuses)+"}"+boundary+"class Sync:Boundary{"+members+"}class Combo:ComboBoundary{"+combo+"}"+types+shared+cycle+File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Scenarios.cs.txt"))
    +"enum STtoAOEStrategy { Hagakure, Setsugekka } class BaseAoe:Sync { public STtoAOEStrategy STtoAOE; public bool HasFugetsu=true,HasFuka=true,HasGetsu,HasKa; protected override bool GeneralGCD(out IAction? act) {"
    +baseAoe+" act=null;return false; } }"+File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"BaseAoeScenarios.cs.txt"));
if(horizonDiagnostic)assembled+=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"HorizonScenarios.cs.txt"));
var compilation=CSharpCompilation.Create("SamSelection",[CSharpSyntaxTree.ParseText(assembled)],((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p=>MetadataReference.CreateFromFile(p)),new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
using var stream=new MemoryStream();var result=compilation.Emit(stream);
if(!result.Success){foreach(var d in result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error))Console.WriteLine(d);File.WriteAllText(Path.Combine(Path.GetTempPath(),"sam-selection-generated.cs"),assembled);return 2;}
stream.Position=0;var assembly=AssemblyLoadContext.Default.LoadFromStream(stream);var coreResult=(int)assembly.GetType("Scenarios")!.GetMethod("Run")!.Invoke(null,null)!;
var aoeResult=(int)assembly.GetType("BaseAoeScenarios")!.GetMethod("Run")!.Invoke(null,null)!;
var hagakureResult=(int)assembly.GetType("HagakureRecoveryScenarios")!.GetMethod("Run")!.Invoke(null,null)!;
var horizonResult=horizonDiagnostic?(int)assembly.GetType("HorizonScenarios")!.GetMethod("Run")!.Invoke(null,null)!:0;
return coreResult==0&&aoeResult==0&&hagakureResult==0&&horizonResult==0?0:1;
