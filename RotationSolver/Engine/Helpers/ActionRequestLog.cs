namespace RotationSolver.Engine.Helpers;

/// <summary>
/// Actions the game has accepted a request for, before any effect or status of them has arrived.
/// A server rejection withdraws one at once; one that silently never lands ages out.
/// </summary>
internal sealed class ActionRequestLog
{
	private readonly Dictionary<uint, long> _acceptedAt = [];

	internal void Record(uint actionId, long nowMs) => _acceptedAt[actionId] = nowMs;

	internal void Cancel(uint actionId) => _acceptedAt.Remove(actionId);

	internal bool Within(uint actionId, long nowMs, long windowMs)
		=> _acceptedAt.TryGetValue(actionId, out var at) && nowMs - at < windowMs;

	internal void Clear() => _acceptedAt.Clear();
}
