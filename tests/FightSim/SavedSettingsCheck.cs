using System.Text.Json;

namespace FightSim;

/// <summary>Both layouts of RotationSolver.json give the sim the same settings, and an unreadable file never passes as defaults.</summary>
internal static class SavedSettingsCheck
{
	private const string Standard = """
		{"Format":1,"Nodes":{
			"basic.timer":{"Version":1,"Values":{},"Scopes":{"job:MCH":{"Action6Head":0.15}}},
			"rotations":{"Version":1,"Values":{},"Scopes":{
				"job:MCH":{"RotationChoice":"R.MCH_Plan",
					"RotationConfigurations":{"R.MCH_Plan":{"OpenerBurstMeds":"True"}},
					"RotationActionConfig":{"7410":{"IsEnabled":false}}},
				"job:BRD":{"RotationChoice":"R.BRD_Plan"}}}},
		"Profiles":{}}
		""";

	private const string Legacy = """
		{"_action6headDict":{"MCH":0.15},
		"_rotationConfigurationsDict":{"MCH":{"R.MCH_Plan":{"OpenerBurstMeds":"True"}}},
		"_rotationActionConfigDict":{"MCH":{"7410":{"IsEnabled":false}}}}
		""";

	public static void Run()
	{
		foreach (var (layout, json) in new[] { ("standard", Standard), ("legacy", Legacy) })
		{
			var mch = Read(json, "MCH");
			Require(mch.Rotation("R.MCH_Plan") is { } values && values.GetProperty("OpenerBurstMeds").GetString() == "True", $"{layout}: rotation options not read");
			Require(mch.Rotation("R.MCH_Reborn") == null, $"{layout}: another rotation's options returned");
			Require(mch.Action(7410) is { } action && !action.GetProperty("IsEnabled").GetBoolean(), $"{layout}: action settings not read");
			Require(mch.Action(16498) == null, $"{layout}: settings invented for an unsaved action");
			Require(mch.ActionAhead == 0.15f, $"{layout}: action ahead {mch.ActionAhead}, expected 0.15");
		}

		foreach (var job in new[] { "BRD", "BLM" }) // no options saved, and no scope at all: the game runs defaults too
		{
			var settings = Read(Standard, job);
			Require(settings.Rotation("R.MCH_Plan") == null && settings.Action(7410) == null && settings.ActionAhead == null, job + ": another job's settings returned");
		}

		Throws("{}", "a file in neither layout");
		Throws("""{"Format":1,"Profiles":{}}""", "a standard file without its Nodes");
		Throws("""{"Format":2,"Nodes":{}}""", "a newer format");
		Console.WriteLine("Saved settings checks passed.");
	}

	private static SavedSettings Read(string json, string job) => SavedSettings.Read(JsonDocument.Parse(json).RootElement, job);

	private static void Throws(string json, string what)
	{
		try
		{
			Read(json, "MCH");
		}
		catch (InvalidDataException)
		{
			return;
		}
		Require(false, what + " was accepted");
	}

	private static void Require(bool ok, string what)
	{
		if (!ok) throw new InvalidOperationException("Saved settings: " + what);
	}
}
