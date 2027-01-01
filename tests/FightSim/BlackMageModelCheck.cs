using System.Text.Json;
using RotationSolver.Engine.Data;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

/// <summary>Independent level-100 job-guide rules, exercised against BlackMage itself,
/// not against the production selector or fitted FFLogs damage numbers.</summary>
internal static class BlackMageModelCheck
{
	private sealed record GaugeState(int Element, byte Hearts, byte Polyglot, bool Paradox, int Soul)
	{
		internal static GaugeState Read() => new(BlackMage.Gauge.Element, BlackMage.Gauge.UmbralHearts,
			BlackMage.Gauge.Polyglot, BlackMage.Gauge.Paradox, BlackMage.Gauge.AstralSoul);
	}
	private sealed record NativeObservation(long OffsetMs, string Action, GaugeState Before, GaugeState After, string[] GrantedStatuses);
	private sealed record NativeFixture(int Schema, NativeObservation[] Observations);

	public static void Run()
	{
		var errors = new List<string>();
		int checks = 0;
		void Check(string label, bool condition)
		{
			checks++;
			if (!condition) errors.Add(label);
		}

		var actor = new TimelineActor("boss", 0x45AF, "Pandora", [[0, 120]], [[0, 1]], [[0, 100, 100]], null);
		var timeline = new Timeline("BLM model rule regression", "BLM", 120, [actor], [[0, 100, 100]], [], [], [], [], [], 0,
			[], [], [], "BLM", ["BLM"], [], false);
		BlackMage Fresh(int element = 0, byte hearts = 0, byte soul = 0)
		{
			var job = new BlackMage(.2f, .2f, timeline);
			Game.Reset(timeline, job, 0);
			BlackMage.Gauge.Element = element;
			BlackMage.Gauge.UmbralHearts = hearts;
			BlackMage.Gauge.AstralSoul = soul;
			return job;
		}
		// Exercise the model's own execution transition. These are deliberately seeded job states,
		// not a rotation's chosen action nor a fabricated status transition in the test.
		void Land(BlackMage job, ActionID id) => job.Execute(job.Spec(id), null, []);

		var blm = Fresh(1, soul: 5);
		Check("Despair is available from AF I with MP", blm.GameAllows(DespairPvE));
		Land(blm, DespairPvE);
		Check("Despair takes all MP", BlackMage.Mp == 0f);
		Check("Despair grants AF III", BlackMage.Gauge.Element == 3);
		Check("Despair cannot create a sixth Astral Soul", BlackMage.Gauge.AstralSoul == 5);
		Check("Flare Star is still locked after five Soul plus Despair", !blm.GameAllows(FlareStarPvE));
		blm = Fresh(3, soul: 5);
		Land(blm, FireIvPvE);
		Check("Fire IV creates the sixth Soul and unlocks Flare Star", BlackMage.Gauge.AstralSoul == 6 && blm.GameAllows(FlareStarPvE));
		Land(blm, FlareStarPvE);
		Check("Flare Star consumes the gauge", BlackMage.Gauge.AstralSoul == 0);

		blm = Fresh(1);
		Land(blm, BlizzardIiiPvE);
		Check("AF I to UI III does not grant Paradox", !BlackMage.Gauge.Paradox);
		blm = Fresh(3);
		Land(blm, BlizzardIiiPvE);
		Check("AF III to UI III grants Paradox", BlackMage.Gauge.Paradox);
		blm = Fresh(-1, 3);
		Land(blm, FireIiiPvE);
		Check("UI I with three hearts to AF III does not grant Paradox", !BlackMage.Gauge.Paradox);
		blm = Fresh(-3, 0);
		Land(blm, FireIiiPvE);
		Check("UI III with zero hearts to AF III does not grant Paradox", !BlackMage.Gauge.Paradox);
		blm = Fresh(-3, 3);
		Land(blm, FireIiiPvE);
		Check("UI III with three hearts to AF III grants Paradox", BlackMage.Gauge.Paradox);

		blm = Fresh();
		Game.Step(6f);
		Check("No neutral-state Thunderhead from time alone", !blm.GameAllows(HighThunderPvE));
		Land(blm, FireIiiPvE);
		Check("Elemental entry grants Thunderhead", blm.GameAllows(HighThunderPvE));
		Land(blm, HighThunderPvE);
		Check("Thunder consumes Thunderhead", !blm.GameAllows(HighThunderPvE));
		Game.Step(6f);
		Check("No time-only Thunderhead regeneration", !blm.GameAllows(HighThunderPvE));
		Land(blm, FireIvPvE);
		Check("Same-element Fire IV cannot grant Thunderhead", !blm.GameAllows(HighThunderPvE));
		Land(blm, TransposePvE);
		Check("Elemental switch grants Thunderhead", blm.GameAllows(HighThunderPvE));

		blm = Fresh(-3);
		Check("Manafont unavailable in Umbral Ice", !blm.GameAllows(ManafontPvE));
		blm = Fresh();
		Check("Manafont unavailable without Astral Fire", !blm.GameAllows(ManafontPvE));
		blm = Fresh(1);
		Check("Manafont available in AF I", blm.GameAllows(ManafontPvE));
		Land(blm, ManafontPvE);
		Check("Manafont grants AF III, full MP, three hearts, Paradox and Thunderhead",
			BlackMage.Gauge.Element == 3 && BlackMage.Mp == 10000f && BlackMage.Gauge.UmbralHearts == 3 &&
			BlackMage.Gauge.Paradox && blm.GameAllows(HighThunderPvE));

		blm = Fresh(-3);
		BlackMage.Gauge.Paradox = true;
		Land(blm, ParadoxPvE);
		Check("UI Paradox costs no MP and does not grant Firestarter",
			BlackMage.Mp == 10000f && !Game.Player.Statuses.ContainsKey(StatusID.Firestarter));
		blm = Fresh(3);
		BlackMage.Gauge.Paradox = true;
		Land(blm, ParadoxPvE);
		Check("AF Paradox grants Firestarter and costs 1600 MP", Game.Player.Statuses.ContainsKey(StatusID.Firestarter) && BlackMage.Mp == 8400f);
		Game.Step(31f);
		Check("Firestarter is not timed out by 31 seconds", Game.Player.Statuses.ContainsKey(StatusID.Firestarter));

		blm = Fresh(3);
		Check("Scathe is instant without a proc", blm.BeginCast(blm.Spec(ScathePvE)) == 0f);
		Game.Player.Statuses[StatusID.Swiftcast] = 10f;
		Check("Scathe does not consume Swiftcast", blm.BeginCast(blm.Spec(ScathePvE)) == 0f &&
			Game.Player.Statuses.ContainsKey(StatusID.Swiftcast));

		blm = Fresh(3);
		Land(blm, LeyLinesPvE);
		Check("Ley Lines applies 20 seconds of haste (7.2 onward)", Game.Player.Statuses[StatusID.CircleOfPower] == 20f);
		Check("Ley Lines cannot be redeployed while its effect remains", !blm.GameAllows(LeyLinesPvE));
		Game.Step(20.1f);
		Check("Ley Lines haste does not persist beyond 20 seconds", blm.HasteFactor == 1f);
		Check("Ley Lines is no longer status-blocked", blm.GameAllows(LeyLinesPvE));

		// Actual saved action effects and gauge packets (anonymized same-timestamp groups).
		// Seed only the observed PRE-action gauge; run actual model legality and transition.
		using (var fixtureStream = typeof(BlackMageModelCheck).Assembly.GetManifestResourceStream("FightSim.BlmGaugeObservations")
			?? throw new InvalidOperationException("Missing BLM native observation fixture."))
		{
			var native = JsonSerializer.Deserialize<NativeFixture>(fixtureStream)
				?? throw new InvalidOperationException("Invalid BLM native observation fixture.");
			if (native.Schema != 1 || native.Observations.Length < 10)
				throw new InvalidOperationException("Unexpected BLM native observation schema or missing samples.");
			foreach (var sample in native.Observations)
			{
				var id = Enum.Parse<ActionID>(sample.Action);
				var before = sample.Before;
				blm = Fresh(before.Element, before.Hearts, (byte)before.Soul);
				BlackMage.Gauge.Polyglot = before.Polyglot;
				BlackMage.Gauge.Paradox = before.Paradox;
				var prefix = $"Observed +{sample.OffsetMs}ms {sample.Action}";
				Check($"{prefix}: legal action", blm.GameAllows(id));
				Land(blm, id);
				var actual = GaugeState.Read();
				Check($"{prefix}: gauge expected {sample.After}, got {actual}", actual == sample.After);
				foreach (var granted in sample.GrantedStatuses)
					Check($"{prefix}: observed status grant {granted}", Game.Player.Statuses.ContainsKey(Enum.Parse<StatusID>(granted)));
			}
		}

		blm = Fresh(3, soul: 5);
		Land(blm, BlizzardIiiPvE);
		Check("Direct switch out of Astral Fire clears Astral Soul", BlackMage.Gauge.Element == -3 && BlackMage.Gauge.AstralSoul == 0);
		blm = Fresh(3, soul: 3);
		Land(blm, TransposePvE);
		Land(blm, FireIiiPvE);
		for (int i = 0; i < 3; i++) Land(blm, FireIvPvE);
		Check("Returning to AF cannot combine old and new Soul across a stance change",
			BlackMage.Gauge.AstralSoul == 3 && !blm.GameAllows(FlareStarPvE));

		foreach (var failure in errors) Console.Error.WriteLine($"FAIL: {failure}");
		if (errors.Count > 0) throw new InvalidOperationException($"BLM model: {errors.Count} of {checks} rule checks failed.");
		Console.WriteLine($"BLM model: {checks} rule checks passed.");
	}
}
