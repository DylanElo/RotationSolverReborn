namespace RotationSolver.Updaters;

internal static class NoCastingStatusWindow
{
	// Lindwurm's facing-dependent knockbacks/cones resolve at expiry. Match
	// DoAction's three-second stop window, rather than cancelling for all 32 seconds.
	// DMU's Acceleration Bomb (5546, 50s or more) also only checks at expiry: without the
	// window auto attacks stay off for the whole debuff.
	// Other configured statuses retain their existing immediate cancellation.
	internal static bool IsActive(uint statusId, float remainingTime) => statusId switch
	{
		4747 or 4748 or 4759 or 4760 or 4751 or 4976 or 5546 => remainingTime < 3f,
		_ => true,
	};
}
