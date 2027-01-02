using RotationSolver.RebornRotations;
using RotationSolver.RebornRotations.Ranged;

namespace RotationSolver.Rotations.Ranged.Bard;

// Members this fork added to upstream's BRD_Reborn. They live here so that BRD_Reborn.cs
// stays close to upstream. Settings and other attributed members stay there to keep their order.
public partial class BRD_Reborn
{
	private bool PaddingFatebreaker => PadFatebreaker && FRUPad.Padding(CurrentTarget, CombatTime);

	/// <summary>
	/// A DoT or Iron Jaws pays back the potency it gives up against a filler after ~8s of ticks for Stormbite/Iron Jaws
	/// (-120 vs Burst Shot, ~46 per tick with Hawk's Eye procs) and ~5s for Caustic Bite (-70 vs Burst Shot). Closer to a
	/// BossMod downtime it is a loss: top FRU Bards skip them on the CT return.
	/// </summary>
	internal const float CausticDoTBreakEven = 5f;

	internal const float DoTBreakEven = 8f;

	internal static bool DoTPaysOff(float downtimeIn) => downtimeIn >= DoTBreakEven;

	private static bool UptimeForDoT => DoTPaysOff(BMRDowntimeIn);

	private static bool TargetLivesForDoT(IBattleChara? target)
	{
		var ttk = target?.GetTTK() ?? float.NaN;
		return !(ttk > 0f) || DoTPaysOff(ttk);
	}

	/// <summary>Another job's raid buff is up (or its debuff is on the target): the party is bursting now.</summary>
	private protected static bool PartyRaidBuffUp
	{
		get
		{
			foreach (var b in Buffs)
			{
				if (b.JobAbbr != "BRD" && IsUp(b)) return true;
			}
			return false;
		}
	}

	/// <summary>
	/// The first of our burst buffs or an up party raid buff ends within a GCD: the last GCD still under all four. Party buffs
	/// that start before ours also end first. (Two GCDs was tried: FightSim -0.16%, it only clips DoTs.)
	/// </summary>
	private bool BurstEndsNextGcd
	{
		get
		{
			if (StatusHelper.PlayerWillStatusEndGCD(1, 1, true, StatusID.BattleVoice, StatusID.RadiantFinale, StatusID.RagingStrikes))
				return true;
			foreach (var b in Buffs)
			{
				if (b.JobAbbr == "BRD") continue;
				if (b.Type == StatusType.Buff
					? StatusHelper.PlayerHasStatus(false, b.Ids) && StatusHelper.PlayerWillStatusEndGCD(1, 1, false, b.Ids)
					: CurrentTarget is { } t && t.HasStatus(false, b.Ids) && t.WillStatusEndGCD(1, 1, false, b.Ids))
				{
					return true;
				}
			}
			return false;
		}
	}

	private static bool IsUp(StatusInfo b) => b.Type == StatusType.Buff
		? StatusHelper.PlayerHasStatus(false, b.Ids)
		: CurrentTarget?.HasStatus(false, b.Ids) == true;

	/// <summary>
	/// The party's burst has started, not one early buff: BRD Plan slides its window in only on this. A lone Divination or Mug
	/// up to 8s early would otherwise drag Battle Voice (itself a raid buff) ahead of everyone else's.
	/// </summary>
	private protected static bool PartyBurstStarted
	{
		get
		{
			HashSet<string> activeJobs = [];
			HashSet<string> otherBuffJobs = [];
			foreach (var b in Buffs)
			{
				if (b.JobAbbr == "BRD") continue;
				_ = otherBuffJobs.Add(b.JobAbbr);
				if (IsUp(b)) _ = activeJobs.Add(b.JobAbbr);
			}
			return SlidesWindow(activeJobs.Count, otherBuffJobs.Count);
		}
	}

	/// <summary>Two jobs bursting, or every other buff job when the party has fewer.</summary>
	internal static bool SlidesWindow(int activeJobs, int otherBuffJobs) => activeJobs > 0 && activeJobs >= Math.Min(2, otherBuffJobs);

	/// <summary>BRD Plan: a planned burst window is open (or in its late grace).</summary>
	private protected virtual bool PlanWindowOpen => false;

	/// <summary>
	/// Battle Voice skips its 10s TTK check while the party bursts or a plan window is open: a fresh target (crystals, P4, P5)
	/// reads no TTK for 2.5s after its first HP loss, which averages to 0 and held Battle Voice behind the party's buffs.
	/// The check exists for dying trash, which a live party burst rules out.
	/// </summary>
	private bool BurstSkipsTTK => PartyRaidBuffUp || PlanWindowOpen;

	/// <summary>BRD Plan: Battle Voice (and so Finale and Raging Strikes) waits for the planned window.</summary>
	private protected virtual bool HoldBurst => false;

	/// <summary>Seconds until the planned burst window; only meaningful while HoldBurst.</summary>
	private protected virtual float PlannedBurstIn => 0f;

	/// <summary>
	/// A planned hold long enough that Sidewinder (60s recast) and refilled Soul Voice are back for the window,
	/// even if party buffs pull it in by BRD Plan's 8s slide.
	/// </summary>
	private bool LongPlannedHold => HoldBurst && PlannedBurstIn >= 60f + BRD_Plan.WindowSlide;

