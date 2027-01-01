using System.Reflection;
using Dalamud.Game.ClientState.JobGauge.Enums;
using RotationSolver.Engine.Data;
using RotationSolver.RebornRotations.Ranged;
using RotationSolver.Rotations.Ranged.Bard;
using static RotationSolver.Engine.Data.ActionID;

namespace FightSim;

/// <summary>Exercises the production Apex selector and its capped-gauge exceptions.</summary>
internal static class BardApexPolicyCheck
{
	public static void Run(Timeline timeline)
	{
		var checks = 0;
		PolicyRotation Reset(byte soul = 100, bool hold = false, float plannedIn = 0f, bool final = false, uint? oid = null)
		{
			var fixture = timeline with
			{
				Duration = 1000,
				Actors = [new("boss", oid ?? (final ? 0x45AFu : 0x45A9u), "boss", [[0f, 1000f]], [[0f, 1f]], [[0f, 100f, 110f]], null)],
				PartyBuffs = [], PlayerDebuffs = [], EnemyDebuffs = [], LoggedCasts = [], EnemyCasts = [],
				PlayerTarget = [], PlayerPos = [[0f, 100f, 100f]], PlanWindows = [],
			};
			Game.Reset(fixture, new Bard(.2f, .2f), 0);
			Game.Step(100f);
			Game.TtkOverride = final ? 3f : 500f;
			Bard.Gauge.Song = Song.WanderersMinuet;
			Bard.Gauge.SongEnd = Game.Now + 30f;
			Bard.Gauge.SoulVoice = soul;
			foreach (var target in Game.Hostiles)
			{
				target.Statuses[StatusID.Stormbite] = 45f;
				target.Statuses[StatusID.CausticBite] = 45f;
			}
			Game.Cooldown(BattleVoicePvE).FullAt = Game.Now + 13f;
			Game.Cooldown(RagingStrikesPvE).FullAt = Game.Now + 11.58f;
			return new PolicyRotation(hold, plannedIn);
		}
		void Require(PolicyRotation rotation, bool expected, string name)
		{
			if (!PolicyRotation.ApexArrowPvE.CanUse(out _))
				throw new InvalidOperationException("BRD Apex policy: fixture cannot use Apex: " + name);
			object?[] args = [null];
			var actual = (bool)typeof(BRD_Reborn).GetMethod("CanUseApexArrow", BindingFlags.Instance | BindingFlags.NonPublic)!
				.Invoke(rotation, args)!;
			if (actual != expected) throw new InvalidOperationException($"BRD Apex policy: {name}: expected {expected}, got {actual}");
			checks++;
		}
		Require(Reset(), false, "capped Minuet holds for Battle Voice in 13s despite Raging Strikes outside 10s");
		Require(Reset(80), false, "partial gauge also waits for the nearby burst");
		var distant = Reset();
		Game.Cooldown(BattleVoicePvE).FullAt = Game.Now + 30f;
		Require(distant, true, "capped Minuet still spends when Battle Voice is distant");
		var boundary = Reset();
		Game.Cooldown(BattleVoicePvE).FullAt = Game.Now + 25f;
		Require(boundary, false, "near-burst hold includes the 25s boundary");
		var outside = Reset();
		Game.Cooldown(BattleVoicePvE).FullAt = Game.Now + 25.1f;
		Require(outside, true, "capped Minuet spends outside the 25s boundary");
		var manualBurst = Reset();
		Game.AutoBurst = false;
		Require(manualBurst, true, "AutoBurst off does not wait indefinitely");
		Game.ForecastOverride = (.55f, 80f);
		Game.TargetTtkOverride = _ => .55f;
		Require(manualBurst, true, "AutoBurst off retains priority at an imminent downtime and target-lifetime boundary");
		Require(Reset(100, true, 68f), true, "long planned hold permits capped-gauge spending");
		Require(Reset(80, true, 68f), false, "long planned hold does not dump a partial gauge");
		var payloadWindow = Game.GcdTotal * 2f + .5f;
		foreach (var (downtime, expected) in new[]
		{
			(0f, false), (.55f, false), (payloadWindow - .01f, false), (payloadWindow, false),
			(payloadWindow + .01f, true), (float.MaxValue, true), (float.NaN, true), (-1f, true),
		})
		{
			var late = Reset(100, true, 999f);
			Bard.Gauge.Song = Song.MagesBallad;
			Game.Cooldown(BattleVoicePvE).FullAt = Game.Now + 110f;
			Game.ForecastOverride = (downtime, 80f);
			Require(late, expected, $"long-hold Ballad Apex with downtime in {downtime}s cannot bypass the boundary guard");
		}
		foreach (var (targetLife, expected) in new[]
		{
			(0f, false), (.55f, false), (payloadWindow, false), (payloadWindow + .01f, true),
			(float.NaN, true), (-1f, true),
		})
		{
			var killGated = Reset(100, true, 999f);
			Bard.Gauge.Song = Song.MagesBallad;
			Game.Cooldown(BattleVoicePvE).FullAt = Game.Now + 110f;
			Game.ForecastOverride = (float.MaxValue, float.MaxValue);
			Game.TargetTtkOverride = _ => targetLife;
			Game.AverageTtkOverride = 500f;
			Require(killGated, expected, $"long-hold Apex respects resolved target lifetime {targetLife}s with no downtime forecast");
		}
		var buffed = Reset();
		Game.Player.Statuses[StatusID.RagingStrikes] = 15f;
		Game.Player.Statuses[StatusID.BattleVoice] = 15f;
		Game.Cooldown(BattleVoicePvE).FullAt = Game.Now + 110f;
		Require(buffed, true, "active burst spends Apex normally");
		Require(Reset(final: true), true, "final-kill dump overrides the approaching burst hold");
		var finalBoundary = Reset(100, true, 999f, final: true);
		Game.ForecastOverride = (.55f, 80f);
		Require(finalBoundary, true, "final-kill dumping retains priority over the long-hold boundary guard");
		// Real P1 loss/success estimates from Jan 2 audit. These are retrospective estimates
		// at the Apex effect, not recovered pre-decision forecasts; replay only as fixture boundaries.
		PolicyRotation Dmu(float downtime, float returnIn = float.MaxValue, uint oid = 0x4C30u)
		{
			var rotation = Reset(oid: oid);
			Game.Cooldown(BattleVoicePvE).FullAt = Game.Now + 50f;
			Game.ForecastOverride = (downtime, returnIn);
			return rotation;
		}
		foreach (var (time, eta) in new[] { ("00:10:48", 1.882f), ("00:19:10", 2.154f),
			("00:25:05", 2.507f), ("00:31:19", 2.337f), ("00:55:17", 2.169f) })
			Require(Dmu(eta), false, $"DMU observed lost combo ETA proxy {time}");
		foreach (var eta in new[] { 4.39f, 4.80f, 4.96f, 7.20f })
			Require(Dmu(eta), true, $"DMU observed successful combo ETA proxy {eta}");
		Require(Dmu(2f, 5f), true, "known short return fits entitlement");
		Require(Dmu(2f, 14f), false, "known long return cannot fit pair");
		foreach (var eta in new[] { float.NaN, -0.1f, float.MaxValue })
			Require(Dmu(eta), true, $"DMU unknown ETA preserves policy {eta}");
		var withoutBlast = Dmu(2f);
		Game.Level = 80;
		Require(withoutBlast, true, "synced80 Apex has no Blast trait, no paired payload guard");
		var withBlast = Dmu(2f);
		Game.Level = 86;
		Require(withBlast, false, "synced86 Apex has Blast trait");
		Require(Dmu(2f, oid: 0x4C32u), true, "P2 W8 unrelated to P1 deadline");
		var changingForecast = Dmu(2f);
		Require(changingForecast, false, "initial defer does not consume resource");
		Game.ForecastOverride = (4.4f, float.MaxValue);
		Require(changingForecast, true, "new snapshot releases previous defer");
		Game.ForecastOverride = (2f, float.MaxValue);
		Require(changingForecast, false, "proposal does not create a confirmed entitlement");
		Console.WriteLine($"BRD Apex policy: {checks} stateful selector checks passed.");
	}

	private sealed class PolicyRotation(bool hold, float plannedIn) : BRD_Reborn
	{
		private protected override bool HoldBurst => hold;
		private protected override float PlannedBurstIn => plannedIn;
	}
}
