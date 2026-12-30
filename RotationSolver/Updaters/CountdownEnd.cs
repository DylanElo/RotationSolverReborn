namespace RotationSolver.Updaters;

internal static class CountdownEnd
{
	private const float MinRemaining = 0.2f;
	private const float Tolerance = 0.1f;

	// A countdown reads 0 both when it is cancelled and when it runs out. It was cancelled only if it vanished before it
	// could have run out: a frame gap at the pull can step straight from the last reading to 0.
	internal static bool WasCancelled(float lastRemaining, float secondsSinceLast, bool inCombat)
		=> !inCombat && lastRemaining > MinRemaining && secondsSinceLast < lastRemaining - Tolerance;
}