	/// <summary>BRD Plan: the potion goes ahead of the window, before Raging Strikes is due.</summary>
	private protected virtual bool PotionBeforeBurst => false;

	/// <summary>
	/// Potion burst due. FRU: the listed bursts (PotionTimes). Elsewhere every burst the tincture is back for, at its start,
	/// as top logs do (0:00, 6:00, 12:00); this used to pot only on the countdown. BRD Plan reads its plan's potion windows.
	/// </summary>
	private protected virtual bool PotionNow => DataCenter.IsInFRU
		? PotionDue(CombatTime, PotionTimes)
		: PotionFitsBurst(HasBattleVoice || !BattleVoicePvE.EnoughLevel, StatusHelper.PlayerStatusTime(true, StatusID.RagingStrikes));

	/// <summary>Raging Strikes time left under which a tincture back mid-burst waits for the next burst instead.</summary>
	internal const float PotionLateLimit = 15f;

	/// <summary>
	/// Our burst is committed (Battle Voice out) and Raging Strikes is not yet up or has most of its 20s left. Tying it to Battle
	/// Voice keeps a ready Raging Strikes in downtime from spending the tincture; the late limit stops a tincture that comes back
	/// a few seconds into a drifted burst from covering only its tail and missing the next one.
	/// </summary>
	internal static bool PotionFitsBurst(bool burstCommitted, float ragingStrikesLeft)
		=> burstCommitted && (ragingStrikesLeft <= 0f || ragingStrikesLeft >= PotionLateLimit);

	// ponytail: fixed combat times drift with kill speed; ±20s plus the Raging Strikes gate absorbs normal variance.
	/// <summary>Drain two stacks before Empyreal and a coincident song tick can overflow Repertoire.</summary>
	internal static bool TwoStackPPBeforeEmpyreal(int repertoire, bool empyrealSoon)
		=> repertoire == 2 && empyrealSoon;

	internal static bool PotionDue(float combatTime, string times)
	{
		foreach (var entry in times.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			if (float.TryParse(entry, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var t)
				&& Math.Abs(combatTime - t) <= 20f)
			{
				return true;
			}
		}
		return false;
	}

	private uint _lastTargetBaseId;

	private float _lastTargetHp;

	/// <summary>Per enemy and independent DoT family: last observed finite timer and estimated multiplier.</summary>
	private readonly Dictionary<ulong, (float Remain, float Snapshot)> _dots = [];
	private readonly Dictionary<ulong, (float Remain, float Snapshot)> _causticDots = [];

	/// <summary>Codas the current (or next) own Radiant Finale consumed; 0 when unknown.</summary>
	private int _finaleCodas;

	/// <summary>Radiant Finale is 2% per Coda; unknown (another Bard's, or none seen yet) reads as 3 Codas.</summary>
	internal static float FinaleWeight(int codas) => 0.02f * (codas is >= 1 and <= 3 ? codas : 3);

	/// <summary>
	/// Approximate damage each tracked buff adds to a DoT tick. Crit and direct-hit buffs are converted at ~60% crit / 25% DH damage.
	/// </summary>
	// ponytail: fixed values; potion at ~6% from main stat. Tune here if logs disagree. Finale is weighted by Codas, see FinaleWeight.
	private static readonly Dictionary<string, float> BuffWeights = new()
	{
		["Divination"] = 0.06f, ["Battle Voice"] = 0.05f, ["Technical Finish"] = 0.05f,
		["Battle Litany"] = 0.06f, ["Brotherhood"] = 0.05f, ["Starry Muse"] = 0.05f,
		["Arcane Circle"] = 0.03f, ["Embolden"] = 0.05f, ["Chain Stratagem"] = 0.06f, ["Searing Light"] = 0.05f,
	};

	/// <summary>Burst buff time left that still fits Barrage's Refulgent and Resonant Arrow (3 GCDs).</summary>
	private const float BarrageLastCall = 7.5f;

	private const float RagingStrikesWeight = 0.15f;

	private const float MedicatedWeight = 0.06f;

	// Mug and its upgrade Dokumori grant the same 5% target vulnerability in PvE.
	// The party registry deliberately groups all three native status IDs under one row.
	private const float NinjaTargetDebuffWeight = 0.05f;

	/// <summary>
	/// Damage multiplier a DoT applied on the target now would snapshot: tracked raid buffs (own Battle Voice and Finale included,
	/// target debuffs read on that target), Raging Strikes, potion.
	/// </summary>
	private float BuffSnapshotOn(IBattleChara? target)
	{
		var multiplier = 1f;
		var ninjaWeighted = false;
		foreach (var b in Buffs)
		{
			// Match actual status identity on the resolved action target, not a display-name key.
			// The live party registry has "Mug / Dokumori"; the old independent name keys
			// silently omitted the debuff. Treat its aliases as one contribution.
			if (b.JobAbbr == "NIN" && b.Type == StatusType.Debuff)
			{
				if (!ninjaWeighted && target?.HasStatus(false, StatusID.Mug, StatusID.Dokumori, StatusID.Dokumori_4303) == true)
				{
					multiplier *= 1f + NinjaTargetDebuffWeight;
					ninjaWeighted = true;
				}
				continue;
			}
			var active = b.Type == StatusType.Buff ? StatusHelper.PlayerHasStatus(false, b.Ids) : target?.HasStatus(false, b.Ids) == true;
			if (!active) continue;
			if (b.Name == "Radiant Finale") multiplier *= 1f + FinaleWeight(_finaleCodas);
			else if (BuffWeights.TryGetValue(b.Name, out var weight)) multiplier *= 1f + weight;
		}
		if (HasRagingStrikes) multiplier *= 1f + RagingStrikesWeight;
		if (StatusHelper.PlayerHasStatus(true, StatusID.Medicated)) multiplier *= 1f + MedicatedWeight;
		return multiplier;
	}

