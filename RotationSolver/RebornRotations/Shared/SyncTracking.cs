using ECommons.DalamudServices;
using StatusInfo = RotationSolver.Rotations.CustomRotation.StatusInfo;
using StatusType = RotationSolver.Rotations.CustomRotation.StatusType;

namespace RotationSolver.RebornRotations;

// What the Sync rotations (MCH, VPR, SAM, BLM) observe, as opposed to what they do about it. Only observation belongs
// here: which raid buffs are up, and whether a dungeon pull is a boss. Burst decisions differ by job and stay in each
// rotation, as do the target it judges by and how long it expects a buff it has not seen.

/// <summary>What one look at the party's raid buffs found.</summary>
/// <param name="Active">Expected buffs that are up and raise damage on the target. Both Ninja sources count once.</param>
/// <param name="Expected">Buffs expected this fight, counted the same way.</param>
/// <param name="AnchorJobActive">The job chosen to anchor the two-minute cycle has a buff up.</param>
/// <param name="ActiveAnchorJobs">
/// Distinct jobs with a buff up, on any enemy. Jobs, not statuses: Bard alone has two (Battle Voice, Radiant Finale),
/// which would otherwise let one job look like a raid burst.
/// </param>
/// <param name="ExpectedAnchorJobs">Distinct jobs with an expected buff.</param>
/// <param name="ShortestActiveRemaining">Seconds left on the buff that ends first, or MaxValue when none is up.</param>
/// <param name="ExpectedNames">The expected buffs, for the log.</param>
internal readonly record struct SyncPartyBuffScan(
	int Active,
	int Expected,
	bool AnchorJobActive,
	int ActiveAnchorJobs,
	int ExpectedAnchorJobs,
	float ShortestActiveRemaining,
	string ExpectedNames);

internal static class SyncPartyBuffs
{
	/// <param name="buffs">The raid buffs this party can bring.</param>
	/// <param name="target">The enemy the rotation judges damage on; only a debuff on it counts as active.</param>
	/// <param name="current">The selected target, searched for raid debuffs first.</param>
	/// <param name="hostile">The rotation's own hostile target, searched second.</param>
	/// <param name="anchorJob">Job abbreviation chosen to anchor the cycle, or null for automatic.</param>
	/// <param name="observed">Buffs seen this fight; the scan adds to it in combat.</param>
	/// <param name="shouldExpect">Whether a buff is expected, given that it has or has not been seen.</param>
	/// <param name="onActive">Called for each buff that is up, with its seconds left.</param>
	/// <param name="scanAllObservedHostiles">For an independent cadence observation, ignore selected targets and consider all sampled hostile debuff carriers.</param>
	internal static SyncPartyBuffScan Scan(
		IReadOnlyList<StatusInfo> buffs,
		IBattleChara? target,
		IBattleChara? current,
		IBattleChara? hostile,
		bool hasPlayer,
		bool inCombat,
		string? anchorJob,
		HashSet<StatusInfo> observed,
		Func<bool, bool> shouldExpect,
		Action<StatusInfo, float>? onActive = null,
		bool scanAllObservedHostiles = false)
	{
		var anchorJobActive = false;
		var active = 0;
		var expected = 0;
		var ninjaActive = false;
		var ninjaExpected = false;
		var shortestActiveRemaining = float.MaxValue;
		var names = new List<string>(buffs.Count);
		var activeJobs = new HashSet<string>();
		var expectedJobs = new HashSet<string>();

		// anchorJob deliberately does not filter this loop. It selects which buff is allowed to move the two-minute
		// anchor; narrowing the overlap counts to one job as well would mean "sync to the Dancer" also stopped the
		// rotation from noticing the other seven players.
		for (var index = 0; index < buffs.Count; index++)
		{
			var buff = buffs[index];
			// A raid debuff on another boss still marks the burst, but only one on our target raises our damage.
			var anchorActive = IsUp(buff, current, hostile, hasPlayer, scanAllObservedHostiles);
			var isActive = buff.Type == StatusType.Buff ? anchorActive
				: target?.HasStatus(false, buff.Ids) == true;
			if (inCombat && anchorActive) _ = observed.Add(buff);
			var isExpected = shouldExpect(observed.Contains(buff));
			if (isExpected)
			{
				names.Add($"{buff.JobAbbr} {buff.Name}");
				expectedJobs.Add(buff.JobAbbr);
			}

			if (anchorActive)
			{
				activeJobs.Add(buff.JobAbbr);
				anchorJobActive |= anchorJob is not null
					&& string.Equals(buff.JobAbbr, anchorJob, StringComparison.OrdinalIgnoreCase);
			}

			if (isActive)
			{
				var remaining = Remaining(buff, target, hasPlayer);
				onActive?.Invoke(buff, remaining);
				shortestActiveRemaining = Math.Min(shortestActiveRemaining, remaining);
			}

			if (buff.JobAbbr == "NIN")
			{
				ninjaActive |= isActive;
				ninjaExpected |= isExpected;
				continue;
			}

			if (!isExpected) continue;
			expected++;
			if (isActive) active++;
		}

		if (ninjaExpected)
		{
			expected++;
			if (ninjaActive) active++;
		}

		return new(active, expected, anchorJobActive, activeJobs.Count, expectedJobs.Count, shortestActiveRemaining,
			string.Join(", ", names));
	}

