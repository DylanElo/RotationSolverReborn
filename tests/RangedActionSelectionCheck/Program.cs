using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Receipt labels are stable data, not localized UI. Keep numeric interpolation invariant
// across Windows/Linux and thread/host locales (including a non-English test host).
var hostCulture = CultureInfo.CurrentCulture.Name;
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
Console.WriteLine($"LABEL_CULTURE host={hostCulture} canonical=Invariant");
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
string? baseline = args.Length == 2 && args[0] == "--baseline-ref" ? args[1] : null;
string SourceReceipt(string path, string source)
{
    // Normalize checkout line endings, not source tokens. Bind actual extracted source and the
    // actual copied fixture text consumed by the compiler, rather than only method labels.
    var normalized = source.Replace("\r\n", "\n");
    Console.WriteLine($"SOURCE_FILE {path} {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))}");
    return source;
}
string ReadPath(string path)
{
    if (baseline == null) return SourceReceipt(path, File.ReadAllText(Path.Combine(root, path)));
    var p = Process.Start(new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, ArgumentList = { "show", baseline + ":" + path } })!;
    var source = p.StandardOutput.ReadToEnd(); p.WaitForExit();
    if (p.ExitCode != 0) throw new Exception("git show failed");
    return SourceReceipt(path, source);
}
string Read(string file) => ReadPath("RotationSolver/RebornRotations/Ranged/" + file + ".cs");
// Reads a Reborn class together with the fork's own members in its .Fork.cs file, which older baselines do not have.
SyntaxNode Reborn(string path, string name, string suffix = ".Fork.cs")
{
    var main = CSharpSyntaxTree.ParseText(ReadPath(path + ".cs")).GetRoot();
    var cls = main.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == name);
    if (!cls.Modifiers.Any(SyntaxKind.PartialKeyword)) return main;
    var fork = CSharpSyntaxTree.ParseText(ReadPath(path + suffix)).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
    return main.ReplaceNode(cls, cls.AddMembers(fork.Members.ToArray()));
}
var brd = Reborn("RotationSolver/Rotations/Ranged/Bard/BRD_Reborn", "BRD_Reborn");
var mch = Reborn("RotationSolver/Rotations/Ranged/Machinist/MCH_Reborn", "MCH_Reborn");
var sync = Reborn("RotationSolver/RebornRotations/Ranged/MCH_SyncPlus", "MCH_SyncPlus", ".Fru.cs");
var bardBase = CSharpSyntaxTree.ParseText(ReadPath("RotationSolver/Rotations/Ranged/Bard/BardRotation.cs")).GetRoot();
string Members(SyntaxNode source, string owner, params string[] names)
{
    var cls = source.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == owner);
    return string.Join("\n", names.Select(name =>
    {
        var member = cls.Members.SingleOrDefault(m => m is MethodDeclarationSyntax d && d.Identifier.Text == name || m is PropertyDeclarationSyntax p && p.Identifier.Text == name);
        if (member == null && baseline != null && name is "WantsApexArrow" or "ApexPayloadAdmits" or "TryApplyDoT" or "CanUseDoT" or "ShouldReserveP4BurstWeave" or "ShouldReserveSongWeave" or "ReserveFruSongWeave" or "TargetLivesForDoT" or "HoldReassembleForChainSawCleave" or "CountCodas" or "TrackDotSnapshot" or "ObservedDotTimer" or "BurstEndRefreshPaysOn" or "BurstEndRefreshPaysForPair" or "FullMetalFieldWithoutWildfire" or "CanPrepareBarrelBeforeDowntime" or "HoldQueenForWildfireWeave") return "";
        if (member == null) throw new Exception($"Required production method missing: {owner}.{name}");
        var body = member.ToString();
        Console.WriteLine($"SOURCE {owner}.{name} {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)))[..12]}");
        return body;
    }));
}
string Whole(SyntaxNode source, string name) => source.DescendantNodes().OfType<TypeDeclarationSyntax>().Single(c => c.Identifier.Text == name).ToString();
var brdConstants = string.Join('\n', brd.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "BRD_Reborn")
    .Members.OfType<FieldDeclarationSyntax>().Where(f => f.Modifiers.Any(SyntaxKind.ConstKeyword)).Select(f => f.ToString()));
