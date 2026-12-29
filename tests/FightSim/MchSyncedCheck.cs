using System.ComponentModel;
using System.Text.Json;
using RotationSolver.RebornRotations.Ranged;
using RotationSolver.Rotations;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

/// <summary>
/// MCH Plan through synthetic fights the logged FRU and M11S pulls never reach: synced levels, parties with few or no
/// raid buffs, late or absent buffs, short fights and downtime. Prints one line per fight; a line is flagged when a
/// Wildfire is lost or idle. The first fight is the Alphascape V3.0 run of 2026-12-30 (level 70), buffs as logged.
/// </summary>
internal static class MchSyncedCheck
{
	private sealed record Fight(string Name, int Level, float Duration, List<(float, float)> Up, string[] Jobs, List<(string Job, string Status, float Start, float End)> Buffs, bool Forecast);

	private static readonly Dictionary<string, (string Status, bool Debuff)> Raid = new()
	{
		["RDM"] = ("Embolden", false), ["SMN"] = ("SearingLight", false), ["AST"] = ("Divination", false), ["RPR"] = ("ArcaneCircle", false), ["SCH"] = ("ChainStratagem", true), ["NIN"] = ("Dokumori", true),
	};

	/// <summary>Buffs every two minutes: each job pressing at its own offset for 20 seconds.</summary>
	private static List<(string, string, float, float)> Cycle(string[] jobs, float duration, Func<int, float> first)
	{
		var result = new List<(string, string, float, float)>();
		for (var n = 0; first(n) < duration; n++)
			for (var i = 0; i < jobs.Length; i++)
				result.Add((jobs[i], Raid[jobs[i]].Status, first(n) + i * 1.5f, first(n) + i * 1.5f + 20f));
		return result;
	}

	private static Fight M1() => new("M1 opener as logged", 100, 60f, [(0f, 60f)], ["AST", "RPR", "RDM", "SCH"],
		[("AST", "Divination", 5.5f, 25.5f), ("RPR", "ArcaneCircle", 5.8f, 25.8f), ("SCH", "ChainStratagem", 6.2f, 26.2f), ("RDM", "Embolden", 8.9f, 28.9f)], true);

	private static Fight Alphascape(bool forecast) => new($"Alphascape V3.0 as logged, {(forecast ? "with" : "no")} timeline", 70, 381.7f,
		[(0f, 127.9f), (138f, 180.8f), (230.7f, 381.7f)], ["RDM", "SCH", "SMN", "NIN"],
		[("SMN", "SearingLight", 2.8f, 22.8f), ("NIN", "Dokumori", 3.6f, 24.7f), ("RDM", "Embolden", 9.1f, 25.9f), ("SCH", "ChainStratagem", 20.5f, 40.5f),
			("NIN", "Dokumori", 139.1f, 160.1f), ("SMN", "SearingLight", 139.5f, 159.5f), ("RDM", "Embolden", 142.3f, 162.3f), ("SCH", "ChainStratagem", 143.9f, 163.8f),
			("NIN", "Dokumori", 259.1f, 280.1f), ("SCH", "ChainStratagem", 265.9f, 285.9f), ("RDM", "Embolden", 282.9f, 302.9f), ("SMN", "SearingLight", 289.9f, 305.7f)], forecast);

