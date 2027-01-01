using ECommons.Hooks.ActionEffectTypes;

namespace RotationSolver.Engine.Helpers;

/// <summary>
/// Copy native ActionEffectSet payload while its ECommons TargetEffect pointers are still valid.
/// The producer never stores native objects/pointers or reads a selection/plan/CurrentTarget.
/// </summary>
internal static class StatusEffectObservationProducer
{
	internal static int Observe(StatusEffectObservationLedger ledger, long generation, long observedAtMs,
		uint territoryId, bool inCombatAtObservation, ulong observedSourceId, ActionEffectSet set)
	{
		if (set.TargetEffects == null) return 0;
		List<StatusEffectObservation>? batch = null;
		for (var row = 0; row < set.TargetEffects.Length; row++)
		{
			var target = set.TargetEffects[row];
			// ECommons TargetEffect exposes the eight native slots individually; its
			// GetSpecificTypeEffect returns only the first matching slot. Preserve all.
			for (var slot = 0; slot < 8; slot++)
			{
				var entry = target[slot];
				var kind = entry.type switch
				{
					ActionEffectType.ApplyStatusEffectTarget => ObservedStatusEffectKind.ApplyTarget,
					ActionEffectType.ApplyStatusEffectSource => ObservedStatusEffectKind.ApplySource,
					_ => (ObservedStatusEffectKind)0,
				};
				if (kind == 0 || entry.value == 0) continue;
				var e = new StatusEffectObservation(generation, observedAtMs, territoryId, inCombatAtObservation,
					observedSourceId, target.TargetID, set.Header.ActionID, set.Header.ActionTypeByte,
					set.Header.SourceSequence, set.Header.GlobalEffectCounter, row, slot, kind, entry.value,
					entry.param0, entry.param1, entry.param2, entry.mult, entry.flags);
				(batch ??= []).Add(e);
			}
		}
		return batch == null ? 0 : ledger.ObserveBatch(batch);
	}
}
