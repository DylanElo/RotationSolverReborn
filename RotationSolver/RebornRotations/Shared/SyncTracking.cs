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