	private int CountCodas()
	{
		var count = 0;
		foreach (var c in Coda)
		{
			if (c != Song.None) count++;
		}
		return count;
	}

	private static string FormatPlayerStatuses()
	{
		if (Player == null) return string.Empty;
		var sb = new System.Text.StringBuilder();
		foreach (var s in Player.StatusList)
		{
			if (s.StatusId == 0) continue;
			if (sb.Length > 0) _ = sb.Append(',');
			_ = sb.Append($"{s.StatusId}:{s.RemainingTime:F1}");
		}
		return sb.ToString();
	}

	/// <summary>
	/// Track each DoT family's observed timer independently, even when switching targets.
	/// A timer jump samples current buffs as an estimate, not the server's application or damage snapshot.
	/// </summary>
	private void TrackDotSnapshots()
	{
		// Codas only reach 0 when Finale consumes them, so the last nonzero count before the buff is the count it used.
		var codas = CountCodas();
		if (!HasRadiantFinale && codas > 0) _finaleCodas = codas;

		if (!InCombat)
		{
			_dots.Clear();
			_causticDots.Clear();
			return;
		}

		foreach (var target in AllHostileTargets)
		{
			float? sampled = null;
			float CurrentMultiplier() => sampled ??= BuffSnapshotOn(target);
			TrackDotSnapshot(_dots, target.GameObjectId, target.StatusTime(true, StatusID.Stormbite, StatusID.Windbite), CurrentMultiplier);
			TrackDotSnapshot(_causticDots, target.GameObjectId, target.StatusTime(true, StatusID.CausticBite, StatusID.VenomousBite), CurrentMultiplier);
		}
	}

	// StatusTime returns MaxValue during the transient ApplyStatus window, and for a status without a readable timer.
	// Neither is proof of a refresh; preserve the last finite observation until the status list can be sampled.
	internal static bool ObservedDotTimer(float remain) => float.IsFinite(remain) && remain >= 0f && remain < float.MaxValue;

	private static void TrackDotSnapshot(Dictionary<ulong, (float Remain, float Snapshot)> dots, ulong targetId, float remain, Func<float> current)
	{
		if (!ObservedDotTimer(remain)) return;
		dots[targetId] = (remain, NextDotSnapshot(dots.TryGetValue(targetId, out var dot) ? dot : null, remain, current));
	}

	/// <summary>One enemy's snapshot after a frame: re-read on a refresh, kept otherwise, 1 when first seen.</summary>
	internal static float NextDotSnapshot((float Remain, float Snapshot)? seen, float remain, Func<float> current)
		=> seen is not { } dot ? 1f : ObservedDotTimer(remain) && DotRefreshed(dot.Remain, remain) ? current() : dot.Snapshot;

	private float DotSnapshotOn(IBattleChara? target)
		=> target != null && _dots.TryGetValue(target.GameObjectId, out var dot) ? dot.Snapshot : 1f;

	internal static bool DotRefreshed(float before, float now) => now > before + 2f;

	private const float DotPotencyPerSecond = 15f; // Stormbite 25 + Caustic Bite 20 every 3s

	private const float IronJawsLoss = 120f;       // Iron Jaws 100 against Burst Shot 220

	private const float DotDuration = 45f;

	/// <summary>
	/// The burst-end Iron Jaws re-applies both DoTs at the current multiplier for 45s. Gain: the remaining time at (now - old snapshot),
	/// plus the rest of the 45s at (now - 1), which without it would tick after an unbuffed refresh. Cost: the clipped remaining time
	/// brings the next Iron Jaws forward, ~IronJawsLoss * remain / 45. Unknown snapshot reads 1 (unbuffed).
	/// Both spans stop at target death or the next downtime, whichever comes first (unknown values keep the 45s horizon).
	/// If the old DoTs outlive the target, no later refresh is saved: pay the full buffed filler loss now.
	/// </summary>
	internal static bool BurstEndRefreshPays(float now, float dotSnapshot, float remain, float ttk = float.NaN, float downtimeIn = float.PositiveInfinity)
	{
		var horizon = Math.Min(ttk > 0f ? Math.Min(ttk, DotDuration) : DotDuration,
			downtimeIn >= 0f ? downtimeIn : DotDuration);
		var clipped = Math.Min(remain, horizon);
		var cost = horizon <= remain ? IronJawsLoss * now : IronJawsLoss * remain / DotDuration;
		return DotPotencyPerSecond * (clipped * (now - dotSnapshot) + (horizon - clipped) * (now - 1f)) > cost;
	}

