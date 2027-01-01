using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
// Regression check for the raid buff scan and dungeon boss tracker of the four Sync rotations.
// Compiles each rotation's tracker members (plus RebornRotations/Shared/*.cs) against a fake game,
// drives them, and compares a hash of everything they report against expected.txt. See README.md.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var here = AppContext.BaseDirectory;
var project = Path.GetFullPath(Path.Combine(here, "../../../"));
string Option(string name)
{
	var i = Array.IndexOf(args, name);
	if (i < 0) return null;
	return i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : throw new ArgumentException(name + " requires a directory");
}
// CI passes the built plugin's path as an argument; this check reads sources only and ignores it.
var repo = Option("--repo") ?? Path.GetFullPath(Path.Combine(project, "../../"));
var dump = Option("--dump");
if (args.Contains("--update")) throw new ArgumentException("The frozen original tracker baseline cannot be updated by this diagnostic.");
var jobsIndex = Array.IndexOf(args, "--jobs");
var jobFilter = jobsIndex < 0 ? null : jobsIndex+1 < args.Length ? args[jobsIndex+1].Split(',') : throw new ArgumentException("--jobs requires a comma separated job list");
if (jobFilter != null && (jobFilter.Length != jobFilter.Distinct().Count() || jobFilter.Any(j => j is not ("MCH" or "SAM" or "VPR" or "BLM"))))
    throw new ArgumentException("Invalid or duplicate --jobs");
var randomOnly = args.Contains("--random-only");
var historicalOnly = args.Contains("--historical-only");
if (historicalOnly && randomOnly) throw new ArgumentException("Choose one diagnostic subset.");
var annotated = args.Contains("--annotated");

if (dump != null) Directory.CreateDirectory(dump);
var expectedPath = Path.Combine(project, historicalOnly ? "expected-historical-only.txt" : "expected.txt");
var expected = File.Exists(expectedPath)
	? File.ReadAllLines(expectedPath).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1])
	: new Dictionary<string, string>();

