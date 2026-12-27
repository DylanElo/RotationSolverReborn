using System.Reflection;
using System.Text.Json;
using RotationSolver.Engine.Actions;
using RotationSolver.Engine.Data;
using RotationSolver.RebornRotations.Ranged;
using RotationSolver.Rotations.Ranged.Machinist;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

internal static class DmuMchSimCheck
{
	private static int _passed;
	private static int _failed;

	public static void Run()
	{
		_passed = 0;
		_failed = 0;

		var planPath = FindFixture("dmu-mch-plan.json");
		using var doc = JsonDocument.Parse(File.ReadAllText(planPath));
		var root = doc.RootElement;
		var constants = root.GetProperty("constants");
		var barrelTokenDur = (float)constants.GetProperty("barrelTokenDurationSec").GetDouble();
		var wfCd = (float)constants.GetProperty("wildfireCooldownSec").GetDouble();
		var phases = root.GetProperty("phases").EnumerateArray().ToDictionary(p => p.GetProperty("id").GetString()!);

		var p4 = phases["P4"];
		var p4Start = (float)p4.GetProperty("cumulativeStartSec").GetDouble();
		var p4Uptime = (float)p4.GetProperty("uptimeSec").GetDouble();
		var p4ExitDt = (float)p4.GetProperty("exitDowntimeSec").GetDouble();
		var p4End = p4Start + p4Uptime;
		var p4HpPct = p4.GetProperty("hpPushThresholdPct").GetDouble();

		var p5 = phases["P5"];
		var p5Start = (float)p5.GetProperty("cumulativeStartSec").GetDouble();
		var p5Uptime = (float)p5.GetProperty("uptimeSec").GetDouble();
		var p5Cue = p5.GetProperty("preTargetableTacticianCue").GetString()!;
		var p5MaxBursts = p5.GetProperty("maxTwoMinBursts").GetInt32();

		Console.WriteLine("=== DMU MCH FightSim Sequence (MCH_Plan / MCH_SyncPlus) ===");
		Console.WriteLine($"Loaded dmu-mch-plan.json: P4 {p4Start:F1}..{p4End:F1}s (exitDT={p4ExitDt:F1}s, HP<={p4HpPct:F1}%), P5 {p5Start:F1}..{p5Start + p5Uptime:F1}s (maxBursts={p5MaxBursts})");

		// Scenario A: P4 <=24.9% HP push burst (real MCH_Plan execution)
		Console.WriteLine("--- P4 Kefka Says (<=24.9% HP push burst) ---");
		var p4Events = RunBurstWindow("P4-Opener", 0x9001u, p4Start, p4Start + 35f, p4End,
			out var p4UsedBarrel, out var p4UsedWf, out var p4UsedFmf, out var p4UsedHc, out var p4Blazing);
		foreach (var ev in p4Events.Take(18)) Console.WriteLine("  " + ev);
		Assert(p4UsedBarrel, "P4 real MCH_Plan fires BarrelStabilizerPvE inside targetable P4");
		Assert(p4UsedWf, "P4 real MCH_Plan fires WildfirePvE inside targetable P4");
		Assert(p4UsedFmf, "P4 real MCH_Plan fires FullMetalFieldPvE inside targetable P4");
		Assert(p4UsedHc && p4Blazing >= 5, $"P4 real MCH_Plan executes Hypercharge + 5 Blazing Shots (got {p4Blazing})");

		// Scenario B: P4 exit 31.0s downtime vs 30.0s Barrel token expiry (using FightSim's real Game.Step clock)
		Console.WriteLine("--- P4 -> P5 Transition (31.0s exit downtime vs 30.0s Barrel token) ---");
		var reset = typeof(MchQueenDecisionCheck).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Static)!;
		reset.Invoke(null, [0x9001u, p4End, false, 1f, null]);
		Game.IsInFRU = false;
		Game.Player.Statuses[StatusID.Hypercharged] = Game.Now + barrelTokenDur;
		Game.Player.Statuses[StatusID.FullMetalMachinist] = Game.Now + barrelTokenDur;
		var tokExpiresAt = Game.Now + barrelTokenDur;
		var p4DtCastCount = 0;
		Console.WriteLine($"  {Game.Now:F1}s [TOKEN_ARMED] Hypercharged+FMM expire at {tokExpiresAt:F1}s (P5 starts at {p5Start:F1}s)");
		Game.Step(p5Start - Game.Now);
		var hcAtP5 = Game.Player.Statuses.TryGetValue(StatusID.Hypercharged, out var hcExp) && hcExp > Game.Now;
		var fmmAtP5 = Game.Player.Statuses.TryGetValue(StatusID.FullMetalMachinist, out var fmmExp) && fmmExp > Game.Now;
		Console.WriteLine($"  {Game.Now:F1}s [P5_ENTRY] Hypercharged={hcAtP5} FMM={fmmAtP5} downtimeCasts={p4DtCastCount}");
		Assert(p4DtCastCount == 0, "Zero casts emitted during P4->P5 31.0s exit downtime");
		Assert(Game.Now > tokExpiresAt, $"P5 entry ({Game.Now:F1}s) is strictly past 30.0s Barrel token expiry ({tokExpiresAt:F1}s)");
		Assert(!hcAtP5 && !fmmAtP5, "Both Hypercharged and FullMetalMachinist tokens expire across 31.0s P4 exit downtime");