	private bool BurstEndRefreshPaysOn(IBattleChara target)
	{
		var storm = target.StatusTime(true, StatusID.Stormbite, StatusID.Windbite);
		var caustic = target.StatusTime(true, StatusID.CausticBite, StatusID.VenomousBite);
		var causticSnapshot = _causticDots.TryGetValue(target.GameObjectId, out var dot) ? dot.Snapshot : 1f;
		return BurstEndRefreshPaysForPair(BuffSnapshotOn(target), DotSnapshotOn(target), storm,
			causticSnapshot, caustic, target.GetTTK(), BMRDowntimeIn);
	}

	/// <summary>Estimated combined gain using separately observed multipliers and the earlier known timer.</summary>
	internal static bool BurstEndRefreshPaysForPair(float now, float stormSnapshot, float stormRemain,
		float causticSnapshot, float causticRemain, float ttk, float downtimeIn)
	{
		// Only the optional early refresh uses this estimate. Native due/maintenance selection is unchanged.
		if (!ObservedDotTimer(stormRemain) || !ObservedDotTimer(causticRemain) || stormRemain <= 0f || causticRemain <= 0f)
			return false;
		// Iron Jaws refreshes both when the earlier timer comes due, so the alternative's old
		// multipliers last only to that common refresh. Preserve the existing horizon/cost model.
		var nextDue = Math.Min(stormRemain, causticRemain);
		var weightedSnapshot = stormSnapshot == causticSnapshot
			? stormSnapshot : (25f * stormSnapshot + 20f * causticSnapshot) / 45f;
		return BurstEndRefreshPays(now, weightedSnapshot, nextDue, ttk, downtimeIn);
	}

	/// <summary>Cast before Return becomes Stun; the old 7-10s interval was entirely inside the lockout.</summary>
	internal const float StandaloneFinaleLead = 12.2f;

	/// <summary>Finale's 20s buff should still cover most of the return: no earlier than this before it.</summary>
	internal const float StandaloneFinaleLatest = 15f;

	/// <summary>
	/// Seconds until the CT return, from our own debuffs (2 pulls): the bosses came back 19.1-19.3s after Return (7s) landed and
	/// 3.1-3.2s after the Stun that follows it ended. BossMod's estimate ran ~5.5s early, which closed the Finale window before the
	/// game allowed actions again.
	/// </summary>
	internal static float CtReturnIn(float returnLeft, float stunLeft, float bossModEstimate)
		=> returnLeft > 0f ? returnLeft + 12.2f : stunLeft > 0f ? stunLeft + 3.15f : bossModEstimate;

	/// <summary>
	/// FRU CT (P4 pair gone): a Finale without Battle Voice, then Encore on the return (top Bards: Xw 12:20, Aqualyy 12:22, ~13s
	/// before it, back for P5 at 14:13/14:16). Reserve Paeon before CT so its Coda can be rebuilt after Finale, before the P5 lockout.
	/// </summary>
	internal static bool ShouldUseStandaloneFinale(bool fruCtDowntime, float downtimeLeft, int codas, bool battleVoiceCooling)
		=> fruCtDowntime && downtimeLeft is >= StandaloneFinaleLead and <= StandaloneFinaleLatest && codas >= 2 && battleVoiceCooling;

	private bool _ctFinaleSelected;

	private bool _ctFinaleConfirmed;

	private bool _ctRecoveryPpDrained;

	private bool _p5MinuetReserved;

	private float _ctMinuetNotBefore;

	private bool DefaultCtSongOrder => FirstSong == SongTrack.WanderersMinuet
		&& SecondSong == SongTrack.MagesBallad && ThirdSong == SongTrack.ArmysPaeon;

	private bool CtCodaRecoveryPending => _ctFinaleConfirmed && DefaultCtSongOrder && !HasBattleVoice
		&& (Array.IndexOf(Coda, Song.ArmysPaeon) < 0 || Array.IndexOf(Coda, Song.MagesBallad) < 0);

	// The gauge reports no song / a 0 timer for a moment after a cast (live 10-18: Paeon 0.5s after the CT Minuet, two P5 Codas),
	// so a Minuet cast in the last 10s counts as running whatever the gauge says; same guard as the ordinary song switch.
	private bool HoldCtMinuetTail => CtCodaRecoveryPending && AliveP4Pair
		&& ((Song == Song.WanderersMinuet && SongTime + DataCenter.DefaultGCDRemain > 0.5f)
			|| (TheWanderersMinuetPvE.Cooldown.IsCoolingDown && !TheWanderersMinuetPvE.Cooldown.ElapsedAfter(10)));

	private bool AliveP4Pair => DataCenter.IsInFRU
		&& (CurrentTarget is { BaseId: 0x45A9 or 0x45AB } pair ? pair.GetHealthRatio() > 0.05f
			: CurrentTarget == null && _lastTargetBaseId is 0x45A9 or 0x45AB && _lastTargetHp > 0.05f);

	private bool WaitForP5Minuet => _p5MinuetReserved && DefaultCtSongOrder && DataCenter.IsInFRU
		&& (CombatTime < _ctMinuetNotBefore || (DataCenter.AllHostileTargets.Count == 0 && BMRDowntimeEndIn is > 0f and < float.MaxValue));

	private bool ReserveCtPaeon => !_ctFinaleSelected && !_p5MinuetReserved && ShouldReserveCtPaeon(IsBurst && RadiantFinalePvE.EnoughLevel && RadiantFinalePvE.Config.IsEnabled,
		DefaultCtSongOrder, AliveP4Pair, DataCenter.AllHostileTargets.Count == 0,
		BMRDowntimeIn, BMRDowntimeEndIn, RadiantFinalePvE.Cooldown.RecastTimeRemain, HasRadiantFinale)
		&& TheWanderersMinuetPvE.Cooldown.RecastTimeRemain <= BMRDowntimeEndIn;

