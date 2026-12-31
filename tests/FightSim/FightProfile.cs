using RotationSolver.Engine.Data;

namespace FightSim;

/// <summary>What a log does not say about its fight, or the rotation reads from the game: one entry per scoreable fight.</summary>
internal sealed record FightProfile(
	string Name, string BmrModule, uint TerritoryId, TerritoryContentType ContentType,
	(string Name, uint[] BaseIds)[] Phases, Dictionary<uint, float> Hitboxes, bool CheckRange)
{
	/// <summary>Enemies without a listed hitbox are adds.</summary>
	public float Hitbox(uint baseId) => Hitboxes.GetValueOrDefault(baseId, 1f);

	// Range is not applied to FRU: its recorded scores assume a player always in reach.
	public static readonly FightProfile Fru = new("FRU", "FRU", 1238, TerritoryContentType.UltimateRaids,
		[("P1", [0x459B]), ("P2", [0x459F]), ("P3", [0x45A7]), ("P4", [0x45A9, 0x45AB]), ("P5", [0x45AF])],
		new() { [0x459B] = 5f, [0x459F] = 5f, [0x45A7] = 5f, [0x45A9] = 5f, [0x45AB] = 5f, [0x45AF] = 5f }, CheckRange: false);

	// Ids and hitboxes from BossMod's M11STheTyrant module; its states flag no downtime. Territory as RSR's IsInM11S.
	public static readonly FightProfile M11S = new("M11S", "M11STheTyrant", 1325, TerritoryContentType.Raids,
		[("P1", [0x4AEC])], new() { [0x4AEC] = 5f, [0x4AED] = 2.16f }, CheckRange: true);

	// Stand-in boss for the synthetic fights of --check-mch-synced: any raid that is not FRU.
	public static readonly FightProfile Synthetic = new("Synthetic", "Synthetic", 1, TerritoryContentType.Raids,
		[("P1", [1u])], new() { [1u] = 5f }, CheckRange: false);

	// DMU ids/radii from BMR DMUEnums.cs, territory from RSR DataCenter.Territory.cs.
	// P3's other visual Kefka and P4's Neo Exdeath/Chaos are not asserted targetable.
	// No movement or range certification: synthetic actors use invented in-range positions.
	public static readonly FightProfile Dmu = new("DMU", "DMU", 1363, TerritoryContentType.UltimateRaids,
		[("P1", [0x4C30]), ("P2", [0x4C32]), ("P3", [0x4C34, 0x4C35]), ("P4", [0x482B]), ("P5", [0x4C37])],
		new() { [0x4C30] = 6f, [0x4C32] = 6.02f, [0x4C34] = 6f, [0x4C35] = 3.8f, [0x482B] = 6f, [0x4C37] = 8.01f }, CheckRange: false);

	private static readonly FightProfile[] All = [Fru, M11S, Dmu, Synthetic];

	/// <summary>The fight whose bosses the log contains, or null when there is no profile for it.</summary>
	public static FightProfile? Find(Timeline timeline)
		=> All.FirstOrDefault(p => timeline.Actors.Any(a => p.Phases.Any(phase => phase.BaseIds.Contains(a.BaseId))));
}
