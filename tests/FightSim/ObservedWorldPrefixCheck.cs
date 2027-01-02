using System.Text.Json;

namespace FightSim;

/// <summary>
/// Opt-in expected-red audit of world samples. Uses the existing actual Game,
/// Enemy, matching and range model unchanged. Only the synthetic suffix differs.
/// These are prefix invariants, not an assumed policy for unknown observations.
/// </summary>
internal static class ObservedWorldPrefixCheck
{
    public static int Run(Timeline template, bool observedWorldOnly = false)
    {
        var failed = 0;
        var controls = 0;
        var invalid = 0;

        TimelineActor Actor(uint baseId, List<float[]> spans, List<float[]> hp, List<float[]> pos)
            => new("actor", baseId, "test actor", spans, hp, pos, null);
        Timeline Scenario(TimelineActor actor, List<float[]>? playerPos = null, float? firstOwnCast = null)
            => template with
            {
                Source = "causal-world-prefix-test", Player = "fixture", Duration = 100f,
                Actors = [actor], PlayerPos = playerPos ?? [[0f, 100f, 100f]],
                PlayerTarget = [], PartyBuffs = [], PlayerDebuffs = [], EnemyDebuffs = [],
                EnemyCasts = [], PlanWindows = [], LoggedHits = [],
                LoggedCasts = firstOwnCast.HasValue
                    ? [[JsonSerializer.SerializeToElement(firstOwnCast.Value), JsonSerializer.SerializeToElement("test")]]
                    : [],
                PartyJobs = ["BRD"], LoggedDamage = 0, Job = "BRD"
            };

        (T Prefix, T Reached) Observe<T>(Timeline timeline, float before, float after, Func<Timeline, T> read)
        {
            Game.Reset(timeline, new Bard(.2f, .2f), 0, observedTargetOnly: true, observedWorldOnly: observedWorldOnly);
            if (before != 0)
                Game.Step(before);
            var prefix = read(timeline);
            Game.Step(after - Game.Now);
            return (prefix, read(timeline));
        }

        void Same<T>(string name, T first, T second)
        {
            if (EqualityComparer<T>.Default.Equals(first, second))
                Console.WriteLine($"PASS prefix {name}: {first} == {second}");
            else
            {
                failed++;
                Console.WriteLine($"RED prefix {name}: {first} != {second}");
            }
        }

        void Control(bool ok, string name)
        {
            if (ok)
            {
                controls++;
                Console.WriteLine($"PASS reached {name}");
            }
            else
            {
                invalid++;
                Console.WriteLine($"INVALID reached {name}");
            }
        }

        Timeline Hp(float hp) => Scenario(Actor(0x459B, [[0f, 100f]], [[5f, hp]], [[0f, 100f, 100f]]));
        var hpA = Observe(Hp(.2f), 2f, 5.5f, _ => Game.Enemies[0].Chara.HealthRatio());
        var hpB = Observe(Hp(.8f), 2f, 5.5f, _ => Game.Enemies[0].Chara.HealthRatio());
        Same("future-first-hp", hpA.Prefix, hpB.Prefix);
        Control(hpA.Reached == .2f && hpB.Reached == .8f, "hp sample at or before now is honored");

        var targetA = Observe(Hp(0), 2f, 5.5f, _ => Game.Target != null);
        var targetB = Observe(Hp(.8f), 2f, 5.5f, _ => Game.Target != null);
        Same("future-first-hp-target", targetA.Prefix, targetB.Prefix);
        Control(!targetA.Reached && targetB.Reached, "reached health can affect targetability");

        Timeline Pose(float x) => Scenario(Actor(0x459B, [[0f, 100f]], [[0f, 1f]], [[5f, x, 100f]]));
        var poseA = Observe(Pose(110f), 2f, 5.5f, _ => Game.Enemies[0].Position.X);
        var poseB = Observe(Pose(130f), 2f, 5.5f, _ => Game.Enemies[0].Position.X);
        Same("future-first-enemy-position", poseA.Prefix, poseB.Prefix);
        Control(poseA.Reached == 110f && poseB.Reached == 130f, "reached enemy position");

        Timeline Return(float x) => Scenario(Actor(0x459B, [[0f, 3f], [4f, 100f]], [[0f, 1f]],
            [[2f, 100f, 100f], [4.4f, x, 100f]]));
        var returnA = Observe(Return(120f), 4.1f, 4.6f, _ => Game.Enemies[0].Position.X);
        var returnB = Observe(Return(140f), 4.1f, 4.6f, _ => Game.Enemies[0].Position.X);
        Same("future-return-pose-with-observed-old-position", returnA.Prefix, returnB.Prefix);
        Control(returnA.Reached == 120f && returnB.Reached == 140f, "reached return pose");

        Timeline Range(float x) => Scenario(Actor(0x4AEC, [[0f, 100f]], [[0f, 1f]], [[0f, 100f, 100f]]),
            [[5f, x, 100f]]);
        var rangeA = Observe(Range(100f), 2f, 5.5f, _ => Game.InRange(Game.Enemies[0].Chara));
        var rangeB = Observe(Range(200f), 2f, 5.5f, _ => Game.InRange(Game.Enemies[0].Chara));
        Same("future-first-player-position-range", rangeA.Prefix, rangeB.Prefix);
        Control(rangeA.Reached && !rangeB.Reached, "M11S reached position actually changes range");

        Timeline Opening(float castAt) => Scenario(Actor(0x459B, [[3f, 100f]], [[0f, 1f]], [[0f, 100f, 100f]]),
            firstOwnCast: castAt);
        var openingA = Observe(Opening(1f), 0, 3.5f,
            t => (Target: Game.Target != null, InputSpan: t.Actors[0].Spans[0][0]));
        var openingB = Observe(Opening(2f), 0, 3.5f,
            t => (Target: Game.Target != null, InputSpan: t.Actors[0].Spans[0][0]));
        Same("future-first-own-cast-target", openingA.Prefix.Target, openingB.Prefix.Target);
        Same("reset-source-span-must-not-mutate", 3f, openingB.Prefix.InputSpan);
        Control(openingA.Reached.Target && openingB.Reached.Target, "both actors present after observed span begins");

        if (observedWorldOnly)
        {
            Timeline Roster(string futureKey) => Scenario(Actor(0x459B, [[0f, 100f]], [[0f, 1f]], [[0f, 100f, 100f]])) with
            {
                Actors = [
                    new(futureKey, 0x459F, futureKey, [[5f, 100f]], [[5f, 1f]], [[5f, 100f, 100f]], null),
                    new("visible", 0x459B, "visible", [[0f, 100f]], [[0f, 1f]], [[0f, 100f, 100f]], null)],
            };
            var rosterA = Observe(Roster("future-a"), 2f, 5.5f, _ => string.Join(",", Game.CurrentObjects.Select(o => $"{o.GameObjectId}:{o.Name}")));
            var rosterB = Observe(Roster("future-b"), 2f, 5.5f, _ => string.Join(",", Game.CurrentObjects.Select(o => $"{o.GameObjectId}:{o.Name}")));
            Same("future-actor-identity", rosterA.Prefix, rosterB.Prefix);
            Control(rosterA.Prefix == "100:visible" && rosterA.Reached == "100:visible,101:future-a" && rosterB.Reached == "100:visible,101:future-b", "new actor appears only at reached observation");

            Timeline Forecast(float end) => Scenario(Actor(0x459B, [[0f, end], [end + 5, 100f]], [[0f, 1f]], [[0f, 100f, 100f]])) with
            {
                PlanWindows = [new(end, end + 10f, false)], PartyJobs = null,
                PartyBuffs = [new("BattleVoice", end == 10 ? "BRD" : "DRG", 1f, end, end + 10f)],
            };
            var forecastA = Observe(Forecast(10), 2f, 30f, _ => (Game.DowntimeIn, Game.DowntimeEndIn, Game.PlanEnabled, Game.PlannedActions(100).Count, Jobs: string.Join(",", Game.PartyJobs)));
            var forecastB = Observe(Forecast(20), 2f, 30f, _ => (Game.DowntimeIn, Game.DowntimeEndIn, Game.PlanEnabled, Game.PlannedActions(100).Count, Jobs: string.Join(",", Game.PartyJobs)));
            Same("future-unobserved-plan-and-party-roster", forecastA.Prefix, forecastB.Prefix);
            Control(forecastA.Prefix == (float.MaxValue, float.MaxValue, false, 0, "BRD") && forecastA.Reached.Jobs == "BRD" && forecastB.Reached.Jobs.Contains("DRG"), "unknown forecast and reached buff job facts are distinct");
            Game.ForecastOverride = (10, 15);
            Control(Game.DowntimeIn == 10 && Game.DowntimeEndIn == 15, "explicit supplied forecast is still honored");

            Game.Reset(Hp(.2f), new Bard(.2f, .2f), 0, observedWorldOnly: true);
            Control(float.IsNaN(Game.Enemies[0].Chara.HealthRatio()) && Game.RecordedHP.All(record => record.Item2?.Count == 0), "unknown HP absent from TTK history");
        }

        // An unexpected exception or a failed positive control is not accepted as an expected red.
        Console.WriteLine($"Observed world audit: {failed} prefix violations, {controls} reached controls, {invalid} invalid controls");
        return invalid != 0 ? 2 : failed != 0 ? 1 : 0;
    }
}
