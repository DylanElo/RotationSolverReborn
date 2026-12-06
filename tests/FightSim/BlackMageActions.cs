using FightSim;
using RotationSolver.Engine.Actions;
using RotationSolver.Engine.Data;
using RotationSolver.Engine.Helpers;

namespace RotationSolver.Rotations.Magical.BlackMage;

/// <summary>The role-action settings CustomRotation_Actions gives the rotations' Swiftcast and Lucid Dreaming (the fake CustomRotation has none).</summary>
public partial class BlackMageRotation
{
	static partial void ModifySwiftcastPvE(ref ActionSetting setting)
	{
		setting.StatusProvide = StatusHelper.SwiftcastStatus;
		setting.IsFriendly = true;
	}

	static partial void ModifyLucidDreamingPvE(ref ActionSetting setting)
	{
		setting.ActionCheck = () => FightSim.BlackMage.Mp < 6000f && Game.InCombat;
		setting.IsFriendly = true;
	}
}