	/// <summary>
	/// On the player, or on any enemy that could carry the raid's debuff: raid cadence is observed across bosses,
	/// even when the party debuffs a different enemy from ours.
	/// </summary>
	private static bool IsUp(StatusInfo buff, IBattleChara? current, IBattleChara? hostile, bool hasPlayer, bool scanAllObservedHostiles)
	{
		if (buff.Type == StatusType.Buff)
		{
			return hasPlayer && StatusHelper.PlayerHasStatus(false, buff.Ids);
		}

		// Opt-in neutral cadence observation: do not let selecting a non-boss actor
		// or evaluating an action target create a new debuff carrier.
		if (!scanAllObservedHostiles)
		{
			if (current?.HasStatus(false, buff.Ids) == true) return true;
			if (hostile?.HasStatus(false, buff.Ids) == true) return true;
		}

		var hostiles = DataCenter.AllHostileTargets;
		for (var index = 0; index < hostiles.Count; index++)
		{
			var other = hostiles[index];
			if ((scanAllObservedHostiles || other.IsBossFromIcon()) && other.HasStatus(false, buff.Ids)) return true;
		}

		return false;
	}

	/// <summary>Seconds left on a buff: the player's own, or the debuff on the target.</summary>
	internal static float Remaining(StatusInfo buff, IBattleChara? target, bool hasPlayer)
	{
		if (buff.Type == StatusType.Buff)
		{
			return hasPlayer ? StatusHelper.PlayerStatusTime(false, buff.Ids) : 0f;
		}

		return target?.StatusTime(false, buff.Ids) ?? 0f;
	}
}


// Numeric observation facts only. No retained live actor wrappers: preview/candidate
// evaluation cannot advance history or read a newly changed target status mid-sample.
internal readonly record struct SyncPartyBuffActorFact(bool Active, float Remaining);
internal sealed record SyncPartyBuffFact(StatusInfo Buff, bool Expected, bool AnchorActive,
    SyncPartyBuffActorFact Player, IReadOnlyDictionary<ulong, SyncPartyBuffActorFact> Actors)
{
    internal SyncPartyBuffActorFact On(ulong actor) => Buff.Type == StatusType.Buff ? Player
        : Actors.TryGetValue(actor, out var fact) ? fact : default;
}

internal sealed class SyncPartyBuffFrame
{
    private readonly SyncPartyBuffFact[] _facts;
    private readonly string? _anchorJob;
    internal static SyncPartyBuffFrame Empty { get; } = new([], null);
    private SyncPartyBuffFrame(SyncPartyBuffFact[] facts, string? anchorJob)
    {
        _facts = facts;
        _anchorJob = anchorJob;
    }