	private static IEnumerable<Fight> Fights()
	{
		yield return M1();
		yield return Alphascape(true);
		yield return Alphascape(false);
		string[] four = ["RDM", "SCH", "SMN", "NIN"];
		var parties = new (string Name, string[] Jobs, Func<float, List<(string, string, float, float)>> Buffs)[]
		{
			("four buffs", four, d => Cycle(four, d, n => 5f + 120f * n)),
			("one buff", ["SCH"], d => Cycle(["SCH"], d, n => 7f + 120f * n)),
			("no buff jobs", [], _ => []),
			("buffs never pressed", four, _ => []),
			("buffs 20s late", four, d => Cycle(four, d, n => 25f + 120f * n)),
			("second burst 30s late", four, d => Cycle(four, d, n => 5f + 120f * n + (n > 0 ? 30f : 0f))),
			("only the opener burst", four, d => Cycle(four, d, n => n == 0 ? 5f : 1e6f)),
			("second burst on missing", four, d => Cycle(four, d, n => n == 1 ? 1e6f : 5f + 120f * n)),
			("buffs 40s late", four, d => Cycle(four, d, n => 45f + 120f * n)),
			("second burst 45s late", four, d => Cycle(four, d, n => 5f + 120f * n + (n > 0 ? 45f : 0f))),
			("second burst 60s late", four, d => Cycle(four, d, n => 5f + 120f * n + (n > 0 ? 60f : 0f))),
			("second burst 75s late", four, d => Cycle(four, d, n => 5f + 120f * n + (n > 0 ? 75f : 0f))),
		};
		var shapes = new (string Name, float Duration, List<(float, float)> Up)[]
		{
			("60s fight", 60f, [(0f, 60f)]),
			("150s", 150f, [(0f, 150f)]),
			("390s", 390f, [(0f, 390f)]),
			("390s, gone 115-135 and 225-260", 390f, [(0f, 115f), (135f, 225f), (260f, 390f)]),
		};
		foreach (var level in new[] { 70, 80, 90, 100 })
		foreach (var party in parties)
		foreach (var shape in shapes)
		foreach (var forecast in new[] { true, false })
		{
			if (!forecast && shape.Up.Count == 1) continue; // nothing to forecast
			yield return new($"L{level} {party.Name}, {shape.Name}{(forecast ? "" : ", no timeline")}", level, shape.Duration, shape.Up, party.Jobs, party.Buffs(shape.Duration), forecast);
		}
	}

	/// <summary>
	/// The two ways the logged run lost Wildfire, set up directly: everything recharging but Wildfire, then
	/// Wildfire has to go before the Hypercharge it needs.
	/// </summary>
	private static List<string> Regressions()
	{
		var failed = new List<string>();
		foreach (var level in new[] { 70, 100 })
		{
		// Barrel's free Hypercharge in hand while only the first of four buffs is up.
		if (!LeadsHypercharge(["SMN", "SCH", "RDM", "NIN"], [("SMN", "SearingLight", 0f, 20f), ("SCH", "ChainStratagem", 3f, 23f),
			("RDM", "Embolden", 3f, 23f), ("NIN", "Dokumori", 3f, 23f)], heat: 5, free: true, level: level))
			failed.Add($"L{level} opener: the free Hypercharge went before Wildfire");
		// A full Heat gauge in a confirmed burst.
		if (!LeadsHypercharge(["SMN"], [("SMN", "SearingLight", 0f, 20f)], heat: 100, free: false, level: level))
			failed.Add($"L{level} capped Heat: Hypercharge went before Wildfire");
		}
		// Buffs just went up with a tool 9s out: the Overheat is over before it is back, so Wildfire does not wait for it.
		if (!LeadsHypercharge(["SMN"], [("SMN", "SearingLight", 0f, 20f)], heat: 50, free: true, drillIn: 9f))
			failed.Add("tool window: Wildfire waited for a Drill the Overheat would not have delayed");
		// The log's whole prefix, and only up to Full Metal Field, where the rotation picks the weaves itself.
		foreach (var presses in new[] { 13, 10 })
			if (!OpensWildfire(presses))
				failed.Add($"M1 opener after {presses} logged presses: Wildfire lost");
		foreach (var level in new[] { 70, 100 })
			if (!GcdsAfterJump(level))
				failed.Add($"L{level} downtime: no GCD when the boss came back from a jump taken right after a Hypercharge");
		foreach (var level in new[] { 70, 100 })
		{
			if (FirstWildfireWithoutBuffs(level, "60") is not (>= 60f and < 75f))
				failed.Add($"L{level} buffs never pressed: Wildfire did not go when the 60s wait ran out");
			if (FirstWildfireWithoutBuffs(level, "0") is < 100f)
				failed.Add($"L{level} buffs never pressed: with no limit Wildfire did not wait");
		}
		return failed;
	}

	/// <summary>Four raid-buff jobs in the party and none of them presses anything.</summary>
	private static float FirstWildfireWithoutBuffs(int level, string limit)
	{
		var rotation = Prepare(new Fight("regression", level, 150f, [(0f, 150f)], ["RDM", "SCH", "SMN", "NIN"], [], true));
		Set(rotation, "RaidBuffWaitLimit", limit);
		Driver.Run(rotation, 0, false);
		var wildfire = Game.Casts.FirstOrDefault(c => c.Action.StartsWith("Wildfire"));
		return wildfire.Action == null ? float.MaxValue : wildfire.Time;
	}

