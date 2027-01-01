using System.Text.Json;
using System.Text.Json.Serialization;
using JsonException = System.Text.Json.JsonException;

namespace RotationSolver.Integrations.IPC;

// This boundary accepts observed facts and conditional authored estimates as different types.
// It never turns a state countdown into proof of actor lifetime or future attackability.
internal readonly record struct BmrObservationActorKey(ulong InstanceID, uint OID, int? SpawnIndex = null);
internal readonly record struct BmrObservationContext(Guid ConsumerEpoch, ushort TerritoryID, ushort? ContentID, BmrObservationActorKey Actor);
internal readonly record struct BmrObservationGeneration(Guid ProviderSession, Guid StateMachineIdentity, ulong ActivationSequence,
	ulong TransitionSequence, int PhaseIndex, uint StateID);
internal sealed record BmrObservedFrame(uint ObservationTick, ulong FrameQpc, ulong QpcFrequency, long WorldFrameTimestampTicks);
internal sealed record BmrObservedCast(uint ActionID, string ActionType, uint RawActionID, ulong TargetInstanceID,
	float? ReportedElapsedSeconds, float? ReportedTotalSeconds, float? ReportedRemainingSeconds, bool Interruptible, bool EventHappened);
internal sealed record BmrObservedActor(ulong InstanceID, uint OID, int SpawnIndex, string ActorType, bool Targetable,
	bool Dead, bool Destroyed, bool Ally, uint CurrentHP, uint MaxHP, BmrObservedCast? ObservedCast);
internal sealed record BmrObservedModule(string ModuleType, ulong PrimaryActorInstanceID, uint PrimaryActorOID, Guid StateMachineIdentity,
	ulong ActivationSequence, ulong TransitionSequence, long StateMachineUpdatedAtTicks, long StateEnteredAtTicks,
	bool StateFrameAligned, int PhaseIndex, string? PhaseName, uint? StateID, string? StateName, float? ElapsedSeconds, bool PhaseConditionMayInterrupt);
internal sealed record BmrNominalTargetabilityDeclaration(string Subject, bool ExpectedTargetable, float? MinimumCheckDelaySeconds);
internal sealed record BmrNominalState(uint StateID, string Name, string[] EndHints, float? AuthoredDurationSeconds, float? EstimatedStartsIn,
	float? EstimatedEndsIn, string Timing, int SuccessorCount, uint[] SuccessorIDs, BmrNominalTargetabilityDeclaration? TargetabilityCheck);
internal sealed record BmrNominalForecast(float LookAheadSeconds, float? CurrentNominalRemainingSeconds, bool CurrentStateOverdue,
	string StopReason, BmrNominalState[] States);

internal sealed record BmrObservationReceipt(BmrObservationContext Context, BmrObservationGeneration Generation, BmrObservedFrame Frame,
	BmrObservedModule Module, BmrObservedActor Actor, BmrObservedActor? ObservedPrimaryActor, ulong PlayerTargetInstanceID,
	BmrNominalForecast? NominalForecast, string NominalStatus, long RequestQpc, long ReceiptQpc, long AcceptedQpc, TimeSpan FreshnessBudget);
internal enum BmrObservationFailure
{
	None, InvalidRequest, ContextChanged, TransportUnavailable, Malformed, UnsupportedSchema, NoActiveModule, EncounterMismatch,
	ActorMismatch, StaleOrClockMismatch, ProviderGenerationChanged, OutOfOrder, ConcurrentRead,
}
internal readonly record struct BmrObservationResult(BmrObservationReceipt? Receipt, BmrObservationFailure Failure);

