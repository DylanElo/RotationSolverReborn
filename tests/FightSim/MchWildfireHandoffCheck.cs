using System.Reflection;
using RotationSolver.Engine.Data;
using RotationSolver.RebornRotations.Ranged;
using RotationSolver.Rotations.Ranged.Machinist;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

/// <summary>
/// M10S, 31 Dec: Full Metal Field, then Wildfire, and Reassemble took the only weave left because the Wildfire buff
/// had not arrived yet. Hypercharge came after a late Drill and three Wildfires lost their sixth hit.
/// </summary>
internal static class MchWildfireHandoffCheck
{
	public static void Run()
	{
		var checks = 0;
		foreach (var (mode, buffUp) in new[] { ("buff not yet up", false), ("buff up", true) })
		{
			var rotation = (MCH_Plan)typeof(MchQueenDecisionCheck).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Static)!
				.Invoke(null, [0x45A3u, 100f, true, 1f, null])!;
			// Party buffs are not the subject: the Personal plan keeps Reassemble from waiting for them, so it competes.
			var plan = typeof(MCH_Plan).GetProperty("SyncPlusBurstPlan", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			Require(plan != null, "burst plan setting missing");
			plan!.SetValue(rotation, Enum.Parse(plan.PropertyType, "Personal"));
			Game.TtkOverride = 250;
			Machinist.Gauge.Heat = 50;
			Machinist.Gauge.Battery = 0;
			Game.Player.Statuses[StatusID.FullMetalMachinist] = 25;
			Game.Cooldown(ReassemblePvE).FullAt = 0;
			Game.Cooldown(DrillPvE).FullAt = 0;
			Game.Cooldown(WildfirePvE).FullAt = 0;
			Require(MCH_Reborn.FullMetalFieldPvE.CanUse(out var field, skipTTKCheck: true), "Full Metal Field setup unavailable");
			Game.Execute(field);
			Game.Step(.7f);
			Require(MCH_Reborn.WildfirePvE.CanUse(out var wildfire, skipTTKCheck: true), "Wildfire setup unavailable");
			Game.Execute(wildfire);
			Game.Step(.7f);
			if (!buffUp)
			{
				Game.Player.Statuses.Remove(StatusID.Wildfire_1946);
				Game.Target.Statuses.Remove(StatusID.Wildfire);
			}
			Require(MCH_Reborn.DrillPvE.CanUse(out var drill, skipTTKCheck: true), "Drill setup unavailable");
			var selected = rotation.NextAbility(drill);
			Require(selected?.ID == (uint)HyperchargePvE,
				$"{mode}: Hypercharge takes the weave after Full Metal Field and Wildfire, not {(selected == null ? "nothing" : ((ActionID)selected.ID).ToString())}");
			checks++;
		}
		// M9S, 2 Jan: the game had accepted Wildfire, but neither its buff nor its effect was there to read when the
		// weave behind it was chosen, and Reassemble took it. Each case starts from that state.
		foreach (var (name, requested, rejected, wait, hypercharge) in new[]
		{
			("accepted request, nothing back yet", true, false, 0f, true),
			// 0.7s has passed at wait 0; M9S showed the buff 0.9s after the press, so the request must still count then.
			("accepted request, as old as the M9S buff delay", true, false, .2f, true),
			("no accepted request", false, false, 0f, false),
			("request the server rejected", true, true, 0f, false),
			("accepted request that never lands", true, false, 1.5f, false),
		})
		{
			var rotation = (MCH_Plan)typeof(MchQueenDecisionCheck).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Static)!
				.Invoke(null, [0x45A3u, 100f, true, 1f, null])!;
			RotationSolver.Engine.State.DataCenter.Requests.Clear();
			var plan = typeof(MCH_Plan).GetProperty("SyncPlusBurstPlan", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			plan!.SetValue(rotation, Enum.Parse(plan.PropertyType, "Personal"));
			Game.TtkOverride = 250;
			Machinist.Gauge.Heat = 0;
			Machinist.Gauge.Battery = 60;
			Game.Player.Statuses[StatusID.FullMetalMachinist] = 25;
			Game.Cooldown(ReassemblePvE).FullAt = 0;
			Game.Cooldown(DrillPvE).FullAt = 0;
			Game.Cooldown(WildfirePvE).FullAt = 0;
			Require(MCH_Reborn.FullMetalFieldPvE.CanUse(out var field, skipTTKCheck: true), "Full Metal Field setup unavailable");
			Game.Execute(field);
			Game.Step(.7f);
			Game.Player.Statuses[StatusID.Hypercharged] = 25;
			var lastAction = typeof(Game).GetProperty("LastAction")!;
			var beforeWildfire = lastAction.GetValue(null);
			Require(MCH_Reborn.WildfirePvE.CanUse(out var wildfire, skipTTKCheck: true), "Wildfire setup unavailable");
			Game.Execute(wildfire);
			var id = MCH_Reborn.WildfirePvE.ID;
			if (requested) RotationSolver.Engine.State.DataCenter.Requests.Record(id, (long)(Game.Now * 1000));
			if (rejected) RotationSolver.Engine.State.DataCenter.Requests.Cancel(id);
			Game.Step(.7f + wait);
			Game.Player.Statuses.Remove(StatusID.Wildfire_1946);
			Game.Target.Statuses.Remove(StatusID.Wildfire);
			lastAction.SetValue(null, beforeWildfire);
			Require(MCH_Reborn.DrillPvE.CanUse(out var drill, skipTTKCheck: true, usedUp: true), "Drill setup unavailable");
			var selected = rotation.NextAbility(drill);
			Require((selected?.ID == (uint)HyperchargePvE) == hypercharge,
				$"{name}: got {(selected == null ? "nothing" : ((ActionID)selected.ID).ToString())}");
			if (!hypercharge) Require(rotation.NextGcd() != null, name + ": the GCD must not wait for Hypercharge");
			RotationSolver.Engine.State.DataCenter.Requests.Clear();
			checks++;
		}
		// Wildfire up, Hypercharge ready: the GCD waits for it only while a weave is left to put it in.
		foreach (var spent in new[] { false, true })
		{
			var rotation = (MCH_Plan)typeof(MchQueenDecisionCheck).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Static)!
				.Invoke(null, [0x45A3u, 100f, true, 1f, null])!;
			Game.TtkOverride = 250;
			Machinist.Gauge.Heat = 50;
			Game.Player.Statuses[StatusID.Wildfire_1946] = 8;
			RotationSolver.Engine.State.DataCenter.Weaves = null;
			RotationSolver.Engine.State.DataCenter.WeaveSlotsSpent = spent;
			var held = rotation.NextGcd() == null;
			RotationSolver.Engine.State.DataCenter.WeaveSlotsSpent = false;
			Require(held != spent, spent ? "GCD held for a Hypercharge that has no weave left" : "GCD not held for the Hypercharge");
			checks++;
		}
		// FRU P4, 31 Dec: prepared FMF, capped paid Heat, open plan and first buff due in .9s.
		// Run the production ability selector with the same simulated boundary as the M10S checks.
		{
			var rotation = (MCH_Plan)typeof(MchQueenDecisionCheck).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Static)!
				.Invoke(null, [0x45A9u, 633.3f, true, 1f, null])!;
			Game.TtkOverride = 250;
			Game.Timeline.PlanWindows.Add(new(631.1f, 651.1f, false));
			Game.Timeline.PartyBuffs.Add(new("Starry Muse", "PCT", 1.05f, 634.2f, 654.2f));
			Machinist.Gauge.Heat = 100;
			Game.Player.Statuses[StatusID.FullMetalMachinist] = 20;
			Game.Cooldown(WildfirePvE).FullAt = 0;
			Game.Step(.01f);
			var noGcd = RotationSolver.Engine.Actions.BaseAction.Create(None, (ref RotationSolver.Engine.Actions.ActionSetting _) => { });
			Require(rotation.NextAbility(noGcd)?.ID != (uint)HyperchargePvE,
				"prepared P4 payload must not spend paid Heat at 0/1 buffs");
			Game.Step(1f);
			Require(rotation.NextAbility(noGcd)?.ID != (uint)HyperchargePvE,
				"arriving buffs do not invert the Full Metal Field/Wildfire handoff");
			checks += 2;
		}
		Console.WriteLine($"MCH Wildfire to Hypercharge handoff: {checks} selector scenarios passed.");
	}

	private static void Require(bool value, string message)
	{
		if (!value) throw new InvalidOperationException(message);
	}
}