var failed = 0;
// Named logs rather than every file, so adding a fight to FightSim does not change the hashes.
string[] fightNames = ["fru-964FmTBDCyp21Qw3-2.json", "fru-XJpcY8aNzDnKkhL6-7.json", "fru-blm-BbK-1.json", "fru-blm-qf3-260.json", "fru-blm-vNG-2.json", "fru-jD6z47YVBXrCbK9F-5.json", "fru-mch-2aRDctPvxh6j9WLk-19.json", "fru-mch-AWXjPmH98Vqhzya4-10.json", "fru-mch-AWXjPmH98Vqhzya4-7.json", "fru-mch-AWXjPmH98Vqhzya4-8.json", "fru-mch-KVcL9FTGx2bMH83C-5.json", "fru-mch-gNfDjbmTPvGK16dx-3.json", "fru-mch-jJXkAtKaFQPyH4Wn-27.json", "fru-mch-jJXkAtKaFQPyH4Wn-5.json", "m11s-brd-4Px8VdBcQwFznCkr-1.json", "m11s-mch-YrdPJbcCy6aWxGkH-8.json", "zX9LjrWh3v1F8AMQ-12.json"];
var fights = randomOnly ? [] : fightNames.Select(n => Path.Combine(project, "../FightSim/timelines", n)).ToArray();
var rb = Path.Combine(repo, "RotationSolver/RebornRotations");
var fieldPattern = new Regex(@"^_(activePartyBuffs|expectedPartyBuffs\w*|expected\w*Jobs|anchorJobActive|activeAnchorJobs|shortestActivePartyBuffRemaining|observedPartyBuffs|lastPartyBuffScan\w*|dungeon\w*|bankDungeonBurst|lastDungeonLogState|learnedBuffWindows|burstCandidateTarget|timingComputedAt|lastObservedPartyBurstAt|observedPartyBurstCycle|partyCadence|cadenceLastEncounterTime|cadenceObservedBuffs|anchorWasWorthy|partyBuffFrame|timingChoice)$");
string[] memberNames = ["UpdateExpectedPartyBuffs", "FindDebuffCarrier", "IsPartyBuffActive", "PartyBuffRemaining", "IsAnchorWorthy", "UpdateDungeonTracker", "LogDungeonState", "AutomaticDungeon", "ActualSchedulerTarget", "SchedulerTarget", "IsCurrentTargetBoss", "EncounterTime", "ResetPartyBurstAnchor"];
var shared = Directory.Exists(Path.Combine(rb, "Shared")) ? Directory.GetFiles(Path.Combine(rb, "Shared"), "*.cs") : [];
foreach (var (tag, rel) in new[] { ("MCH", "Ranged/MCH_SyncPlus.cs"), ("VPR", "Melee/VPR_SyncPlus.cs"), ("SAM", "Melee/SAM_SyncPlus.cs"), ("BLM", "Magical/BLM_SyncPlus.cs") })
{
	if (jobFilter != null && !jobFilter.Contains(tag)) continue;
	var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(rb, rel))).GetCompilationUnitRoot();
	var cls = tree.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.Text == $"{tag}_SyncPlus");
	var members = new List<string>();
	foreach (var m in cls.Members)
	{
		if (m is FieldDeclarationSyntax f && f.Declaration.Variables.Any(v => fieldPattern.IsMatch(v.Identifier.Text) || v.Identifier.Text is "DungeonBossCombatFallback" or "PartyBurstCycle")) members.Add(f.ToString());
		else if (m is MethodDeclarationSyntax d && memberNames.Contains(d.Identifier.Text)) members.Add(d.ToString());
		else if (m is PropertyDeclarationSyntax p && memberNames.Contains(p.Identifier.Text)) members.Add(p.ToString());
	}
	var types = new List<string>();
	foreach (var t in tree.DescendantNodes().OfType<MemberDeclarationSyntax>())
	{
		if (t is EnumDeclarationSyntax e && (e.Identifier.Text == $"{tag}SyncPlusPlan" || e.Identifier.Text == $"{tag}SyncPlusAnchorJob")) types.Add(e.ToString());
		if (t is RecordDeclarationSyntax r && r.Identifier.Text is "VPRSyncPlusObservedWindow" or "VPRSyncPlusCadence" or "VPRSyncPlusTimingChoice") types.Add(r.ToString());
		if (t is ClassDeclarationSyntax pc && pc.Identifier.Text == $"{tag}SyncPlusPolicy")
			types.Add($"static class {tag}SyncPlusPolicy {{\n" + string.Join('\n', pc.Members.Where(x => x is FieldDeclarationSyntax || x is MethodDeclarationSyntax md && md.Identifier.Text is "ShouldExpectPartyBuff" or "IsSignificantPartyBurst" or "ShouldObservePartyBurst" or "AdvancePartyBurstCycle").Select(x => x.ToString())) + "\n}");
	}
	var source = File.ReadAllText(Path.Combine(here, "Boundary.cs.txt"))
		.Replace("__TAG__", tag).Replace("// MEMBERS", string.Join('\n', members)).Replace("// TYPES", string.Join('\n', types));
	var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(source, path: "boundary.cs") };
	// Shared sources get the fake game in place of their usings.
	foreach (var s in shared)
		trees.Add(CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic; global using System.Linq;\n"
			+ Regex.Replace(File.ReadAllText(s).TrimStart('\uFEFF'), @"^(using [^;]*(ECommons|RotationSolver|Dalamud)[^;]*;|namespace [^;{]+;)\r?$", "", RegexOptions.Multiline), path: s));
	var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
	var comp = CSharpCompilation.Create("T" + tag, trees, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable));
	using var ms = new MemoryStream();
	var res = comp.Emit(ms);
	if (!res.Success) { File.WriteAllText(Path.Combine(here, tag + ".generated.cs"), source); foreach (var d in res.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(20)) Console.Error.WriteLine(d); return 2; }
	ms.Position = 0;
	var asm = AssemblyLoadContext.Default.LoadFromStream(ms);
	using var sha = SHA256.Create();
	int[] rowCounts;
	using (var w = new StreamWriter(dump != null ? File.Create(Path.Combine(dump, tag + ".trace")) : new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write), new UTF8Encoding(false)) { NewLine = "\n" })
		rowCounts = (int[])asm.GetType("Scenarios")!.GetMethod("Run")!.Invoke(null, [w, fights, annotated, !historicalOnly])!;
	Console.WriteLine($"ROWS {tag} random={rowCounts[0]} historical={rowCounts[1]}");
	if (dump != null) { using var trace = File.OpenRead(Path.Combine(dump, tag + ".trace")); sha.ComputeHash(trace); }
	var hash = Convert.ToHexString(sha.Hash!);

	var ok = expected.GetValueOrDefault(tag) == hash;
	if (randomOnly || annotated) { Console.WriteLine($"DIAG {tag} tracker subset trace {hash}"); continue; }
	if (!ok) failed++;
	Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {tag} tracker trace {hash}");
}
if (failed > 0) Console.Error.WriteLine("Tracker behaviour changed. See tests/SyncTrackingCheck/README.md to find the first differing step.");
return failed == 0 ? 0 : 1;
