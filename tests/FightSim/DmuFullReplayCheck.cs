using System.Reflection;
using System.Text.Json;
using RotationSolver.Engine.Actions;
using RotationSolver.Engine.Data;
using RotationSolver.RebornRotations.Ranged;
using RotationSolver.Rotations;
using RotationSolver.Rotations.Ranged.Machinist;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

/// <summary>Continuous synthetic DMU replay. No game/IPC, no assertion of a real P5 clear.</summary>
internal static class DmuFullReplayCheck
{
	private sealed record Scenario(string Name, float[] Up, float[] Gaps, float P3EarlierEnd, bool UsePlan);
	private sealed record Phase(string Id, float Start, float End);
	public static void Run()
	{
		// Source: dmu-mch-plan.json at a89766f3 (itself explicitly nominal).
		// Early-bound cases approximate observed P1 last MCH hit (~187s)
		// and first P2 hit (~198s), not exact targetability. All later windows
		// (including P2 completion), HP, positions, buffs and kill orders synthetic.
		var cases = new Scenario[]
		{
			new("nominal", [201.9f, 173.5f, 304.6f, 128.7f, 221.6f], [10.3f, 46.2f, 2.1f, 31.1f], 0, true),
			new("early-bound", [187f, 173.5f, 304.6f, 128.7f, 221.6f], [11f, 46.2f, 2.1f, 31.1f], 0, true),
			new("asymmetric-p3-fast-p4", [187f, 150f, 280f, 105f, 200f], [11f, 46.2f, 2.1f, 31.1f], 19f, true),
			new("slow-push", [201.9f, 173.5f, 304.6f, 135.1f, 221.6f], [10.3f, 46.2f, 2.1f, 35f], 8f, true),
			new("no-plan", [187f, 173.5f, 304.6f, 128.7f, 221.6f], [11f, 46.2f, 2.1f, 31.1f], 12f, false),
		};
		foreach (var c in cases)
			for (var seed = 0; seed < 2; seed++) Run(c, seed);
		Console.WriteLine("DMU full-fight offline replay: 5 synthetic scenarios x 2 deterministic seeds.");
	}

