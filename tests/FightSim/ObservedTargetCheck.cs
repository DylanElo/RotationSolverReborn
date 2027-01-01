using System.Text.Json;

namespace FightSim;

/// <summary>Prefix-invariance control for the actual Game.Refresh target choice.</summary>
internal static class ObservedTargetCheck
{
	public static void Run(Timeline template)
	{
		TimelineActor Actor(string key, uint baseId, float start, float end)
			=> new(key, baseId, key, [[start, end]], [[0f, 1f]], [[0f, 100f, 100f]], null);
		JsonElement[] Switch(float at, string key)
			=> [JsonSerializer.SerializeToElement(at), JsonSerializer.SerializeToElement(key)];
		Timeline Scenario(string future, bool initial)
			=> template with
			{
				Duration = 100f,
				Actors = [Actor("initial", 0x459B, 0, 3), Actor("first", 0x459F, 4, 100), Actor("second", 0x45A7, 4, 100)],
				PlayerTarget = initial ? [Switch(0, "initial"), Switch(8, future)] : [Switch(8, future)],
				PlayerPos = [[0f, 100f, 100f]], LoggedCasts = [], LoggedHits = [],
				PartyBuffs = [], PlayerDebuffs = [], EnemyDebuffs = [], EnemyCasts = [], PlanWindows = [],
			};
		string?[] Observe(string future, bool initial, bool observedOnly)
		{
			Game.Reset(Scenario(future, initial), new Bard(.2f, .2f), 0, observedOnly);
			var result = new List<string?> { Game.Target?.Name };
			foreach (var at in new[] { 2f, 3.5f, 4.5f, 7.9f, 8.1f })
			{
				Game.Step(at - Game.Now);
				result.Add(Game.Target?.Name);
			}
			return result.ToArray();
		}

		foreach (var initial in new[] { true, false })
		{
			var a = Observe("first", initial, true);
			var b = Observe("second", initial, true);
			var oracleA = Observe("first", initial, false);
			var oracleB = Observe("second", initial, false);
			if (!a[..^1].SequenceEqual(b[..^1]))
				throw new Exception("Future player target changed the observed-target prefix");
			if (!a[..^1].SequenceEqual(new string?[] { "initial", "initial", null, "first", "first" }))
				throw new Exception("Observed target or live fallback/empty actor selection incorrect");
			if (a[^1] != "first" || b[^1] != "second")
				throw new Exception("Reached target switch was not honored");
			if (oracleA[..^1].SequenceEqual(oracleB[..^1]))
				throw new Exception("Oracle negative control did not expose future player target");
		}
		Console.WriteLine("Observed target: 2 causal prefix controls and 2 oracle negative controls passed.");
	}
}