var nativeBardActions = new[] { "StraightShotPvE", "RefulgentArrowPvE", "WideVolleyPvE", "ShadowbitePvE", "BurstShotPvE", "HeavyShotPvE", "LadonsbitePvE", "QuickNockPvE", "StormbitePvE", "CausticBitePvE", "WindbitePvE", "VenomousBitePvE" };
var nativeBard = "class NativeBardDefaults {" + Members(bardBase, "BardRotation", nativeBardActions.Select(a => "Modify" + a).ToArray()).Replace("static partial void", "static void")
    + " public static void Apply(FakeAction a) { var s=a.Setting; switch(a.ID){"
    + string.Join("", nativeBardActions.Select(a => $"case ActionID.{a}: Modify{a}(ref s); break;"))
    + "} a.Setting=s; if(s.CreateConfig!=null)a.Config=s.CreateConfig(); } }\n";
var dotReadiness = brd.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(p => p.Identifier.Text == "DotsReadyForBurst")
    ? Members(brd, "BRD_Reborn", "DotsReadyForBurst") : "";
// Test the actual property separately so the other scenarios can retain explicit fixture burst states.
var production = nativeBard + "class BrdQuestStatus : Boundary {" + Members(brd, "BRD_Reborn", "InBurstStatus") + " public bool ReadBurst()=>InBurstStatus; }\n"
    + "class Brd : Boundary {" + brdConstants + dotReadiness + Members(brd, "BRD_Reborn", "GeneralGCD", "EmergencyAbility", "AttackAbility", "FinalKillDump", "BurstBuffEndsWithin", "ChargesCapInDowntime", "BurstEndsNextGcd", "ShouldReserveP4BurstWeave", "ShouldReserveSongWeave", "ReserveFruSongWeave", "TwoStackPPBeforeEmpyreal", "CanUseApexArrow", "WantsApexArrow", "ApexPayloadAdmits", "TryApplyDoT", "CanUseDoT", "DoTPaysOff", "TargetLivesForDoT", "BurstEndRefreshPays", "DotSnapshotOn", "TrackDotSnapshots", "NextDotSnapshot", "DotRefreshed", "ObservedDotTimer", "TrackDotSnapshot", "BurstEndRefreshPaysOn", "BurstEndRefreshPaysForPair", "BuffSnapshotOn", "FinaleWeight", "CountCodas") + "}\n"
    + "class Mch : Boundary {" + Members(mch, "MCH_Reborn", "GeneralGCD", "AttackAbility", "HoldReassembleForChainSawCleave", "FullMetalFieldWithoutWildfire", "CanPrepareBarrelBeforeDowntime", "HoldQueenForWildfireWeave") + "}\n"
    + "class Sync : Mch {" + string.Join(" ", sync.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "MCH_SyncPlus").Members.OfType<FieldDeclarationSyntax>().Where(f => f.Modifiers.Any(SyntaxKind.ConstKeyword) && f.ToString().Contains(" Final")).Select(f => f.ToString())) + Members(sync, "MCH_SyncPlus", "GeneralGCD", "AttackAbility") + "}\n"
    + Whole(mch, "MCHBurstActionPolicy") + "\n" + Whole(sync, "MCHSyncPlusPolicy");
var actions = Regex.Matches(production, @"\b\w+PvE\b").Select(m => m.Value).Distinct().Order().ToArray();
var statuses = Regex.Matches(production, @"StatusID\.(\w+)").Select(m => m.Groups[1].Value).Distinct().ToArray();
var generated = "using System; using System.Linq; using System.Collections.Generic; using System.Numerics; using ActionSetting=FakeSetting;\n"
    + "enum ActionID { None," + string.Join(',', actions) + "}\n"
    + "enum StatusID {" + string.Join(',', statuses) + "}\n"
    + SourceReceipt("tests/RangedActionSelectionCheck/Boundary.cs.txt", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Boundary.cs.txt")))
        .Replace("// ACTIONS", string.Join('\n', actions.Select(a => $"public FakeAction {a} = new(ActionID.{a});")))
    + production + SourceReceipt("tests/RangedActionSelectionCheck/Scenarios.cs.txt", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios.cs.txt")));
var compilation = CSharpCompilation.Create("SelectionScenarios", [CSharpSyntaxTree.ParseText(generated)],
    ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)),
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
using var stream = new MemoryStream();
var result = compilation.Emit(stream);
if (!result.Success)
{
    File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "generated.cs"), generated);
    foreach (var d in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) Console.Error.WriteLine(d);
    return 2;
}
stream.Position = 0;
var assembly = AssemblyLoadContext.Default.LoadFromStream(stream);
return (int)assembly.GetType("Scenarios")!.GetMethod("Run")!.Invoke(null, null)!;
