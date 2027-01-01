using System.Diagnostics;
using ECommons.DalamudServices;

namespace RotationSolver.Integrations.IPC;

/// <summary>Optional on-demand V1 IPC adapter. No static binding, event subscription, polling, or legacy IPC fallback.</summary>
internal sealed class BmrTimelineObservationReader
{
	private readonly BmrTimelineObservationBoundary _boundary = new();

	internal BmrObservationResult Read(Func<BmrObservationContext> currentContext, TimeSpan freshnessBudget, float lookAheadSeconds)
		=> _boundary.Read(currentContext, Fetch, Stopwatch.GetTimestamp, Stopwatch.Frequency, freshnessBudget, lookAheadSeconds);

	internal bool IsCurrent(BmrObservationReceipt receipt, BmrObservationContext context, BmrObservationGeneration generation, TimeSpan freshnessBudget)
		=> _boundary.IsCurrent(receipt, context, generation, Stopwatch.GetTimestamp(), Stopwatch.Frequency, freshnessBudget);

	private static string? Fetch(ulong actorInstanceId, float horizon)
		=> Svc.PluginInterface.GetIpcSubscriber<ulong, float, string>("BossModReborn.Timeline.GetObservationV1").InvokeFunc(actorInstanceId, horizon);
}
