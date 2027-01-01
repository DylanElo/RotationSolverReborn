// Minimal synthetic ECommons boundary. Exact field names/types/indexer match the 3.2.1.31
// package source (19c57dbe69e6a578a2f9947163bcca6fb5d1772f).
namespace ECommons.Hooks.ActionEffectTypes;

public enum ActionEffectType : byte
{
	Nothing = 0, Damage = 3, ApplyStatusEffectTarget = 14, ApplyStatusEffectSource = 15,
	LoseStatusEffectTarget = 17, StatusNoEffect = 20,
}

public struct EffectEntry
{
	public ActionEffectType type;
	public byte param0, param1, param2, mult, flags;
	public ushort value;
}

public readonly record struct TargetEffect(ulong TargetID, EffectEntry[] Entries)
{
	public EffectEntry this[int index] => index >= 0 && index < Entries.Length && index < 8 ? Entries[index] : default;

	// The original ECommons implementation returns only its first matching slot.
	public bool GetSpecificTypeEffect(ActionEffectType type, out EffectEntry effect)
	{
		for (var i = 0; i < 8; i++)
			if (this[i].type == type) { effect = this[i]; return true; }
		effect = default;
		return false;
	}
}
public struct EffectHeader
{
	public uint ActionID;
	public uint GlobalEffectCounter;
	public ushort SourceSequence;
	public byte ActionTypeByte;
}
public readonly record struct ActionEffectSet(EffectHeader Header, TargetEffect[] TargetEffects)
{
	// Reproduce ECommons 3.2.1.31's existing projection, not a new application model.
	public Dictionary<ulong, uint> GetSpecificTypeEffect(ActionEffectType type)
	{
		var result = new Dictionary<ulong, uint>();
		foreach (var effect in TargetEffects)
		{
			if (effect.GetSpecificTypeEffect(type, out var e))
				result[effect.TargetID] = e.value;
		}
		return result;
	}
}
