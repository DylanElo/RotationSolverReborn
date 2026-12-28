using System.Text.Json;

namespace FightSim;

/// <summary>
/// One job's RSR settings from RotationSolver.json, in either layout: the old flat one (<c>_rotationConfigurationsDict[job]</c>)
/// or the standard one (<c>Nodes.&lt;node&gt;.Scopes["job:XXX"].&lt;Setting&gt;</c>). Anything not saved is null and stays at the
/// default, as in game; a file in neither layout throws instead of passing for defaults.
/// </summary>
internal sealed record SavedSettings(JsonElement? Rotations, JsonElement? Actions, float? ActionAhead)
{
	public static SavedSettings Read(JsonElement root, string job)
	{
		if (Member(root, "Format") is { } format)
		{
			if (format.ValueKind != JsonValueKind.Number || format.GetInt32() != 1 || Member(root, "Nodes") is not { } nodes)
				throw new InvalidDataException($"RotationSolver.json: unsupported standard format {format}");
			JsonElement? Scoped(string node, string setting) => Member(Member(Member(Member(nodes, node), "Scopes"), "job:" + job), setting);
			return new(Scoped("rotations", "RotationConfigurations"), Scoped("rotations", "RotationActionConfig"),
				Scoped("basic.timer", "Action6Head")?.GetSingle());
		}

		if (Member(root, "_rotationConfigurationsDict") is not { } rotations)
			throw new InvalidDataException("RotationSolver.json: neither the standard nor the old settings layout");
		return new(Member(rotations, job), Member(Member(root, "_rotationActionConfigDict"), job),
			Member(Member(root, "_action6headDict"), job)?.GetSingle());
	}

	public JsonElement? Rotation(string rotationType) => Member(Rotations, rotationType);

	public JsonElement? Action(uint gameId) => Member(Actions, gameId.ToString());

	private static JsonElement? Member(JsonElement? element, string name)
		=> element is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var value) ? value : null;
}