// One instance per consumer. The caller owns a unique epoch for a combat/context lifetime.
// All methods are synchronous; the optional IPC adapter calls from the normal framework thread.
internal sealed class BmrTimelineObservationBoundary
{
	private sealed record WireSnapshot(int SchemaVersion, Guid ProviderSession, uint ObservationTick, ulong FrameQpc, ulong QpcFrequency,
		long WorldFrameTimestampTicks, ushort TerritoryID, ushort ContentID, string Availability, ulong PlayerTargetInstanceID,
		ulong RequestedActorInstanceID, BmrObservedActor? RequestedActor, BmrObservedActor? ObservedPrimaryActor, BmrObservedModule? Module,
		BmrNominalForecast? NominalForecast);

	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		RespectRequiredConstructorParameters = true, MaxDepth = 16, PropertyNameCaseInsensitive = false,
		NumberHandling = JsonNumberHandling.Strict,
	};
	private const int MaxJsonChars = 131072;
	private Guid _consumerEpoch;
	private bool _revoked;
	private BmrObservationGeneration? _highWater;
	private ulong _lastFrameQpc;
	private long _stateEnteredAtTicks;
	private BmrObservationReceipt? _latest;
	private int _reading;

	internal BmrObservationResult Read(Func<BmrObservationContext> currentContext, Func<ulong, float, string?> fetch,
		Func<long> clock, long qpcFrequency, TimeSpan freshnessBudget, float lookAheadSeconds)
	{
		if (Interlocked.Exchange(ref _reading, 1) != 0)
			return new(null, BmrObservationFailure.ConcurrentRead);
		// A failed attempt never leaves the previous receipt usable.
		_latest = null;
		try
		{
			var before = currentContext();
			if (!ValidContext(before) || qpcFrequency <= 0 || freshnessBudget <= TimeSpan.Zero
				|| !float.IsFinite(lookAheadSeconds) || lookAheadSeconds is < 0 or > 120)
				return new(null, BmrObservationFailure.InvalidRequest);

			if (_consumerEpoch != before.ConsumerEpoch)
			{
				_consumerEpoch = before.ConsumerEpoch;
				_highWater = null;
				_revoked = false;
			}
			if (_revoked) return new(null, BmrObservationFailure.ProviderGenerationChanged);
			var requestAt = clock();
			var json = fetch(before.Actor.InstanceID, lookAheadSeconds);
			var receivedAt = clock();
			var after = currentContext();
			if (before != after)
				return new(null, BmrObservationFailure.ContextChanged);
			var acceptedAt = clock();
			return Accept(json, before, requestAt, receivedAt, acceptedAt, qpcFrequency, freshnessBudget, lookAheadSeconds);
		}
		catch
		{
			// Missing/older provider, failed native call, or lost context: fail closed; scalar IPC is untouched.
			return new(null, BmrObservationFailure.TransportUnavailable);
		}
		finally { Volatile.Write(ref _reading, 0); }
	}

	internal bool IsCurrent(BmrObservationReceipt receipt, BmrObservationContext context, BmrObservationGeneration expectedGeneration,
		long now, long qpcFrequency, TimeSpan freshnessBudget)
		=> Volatile.Read(ref _reading) == 0 && ReferenceEquals(receipt, _latest) && receipt.Context == context && receipt.Generation == expectedGeneration
			&& now >= receipt.AcceptedQpc && Fresh(receipt.Frame.FrameQpc, receipt.Frame.QpcFrequency, receipt.RequestQpc, receipt.ReceiptQpc,
				now, qpcFrequency, freshnessBudget < receipt.FreshnessBudget ? freshnessBudget : receipt.FreshnessBudget);

	private static bool ValidContext(BmrObservationContext c)
		=> c.ConsumerEpoch != Guid.Empty && c.TerritoryID != 0 && c.Actor.InstanceID is not 0 and not 0xE0000000 && c.Actor.OID != 0;

	private static bool Fresh(ulong frameQpc, ulong frameFrequency, long requestAt, long receivedAt, long now, long localFrequency, TimeSpan maxAge)
		=> localFrequency > 0 && frameFrequency == (ulong)localFrequency && frameQpc > 0 && frameQpc <= long.MaxValue
			&& requestAt >= 0 && receivedAt >= requestAt && now >= receivedAt && (long)frameQpc <= receivedAt
			&& maxAge > TimeSpan.Zero && (now - (long)frameQpc) / (double)localFrequency <= maxAge.TotalSeconds
			&& (now - requestAt) / (double)localFrequency <= maxAge.TotalSeconds;

	private BmrObservationResult Accept(string? json, BmrObservationContext context, long requestAt, long receivedAt, long acceptedAt,
		long frequency, TimeSpan budget, float horizon)
	{
		if (string.IsNullOrWhiteSpace(json)) return new(null, BmrObservationFailure.TransportUnavailable);
		if (json.Length > MaxJsonChars) return new(null, BmrObservationFailure.Malformed);
		WireSnapshot? s;
		try
		{
			using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
			if (doc.RootElement.ValueKind != JsonValueKind.Object || !NoDuplicateKeys(doc.RootElement)
				|| !doc.RootElement.TryGetProperty("SchemaVersion", out var version) || !version.TryGetInt32(out var v))
				return new(null, BmrObservationFailure.Malformed);
			if (v != 1) return new(null, BmrObservationFailure.UnsupportedSchema);
			s = doc.RootElement.Deserialize<WireSnapshot>(JsonOptions);
		}
		catch (JsonException) { return new(null, BmrObservationFailure.Malformed); }
		catch (InvalidOperationException) { return new(null, BmrObservationFailure.Malformed); }
		if (s == null || s.ProviderSession == Guid.Empty || s.WorldFrameTimestampTicks <= 0 || s.WorldFrameTimestampTicks > DateTime.MaxValue.Ticks)
			return new(null, BmrObservationFailure.Malformed);
		if (s.TerritoryID != context.TerritoryID || context.ContentID is ushort content && s.ContentID != content)
			return new(null, BmrObservationFailure.EncounterMismatch);
		if (!Fresh(s.FrameQpc, s.QpcFrequency, requestAt, receivedAt, acceptedAt, frequency, budget))
			return new(null, BmrObservationFailure.StaleOrClockMismatch);
		if (s.Availability is "NoActiveModule" or "InactiveStateMachine")
		{
			// An observed module loss after a valid activation cannot be bridged by a cached old reply.
			if (_highWater != null) _revoked = true;
			return new(null, BmrObservationFailure.NoActiveModule);
		}
		if (s.Availability != "ActiveState" || s.Module is not { } m || !ValidModule(s, m)) return new(null, BmrObservationFailure.Malformed);
		if (s.RequestedActorInstanceID != context.Actor.InstanceID || s.RequestedActor is not { } a
			|| a.InstanceID != context.Actor.InstanceID || a.OID != context.Actor.OID
			|| context.Actor.SpawnIndex is int index && a.SpawnIndex != index)
			return new(null, BmrObservationFailure.ActorMismatch);
		if (!ValidActor(a) || s.ObservedPrimaryActor is { } p && (!ValidActor(p) || p.InstanceID != m.PrimaryActorInstanceID || p.OID != m.PrimaryActorOID))
			return new(null, BmrObservationFailure.Malformed);
		if (!ValidForecast(s.NominalForecast, m, horizon, out var nominal, out var nominalStatus))
			return new(null, BmrObservationFailure.Malformed);

		var generation = new BmrObservationGeneration(s.ProviderSession, m.StateMachineIdentity, m.ActivationSequence,
			m.TransitionSequence, m.PhaseIndex, m.StateID!.Value);
		if (_highWater is { } last)
		{
			// Only the caller's new combat/context epoch can establish a replacement provider or pull.
			if (generation.ProviderSession != last.ProviderSession || generation.StateMachineIdentity != last.StateMachineIdentity
				|| generation.ActivationSequence != last.ActivationSequence)
			{
				_revoked = true;
				return new(null, BmrObservationFailure.ProviderGenerationChanged);
			}
			if (s.FrameQpc < _lastFrameQpc || generation.TransitionSequence < last.TransitionSequence || generation.PhaseIndex < last.PhaseIndex
				|| generation.TransitionSequence == last.TransitionSequence
					&& (generation != last || m.StateEnteredAtTicks != _stateEnteredAtTicks))
				return new(null, BmrObservationFailure.OutOfOrder);
		}
		_highWater = generation;
		_lastFrameQpc = s.FrameQpc;
		_stateEnteredAtTicks = m.StateEnteredAtTicks;
		_latest = new(context, generation, new(s.ObservationTick, s.FrameQpc, s.QpcFrequency, s.WorldFrameTimestampTicks),
			m, a, s.ObservedPrimaryActor, s.PlayerTargetInstanceID, nominal, nominalStatus, requestAt, receivedAt, acceptedAt, budget);
		return new(_latest, BmrObservationFailure.None);
	}

	private static bool NoDuplicateKeys(JsonElement element)
	{
		if (element.ValueKind == JsonValueKind.Object)
		{
			HashSet<string> keys = new(StringComparer.Ordinal);
			foreach (var p in element.EnumerateObject())
				if (!keys.Add(p.Name) || !NoDuplicateKeys(p.Value)) return false;
		}
		else if (element.ValueKind == JsonValueKind.Array)
			foreach (var e in element.EnumerateArray())
				if (!NoDuplicateKeys(e)) return false;
		return true;
	}

	private static bool Finite(float? value) => value == null || float.IsFinite(value.Value);
	private static bool ValidModule(WireSnapshot s, BmrObservedModule m)
		=> !string.IsNullOrEmpty(m.ModuleType) && m.StateMachineIdentity != Guid.Empty && m.ActivationSequence > 0 && m.TransitionSequence > 0
			&& m.PhaseIndex >= 0 && m.StateID != null && m.StateName != null && m.PhaseName != null && Finite(m.ElapsedSeconds)
			&& m.StateEnteredAtTicks > 0 && m.StateMachineUpdatedAtTicks >= m.StateEnteredAtTicks && m.StateMachineUpdatedAtTicks <= s.WorldFrameTimestampTicks
			&& m.StateFrameAligned == (m.StateMachineUpdatedAtTicks == s.WorldFrameTimestampTicks);

	private static bool ValidActor(BmrObservedActor a)
		=> a.InstanceID is not 0 and not 0xE0000000 && !string.IsNullOrEmpty(a.ActorType)
			&& (a.ObservedCast is not { } c || !string.IsNullOrEmpty(c.ActionType) && c.ActionID == (c.RawActionID & 0xffffff)
				&& Finite(c.ReportedElapsedSeconds) && Finite(c.ReportedTotalSeconds) && Finite(c.ReportedRemainingSeconds));

	private static bool ValidForecast(BmrNominalForecast? f, BmrObservedModule m, float horizon,
		out BmrNominalForecast? nominal, out string status)
	{
		nominal = null;
		status = m.StateFrameAligned ? "NoNominalForecast" : "StateNotUpdatedAtObservation";
		if (f == null) return true;
		if (f.LookAheadSeconds != horizon || f.States is not { Length: > 0 and <= 64 } || f.States[0] == null
			|| f.States[0].StateID != m.StateID || !Finite(f.CurrentNominalRemainingSeconds)
			|| f.CurrentStateOverdue != (f.CurrentNominalRemainingSeconds is <= 0)) return false;
		float? previousEnd = null;
		bool estimated = true;
		HashSet<uint> seen = [];
		for (int i = 0; i < f.States.Length; ++i)
		{
			var state = f.States[i];
			if (state == null || state.Name == null || state.EndHints == null || state.SuccessorIDs == null || state.SuccessorIDs.Length > 16
				|| state.SuccessorCount < 0 || state.SuccessorIDs.Length != Math.Min(state.SuccessorCount, 16) || !Finite(state.AuthoredDurationSeconds)
				|| !Finite(state.EstimatedStartsIn) || !Finite(state.EstimatedEndsIn)) return false;
			if (!seen.Add(state.StateID)) return false;
			if (i > 0 && (f.States[i - 1].SuccessorCount != 1 || f.States[i - 1].SuccessorIDs[0] != state.StateID)) return false;
			if (state.TargetabilityCheck is { } t && (t.Subject is not ("PrimaryActor" or "DynamicActor") || !Finite(t.MinimumCheckDelaySeconds)))
				return false;
			if (state.Timing == "AuthoredEstimate")
			{
				if (!estimated || state.AuthoredDurationSeconds is not >= 0 || state.EstimatedEndsIn is not > 0
					|| (i == 0 ? state.EstimatedStartsIn != null || state.EstimatedEndsIn != f.CurrentNominalRemainingSeconds
						: state.EstimatedStartsIn != previousEnd || state.EstimatedStartsIn > state.EstimatedEndsIn))
					return false;
				previousEnd = state.EstimatedEndsIn;
			}
			else if (state.Timing == "Unknown" && state.EstimatedStartsIn == null && state.EstimatedEndsIn == null) estimated = false;
			else return false;
		}

		if (f.StopReason is not ("EndOfStateChain" or "LookAhead" or "PhaseBoundary" or "UnresolvedBranch" or "Cycle"
			or "StateLimit" or "InvalidTiming" or "CurrentStateOverdue" or "StateNotUpdatedAtObservation")) return false;
		if (!m.StateFrameAligned) return true; // actor observation can be current when the state machine was not updated
		status = f.StopReason;
		var last = f.States[^1];
		if (f.StopReason == "EndOfStateChain" && last.SuccessorCount != 0
			|| f.StopReason == "LookAhead" && (last.SuccessorCount != 1 || last.EstimatedEndsIn is not float end || end <= horizon)) return false;
		if (!f.CurrentStateOverdue && f.CurrentNominalRemainingSeconds is > 0 && estimated && f.StopReason is ("EndOfStateChain" or "LookAhead"))
		{
			nominal = f; // only authored estimates, never a targetability certificate
			status = "AuthoredEstimate";
		}
		return true;
	}
}