    // Called only from the real observation owner, never from a policy getter/probe.
    // Keep the legacy anchor semantics: current/hostile actors or any sampled boss
    // can mark cadence, but only the candidate actor supplies its damage debuff.
    internal static SyncPartyBuffFrame CaptureAndObserve(IReadOnlyList<StatusInfo> buffs,
        IBattleChara? current, IBattleChara? hostile, bool hasPlayer, bool inCombat,
        string? anchorJob, HashSet<StatusInfo> observed, Func<bool, bool> shouldExpect)
    {
        if (buffs.Count == 0) return Empty;
        var actors = new Dictionary<ulong, IBattleChara>();
        foreach (var actor in DataCenter.AllHostileTargets) actors.TryAdd(actor.GameObjectId, actor);
        if (current != null) actors[current.GameObjectId] = current;
        if (hostile != null) actors[hostile.GameObjectId] = hostile;
        var currentId = current?.GameObjectId ?? 0;
        var hostileId = hostile?.GameObjectId ?? 0;
        var anchorActors = new HashSet<ulong>();
        foreach (var (actorId, actor) in actors)
            if (actorId == currentId || actorId == hostileId || actor.IsBossFromIcon()) anchorActors.Add(actorId);
        var facts = new List<SyncPartyBuffFact>(buffs.Count);
        foreach (var buff in buffs)
        {
            var byActor = new Dictionary<ulong, SyncPartyBuffActorFact>();
            var player = default(SyncPartyBuffActorFact);
            var anchorActive = false;
            if (buff.Type == StatusType.Buff)
            {
                player = new(hasPlayer && StatusHelper.PlayerHasStatus(false, buff.Ids),
                    hasPlayer ? StatusHelper.PlayerStatusTime(false, buff.Ids) : 0f);
                anchorActive = player.Active;
            }
            else
            {
                foreach (var (actorId, actor) in actors)
                {
                    var active = actor.HasStatus(false, buff.Ids);
                    byActor.Add(actorId, new(active, actor.StatusTime(false, buff.Ids)));
                    if (active && anchorActors.Contains(actorId))
                        anchorActive = true;
                }
            }
            if (inCombat && anchorActive) observed.Add(buff);
            facts.Add(new(buff, shouldExpect(observed.Contains(buff)), anchorActive, player, byActor));
        }
        return new(facts.ToArray(), anchorJob);
    }

    internal IEnumerable<(StatusInfo Buff, float Remaining)> ActiveOn(ulong target)
    {
        foreach (var fact in _facts)
        {
            var sample = fact.On(target);
            if (sample.Active)
                yield return (fact.Buff, sample.Remaining);
        }
    }

    internal IEnumerable<(StatusInfo Buff, SyncPartyBuffActorFact Sample)> ExpectedOn(ulong target)
    {
        foreach (var fact in _facts)
        {
            if (fact.Expected)
                yield return (fact.Buff, fact.On(target));
        }
    }

    // This exactly mirrors legacy Scan counting, but has no onActive callback or
    // mutable observed set. MCH/BLM retain legacy Scan until separately verified.
    internal SyncPartyBuffScan Project(ulong target)
    {
        var active = 0;
        var expected = 0;
        var ninjaActive = false;
        var ninjaExpected = false;
        var shortest = float.MaxValue;
        var names = new List<string>(_facts.Length);
        var activeJobs = new HashSet<string>();
        var expectedJobs = new HashSet<string>();
        var anchorActive = false;
        foreach (var fact in _facts)
        {
            var buff = fact.Buff;
            var sample = fact.On(target);
            if (fact.Expected)
            {
                names.Add($"{buff.JobAbbr} {buff.Name}");
                expectedJobs.Add(buff.JobAbbr);
            }
            if (fact.AnchorActive)
            {
                activeJobs.Add(buff.JobAbbr);
                anchorActive |= _anchorJob != null &&
                    string.Equals(buff.JobAbbr, _anchorJob, StringComparison.OrdinalIgnoreCase);
            }
            if (sample.Active) shortest = Math.Min(shortest, sample.Remaining);
            if (buff.JobAbbr == "NIN")
            {
                ninjaActive |= sample.Active;
                ninjaExpected |= fact.Expected;
                continue;
            }
            if (!fact.Expected) continue;
            expected++;
            if (sample.Active) active++;
        }
        if (ninjaExpected)
        {
            expected++;
            if (ninjaActive) active++;
        }
        return new(active, expected, anchorActive, activeJobs.Count, expectedJobs.Count, shortest,
            string.Join(", ", names));
    }
}

