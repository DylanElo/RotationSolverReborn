namespace FightSim;

/// <summary>Fight detection, downtime forecast, plan window visibility and range, on a two-window synthetic log.</summary>
internal static class FightProfileCheck
{
	public static void Run()
	{
		static Timeline Log(uint boss) => new("synthetic", "Player", 60f,
			[new TimelineActor("1.1", boss, "Boss", [[0, 20], [30, 60]], [[0, 1]], [[0, 100, 100], [40, 140, 100]], null)],
			[[0, 100, 100]], [], [], [], [new PlanWindow(35, 55, false)], [], 0, null, [], new(), "MCH", PlanHiddenAcrossKills: true);
		static void Require(bool ok, string what)
		{
			if (!ok) throw new InvalidOperationException("Fight profile: " + what);
		}

		Require(FightProfile.Find(Log(0x4AEC)) == FightProfile.M11S, "M11S not recognised");
		Require(FightProfile.Find(Log(0x459B)) == FightProfile.Fru, "FRU not recognised");
		Require(FightProfile.Find(Log(0x1234)) == null, "an unknown boss must have no profile");

		Game.Reset(Log(0x4AEC), new Machinist(0.2f, 0.2f), 0);
		Require(!Game.IsInFRU, "M11S must not run FRU rules");
		Require(Game.DowntimeIn == float.MaxValue && Game.DowntimeEndIn == float.MaxValue, "M11S has no downtime forecast");
		Require(Game.PlannedActions(120f).Count == 1, "plan window hidden");
		var boss = Game.Hostiles.Single();
		Require(Game.InRange(boss), "boss at the player's position is in range");
		while (Game.Now < 45f) Game.Step(0.5f);
		Require(!Game.InRange(boss) && !Game.InRange(Game.Hostiles.Single()), "boss 40y away is out of range");
		Require(Game.OutOfRange is > 4f and < 6f, $"out of range {Game.OutOfRange:F1}s, expected about 5");
		Console.WriteLine("Fight profile checks passed.");
	}
}