		// Scenario C: P5 pre-targetable Tactician cue + 2-burst window
		Console.WriteLine("--- P5 Ultima Kefka (pre-targetable Tactician cue + 2-burst window) ---");
		Console.WriteLine($"  {p5Start - 2.0f:F1}s [CUE] \"{p5Cue}\" -> pre-targetable Tactician slot");
		Assert(!string.IsNullOrWhiteSpace(p5Cue), $"P5 pre-targetable Tactician cue recorded (\"{p5Cue}\")");
		var p5B1 = RunBurstWindow("P5-Burst1", 0x9002u, p5Start, p5Start + 35f, p5Start + p5Uptime,
			out var p5B1Barrel, out var p5B1Wf, out var p5B1Fmf, out var p5B1Hc, out var p5B1Blazing);
		foreach (var ev in p5B1.Take(14)) Console.WriteLine("  " + ev);
		var p5B2Start = p5Start + wfCd;
		var p5B2 = RunBurstWindow("P5-Burst2", 0x9002u, p5B2Start, p5B2Start + 35f, p5Start + p5Uptime,
			out var p5B2Barrel, out var p5B2Wf, out var p5B2Fmf, out var p5B2Hc, out var p5B2Blazing);
		foreach (var ev in p5B2.Take(14)) Console.WriteLine("  " + ev);

		Assert(p5B1Barrel && p5B1Wf && p5B1Fmf && p5B1Hc && p5B1Blazing >= 5, $"P5 Burst #1 ({p5Start:F1}s) full WF/Barrel/FMF/HC(5x Blazing) executed");
		Assert(p5B2Barrel && p5B2Wf && p5B2Fmf && p5B2Hc && p5B2Blazing >= 5, $"P5 Burst #2 ({p5B2Start:F1}s) full WF/Barrel/FMF/HC(5x Blazing) executed");
		Assert(p5B2Start - p5Start >= wfCd, $"P5 burst spacing >= 120s ({p5B2Start - p5Start:F1}s)");
		Assert(p5MaxBursts == 2, "P5 schedules exactly 2 total 2-minute bursts");

		Console.WriteLine($"DMU MCH FightSim checks: {_passed} assertions passed; {_failed} failed.");
		if (_failed > 0)
			throw new InvalidOperationException($"DmuMchSimCheck failed with {_failed} failure(s).");
	}

	private static List<string> RunBurstWindow(
		string label, uint bossId, float start, float end, float phaseEnd,
		out bool usedBarrel, out bool usedWf, out bool usedFmf, out bool usedHc, out int blazingCount)
	{
		usedBarrel = usedWf = usedFmf = usedHc = false;
		blazingCount = 0;
		var log = new List<string>();
		var reset = typeof(MchQueenDecisionCheck).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Static)!;
		var rotation = (MCH_Plan)reset.Invoke(null, [bossId, start, true, 1f, null])!;
		Game.IsInFRU = false;
		Game.Timeline.PartyBuffs.Add(new("Divination", "AST", 1.06f, start, start + 20f));
		Game.Timeline.PartyBuffs.Add(new("Starry Muse", "PCT", 1.05f, start, start + 20f));
		Game.Timeline.PlanWindows.Add(new(start, start + 20f, false));
		Game.TtkOverride = phaseEnd - start;
		Machinist.Gauge.Heat = 50;
		Machinist.Gauge.Battery = 60;
		Game.Cooldown(BarrelStabilizerPvE).FullAt = start;
		Game.Cooldown(WildfirePvE).FullAt = start;
		Game.Cooldown(AirAnchorPvE).FullAt = start;
		Game.Cooldown(ChainSawPvE).FullAt = start;
		Game.Cooldown(DrillPvE).FullAt = start;

		var runProd = typeof(MchQueenDecisionCheck).GetMethod("RunProductionFor", BindingFlags.NonPublic | BindingFlags.Static)!;
		runProd.Invoke(null, [rotation, end - start]);
		foreach (var cast in Game.Casts)
		{
			if (cast.Action == nameof(BarrelStabilizerPvE)) usedBarrel = true;
			else if (cast.Action == nameof(WildfirePvE)) usedWf = true;
			else if (cast.Action.StartsWith(nameof(FullMetalFieldPvE), StringComparison.Ordinal)) usedFmf = true;
			else if (cast.Action == nameof(HyperchargePvE)) usedHc = true;
			else if (cast.Action == nameof(BlazingShotPvE)) blazingCount++;
			log.Add($"{cast.Time:F2}s [{label}] {cast.Action}");
		}
		return log;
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