/// <summary>
/// Follows a dungeon pull by pull, so the two-minute burst can be kept from trash for the boss.
/// </summary>
/// <param name="logPrefix">Start of each log line, naming the rotation.</param>
/// <param name="reservedAction">What the rotation keeps for the boss, for the log.</param>
internal sealed class SyncDungeonTracker(string logPrefix, string reservedAction)
{
	/// <summary>
	/// Combat this long in a dungeon is treated as a boss encounter even when the boss lookup
	/// disagrees. IsBossFromIcon is one BNpcBase rank check with no fallback, and the dungeon
	/// reserve it feeds is the only hold a scheduler's ceiling cannot break - so a miss meant
	/// (on Machinist) no Wildfire, no Queen and no second potion for the rest of the dungeon, silently.
	/// So the heuristic stays - but 30s does not separate the two populations. In a logged dungeon trace
	/// the six trash pulls ran roughly 42-54s and every one of them tripped it, while the shortest
	/// real boss ran 2m08s. 90s clears the longest observed trash by 36s and sits 38s under the
	/// shortest observed boss, and it matches Config.BossTimeToKill, which is the number the
	/// framework already uses to mean "this outlives trash". That margin is what makes icon-only
	/// classification safe: the trace cannot prove the icon test caught these three bosses on its
	/// own, but every one of them outran 90s, so a genuine icon miss still resolves here.
	/// ponytail: one dungeon's separation, not a tuned model. Widen if a long trash pull trips it.
	/// </summary>
	private const float BossCombatFallback = 90f;

	private uint _territory;
	private bool _wasInCombat;
	private string _lastLogState = string.Empty;

	internal bool BossEncounter { get; private set; }
	internal bool BossCompleted { get; private set; }

	/// <summary>A trash pull has ended: keep the burst until the boss.</summary>
	internal bool BankBurst { get; private set; }

	// A combat clock rollback without an observed end is not proof of a boss completion.
	// The new observation owner can invalidate uncertain pull history rather than carry it.
	internal void ResetObservation()
	{
		_territory = 0;
		_wasInCombat = false;
		BossEncounter = BossCompleted = BankBurst = false;
		_lastLogState = string.Empty;
	}

	internal void Update(bool automaticDungeon, uint territory, bool inCombat, bool targetIsBoss, float combatTime)
	{
		if (!automaticDungeon)
		{
			_territory = 0;
			_wasInCombat = inCombat;
			BossEncounter = false;
			BossCompleted = false;
			BankBurst = false;
			_lastLogState = string.Empty;
			return;
		}

		if (_territory != territory)
		{
			_territory = territory;
			_wasInCombat = inCombat;
			BossEncounter = targetIsBoss;
			BossCompleted = false;
			BankBurst = false;
			Log(BossEncounter
				? "boss detected; full burst allowed"
				: $"first trash burst allowed; {reservedAction} reserved for boss");
		}

		if (inCombat && targetIsBoss)
		{
			BossEncounter = true;
			Log("boss detected; full burst allowed");
		}
		else if (inCombat && combatTime >= BossCombatFallback)
		{
			BossEncounter = true;
			Log("long combat; treating as a boss despite no boss icon");
		}
		else if (!inCombat && _wasInCombat)
		{
			BossCompleted |= BossEncounter;
			BankBurst = !BossEncounter;
			Log(BankBurst
				? "trash combat ended; banking until boss"
				: "boss combat ended; next trash burst allowed");
			BossEncounter = false;
		}

		_wasInCombat = inCombat;
	}

	private void Log(string state)
	{
		if (_lastLogState == state) return;

		_lastLogState = state;
		Svc.Log.Info($"{logPrefix}{state}");
	}
}