	/// <summary>The boss leaves, unforecast, the moment a Hypercharge goes out, and is back 30s later.</summary>
	private static bool GcdsAfterJump(int level)
	{
		List<(float Time, string Action)> Casts(List<(float, float)> up)
		{
			var rotation = Prepare(new Fight("regression", level, 60f, up, [], [], false));
			var ready = false;
			Driver.Run(rotation, 0, false, () =>
			{
				if (ready || !Game.InCombat) return;
				ready = true;
				Machinist.Gauge.Heat = 100;
				foreach (var id in new[] { BarrelStabilizerPvE, WildfirePvE }) Game.Cooldown(id).FullAt = Game.Now + 90f;
			});
			return Game.Casts.Where(c => !c.Action.StartsWith("NOTE")).Select(c => (c.Time, c.Action.Split(' ')[0])).ToList();
		}

		var jump = Casts([(0f, 60f)]).First(c => c.Action == "HyperchargePvE").Time + 0.1f;
		var after = Casts([(0f, jump), (jump + 30f, 60f)]);
		return after.Any(c => c.Time > jump + 30f && c.Time < jump + 34f
			&& Enum.TryParse<RotationSolver.Engine.Data.ActionID>(c.Action, out var id) && new Machinist(0, 0).Spec(id).IsGcd);
	}

	private static bool LeadsHypercharge(string[] jobs, List<(string, string, float, float)> buffs, byte heat, bool free, float drillIn = -1f, int level = 70)
	{
		var fight = new Fight("regression", level, 60f, [(0f, 60f)], jobs, buffs, true);
		var rotation = Prepare(fight);
		var ready = false;
		Driver.Run(rotation, 0, false, () =>
		{
			if (ready || !Game.InCombat) return;
			ready = true;
			Machinist.Gauge.Heat = heat;
			if (free) Game.Player.Statuses[RotationSolver.Engine.Data.StatusID.Hypercharged] = 30f;
			if (free && level == 100) Game.Player.Statuses[RotationSolver.Engine.Data.StatusID.FullMetalMachinist] = 30f;
			foreach (var id in new[] { DrillPvE, HotShotPvE, BarrelStabilizerPvE }) Game.Cooldown(id).Use();
			if (drillIn >= 0f) Game.Cooldown(DrillPvE).FullAt = Game.Now + drillIn;
			if (!free) Game.Cooldown(BarrelStabilizerPvE).FullAt = Game.Now + 90f;
		});
		var order = Game.Casts.Select(c => c.Action.Split(' ')[0]).Where(a => a is "WildfirePvE" or "HyperchargePvE").FirstOrDefault();
		var first = Game.Casts.FirstOrDefault(c => c.Action.StartsWith("Wildfire"));
		return order == "WildfirePvE" && first.Time < 6f;
	}

	/// <summary>
	/// M1 of 2026-12-30 as logged: the rotation is fed its own opener (Barrel Stabilizer left no weave before Full
	/// Metal Field, then a Queen and a Double Check took the weaves after it) and takes over after the first
	/// <paramref name="presses"/> actions.
	/// </summary>
	private static List<(float Time, string Action)> ReplayM1(int presses)
	{
		var rotation = Prepare(M1());
		var script = new Queue<(float At, ActionID Id)>(
		[
			(0.87f, ChainSawPvE), (1.49f, ReassemblePvE), (3.37f, ExcavatorPvE), (4.04f, CheckmatePvE), (5.83f, AirAnchorPvE),
			(6.99f, DoubleCheckPvE), (8.34f, DrillPvE), (8.92f, CheckmatePvE), (9.63f, BarrelStabilizerPvE), (10.84f, FullMetalFieldPvE),
			(11.38f, AutomatonQueenPvE), (12.05f, DoubleCheckPvE), (13.30f, DrillPvE),
		]);
		while (script.Count > presses) script = new(script.SkipLast(1));
		Driver.Run(rotation, 0, false, null, () =>
		{
			if (script.Count == 0) return false;
			var gcd = rotation.NextGcd(); // the rotation keeps watching the fight while the log plays
			var (at, id) = script.Peek();
			var isGcd = Game.Job.Spec(id).IsGcd;
			if (Game.Now < at - 0.1f || Game.Now < at && !isGcd || isGcd && Game.GcdRemain > 0f || Game.AnimationLock > 0f) return true;
			var action = BaseAction.Create(id, (ref ActionSetting _) => { });
			if (!action.CanUse(out var act, skipStatusProvideCheck: true, skipComboCheck: true, skipAoeCheck: true, usedUp: true, skipTTKCheck: true))
				return Game.Now < at + 0.5f ? true : throw new InvalidOperationException($"the log's {id} could not be pressed at {Game.Now:F2}");
			Game.Execute(act);
			script.Dequeue();
			return true;
		});
		return Game.Casts.Where(c => !c.Action.StartsWith("NOTE")).Select(c => (c.Time, c.Action.Split(' ')[0])).ToList();
	}

