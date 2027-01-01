using System.Diagnostics;
using ECommons.DalamudServices;

namespace RotationSolver.Integrations.IPC;

/// <summary>Optional on-demand evidence reader. No static subscription, event, poll, selector, or legacy fallback.</summary>
internal sealed class BmrPlanOccurrenceObservationReader
{
	private readonly BmrPlanOccurrenceObservationBoundary _boundary = new();

	internal BmrPlanOccurrenceResult Read(Func<BmrPlanOccurrenceContext> currentContext, TimeSpan freshnessBudget, float lookAheadSeconds)
		=> _boundary.Read(currentContext, Fetch, Stopwatch.GetTimestamp, Stopwatch.Frequency, freshnessBudget, lookAheadSeconds);

	internal bool IsCurrent(BmrPlanOccurrenceReceipt receipt, BmrPlanOccurrenceContext context, BmrPlanOccurrenceScope scope, TimeSpan freshnessBudget)
		=> _boundary.IsCurrent(receipt, context, scope, Stopwatch.GetTimestamp(), Stopwatch.Frequency, freshnessBudget);

	private static string? Fetch(float horizon)
	{
		var subscriber = Svc.PluginInterface.GetIpcSubscriber<float, string>("BossModReborn.Plan.GetOccurrenceObservationV1");
		return subscriber.HasFunction ? subscriber.InvokeFunc(horizon) : null;
	}
}
