using System.Reflection;
using System.Text;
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

	private sealed record PhaseWindow(
		string Id, float EntryDt, float Uptime, float ExitDt,
		float Start, float End, bool DualBoss, float[] BurstsRel, float? PotionRel,
		string? PreTargetableCue);

	private sealed record ScenarioResult(
		string Name, float TotalSec, int TotalActions, int Hypercharge, int Blazing,
		int Wildfire, List<int> WildfireHits, int Barrel, int Fmf, int Queen, int Potions,
		int Tactician, int Dismantle, int DowntimeCasts, int ExpiredHypercharged, int ExpiredFmm,
		int ExpiredExcavator, int HeatOvercapEvents, int BatteryOvercapEvents,
		List<string> MissedBursts, string TracePath);

	public static void Run()
	{
		_passed = 0;
		_failed = 0;

		var planPath = FindFixture("dmu-mch-plan.json");
		using var doc = JsonDocument.Parse(File.ReadAllText(planPath));
		var root = doc.RootElement;
		var basePhases = root.GetProperty("phases").EnumerateArray().ToList();
		var traceDir = @"C:\Users\dylan\Projects\dmu-plans\traces";
		Directory.CreateDirectory(traceDir);

		Console.WriteLine("=== Continuous Production MCH_Plan DMU P1-P5 FightSim ===");
		var scenarios = new (string Name, float Scale)[]
		{
			("nominal", 1.00f),
			("faster", 0.86f),
			("slower", 1.08f),
		};

		var results = new List<ScenarioResult>();
		var expectedMinWf = new Dictionary<string, int>
		{
			["nominal"] = 9,
			["faster"] = 8,
			["slower"] = 9,
		};
		foreach (var (name, scale) in scenarios)
		{
			var phases = BuildPhases(basePhases, scale);
			var res = RunContinuousScenario(name, phases, Path.Combine(traceDir, $"rsr-dmu-{name}-after.csv"));
			results.Add(res);
			PrintScenario(res, phases);

			Assert(res.DowntimeCasts == 0, $"{name}: zero casts during downtime ({res.DowntimeCasts})");
			Assert(res.Wildfire >= expectedMinWf[name], $"{name}: optimal continuous Wildfire count ({res.Wildfire} >= {expectedMinWf[name]})");
			Assert(res.MissedBursts.Count == 0, $"{name}: zero avoidable missed continuous Barrel burst windows (missed={res.MissedBursts.Count})");
			Assert(res.Hypercharge is >= 15 and <= 45, $"{name}: realistic continuous Hypercharge count ({res.Hypercharge})");
			Assert(res.Barrel >= expectedMinWf[name] && res.Fmf >= expectedMinWf[name], $"{name}: Barrel ({res.Barrel}) and FMF ({res.Fmf}) match continuous WF cadence");
			Assert(res.Queen >= 10, $"{name}: continuous Automaton Queen count ({res.Queen})");
			Assert(res.Potions >= 2, $"{name}: continuous Potion count >= 2 ({res.Potions})");
			Assert(File.Exists(res.TracePath) && new FileInfo(res.TracePath).Length > 100, $"{name}: trace saved to {res.TracePath}");
		}

		// Verify P4 exit downtime (31.0s) > 30.0s Barrel token expiry in nominal scenario
		var nominalPhases = BuildPhases(basePhases, 1.00f);
		var p4 = nominalPhases.First(p => p.Id == "P4");
		Assert(p4.ExitDt > 30.0f, $"P4 exit downtime ({p4.ExitDt:F1}s) strictly exceeds 30.0s Barrel token duration");

		// Explicit summary table
		Console.WriteLine("\n=== Continuous Summary Table ===");
		Console.WriteLine("Scenario  | Total   | Acts | HC | Blz | WF (hits)                  | Bar | FMF | Qn | Pot | DT_Casts | Exp(HC/FMM/Exc) | Overcap(H/B) | MissedBursts");
		foreach (var r in results)
		{
			var wfStr = $"{r.Wildfire} ([{string.Join(',', r.WildfireHits)}])";
			Console.WriteLine($"{r.Name,-9} | {r.TotalSec,6:F1}s | {r.TotalActions,4} | {r.Hypercharge,2} | {r.Blazing,3} | {wfStr,-26} | {r.Barrel,3} | {r.Fmf,3} | {r.Queen,2} | {r.Potions,3} | {r.DowntimeCasts,8} | {r.ExpiredHypercharged}/{r.ExpiredFmm}/{r.ExpiredExcavator,-11} | {r.HeatOvercapEvents}/{r.BatteryOvercapEvents,-10} | {r.MissedBursts.Count}");
		}

		Console.WriteLine($"\nContinuous DMU MCH_Plan FightSim checks: {_passed} assertions passed; {_failed} failed.");
		if (_failed > 0)
			throw new InvalidOperationException($"DmuMchSimCheck failed with {_failed} failure(s).");
	}

	private static List<PhaseWindow> BuildPhases(List<JsonElement> rawPhases, float uptimeScale)
	{
		var list = new List<PhaseWindow>();
		float cursor = 0f;
		foreach (var p in rawPhases)
		{
			var id = p.GetProperty("id").GetString()!;
			var entryDt = (float)p.GetProperty("entryDowntimeSec").GetDouble();
			var baseUptime = (float)p.GetProperty("uptimeSec").GetDouble();
			var uptime = id == "P4" ? MathF.Round(baseUptime * Math.Min(uptimeScale, 1.05f), 1) : MathF.Round(baseUptime * uptimeScale, 1);
			var exitDt = (float)p.GetProperty("exitDowntimeSec").GetDouble();
			var dual = p.TryGetProperty("dualBoss", out var db) && db.GetBoolean();
			var cue = p.TryGetProperty("preTargetableTacticianCue", out var cq) ? cq.GetString() : null;
			float? potRel = p.TryGetProperty("potionRelSec", out var pr) && pr.ValueKind == JsonValueKind.Number
				? (float)pr.GetDouble() : null;

			cursor += entryDt;
			var start = cursor;
			var end = start + uptime;
			var bursts = p.GetProperty("plannedBurstsRelSec").EnumerateArray()
				.Select(b => (float)b.GetDouble())
				.Where(b => b + 12f <= uptime)
				.ToArray();
			cursor = end + exitDt;
			list.Add(new PhaseWindow(id, entryDt, uptime, exitDt, start, end, dual, bursts, potRel, cue));
		}
		return list;
	}

	private static ScenarioResult RunContinuousScenario(string name, List<PhaseWindow> phases, string tracePath)
	{
		var total = phases[^1].End + phases[^1].ExitDt;
		var actors = new List<TimelineActor>();
		var buffs = new List<PartyBuff>();
		var windows = new List<PlanWindow>();

		for (var i = 0; i < phases.Count; i++)
		{
			var p = phases[i];
			var baseId = 0x9100u + (uint)i * 2u;
			var hpCurve = new List<float[]>();
			for (var t = p.Start; t <= p.End; t += 1f)
				hpCurve.Add([t, Math.Clamp(1f - 0.99f * ((t - p.Start) / Math.Max(1f, p.End - p.Start)), 0.01f, 1f)]);
			actors.Add(new TimelineActor(p.Id, baseId, p.Id, [[p.Start, p.End]], hpCurve, [[p.Start, 100, 100]], null));
			if (p.DualBoss)
				actors.Add(new TimelineActor(p.Id + "_add", baseId + 1u, p.Id + "_Chaos", [[p.Start, p.End]], hpCurve, [[p.Start, 100, 100]], null));
		}

		// Schedule continuous 120s burst windows (respecting real targetability & downtime — no naive per-phase 0s resets).
		var plannedWindows = new List<(string PhaseId, float Start, bool IsPot)>();
		float nextBurstAt = 0f;
		float? lastPotAt = null;
		while (nextBurstAt + 12f <= total)
		{
			// Find the earliest targetable moment >= nextBurstAt with >= 12s remaining in the phase.
			float? placed = null;
			string? placedPhase = null;
			float placedPhaseEnd = 0f;
			foreach (var p in phases)
			{
				if (p.End - 12f < nextBurstAt) continue;
				var candidate = MathF.Max(p.Start, nextBurstAt);
				if (candidate + 12f <= p.End)
				{
					placed = candidate;
					placedPhase = p.Id;
					placedPhaseEnd = p.End;
					break;
				}
			}
			if (placed is not float winStart || placedPhase == null) break;
			var winEnd = MathF.Min(placedPhaseEnd, winStart + 20f);
			var isPot = lastPotAt is null || winStart - lastPotAt.Value >= 270f;
			if (isPot) lastPotAt = winStart;
			buffs.Add(new PartyBuff("Divination", "AST", 1.06f, winStart, winEnd));
			buffs.Add(new PartyBuff("Starry Muse", "PCT", 1.05f, winStart, winEnd));
			windows.Add(new PlanWindow(winStart, winEnd, isPot));
			plannedWindows.Add((placedPhase, winStart, isPot));
			nextBurstAt = winStart + 120f;
		}

		// ONE single Reset at t = 0.0s — NEVER reset again across P1 -> P5!
		var timeline = new Timeline($"DMU-{name}", "MCH", total, actors, [[0, 100, 100]], [], buffs, [], windows, [], 0,
			[], [], [], "MCH", ["MCH", "AST", "PCT"], [], false);
		Game.Reset(timeline, new Machinist(0.2f, 0.2f), 0);
		Game.IsInFRU = false;
		Game.BaseGcd = 2.5f;
		Game.ForecastOverride = null;

		foreach (var property in typeof(MachinistRotation).GetProperties(BindingFlags.Public | BindingFlags.Static))
			if (property.GetValue(null) is IBaseAction action)
			{
				var defaults = action.Setting.CreateConfig?.Invoke() ?? new ActionConfig();
				action.Config.IsEnabled = true;
				action.Config.TimeToKill = action.Setting.TargetStatusProvide?.Length > 0 ? 0 : defaults.TimeToKill;
				action.Config.AoeCount = defaults.AoeCount;
			}

		var rotation = new MCH_Plan();
		var noGcd = BaseAction.Create(None, (ref ActionSetting _) => { });

		var csv = new StringBuilder();
		csv.AppendLine("time_sec,phase,targetable,action,heat,battery,hc_stacks,hypercharged_rem,fmm_rem,excavator_rem");

		int totalActs = 0, hc = 0, blazing = 0, wf = 0, barrel = 0, fmf = 0, queen = 0, pots = 0;
		int tact = 0, dism = 0, dtCasts = 0;
		int expHc = 0, expFmm = 0, expExc = 0;
		int overHeat = 0, overBat = 0;
		bool prevHc = false, prevFmm = false, prevExc = false;
		int wfActiveHits = 0;
		float? wfActiveUntil = null;
		var wfHits = new List<int>();
		var barrelTimes = new List<float>();

		string PhaseAt(float t)
		{
			foreach (var p in phases)
				if (t >= p.Start && t <= p.End) return p.Id;
			return "DT";
		}

		bool IsTargetable(float t) => phases.Any(p => t >= p.Start && t <= p.End);

		int prevCastCount = 0;
		while (Game.Now < total)
		{
			Game.Step(0.02f);
			var targetable = IsTargetable(Game.Now);

			// Track natural token expiries across real continuous clock
			bool curHc = Game.Player.Statuses.ContainsKey(StatusID.Hypercharged);
			bool curFmm = Game.Player.Statuses.ContainsKey(StatusID.FullMetalMachinist);
			bool curExc = Game.Player.Statuses.ContainsKey(StatusID.ExcavatorReady);
			if (prevHc && !curHc && Game.Casts.Count == prevCastCount) expHc++;
			if (prevFmm && !curFmm && Game.Casts.Count == prevCastCount) expFmm++;
			if (prevExc && !curExc && Game.Casts.Count == prevCastCount) expExc++;

			if (wfActiveUntil.HasValue && Game.Now >= wfActiveUntil.Value)
			{
				wfHits.Add(Math.Min(6, wfActiveHits));
				wfActiveUntil = null;
				wfActiveHits = 0;
			}

			if (Game.AnimationLock > 0 || Game.Locked || !targetable)
			{
				prevHc = curHc; prevFmm = curFmm; prevExc = curExc;
				prevCastCount = Game.Casts.Count;
				continue;
			}

			var gcd = rotation.NextGcd();
			IAction? chosen = null;
			if (gcd != null && Game.GcdRemain <= 0.001f)
				chosen = gcd;
			else if (rotation.NextAbility(gcd ?? noGcd) is { } ab)
				chosen = ab;

			if (chosen != null)
			{
				if (!IsTargetable(Game.Now)) dtCasts++;
				byte heatBefore = Machinist.Gauge.Heat;
				byte batBefore = Machinist.Gauge.Battery;
				Game.Execute(chosen);
				totalActs++;
				var nameAct = chosen is MedicineItem ? "Potion" : ((ActionID)chosen.ID).ToString();
				if (chosen.ID == (uint)HyperchargePvE) hc++;
				else if (chosen.ID == (uint)BlazingShotPvE) blazing++;
				else if (chosen.ID == (uint)WildfirePvE) { wf++; wfActiveUntil = Game.Now + 10.0f; wfActiveHits = 0; }
				else if (chosen.ID == (uint)BarrelStabilizerPvE) { barrel++; barrelTimes.Add(Game.Now); }
				else if (chosen.ID == (uint)FullMetalFieldPvE) fmf++;
				else if (chosen.ID == (uint)AutomatonQueenPvE) queen++;
				else if (chosen is MedicineItem) pots++;
				else if (chosen.ID == (uint)TacticianPvE) tact++;
				else if (chosen.ID == (uint)DismantlePvE) dism++;

				if (wfActiveUntil.HasValue && Game.Now < wfActiveUntil.Value && chosen.ID is
					(uint)BlazingShotPvE or (uint)FullMetalFieldPvE or (uint)DrillPvE or (uint)AirAnchorPvE or
					(uint)ChainSawPvE or (uint)ExcavatorPvE or (uint)HeatedSplitShotPvE or (uint)HeatedSlugShotPvE or
					(uint)HeatedCleanShotPvE)
					wfActiveHits++;

				if (heatBefore == 100 && Machinist.Gauge.Heat == 100 && chosen.ID is (uint)HeatedSplitShotPvE or (uint)HeatedSlugShotPvE or (uint)HeatedCleanShotPvE)
					overHeat++;
				if (batBefore == 100 && Machinist.Gauge.Battery == 100 && chosen.ID is (uint)AirAnchorPvE or (uint)ChainSawPvE or (uint)ExcavatorPvE or (uint)HeatedCleanShotPvE)
					overBat++;

				var hcRem = Game.Player.Statuses.TryGetValue(StatusID.Hypercharged, out var hr) ? hr : 0f;
				var fmmRem = Game.Player.Statuses.TryGetValue(StatusID.FullMetalMachinist, out var fr) ? fr : 0f;
				var excRem = Game.Player.Statuses.TryGetValue(StatusID.ExcavatorReady, out var er) ? er : 0f;
				var ohStacks = Game.Player.Statuses.ContainsKey(StatusID.Overheated) ? 1 : 0;
				csv.AppendLine($"{Game.Now:F2},{PhaseAt(Game.Now)},{(targetable ? 1 : 0)},{nameAct},{Machinist.Gauge.Heat},{Machinist.Gauge.Battery},{ohStacks},{hcRem:F1},{fmmRem:F1},{excRem:F1}");
			}

			prevHc = Game.Player.Statuses.ContainsKey(StatusID.Hypercharged);
			prevFmm = Game.Player.Statuses.ContainsKey(StatusID.FullMetalMachinist);
			prevExc = Game.Player.Statuses.ContainsKey(StatusID.ExcavatorReady);
			prevCastCount = Game.Casts.Count;
		}

		if (wfActiveUntil.HasValue)
			wfHits.Add(Math.Min(6, wfActiveHits));

		File.WriteAllText(tracePath, csv.ToString());

		var missed = new List<string>();
		foreach (var (phaseId, winStart, _) in plannedWindows)
		{
			if (!barrelTimes.Any(bt => MathF.Abs(bt - winStart) <= 10f))
				missed.Add($"{phaseId}@{winStart:F1}s");
		}

		return new ScenarioResult(name, total, totalActs, hc, blazing, wf, wfHits, barrel, fmf, queen, pots,
			tact, dism, dtCasts, expHc, expFmm, expExc, overHeat, overBat, missed, tracePath);
	}

	private static void PrintScenario(ScenarioResult r, List<PhaseWindow> phases)
	{
		Console.WriteLine($"--- {r.Name} ({r.TotalSec:F1}s continuous, 0 resets) ---");
		Console.WriteLine($"  actions={r.TotalActions} HC={r.Hypercharge} Blazing={r.Blazing} WF={r.Wildfire} hits=[{string.Join(',', r.WildfireHits)}] Barrel={r.Barrel} FMF={r.Fmf} Queen={r.Queen} Pot={r.Potions} Tact={r.Tactician} Dism={r.Dismantle}");
		Console.WriteLine($"  downtimeCasts={r.DowntimeCasts} expired(HC/FMM/Exc)={r.ExpiredHypercharged}/{r.ExpiredFmm}/{r.ExpiredExcavator} overcap(H/B)={r.HeatOvercapEvents}/{r.BatteryOvercapEvents}");
		if (r.MissedBursts.Count > 0)
			Console.WriteLine($"  missedBursts={string.Join(", ", r.MissedBursts)}");
		var p5 = phases.First(p => p.Id == "P5");
		if (r.Tactician == 0 || r.Dismantle == 0)
			Console.WriteLine($"  mitigationNote: MCH_Plan delegates Tactician/Dismantle to BMR planner (P5 cue: \"{p5.PreTargetableCue}\")");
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