	/// <summary>Wildfire goes before Hypercharge, in the opener buffs, with six weaponskills under it.</summary>
	private static bool OpensWildfire(int presses)
	{
		var casts = ReplayM1(presses);
		var wildfire = casts.FirstOrDefault(c => c.Action == "WildfirePvE").Time;
		var hypercharge = casts.FirstOrDefault(c => c.Action == "HyperchargePvE").Time;
		var hits = casts.Count(c => c.Time > wildfire && c.Time <= wildfire + 10f
			&& Enum.TryParse<ActionID>(c.Action, out var id) && new Machinist(0, 0).Spec(id).IsGcd);
		return wildfire > 0f && wildfire < 15f && hypercharge > wildfire && hits >= 6;
	}

	public static void Run(string[] args)
	{
		if (args.Contains("--probe")) { ReplayM1(10); foreach (var (t, a, _, _) in Game.Casts) if (t < 32f) Console.WriteLine($"  {t,7:F2} {a}"); return; }
		var failed = Regressions();
		foreach (var f in failed) Console.WriteLine("FAIL " + f);
		if (failed.Count == 0) Console.WriteLine("PASS all Machinist regressions");
		var trace = args.SkipWhile(a => a != "--trace").Skip(1).FirstOrDefault();
		var flagged = 0;
		var total = 0;
		foreach (var fight in Fights())
		{
			if (trace != null && !fight.Name.Equals(trace, StringComparison.OrdinalIgnoreCase)) continue;
			total++;
			var line = Play(fight, trace != null);
			if (line.Contains('!')) flagged++;
			Console.WriteLine(line);
		}
		Console.WriteLine($"{total} fights, {flagged} flagged");
		if (failed.Count > 0) throw new InvalidOperationException("Machinist regressions: " + string.Join("; ", failed));
	}

	private static MCH_Plan Prepare(Fight fight)
	{
		var spans = fight.Up.Select(s => new[] { s.Item1, s.Item2 }).ToList();
		var uptime = fight.Up.Sum(s => s.Item2 - s.Item1);
		var hp = new List<float[]>();
		for (var t = 0; t <= (int)fight.Duration; t++)
			hp.Add([t, 1f - 0.999f * fight.Up.Sum(s => Math.Clamp(t - s.Item1, 0f, s.Item2 - s.Item1)) / uptime]);
		var actor = new TimelineActor("boss", 1, "Boss", spans, hp, [[0f, 100f, 108f]], fight.Duration);
		var player = fight.Buffs.Where(b => !Raid[b.Job].Debuff).Select(b => new PartyBuff(b.Status, b.Job, 1.05f, b.Start, b.End)).ToList();
		var enemy = fight.Buffs.Where(b => Raid[b.Job].Debuff).Select(b => new EnemyDebuff("boss", b.Status, b.Job, 1.05f, b.Start, b.End)).ToList();
		List<JsonElement[]> Rows(object[] row) => [row.Select(o => JsonSerializer.SerializeToElement(o)).ToArray()];
		var timeline = new Timeline("synthetic", "Sim", fight.Duration, [actor], [[0f, 100f, 100f]], Rows([0f, "boss"]), player, [], [],
			Rows([0.5f, "Drill"]), 0, null, [], [], "MCH", fight.Jobs.Append("MCH").ToList(), enemy);

		Game.BaseGcd = 2.50f;
		Game.Reset(timeline, new Machinist(0.2f, 0.2f), 0);
		Game.Level = fight.Level;
		if (!fight.Forecast) Game.ForecastOverride = (float.MaxValue, float.MaxValue);
		var rotation = new MCH_Plan();
		Set(rotation, "SyncPlusBurstPlan", "Trust party buffs");
		Set(rotation, "UseSecondBurstMedicine", "False");
		Set(rotation, "UseThirdBurstMedicine", "False");
		Set(rotation, "OpenerBurstMeds", "False");
		if (Environment.GetEnvironmentVariable("LIMIT") is { } limit) Set(rotation, "RaidBuffWaitLimit", limit);
		return rotation;
	}

