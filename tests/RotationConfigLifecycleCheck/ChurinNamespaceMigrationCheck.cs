using Newtonsoft.Json.Linq;
using RotationSolver.Configuration;

namespace RotationSolver.Rotations.Ranged.Machinist
{
    // Synthetic reflection boundary with the real old/current key names and defaults.
    // The actual game rotation does not run in this persistence test.
    internal sealed class ChurinMCH : ICustomRotation
    {
        [RotationConfig(CombatType.PvE)]
        private bool BioMove { get; set; } = true;
        [RotationConfig(CombatType.PvE)]
        private bool WildfireBoss { get; set; }
        internal (bool Bio, bool Wf) Runtime => (BioMove, WildfireBoss);
    }
}

internal static class ChurinNamespaceMigrationCheck
{
    private const string Legacy = "RotationSolver.ExtraRotations.Ranged.ChurinMCH";
    private const string Canonical = "RotationSolver.Rotations.Ranged.Machinist.ChurinMCH";
    private const string Other = "Unrelated.Rotation.ChurinMCH";
    // Independently frozen inventory. The gate must reject silent omission,
    // duplicate substitution, and any failed claim, even with 92 result rows.
    private static readonly string[] Expected =
    [
        "absent canonical raw keys",
        "absent exact old raw values survive real store flush",
        "absent existing empty bucket reset stays empty",
        "absent first migration flush persists only validated keys",
        "absent first migration flush retains old raw bucket",
        "absent migration marks actual store dirty only if validated keys were copied",
        "absent reload after reset/collision/default",
        "absent reopened migrated values remain active",
        "absent runtime applies only proven migration or canonical defaults",
        "absent unknown canonical value preserved",
        "absent unknown old value not promoted",
        "absent unknown root survives",
        "absent unrelated bucket survives real store flush",
        "canonical canonical raw keys",
        "canonical exact old raw values survive real store flush",
        "canonical migration marks actual store dirty only if validated keys were copied",
        "canonical reload after reset/collision/default",
        "canonical runtime applies only proven migration or canonical defaults",
        "canonical unknown canonical value preserved",
        "canonical unknown old value not promoted",
        "canonical unknown root survives",
        "canonical unrelated bucket survives real store flush",
        "empty canonical raw keys",
        "empty exact old raw values survive real store flush",
        "empty migration marks actual store dirty only if validated keys were copied",
        "empty reload after reset/collision/default",
        "empty runtime applies only proven migration or canonical defaults",
        "empty unknown canonical value preserved",
        "empty unknown old value not promoted",
        "empty unknown root survives",
        "empty unrelated bucket survives real store flush",
        "invalid canonical raw keys",
        "invalid exact old raw values survive real store flush",
        "invalid migration marks actual store dirty only if validated keys were copied",
        "invalid reload after reset/collision/default",
        "invalid runtime applies only proven migration or canonical defaults",
        "invalid unknown canonical value preserved",
        "invalid unknown old value not promoted",
        "invalid unknown root survives",
        "invalid unrelated bucket survives real store flush",
        "legacy-import canonical raw keys",
        "legacy-import exact old raw values survive real store flush",
        "legacy-import exact pre-standard input preserved",
        "legacy-import existing empty bucket reset stays empty",
        "legacy-import first migration flush persists only validated keys",
        "legacy-import first migration flush retains old raw bucket",
        "legacy-import reload after reset/collision/default",
        "legacy-import reopened migrated values remain active",
        "legacy-import runtime applies only proven migration or canonical defaults",
        "legacy-import unknown canonical value preserved",
        "legacy-import unknown old value not promoted",
        "legacy-import unrelated bucket survives real store flush",
        "other canonical raw keys",
        "other exact old raw values survive real store flush",
        "other migration marks actual store dirty only if validated keys were copied",
        "other reload after reset/collision/default",
        "other runtime applies only proven migration or canonical defaults",
        "other unknown canonical value preserved",
        "other unknown old value not promoted",
        "other unknown root survives",
        "other unrelated bucket survives real store flush",
        "partial-valid canonical raw keys",
        "partial-valid exact old raw values survive real store flush",
        "partial-valid existing empty bucket reset stays empty",
        "partial-valid first migration flush persists only validated keys",
        "partial-valid first migration flush retains old raw bucket",
        "partial-valid migration marks actual store dirty only if validated keys were copied",
        "partial-valid reload after reset/collision/default",
        "partial-valid reopened migrated values remain active",
        "partial-valid runtime applies only proven migration or canonical defaults",
        "partial-valid unknown canonical value preserved",
        "partial-valid unknown old value not promoted",
        "partial-valid unknown root survives",
        "partial-valid unrelated bucket survives real store flush",
        "sibling-job canonical raw keys",
        "sibling-job exact old raw values survive real store flush",
        "sibling-job migration marks actual store dirty only if validated keys were copied",
        "sibling-job reload after reset/collision/default",
        "sibling-job runtime applies only proven migration or canonical defaults",
        "sibling-job unknown canonical value preserved",
        "sibling-job unknown old value not promoted",
        "sibling-job unknown root survives",
        "sibling-job unrelated bucket survives real store flush",
        "unknown canonical raw keys",
        "unknown exact old raw values survive real store flush",
        "unknown migration marks actual store dirty only if validated keys were copied",
        "unknown reload after reset/collision/default",
        "unknown runtime applies only proven migration or canonical defaults",
        "unknown unknown canonical value preserved",
        "unknown unknown old value not promoted",
        "unknown unknown root survives",
        "unknown unrelated bucket survives real store flush",
    ];
    private static readonly List<(string Name, bool Passed)> Results = [];
    private static int _passed, _failed;
    internal static int Run(string[] args)
    {
        var parent = Directory.CreateTempSubdirectory("rsr-e08-");
        try
        {
            foreach (var kind in new[] { "absent", "legacy-import", "empty", "canonical", "invalid", "partial-valid", "unknown", "other", "sibling-job" })
                RunCase(kind, parent.FullName);
        }
        finally
        {
            ConfigStore.Instance?.Dispose();
            Directory.Delete(parent.FullName, true);
        }
        Console.WriteLine($"Churin namespace migration: {_passed} passed, {_failed} failed (source-linked store; synthetic schema/rotation/game boundary).");
        var mutation = args.SingleOrDefault(arg => arg.StartsWith("--inventory-negative-control=", StringComparison.Ordinal));
        if (mutation != null)
        {
            switch (mutation["--inventory-negative-control=".Length..])
            {
                case "missing": Results.RemoveAt(0); break;
                case "duplicate": Results[0] = Results[1]; break;
                case "failed": Results[0] = (Results[0].Name, false); break;
                default: throw new ArgumentException("Unknown inventory negative control.");
            }
        }
        var expected = new HashSet<string>(Expected, StringComparer.Ordinal);
        var observed = new HashSet<string>(Results.Select(result => result.Name), StringComparer.Ordinal);
        var missing = expected.Except(observed).Order(StringComparer.Ordinal).ToArray();
        var extra = observed.Except(expected).Order(StringComparer.Ordinal).ToArray();
        var duplicates = Results.GroupBy(result => result.Name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
        var failures = Results.Where(result => !result.Passed).Select(result => result.Name).ToArray();
        bool valid = Expected.Length == 92 && expected.Count == 92 && Results.Count == 92
            && missing.Length == 0 && extra.Length == 0 && duplicates.Length == 0 && failures.Length == 0;
        Console.WriteLine($"Inventory {(valid ? "PASS" : "FAIL")} expected={expected.Count} results={Results.Count} missing={missing.Length} extra={extra.Length} duplicate={duplicates.Length} failed={failures.Length}");
        foreach (var name in missing) Console.WriteLine("INVENTORY MISSING " + name);
        foreach (var name in extra) Console.WriteLine("INVENTORY EXTRA " + name);
        foreach (var name in duplicates) Console.WriteLine("INVENTORY DUPLICATE " + name);
        foreach (var name in failures) Console.WriteLine("INVENTORY FAILED " + name);
        return valid ? 0 : 1;
    }
    private static void Check(bool result, string tag)
    {
        if (result) _passed++; else _failed++;
        Results.Add((tag, result));
        Console.WriteLine($"{(result ? "PASS" : "FAIL")} {tag}");
    }
    private static JObject Old(string kind) => new()
    {
        ["BioMove"] = kind == "invalid" ? "not-a-bool" : "False",
        ["WildfireBoss"] = kind is "invalid" or "partial-valid" ? "7" : "True",
        ["UnknownOld"] = "unchanged",
    };
    private static void RunCase(string kind, string parent)
    {
        var dir = Directory.CreateDirectory(Path.Combine(parent,kind));
        var file = Path.Combine(dir.FullName, "synthetic.json");
        var old = Old(kind);
        if (kind == "unknown") old = new JObject { ["UnknownOld"] = "unchanged" };
        var oldKey = kind == "other" ? Other : Legacy;
        var buckets = new JObject { [oldKey] = old.DeepClone() };
        var unrelated = new JObject { ["UnknownSibling"] = "keep" };
        buckets["Unrelated"] = unrelated.DeepClone();
        if (kind == "empty") buckets[Canonical] = new JObject();
        if (kind == "canonical") buckets[Canonical] = new JObject { ["BioMove"] = "True", ["WildfireBoss"] = "False", ["UnknownCanonical"] = "retain" };
        var job = kind == "sibling-job" ? Job.GLA : Job.MCH;
        var root = new JObject
        {
            ["Format"] = 1,
            ["Nodes"] = new JObject
            {
                ["rotations"] = new JObject
                {
                    ["Version"] = 1,
                    ["Values"] = new JObject(),
                    ["Scopes"] = new JObject { [$"job:{job}"] = new JObject { ["RotationConfigurations"] = buckets } },
                },
            },
            ["UnknownRoot"] = new JObject { ["Marker"] = 27 },
        };
        if (kind == "legacy-import")
        {
            root = new JObject
            {
                ["Version"] = Configs.CurrentVersion,
                ["_rotationConfigurationsDict"] = new JObject { [job.ToString()] = buckets.DeepClone() },
            };
        }
        var original = root.ToString();
        File.WriteAllText(file, original);
        DataCenter.Job = job;
        var store = ConfigStore.Load(new FileInfo(file));
        var rotation = new RotationSolver.Rotations.Ranged.Machinist.ChurinMCH();
        var configs = new RotationConfigSet(rotation);
        var expect = kind switch { "absent" or "legacy-import" => (false,true), "partial-valid" => (false,false), _ => (true,false) };
        Check(rotation.Runtime == expect, kind + " runtime applies only proven migration or canonical defaults");
        var liveCanonical = store.Config.GetRotationConfigurations(job, Canonical);
        Check(!liveCanonical.ContainsKey("UnknownOld"), kind + " unknown old value not promoted");
        Check(kind is "absent" or "legacy-import" ? liveCanonical.Count == 2 : kind == "canonical" ? liveCanonical.Count == 3
            : kind == "partial-valid" ? liveCanonical.Count == 1 && liveCanonical.ContainsKey("BioMove") : liveCanonical.IsEmpty,
            kind + " canonical raw keys");
        // Actual ConfigStore dirty latch (legacy import already marks it independently).
        if (kind != "legacy-import")
        {
            var dirty = (bool)typeof(ConfigStore).GetField("_dirty", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(store)!;
            Check(dirty == (kind is "absent" or "partial-valid"), kind + " migration marks actual store dirty only if validated keys were copied");
        }
        else Check(File.ReadAllText(ConfigFiles.PreStandardPath(file)) == original, "legacy-import exact pre-standard input preserved");
        if (kind is "absent" or "legacy-import" or "partial-valid")
        {
            // Exercise real file persistence and reopening before any reset. Preserve the old and canonical independently.
            store.MarkChanged();
            store.Flush();
            store.Dispose();
            var firstSaved = JObject.Parse(File.ReadAllText(file))["Nodes"]!["rotations"]!["Scopes"]![$"job:{job}"]!["RotationConfigurations"]!;
            Check(JToken.DeepEquals(firstSaved[oldKey], old), kind + " first migration flush retains old raw bucket");
            Check(firstSaved[Canonical]?["BioMove"]?.Value<string>() == "False"
                && (kind is "absent" or "legacy-import" ? firstSaved[Canonical]?["WildfireBoss"]?.Value<string>() == "True"
                    : firstSaved[Canonical]?["WildfireBoss"] == null),
                kind + " first migration flush persists only validated keys");
            store = ConfigStore.Load(new FileInfo(file));
            rotation = new RotationSolver.Rotations.Ranged.Machinist.ChurinMCH();
            configs = new RotationConfigSet(rotation);
            Check(rotation.Runtime == expect, kind + " reopened migrated values remain active");
            liveCanonical = store.Config.GetRotationConfigurations(job, Canonical);
            // Explicit reset/removal in a now-existing canonical bucket must never trigger legacy reseeding.
            liveCanonical.Clear();
            configs.Reload();
            Check(rotation.Runtime == (true,false), kind + " existing empty bucket reset stays empty");
        }
        store.MarkChanged();
        store.Flush();
        store.Dispose();
        var roundtrip = JObject.Parse(File.ReadAllText(file));
        var persisted = (JObject)roundtrip["Nodes"]!["rotations"]!["Scopes"]![$"job:{job}"]!["RotationConfigurations"]!;
        Check(JToken.DeepEquals(persisted[oldKey], old), kind + " exact old raw values survive real store flush");
        Check(JToken.DeepEquals(persisted["Unrelated"], unrelated), kind + " unrelated bucket survives real store flush");
        if (kind != "legacy-import")
            Check(JToken.DeepEquals(roundtrip["UnknownRoot"], root["UnknownRoot"]), kind + " unknown root survives");
        Check(kind != "canonical" || persisted[Canonical]?["UnknownCanonical"]?.Value<string>() == "retain", kind + " unknown canonical value preserved");
        var reopened = ConfigStore.Load(new FileInfo(file));
        var after = new RotationSolver.Rotations.Ranged.Machinist.ChurinMCH();
        _ = new RotationConfigSet(after);
        Check(after.Runtime == (true,false), kind + " reload after reset/collision/default");
        reopened.Dispose();
    }
}