	internal static bool ShouldReserveCtPaeon(bool enabled, bool defaultOrder, bool alivePair, bool noHostiles,
		float downtimeIn, float downtimeEndIn, float finaleRecast, bool finaleActive)
		=> enabled && defaultOrder && alivePair && !finaleActive
			// CT lasts under a minute; the longer P5 transition must release Paeon even with stale cached pair HP.
			&& (downtimeIn is >= 0f and <= 20f || noHostiles) && downtimeEndIn is > 0f and < float.MaxValue
			&& (!noHostiles || downtimeEndIn < 60f)
			&& finaleRecast <= downtimeEndIn;

	internal static bool CanRecoverCtPaeon(float recast, float returnIn)
		=> returnIn is > 0f and < float.MaxValue && recast <= returnIn;

	internal static bool ShouldReserveP4BurstWeave(bool fruPair, bool burst, bool hold, float windowIn, bool buffsReady)
		=> fruPair && burst && hold && windowIn is > 0f and <= 1f && buffsReady;

	internal static bool ShouldReserveSongWeave(bool p1Minuet, bool balladReady, float downtimeIn, float downtimeEndIn, float gcd)
		=> p1Minuet && balladReady && downtimeIn >= 0f && downtimeIn <= gcd
			&& downtimeEndIn is > 0f and < float.MaxValue;

	private bool ReserveFruSongWeave => DataCenter.IsInFRU && DefaultCtSongOrder
		&& CurrentTarget is { BaseId: 0x459B } && Song == Song.WanderersMinuet
		&& ShouldReserveSongWeave(true, MagesBalladPvE.CanUse(out _), BMRDowntimeIn, BMRDowntimeEndIn, GCDTime(1));

	internal static float CodaSuccessorStart(float minuetRecast, float downtimeLeft, bool waitForUptime)
	{
		if (!waitForUptime || downtimeLeft is not (> 0f and < float.MaxValue)) return minuetRecast;
		var start = Math.Max(minuetRecast, downtimeLeft);
		// Waiting at most one GCD for Minuet lets Ballad's full 120s recast finish after its 45s song.
		return start is >= 72.5f and < 75f ? 75f : start;
	}

	private bool ReserveCtCodaWeave => _ctFinaleConfirmed && DefaultCtSongOrder && AliveP4Pair
		&& Array.IndexOf(Coda, Song.MagesBallad) < 0
		&& MagesBalladPvE.Cooldown.RecastTimeRemain > 0f
		&& MagesBalladPvE.Cooldown.RecastTimeRemain <= GCDTime(2);

	private IBaseAction SongTrackAction(SongTrack track) => track switch
	{
		SongTrack.MagesBallad => MagesBalladPvE,
		SongTrack.ArmysPaeon => ArmysPaeonPvE,
		_ => TheWanderersMinuetPvE,
	};

	private void UpdateCtRecovery()
	{
		if (!InCombat || HasBattleVoice)
		{
			_ctFinaleSelected = _ctFinaleConfirmed = _ctRecoveryPpDrained = _p5MinuetReserved = false;
			_ctMinuetNotBefore = 0f;
		}
		if (_ctFinaleSelected && HasRadiantFinale && !HasBattleVoice) _ctFinaleConfirmed = true;
		if (_ctFinaleConfirmed && IsLastAbility(ActionID.PitchPerfectPvE)) _ctRecoveryPpDrained = true;
	}

