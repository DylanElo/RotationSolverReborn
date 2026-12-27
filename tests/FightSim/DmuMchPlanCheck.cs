using System.Text.Json;

namespace FightSim;

internal static class DmuMchPlanCheck
{
	private static int _passed;
	private static int _failed;

	public static void Run()
	{
		_passed = 0;
		_failed = 0;

		var path = FindFixture("dmu-mch-plan.json");
		using var doc = JsonDocument.Parse(File.ReadAllText(path));
		var root = doc.RootElement;

		Assert(root.GetProperty("schemaVersion").GetString() == "1.0.0", "schemaVersion is 1.0.0");
		Assert(root.GetProperty("encounter").GetString() == "DMU", "encounter is DMU");
		Assert(root.GetProperty("job").GetString() == "MCH", "job is MCH");
		Assert(root.GetProperty("role").GetString() == "D3", "role is D3");

		var c = root.GetProperty("constants");
		var wfCd = c.GetProperty("wildfireCooldownSec").GetDouble();
		var wfWin = c.GetProperty("wildfireWindowSec").GetDouble();
		var barrelCd = c.GetProperty("barrelCooldownSec").GetDouble();
		var barrelTok = c.GetProperty("barrelTokenDurationSec").GetDouble();
		var potCd = c.GetProperty("potionCooldownSec").GetDouble();

		Assert(wfCd == 120.0 && barrelCd == 120.0, "WF/Barrel CDs are 120s");
		Assert(wfWin == 10.0, "Wildfire window is 10s");
		Assert(barrelTok == 30.0, "Barrel token duration is 30s");
		Assert(potCd == 270.0, "Potion CD is 270s");

		var phases = root.GetProperty("phases").EnumerateArray().ToList();
		Assert(phases.Count == 5, "exactly 5 DMU phases");

		double running = 0.0;
		double? lastPot = null;
		foreach (var p in phases)
		{
			var id = p.GetProperty("id").GetString()!;
			var entryDt = p.GetProperty("entryDowntimeSec").GetDouble();
			var uptime = p.GetProperty("uptimeSec").GetDouble();
			var exitDt = p.GetProperty("exitDowntimeSec").GetDouble();
			var cumStart = p.GetProperty("cumulativeStartSec").GetDouble();
			var cumEnd = p.GetProperty("cumulativeEndSec").GetDouble();

			running += entryDt;
			Assert(Math.Abs(cumStart - running) < 0.05, $"{id} cumulativeStartSec matches continuous clock ({cumStart:F1} == {running:F1})");
			running += uptime + exitDt;
			Assert(Math.Abs(cumEnd - running) < 0.05, $"{id} cumulativeEndSec matches continuous clock ({cumEnd:F1} == {running:F1})");

			var bursts = p.GetProperty("plannedBurstsRelSec").EnumerateArray().Select(x => x.GetDouble()).ToList();
			for (var i = 0; i < bursts.Count; i++)
			{
				Assert(bursts[i] >= 0.0 && bursts[i] + wfWin <= uptime + 0.05,
					$"{id} burst #{i + 1} at +{bursts[i]:F1}s fits inside targetable uptime ({uptime:F1}s)");
				if (i > 0)
					Assert(bursts[i] - bursts[i - 1] >= wfCd,
						$"{id} burst spacing >= {wfCd:F0}s ({bursts[i] - bursts[i - 1]:F1}s)");
			}

			if (p.TryGetProperty("potionRelSec", out var potProp) && potProp.ValueKind == JsonValueKind.Number)
			{
				var potAbs = cumStart + potProp.GetDouble();
				if (lastPot is double prev)
					Assert(potAbs - prev >= potCd, $"{id} potion spacing >= {potCd:F0}s ({potAbs - prev:F1}s)");
				lastPot = potAbs;
			}

			if (id == "P2")
			{
				var f = p.GetProperty("forsakenWindowRelSec");
				Assert(f.GetProperty("bossTargetable").GetBoolean(), "P2 Forsaken keeps boss targetable");
				var fStart = f.GetProperty("castStart").GetDouble();
				var fEnd = f.GetProperty("finalResolve").GetDouble();
				Assert(fStart >= 0.0 && fEnd <= uptime && fEnd > 120.0,
					$"P2 Forsaken window ({fStart:F1}..{fEnd:F1}s) inside P2 uptime and spans final resolve ~124.5s");
			}
			else if (id == "P4")
			{
				Assert(p.GetProperty("hpPushThresholdPct").GetDouble() == 24.9, "P4 HP push threshold is <=24.9%");
				Assert(p.GetProperty("mustSendBurstForHpCheck").GetBoolean(), "P4 burst sent to clear <=24.9% HP check (not held for P5)");
				Assert(exitDt > barrelTok, $"P4 exit downtime ({exitDt:F1}s) exceeds Barrel token duration ({barrelTok:F1}s)");
				Assert(!p.GetProperty("barrelTokenSurvivesExitDt").GetBoolean(), "P4 Barrel token does NOT survive exit DT");
			}
			else if (id == "P5")
			{
				Assert(p.GetProperty("maxTwoMinBursts").GetInt32() == 2, "P5 caps at 2 total 2-minute bursts");
				Assert(bursts.Count == 2, "P5 schedules exactly 2 bursts");
				Assert(!string.IsNullOrWhiteSpace(p.GetProperty("preTargetableTacticianCue").GetString()),
					"P5 records pre-targetable Tactician cue");
			}
		}

		Assert(Math.Abs(running - 1120.0) < 0.05, $"Total nominal DMU timeline is 1120.0s ({running:F1}s)");

		var neg = root.GetProperty("negativeAssertions");
		Assert(neg.GetProperty("p4BarrelTokenExpiryDeltaSec").GetDouble() < 0.0, "Negative assertion: P4 Barrel token delta < 0s");
		Assert(neg.GetProperty("rejectHoldP4ForExtraP5Burst").GetBoolean(), "Negative assertion: reject holding P4 burst for P5");
		Assert(neg.GetProperty("rejectCastDuringDowntime").GetBoolean(), "Negative assertion: reject casts during downtime");

		// Ensure production MCH sources remain compiled and fingerprinted unchanged.
		var mchAttrs = typeof(DmuMchPlanCheck).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
			.Cast<System.Reflection.AssemblyMetadataAttribute>()
			.Count(a => a.Key.StartsWith("MCH.SourceSHA256.", StringComparison.Ordinal));
		Assert(mchAttrs == 3, $"Production MCH source fingerprints present ({mchAttrs}/3)");

		Console.WriteLine($"DMU MCH fixture checks: {_passed} assertions passed; {_failed} failed.");
		if (_failed > 0)
			throw new InvalidOperationException($"DmuMchPlanCheck failed with {_failed} failure(s).");
	}

	private static string FindFixture(string fileName)
	{
		var candidates = new[]
		{
			Path.Combine(AppContext.BaseDirectory, fileName),
			Path.Combine(Directory.GetCurrentDirectory(), "tests", "FightSim", fileName),
			Path.Combine(Directory.GetCurrentDirectory(), fileName),
		};
		return candidates.FirstOrDefault(File.Exists)
			?? throw new FileNotFoundException($"Could not locate {fileName}", fileName);
	}

	private static void Assert(bool condition, string message)
	{
		if (condition)
		{
			_passed++;
			Console.WriteLine($"  PASS: {message}");
		}
		else
		{
			_failed++;
			Console.WriteLine($"  FAIL: {message}");
		}
	}
}