	private static void Run(Scenario c, int seed)
	{
		var phases = new List<Phase>();
		float cursor = 0f;
		for (var i = 0; i < c.Up.Length; i++)
		{
			phases.Add(new($"P{i + 1}", cursor, cursor + c.Up[i]));
			cursor += c.Up[i] + (i < c.Gaps.Length ? c.Gaps[i] : 0);
		}
		var actors = new List<TimelineActor>();
		void Boss(int phaseIndex, uint oid, string key, float shorten = 0f, float x = 100f)
		{
			var p = phases[phaseIndex];
			var end = p.End - shorten;
			float threshold = phaseIndex == 0 ? .149f : phaseIndex == 3 ? .249f : .01f;
			var hp = Enumerable.Range(0, (int)((end - p.Start) * 10))
				.Select(i => new[]{p.Start + i / 10f, Math.Max(threshold, 1f - (1f - threshold) * (i / 10f) / (end - p.Start))}).ToList();
			actors.Add(new TimelineActor(key, oid, key, [[p.Start, end]], hp, [[p.Start, x, 100f]], null, PresentFrom: p.Start));
		}
		Boss(0, 0x4C30, "P1");
		Boss(1, 0x4C32, "P2");
		Boss(2, 0x4C34, "P3a", c.P3EarlierEnd, 96f);
		Boss(2, 0x4C35, "P3b", 0, 104f);
		Boss(3, 0x482B, "P4");
		Boss(4, 0x4C37, "P5");

		// An authored synthetic schedule: 120s recast, wait for a >=12s
		// window. Party buffs intentionally idealized, not observed or generated on the fly.
		var windows = new List<PlanWindow>();
		var buffs = new List<PartyBuff>();
		float due = 0f, lastPotion = -270f;
		foreach (var p in phases)
		{
			var t = Math.Max(due, p.Start);
			while (t + 12 <= p.End)
			{
				var end = Math.Min(t + 20, p.End);
				var potion = t - lastPotion >= 270;
				if (potion) lastPotion = t;
				if (c.UsePlan) windows.Add(new(t, end, potion));
				buffs.Add(new("Divination", "AST", 1.06f, t, end));
				buffs.Add(new("Starry Muse", "PCT", 1.05f, t, end));
				due = t += 120;
			}
		}

		var timeline = new Timeline($"DMU synthetic {c.Name}", "MCH", phases[^1].End, actors,
			[[0,100,100]], [], buffs, [], windows, [], 0, [], [], [], "MCH", ["MCH","AST","PCT"], []);
		Game.Reset(timeline, new Machinist(.2f, .2f), seed);
		Game.BaseGcd = 2.50f;
		Game.ActionAhead = .25f;
		if (Game.Profile != FightProfile.Dmu || Game.IsInFRU || DataCenter.TerritoryID != 1363)
			throw new InvalidOperationException("DMU territory/profile mismatch");
		foreach (var property in typeof(MachinistRotation).GetProperties(BindingFlags.Public | BindingFlags.Static))
			if (property.GetValue(null) is IBaseAction action)
			{
				var defaults = action.Setting.CreateConfig?.Invoke() ?? new ActionConfig();
				action.Config.IsEnabled = true;
				action.Config.TimeToKill = defaults.TimeToKill;
				action.Config.AoeCount = defaults.AoeCount;
				action.Config.StatusRefreshGcdCount = defaults.StatusRefreshGcdCount;
			}
		var rotation = new MCH_Plan();
		var transitions = new List<object>();
		var phaseAt = -1;
		bool finalSeen = false;
		Driver.Run(rotation, seed, replayUtilities: false, afterStep: () =>
		{
			var p = phases.FindIndex(p => Game.Now >= p.Start && Game.Now < p.End);
			if (p != phaseAt)
			{
				transitions.Add(new { phase = p < 0 ? "DT" : phases[p].Id, time = Game.Now,
					heat = Machinist.Gauge.Heat, battery = Machinist.Gauge.Battery,
					wildfireCooldown = Math.Max(0, Game.Cooldown(WildfirePvE).FullAt - Game.Now),
					barrelCooldown = Math.Max(0, Game.Cooldown(BarrelStabilizerPvE).FullAt - Game.Now),
					hasBarrelToken = Game.Player.HasStatus(false, StatusID.Hypercharged) });
				if (p == 4 && Game.Player.HasStatus(false, StatusID.Hypercharged))
					throw new InvalidOperationException($"{c.Name}: P4 Barrel token unexpectedly survives >30s exit downtime");
				phaseAt = p;
			}
			// FightSim fake boundary mirrors the production FinalKillCheck (separate compiled source check).
			if (!float.IsNaN(CustomRotation.FinalKillIn))
			{
				if (p != 4) throw new InvalidOperationException($"{c.Name}: FinalKillIn unexpectedly visible in {p}");
				finalSeen = true;
			}
		});
		if (!finalSeen) throw new InvalidOperationException($"{c.Name}: final kill never observed");

		var casts = Game.Casts.Where(x => !x.Action.StartsWith("NOTE ")).ToList();
		bool Active(string target, float at) => actors.Any(a => a.Key == target && a.Spans.Any(s => at >= s[0] && at < s[1]));
		foreach (var cast in casts.Where(cast => cast.Target != null))
			if (!Active(cast.Target!, cast.Time))
				throw new InvalidOperationException($"{c.Name}: targeted {cast.Action} outside targetable interval");
		foreach (var hit in Game.DamageApplications.Where(hit => hit.Applied && hit.Target != null))
			if (!Active(hit.Target!, hit.Time))
				throw new InvalidOperationException($"{c.Name}: applied damage outside targetable interval");
		var wildfires = casts.Where(x => x.Action == nameof(WildfirePvE)).Select(w =>
		{
			// Report actual same-target modeled damage applications, not a claimed server stack count.
			var detonation = Game.DamageApplications.FirstOrDefault(a => a.Action == "Wildfire" && a.Target == w.Target && a.Time >= w.Time && a.Time < w.Time + 10.1f);
			var appHits = Game.DamageApplications.Count(a => a.Applied && a.Target == w.Target && a.Time >= w.Time && a.Time < (detonation?.Time ?? w.Time + 10f)
				&& a.Action is "BlazingShot" or "HeatedSplitShot" or "HeatedSlugShot" or "HeatedCleanShot" or "Drill" or "AirAnchor" or "ChainSaw" or "Excavator" or "FullMetalField" or "Scattergun" or "AutoCrossbow");
			return new { time = w.Time, target = w.Target, sameTargetWeaponskillApplications = appHits,
				detonationTime = detonation?.Time, detonationApplied = detonation?.Applied ?? false,
				detonationDamage = detonation?.Damage ?? 0 };
		}).ToArray();
		if (wildfires.Any(w => !w.detonationApplied || w.sameTargetWeaponskillApplications < 6))
			throw new InvalidOperationException($"{c.Name}: modeled full Wildfire window lost a detonation or a same-target weapon-skill application");
		var phaseResults = phases.Select(p => new { phase = p.Id, start = p.Start, end = p.End,
			targetedCasts = casts.Count(x => x.Target != null && x.Time >= p.Start && x.Time < p.End),
			wildfires = wildfires.Count(w => w.time >= p.Start && w.time < p.End),
			potency = Game.DamageEvents.Where(d => d.Time >= p.Start && d.Time < p.End).Sum(d => d.Damage) }).ToArray();
		if (phaseResults.Any(p => p.targetedCasts == 0 || p.potency <= 0))
			throw new InvalidOperationException($"{c.Name}: missing phase coverage");
		if (c.P3EarlierEnd > 0 && !casts.Any(x => x.Target == "P3b" && x.Time >= phases[2].End - c.P3EarlierEnd))
			throw new InvalidOperationException($"{c.Name}: missing continued P3 damage on the remaining boss");
		if (wildfires.Length == 0 || wildfires.Zip(wildfires.Skip(1)).Any(p => p.Second.time - p.First.time < 119.98f))
			throw new InvalidOperationException($"{c.Name}: invalid continuous Wildfire recast");
		Console.WriteLine("DMU_REPLAY " + JsonSerializer.Serialize(new { scenario = c.Name, seed, phases = phaseResults,
			transitions, wildfires, casts = casts.Select(x => new { x.Time, x.Action, x.Target, x.Damage }),
			applications = Game.DamageApplications.Select(x => new { x.Time, x.Action, x.Target, x.Damage, x.RequestedDamage, x.Applied }) }));
	}
}