	/// <summary>
	/// Song switches. RotationSolver checks AttackAbility before GeneralAbility, so songs living only in GeneralAbility
	/// lost every contested weave: the FRU clear switched Army's to Wanderer's 8-11s late, burst in Army's Paeon, and
	/// the drift compounded until P5's first burst ran in Mage's Ballad (top logs: Wanderer's first, then buffs).
	/// </summary>
	private bool SongAbility(out IAction? act)
	{
		act = null;
		// Attack selection also reaches this path: confirmation must not wait for GeneralAbility to win a weave.
		UpdateCtRecovery();
		if (CodaGrab(out act))
		{
			return true;
		}
		// Rebuilding is allowed here; a filler song must not replace the Minuet reserved for Pandora.
		if (HoldCtMinuetTail || WaitForP5Minuet) return false;

		// Leaving Minuet discards Repertoire: drain a usable PP first. An unusable PP never delays the song.
		if (Song == Song.WanderersMinuet && Repertoire > 0 && SongEndAfter(WANDRemainTime)
			&& PitchPerfectPvE.CanUse(out act, skipAoeCheck: true, skipComboCheck: true))
		{
			return true;
		}

		if (Song != Song.None)
		{
			var currentSongTrack = Song switch
			{
				Song.WanderersMinuet => SongTrack.WanderersMinuet,
				Song.MagesBallad => SongTrack.MagesBallad,
				Song.ArmysPaeon => SongTrack.ArmysPaeon,
				_ => SongTrack.WanderersMinuet,
			};

			var nextSongTrack = GetNextSongTrack(currentSongTrack);
			var nextSong = SongTrackToSong(nextSongTrack);

			var remainTime = currentSongTrack switch
			{
				SongTrack.WanderersMinuet => WANDRemainTime,
				SongTrack.MagesBallad => MAGERemainTime,
				SongTrack.ArmysPaeon => ARMYRemainTime,
				_ => 0,
			};

			var currentSongAction = currentSongTrack switch
			{
				SongTrack.MagesBallad => MagesBalladPvE,
				SongTrack.ArmysPaeon => ArmysPaeonPvE,
				_ => TheWanderersMinuetPvE,
			};

			// Drifted order (10-17: Paeon skipped in P2 Diamond Dust -> Minuet, Paeon, Ballad): the fixed-order next song is on
			// cooldown, so nothing cuts this one, Minuet starts after the burst Finale (2 Codas) and is too late to play in CT.
			// Minuet comes back on the 2-min burst: take it as soon as it is ready.
			if (FirstSong == SongTrack.WanderersMinuet && currentSongTrack != SongTrack.WanderersMinuet
				&& nextSongTrack != SongTrack.WanderersMinuet && HasHostilesInMaxRange
				&& currentSongAction.Cooldown.ElapsedAfter(10) && !TrySongTrackAction(nextSongTrack, out _)
				// ...and only if that song is back when Minuet ends (one GCD of slack: the no-song wait covers it),
				// else the cut just moves the gap after Minuet.
				&& SongTrackAction(nextSongTrack).Cooldown.WillHaveOneCharge(45f + GCDTime(1))
				&& TrySongTrackAction(SongTrack.WanderersMinuet, out act))
			{
				return true;
			}

			// The gauge can report the new song with a 0 timer for a moment after the cast; two FRU openers
			// switched Wanderer's to Ballad 0.5s in. Never switch in a song's first 10s.
			if (currentSongAction.Cooldown.ElapsedAfter(10) && TrySongTrackAction(nextSongTrack, out act) && SongEndAfter(remainTime))
			{
				if (nextSong == Song.WanderersMinuet)
				{
					if (Song != Song.None || StatusHelper.PlayerHasStatus(true, StatusID.ArmysEthos))
					{
						if (!IsLastAbility(ActionID.ArmysPaeonPvE) && !IsLastAbility(ActionID.MagesBalladPvE))
						{
							return true;
						}
					}
				}
				else if (nextSong == Song.MagesBallad)
				{
					if (Song == Song.WanderersMinuet && (Repertoire == 0 || !HasHostilesInMaxRange || SongEndAfter(1)))
					{
						if (!IsLastAbility(ActionID.ArmysPaeonPvE) && !IsLastAbility(ActionID.TheWanderersMinuetPvE))
						{
							return true;
						}
					}
					else if (Song == Song.ArmysPaeon && SongEndAfterGCD(2) && TheWanderersMinuetPvE.Cooldown.IsCoolingDown)
					{
						if (!IsLastAbility(ActionID.ArmysPaeonPvE) && !IsLastAbility(ActionID.TheWanderersMinuetPvE))
						{
							return true;
						}
					}
				}
				else if (nextSong == Song.ArmysPaeon)
				{
					if (TheWanderersMinuetPvE.EnoughLevel)
					{
						if (SongEndAfter(remainTime))
						{
							if (!IsLastAbility(ActionID.MagesBalladPvE) && !IsLastAbility(ActionID.TheWanderersMinuetPvE))
							{
								return true;
							}
						}

						if (SongEndAfter(2) && MagesBalladPvE.Cooldown.IsCoolingDown && Song == Song.WanderersMinuet)
						{
							if (!IsLastAbility(ActionID.MagesBalladPvE) && !IsLastAbility(ActionID.TheWanderersMinuetPvE))
							{
								return true;
							}
						}
					}
					else if (SongEndAfter(2))
					{
						if (!IsLastAbility(ActionID.MagesBalladPvE) && !IsLastAbility(ActionID.TheWanderersMinuetPvE))
						{
							return true;
						}
					}
				}
			}
		}

		if (Song == Song.None)
		{
			// After a downtime, a Minuet a few seconds out beats starting Paeon: Paeon there put every P5 burst in Army's.
			if (FirstSong == SongTrack.WanderersMinuet && TheWanderersMinuetPvE.EnoughLevel
				&& TheWanderersMinuetPvE.Cooldown.IsCoolingDown && TheWanderersMinuetPvE.Cooldown.RecastTimeRemain < 8f)
			{
				return false;
			}

			// The song just ended a moment before its successor is back: wait rather than start the wrong one. 10-17: Minuet
			// ended 1.4s before Ballad, Paeon went instead and the order stayed flipped all pull (later Finales at 2 Codas).
			var expected = LastSong switch
			{
				Song.WanderersMinuet => (IBaseAction?)SongTrackAction(GetNextSongTrack(SongTrack.WanderersMinuet)),
				Song.MagesBallad => SongTrackAction(GetNextSongTrack(SongTrack.MagesBallad)),
				Song.ArmysPaeon => SongTrackAction(GetNextSongTrack(SongTrack.ArmysPaeon)),
				_ => null,
			};
			if (HasHostilesInMaxRange && expected is { EnoughLevel: true } && expected.Cooldown.IsCoolingDown
				&& expected.Cooldown.RecastTimeRemain < GCDTime(1))
			{
				return false;
			}

			if (TrySongTrackAction(FirstSong, out act))
			{
				return true;
			}

			if (TrySongTrackAction(SecondSong, out act))
			{
				return true;
			}

			if (TrySongTrackAction(ThirdSong, out act))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Top FRU logs cast Mage's Ballad then Army's Paeon back to back as the P4->P5 downtime starts: both songs would
	/// expire in downtime anyway, and the P5 Radiant Finale then has all three Codas. Only when Wanderer's is back
	/// by the end of downtime; the P1->P2 gap is too short and would leave no song for a minute after it.
	/// </summary>
	private bool CodaGrab(out IAction? act)
	{
		act = null;
		// Only a confirmed standalone CT Finale permits rebuilding Codas while the pair is targetable.
		var coda = Coda;
		// Rebuild both Codas even after Finale expires or Minuet is a few seconds late for the P5 return.
		var ctPending = CtCodaRecoveryPending;
		var ctRecovery = ctPending && AliveP4Pair;
		if (!RadiantFinalePvE.EnoughLevel || (DataCenter.AllHostileTargets.Count > 0 && !ctRecovery)) return false;
		var downtimeLeft = BMRDowntimeEndIn;
		// CT is shorter than 60s; latch P5's ~77s transition even if cached pair HP is stale or CT Finale was skipped.
		if (_lastTargetBaseId is 0x45A9 or 0x45AB && downtimeLeft is > 60f and < float.MaxValue)
			_p5MinuetReserved = true;
		if (!ctPending && !ShouldGrabCodas(downtimeLeft, TheWanderersMinuetPvE.Cooldown.IsCoolingDown ? TheWanderersMinuetPvE.Cooldown.RecastTimeRemain : 0f))
		{
			return false;
		}
		if (ctRecovery && (!_ctRecoveryPpDrained || !HoldCtMinuetTail) && Song == Song.WanderersMinuet && Repertoire > 0
			&& PitchPerfectPvE.CanUse(out act, skipAoeCheck: true, skipComboCheck: true)) return true;
		// Use raw song time: SongEndAfterGCD also subtracts the queued GCD and clips the final Repertoire tick.
		if (HoldCtMinuetTail) return false;
		var minuetRecast = TheWanderersMinuetPvE.Cooldown.IsCoolingDown ? TheWanderersMinuetPvE.Cooldown.RecastTimeRemain : 0f;
		var waitForUptime = WaitForP5Minuet;
		var successorStart = CodaSuccessorStart(minuetRecast, downtimeLeft, waitForUptime);
		if (Array.IndexOf(coda, Song.MagesBallad) < 0 && SuccessorBackInTime(successorStart, 1) && MagesBalladPvE.CanUse(out act))
		{
			if (waitForUptime && successorStart > Math.Max(minuetRecast, downtimeLeft))
				_ctMinuetNotBefore = CombatTime + successorStart;
			return true;
		}
		return !ReserveCtPaeon && Array.IndexOf(coda, Song.ArmysPaeon) < 0
			&& SuccessorBackInTime(successorStart, 2) && ArmysPaeonPvE.CanUse(out act);
	}

	internal static bool ShouldGrabCodas(float downtimeLeft, float minuetRecast)
		=> downtimeLeft is > 0f and < float.MaxValue && minuetRecast <= downtimeLeft + 2.5f;

	/// <summary>
	/// A grabbed song is on its 120s recast; it must be back when its turn comes after Minuet (position 1 = Ballad,
	/// 2 = Paeon), or the songs run out in uptime. FRU P4->P5: Minuet back in 76s, ends 121s, Ballad back at 120s.
	/// </summary>
	// ponytail: assumes the default Minuet -> Ballad -> Paeon order and full 45s songs.
	// The successor must actually be ready; a GCD queue allowance would leave a song gap.
	internal static bool SuccessorBackInTime(float minuetRecast, int position)
		=> minuetRecast + 45f * position >= 120f;

	/// <summary>Last seconds of the fight's final kill: nothing carries past it, so nothing is kept for a later window.</summary>
	internal const float FinalKillDumpWindow = 12f;

	/// <summary>
	/// Final kill: buffs still worth a GCD under them go even outside the plan, then the damage oGCDs the burst logic
	/// holds (Sidewinder, Heartbreak charges, a partial Pitch Perfect on the last tick).
	/// </summary>
	private bool FinalKillDump(out IAction? act)
	{
		act = null;
		var left = FinalKillIn;
		if (!InCombat || !(left <= FinalKillDumpWindow)) return false;
		if (left >= GCDTime(1) && (BattleVoicePvE.CanUse(out act, skipTTKCheck: true)
			|| RadiantFinalePvE.CanUse(out act, skipTTKCheck: true)
			|| RagingStrikesPvE.CanUse(out act, skipTTKCheck: true)
			|| (!HasHawksEye && BarragePvE.CanUse(out act, skipTTKCheck: true)))) return true;
		// Biggest first: a capped (or last-tick) Pitch Perfect and Empyreal before Sidewinder and the shared charges.
		return ((Repertoire == 3 || (Repertoire > 0 && (left <= 3.5f
				|| TwoStackPPBeforeEmpyreal(Repertoire, EnhancedEmpyrealArrowTrait.EnoughLevel
					&& EmpyrealArrowPvE.IsEnabled && EmpyrealArrowPvE.Info.EnoughLevelAndQuest()
					&& EmpyrealArrowPvE.Cooldown.WillHaveOneChargeGCD()))))
				&& PitchPerfectPvE.CanUse(out act, skipAoeCheck: true, skipComboCheck: true))
			|| EmpyrealArrowPvE.CanUse(out act, skipTTKCheck: true)
			|| SidewinderPvE.CanUse(out act, skipTTKCheck: true)
			|| RainOfDeathPvE.CanUse(out act, usedUp: true, skipTTKCheck: true)
			|| HeartbreakShotPvE.CanUse(out act, usedUp: true, skipTTKCheck: true)
			|| BloodletterPvE.CanUse(out act, usedUp: true, skipTTKCheck: true);
	}

	private bool CanUseDoT(IBaseAction action, out IAction? act, bool skipStatusProvideCheck = false, float? refreshWithin = null)
	{
		var breakEven = action == CausticBitePvE || action == VenomousBitePvE ? CausticDoTBreakEven : DoTBreakEven;
		// Final kill: a fresh DoT or Iron Jaws refresh only beats Burst Shot with more ticks left than the dump window
		// (live 10-17: Iron Jaws 4.8s before Pandora died).
		if (FinalKillIn <= FinalKillDumpWindow || !(BMRDowntimeIn >= breakEven))
		{
			act = null;
			return false;
		}
		var setting = action.Setting;
		var canTarget = setting.CanTarget;
		var jaws = action == IronJawsPvE;
		// Filter before native resolution: a dying or already-dotted first target must not hide another eligible enemy.
		setting.CanTarget = t => canTarget(t)
			&& (breakEven == DoTBreakEven ? TargetLivesForDoT(t) : t.GetTTK() is not (> 0f and < CausticDoTBreakEven))
			&& (jaws || ((!DOTBoss || t.IsBossFromIcon())
				&& t.WillStatusEndGCD(0, 0, true, setting.TargetStatusProvide ?? [])))
			&& (refreshWithin == null || t.WillStatusEnd(refreshWithin.Value, true, setting.TargetStatusProvide ?? []));
		try
		{
			return action.CanUse(out act, skipStatusProvideCheck: skipStatusProvideCheck);
		}
		finally
		{
			setting.CanTarget = canTarget;
		}
	}

	private bool BurstBuffEndsWithin(float seconds)
		=> StatusHelper.PlayerWillStatusEnd(seconds, false, StatusID.RagingStrikes)
			|| (HasBattleVoice && StatusHelper.PlayerWillStatusEnd(seconds, false, StatusID.BattleVoice))
			|| (HasRadiantFinale && StatusHelper.PlayerWillStatusEnd(seconds, false, StatusID.RadiantFinale));

	/// <summary>Blast Arrow Ready duration, per the enhanced Apex Arrow trait.</summary>
	internal const float BlastEntitlementSeconds = 10f;

	// A conservative *estimate*, not a server guarantee: actual BRD Blast application medians
	// in the historical P4 timing model are 1.64s. Use only 0.5s to reject the clear-cut P1
	// cases, and leave uncertain/outside-boundary forecasts to the existing policy.
	internal const float BlastApplicationLeadEstimate = 0.5f;

	/// <summary>
	/// One admission decision after ordinary Apex desire and native eligibility. The only supported
	/// long forced absence is DMU P1's observed P1->P2 transition; no forecast alone starts a pair.
	/// No state changes on inspection. Already-observed Blast belongs to its native selector.
	/// </summary>
	internal static bool ApexPayloadAdmits(bool existingBlast, bool blastLearned, float soulVoice,
		bool dmuP1, bool timelineActive, float downtimeIn, float returnIn, float gcdRemain, float gcdTotal)
	{
		if (existingBlast) return false;
		if (!blastLearned || soulVoice < 80f || !dmuP1 || !timelineActive) return true;
		if (!float.IsFinite(downtimeIn) || downtimeIn < 0f || downtimeIn == float.MaxValue
			|| !float.IsFinite(gcdRemain) || gcdRemain < 0f || !float.IsFinite(gcdTotal) || gcdTotal <= 0f)
			return true;

		// A forecast which leaves room for the next GCD and an effect is not grounds to hold.
		var earliestBlastEffect = gcdRemain + gcdTotal + BlastApplicationLeadEstimate;
		if (downtimeIn > earliestBlastEffect) return true;

		// If a credible return is within the entitlement, preserve the ordinary policy. A missing
		// return ETA in this specific phase is normal: the next phase is kill-gated and the sampled
		// P1->P2 losses had >10s without a target. This is a phase-specific risk decision, not
		// proof of future targetability. Re-evaluate on every new observation, never latch a hold.
		return float.IsFinite(returnIn) && returnIn > downtimeIn
			&& returnIn <= gcdRemain + BlastEntitlementSeconds - BlastApplicationLeadEstimate;
	}

	/// <summary>Downtime starts within three GCDs and the charges would reach the cap before it ends.</summary>
	private bool ChargesCapInDowntime => BMRDowntimeIn is > 0f and < float.MaxValue && BMRDowntimeIn <= GCDTime(3)
		&& BMRDowntimeEndIn is > 0f and < float.MaxValue
		&& BloodletterPvE.Cooldown.WillHaveXCharges(BloodletterMax, BMRDowntimeEndIn - GCDTime(1));
}
