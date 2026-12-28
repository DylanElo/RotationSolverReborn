using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
string Read(string path) {
 if(args.Length==2 && args[0]=="--baseline-ref") {
  var p=Process.Start(new ProcessStartInfo("git"){WorkingDirectory=root,RedirectStandardOutput=true,ArgumentList={"show",args[1]+":"+path}})!;
  var value=p.StandardOutput.ReadToEnd();p.WaitForExit();if(p.ExitCode!=0)throw new Exception("git show failed");return value;
 }
 return File.ReadAllText(Path.Combine(root,path));
}
var objectText=Read("RotationSolver/Engine/Helpers/ObjectHelper.cs");
var prioObjectText=Read("RotationSolver/Engine/Helpers/ObjectHelper.PriorityAndImmunity.cs");
var targetText=Read("RotationSolver/Engine/Actions/ActionTargetInfo.cs");
var targetFilterText=Read("RotationSolver/Engine/Actions/ActionTargetInfo.Filtering.cs");
var targetResultText=Read("RotationSolver/Engine/Actions/ActionTargetInfo.Result.cs");
var objects=CSharpSyntaxTree.ParseText(objectText).GetRoot();
var prioObjects=CSharpSyntaxTree.ParseText(prioObjectText).GetRoot();
var targets=CSharpSyntaxTree.ParseText(targetText).GetRoot();
var targetFilters=CSharpSyntaxTree.ParseText(targetFilterText).GetRoot();
var targetResults=CSharpSyntaxTree.ParseText(targetResultText).GetRoot();
string Method(SyntaxNode rootNode, string name)=>string.Join("\n",rootNode.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m=>m.Identifier.Text==name).Select(m=>m.ToString()));
var prioFields=string.Join("\n",prioObjects.DescendantNodes().OfType<FieldDeclarationSyntax>().Where(f=>f.Declaration.Variables.Any(v=>v.Identifier.Text is "TopPriorityTtlMs" or "_topPriorityCache" or "TimedTreasureMobs" || v.Identifier.Text.StartsWith("FRUCrystal"))));
var priority=Method(prioObjects,"IsTopPriorityHostile")+Method(prioObjects,"IsTopPriorityHostileCore")+Method(prioObjects,"GetTimedTreasureMobIndex")+Method(prioObjects,"GetTopPriorityOrder")+Method(objects,"TryIsMatch")+Method(objects,"IsAttackable");
var helperText=Read("RotationSolver/Engine/Helpers/TargetHelper.cs");
var validity=CSharpSyntaxTree.ParseText(helperText).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.Text=="ValidityCheck").ToString().Replace("private static bool","public static bool");
var crystal=prioObjects.DescendantNodes().OfType<MethodDeclarationSyntax>().SingleOrDefault(m=>m.Identifier.Text=="IsFRUCrystalPriority");
var methods=string.Join("\n",new[]{"FindHostile","FindHostileRaw"}.Select(name=>targetFilters.DescendantNodes().OfType<LocalFunctionStatementSyntax>().Single(m=>m.Identifier.Text==name).ToString()));
var production="static class TargetHelper {"+validity+"} static partial class ObjectHelper {"+prioFields+priority+crystal+"}\nenum TargetType{Big}\nstatic partial class ObjectHelper { internal static bool IsCrucibleThirdBoardPriority(this IBattleChara b)=>false; internal static bool IsTopPriorityNamedHostile(this IBattleChara b)=>false; }\nstatic class Selector { static TargetType ToTargetType(TargetingType t)=>TargetType.Big; static bool IsSortType(TargetType t)=>false; static IBattleChara? PickByTargeting(IEnumerable<IBattleChara> c, TargetType t)=>c.FirstOrDefault(); public static IBattleChara? Pick(IEnumerable<IBattleChara>? battleChara, TargetingType? commandTargeting=null) {var effectiveType=TargetType.Big; return FindHostile();"+methods+"}}\n";
var availability=targets.DescendantNodes().OfType<MethodDeclarationSyntax>().SingleOrDefault(m=>m.Identifier.Text=="CheckTargetAvailability");
if(availability!=null) {
 var candidates=targets.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.Text=="GetCanTargets");
 var candidateGuard=candidates.DescendantNodes().OfType<IfStatementSyntax>().SingleOrDefault(s=>s.Condition.ToString().Contains("!CheckTargetAvailability(target)"));
 if(candidateGuard==null || !candidateGuard.Statement.DescendantNodesAndSelf().OfType<ContinueStatementSyntax>().Any()) throw new Exception("Native availability must reject the candidate before ranking");
 var findTarget=targetResults.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.Text=="FindTarget");
 var calls=findTarget.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
 var getCandidates=calls.Single(c=>c.Expression.ToString()=="GetCanTargets");
 var rank=calls.Single(c=>c.Expression.ToString()=="GetMostCanTargetObjects");
 if(getCandidates.SpanStart>=rank.SpanStart) throw new Exception("Native availability must run before target priority selection");
 var command=targetResults.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.Text=="FindCommandObjectTarget");
 if(command.ToString().Contains("CheckTargetAvailability")) throw new Exception("Explicit object commands must preserve their target intent");
 var policyText=Read("RotationSolver/Engine/Helpers/TargetAvailability.cs");
 var policy=CSharpSyntaxTree.ParseText(policyText).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.Text=="CanTarget");
 production+="static class TargetAvailability {"+policy+"}\nclass NativeAvailability { readonly FakeAction action; bool IsTargetFriendly=>action.Setting.IsFriendly; public NativeAvailability(ActionID id,bool friendly=false) { action=new FakeAction {AdjustedID=(uint)id,Setting=new FakeSetting{IsFriendly=friendly}};} "+availability.ToString().Replace("private readonly bool","public bool")+"}\n";
 Console.WriteLine("SOURCE TargetAvailability "+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(policyText))));
 Console.WriteLine("Native availability binding: 3 source checks passed (candidate rejection, before ranking, command bypass).");
}
Console.WriteLine("SOURCE ObjectHelper "+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(objectText))));
Console.WriteLine("SOURCE TargetHelper "+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(helperText))));
Console.WriteLine("SOURCE ActionTargetInfo "+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(targetText))));
var generated=(availability!=null?"#define TARGET_AVAILABILITY\n":"")+"using System; using System.Linq; using System.Collections.Generic; using System.Numerics; using System.Text.RegularExpressions;\n"+File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Boundary.cs.txt"))+production+File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Scenarios.cs.txt"));
var compilation=CSharpCompilation.Create("TargetDecisions",[CSharpSyntaxTree.ParseText(generated)],((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p=>MetadataReference.CreateFromFile(p)),new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,allowUnsafe:true));
using var stream=new MemoryStream();var result=compilation.Emit(stream);
if(!result.Success){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"generated.cs"),generated);foreach(var d in result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error))Console.Error.WriteLine(d);return 2;}
stream.Position=0;var assembly=AssemblyLoadContext.Default.LoadFromStream(stream);return (int)assembly.GetType("Scenarios")!.GetMethod("Run")!.Invoke(null,null)!;