	private static string Play(Fight fight, bool trace)
	{
		var rotation = Prepare(fight);

		var idle = 0f; // targetable seconds with Wildfire off cooldown and unused
		var worstIdle = 0f;
		var hypercharged = false;
		var lostHypercharge = 0;
		var casts = 0;
		var previous = 0f;
		Driver.Run(rotation, 0, false, () =>
		{


			var dt = Game.Now - previous;
			previous = Game.Now;
			var wildfires = Game.Casts.Count(c => c.Action.StartsWith("Wildfire"));
			if (wildfires != casts) { casts = wildfires; idle = 0f; }
			if (Game.Hostiles.Count > 0 && Game.InCombat && !Game.Cooldown(WildfirePvE).IsCoolingDown) idle += dt;
			worstIdle = Math.Max(worstIdle, idle);
			var has = Game.Player.HasStatus(true, RotationSolver.Engine.Data.StatusID.Hypercharged);
			// Gone without a Hypercharge in the same step: it ran out.
			if (hypercharged && !has && !(Game.Casts.Count > 0 && Game.Casts[^1].Action.StartsWith("Hypercharge") && Game.Now - Game.Casts[^1].Time < 0.1f)) lostHypercharge++;
			hypercharged = has;
		});

		if (trace) foreach (var (t, a, _, _) in Game.Casts) Console.WriteLine($"  {t,7:F2} {a}");
		var gcds = Game.Casts.Where(c => Enum.TryParse<RotationSolver.Engine.Data.ActionID>(c.Action.Split(' ')[0], out var id) && new Machinist(0, 0).Spec(id).IsGcd).Select(c => c.Time).ToList();
		var wf = Game.Casts.Where(c => c.Action.StartsWith("Wildfire")).Select(c => (c.Time, Hits: Math.Min(6, gcds.Count(g => g > c.Time && g <= c.Time + 10f)))).ToList();
		var potency = Game.DamageEvents.Sum(e => e.Damage) / fight.Duration;

		var flags = new List<string>();
		if (wf.Count == 0) flags.Add("no Wildfire");
		else if (wf[0].Time > (fight.Buffs.Count > 0 ? fight.Buffs.Min(b => b.Start) : 0f) + 20f) flags.Add($"first Wildfire {wf[0].Time:F0}s");
		if (worstIdle > 35f) flags.Add($"Wildfire idle {worstIdle:F0}s");
		var shortHits = wf.Count(w => w.Hits < 5 && fight.Up.Any(s => w.Time >= s.Item1 && w.Time + 10f <= s.Item2));
		if (shortHits > 0) flags.Add($"{shortHits} Wildfire under 5 hits");
		if (lostHypercharge > 0) flags.Add($"{lostHypercharge} free Hypercharge expired");
		return $"{fight.Name,-62} WF {string.Join(" ", wf.Select(w => $"{w.Time:F0}({w.Hits})")),-30} {potency,6:F1} p/s{(flags.Count > 0 ? "  ! " + string.Join("; ", flags) : "")}";
	}

	private static void Set(object rotation, string name, string value)
	{
		var prop = rotation.GetType().GetProperty(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
		if (!prop.PropertyType.IsEnum) { prop.SetValue(rotation, Convert.ChangeType(value, prop.PropertyType)); return; }
		var match = Enum.GetNames(prop.PropertyType).First(n => n == value
			|| prop.PropertyType.GetField(n)!.GetCustomAttributes(typeof(DescriptionAttribute), false).Cast<DescriptionAttribute>().Any(d => d.Description == value));
		prop.SetValue(rotation, Enum.Parse(prop.PropertyType, match));
	}
}
