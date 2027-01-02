// FightSim: runs a real RSR rotation through a whole logged fight and reports its expected DPS next to the log's.
//
//   dotnet run --project tests/FightSim -- <timeline.json> [--seeds 20] [--config RotationSolver.json] [--rotation MCH_SyncPlus] [--trace]
//
// The job comes from the timeline (BRD when it does not say); the rotation defaults to BRD_Plan / MCH_Plan.
// Timelines come from timeline.py (FFLogs kill -> enemies, party buffs, lockouts, plan windows, the player's hits).
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using FightSim;
using RotationSolver.Configuration.RotationConfig;
using RotationSolver.Rotations;
using RotationSolver.RebornRotations.Magical;
using RotationSolver.RebornRotations.Ranged;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Driver.IncludeReceiptTargets = args.Contains("--receipt-targets");

if (args.Contains("--check-dmu-full-replay"))
{
	DmuFullReplayCheck.Run();
	return 0;
}

if (args.Contains("--check-dmu-mch-sim"))
{
	DmuMchSimCheck.Run();
	return 0;
}

if (args.Contains("--check-dmu-mch"))
{
	DmuMchPlanCheck.Run();
	return 0;
}

if (args.Contains("--check-mch-pandora-buff-queen"))
{
	MchPandoraBuffQueenCheck.Run();
	return 0;
}

if (args.Contains("--check-mch-wildfire-receipt")) { MchWildfireReceiptCheck.Run(); return 0; }
if (args.Contains("--check-mch-held-out-wildfire")) return MchHeldOutWildfireCheck.Run();
if (args.Contains("--check-mch-post83-held-out-wildfire")) return MchPost83HeldOutWildfireCheck.Run();
if (args.Contains("--check-mch-wildfire-handoff"))
{
	MchWildfireHandoffCheck.Run();
	return 0;
}

if (args.Contains("--check-mch-pandora-final-field"))
{
	MchPandoraFinalFieldCheck.Run();
	return 0;
}

if (args.Contains("--check-mch-ct-barrel"))
{
	MchCtBarrelCheck.Run();
	return 0;
}

if (args.Contains("--check-mch-early-barrel"))
{
	MchEarlyBarrelCheck.Run();
	return 0;
}

if (args.Contains("--check-mch-relativity-barrel"))
{
	MchRelativityBarrelCheck.Run();
	return 0;
}

if (args.Contains("--check-mch-pandora-wildfire"))
{
	MchPandoraWildfireCheck.Run();
	return 0;
}

if (args.Contains("--check-mch-diagnostic-purity")) { MchDiagnosticPurityCheck.Run(); return 0; }
if (args.Contains("--check-mch-rate-applicability")) { MchQueenDecisionCheck.RunRateApplicability(); return 0; }

if (args.Contains("--check-mch-preparation"))
{
	MchQueenDecisionCheck.RunPreparation();
	return 0;
}
if (args.Contains("--check-mch-queen") || args.Contains("--check-mch-phase-entry"))
{
	MchQueenDecisionCheck.Run();
	return 0;
}
if (args.Contains("--check-mch-queen-model"))
{
	MchQueenModelCheck.Run();
	return 0;
}

if (args.Contains("--check-mch-synced"))
{
	MchSyncedCheck.Run(args);
	return 0;
}

if (args.Contains("--check-final-kill"))
{
	FinalKillCheck.Run();
	return 0;
}
if (args.Contains("--check-fight-profiles"))
{
	FightProfileCheck.Run();
	return 0;
}
if (args.Contains("--check-fru-pad"))
{
	FruPadCheck.Run();
	return 0;
}
if (args.Contains("--check-downtime"))
{
	DowntimeForecastCheck.Run();
	return 0;
}
if (args.Contains("--check-settings"))
{
	SavedSettingsCheck.Run();
	return 0;
}

var path = args.FirstOrDefault(a => !a.StartsWith("--")) ?? throw new ArgumentException("usage: FightSim <timeline.json> [--seeds N] [--config RotationSolver.json] [--rotation NAME] [--trace]");
string? Opt(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();
var seeds = int.Parse(Opt("--seeds") ?? "20");
var trace = args.Contains("--trace");
var checkCtCodas = args.Contains("--check-ct-codas");
var seedReport = args.Contains("--seed-report");
var replayUtilities = args.Contains("--replay-utilities");
var seedStart = int.Parse(Opt("--seed-start") ?? "0");
var configPath = Opt("--config") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "pluginConfigs", "RotationSolver.json");

var timeline = Timeline.Load(path);
if (args.Contains("--check-blm-gcd-ability"))
{
	BlmGcdAbilityPolicyCheck.Run(timeline);
	return 0;
}
if (args.Contains("--check-target-prefix"))
{
	ObservedTargetCheck.Run(timeline);
	return 0;
}
// Deliberately independent expected-red world-prefix diagnostic, not a historical release gate.
if (args.Contains("--check-observed-world-prefix"))
    return ObservedWorldPrefixCheck.Run(timeline, args.Contains("--observed-world-only"));
if (args.Contains("--check-target-availability"))
{
	TargetAvailabilityCheck.Run(timeline);
	return 0;
}
if (args.Contains("--check-brd-optional-jaws-payload"))
{
	BardOptionalJawsPayloadCheck.Run(timeline);
	return 0;
}

if (args.Contains("--check-brd-apex-policy"))
{
	BardApexPolicyCheck.Run(timeline);
	return 0;
}
if (args.Contains("--check-application-timing"))
{
	ApplicationTimingCheck.Run(timeline);
	return 0;
}
if (args.Contains("--check-reference-calibration"))
{
	ReferenceCalibrationCheck.Run(timeline);
	return 0;
}
if (args.Contains("--check-return-positions"))
{
	ReturnPositionCheck.Run(timeline);
	return 0;
}
if (args.Contains("--check-geometry"))
{
	GeometryCheck.Run(timeline);
	return 0;
}
if (args.Contains("--check-dot-targeting"))
{
	DotTargetingCheck.Run(timeline);
	return 0;
}
if (args.Contains("--check-ct-recovery"))
{
	BardCtRecoveryCheck.Run(timeline);
	return 0;
}
if (args.Contains("--check-brd-model"))
{
	BardDamageCheck.Run(timeline);
	return 0;
}
if (FightProfile.Find(timeline) is not { } profile)
{
	Console.Error.WriteLine($"No fight profile for {timeline.Source} (enemy ids {string.Join(", ", timeline.Actors.Select(a => $"0x{a.BaseId:X}").Distinct())}). Add one to FightProfile.cs.");
	return 1;
}
var crit = timeline.Stats.GetValueOrDefault("crit", 0.2f);
var dh = timeline.Stats.GetValueOrDefault("dh", 0.2f);
var jobName = timeline.Job ?? "BRD";
var rotationType = typeof(BRD_Plan).Assembly.GetTypes().First(t => t.Name == (Opt("--rotation") ?? (jobName == "MCH" ? nameof(MCH_Plan) : jobName == "BLM" ? nameof(BLM_SyncPlus) : nameof(BRD_Plan))));
IJob NewJob() => jobName == "MCH" ? new Machinist(crit, dh) : jobName == "BLM" ? new BlackMage(crit, dh, timeline) : new Bard(crit, dh);
Game.BaseGcd = float.Parse(Opt("--gcd") ?? (jobName == "MCH" ? "2.50" : jobName == "BLM" ? "2.41" : "2.48")); // measured from the logs' GCD gaps
Console.WriteLine($"{timeline.Source} {timeline.Player} {jobName} {rotationType.Name}: {timeline.Duration:F0}s, crit {crit:P1} DH {dh:P1}, {timeline.PlanWindows.Count} plan windows");

// An explicit --config that is missing fails here; only the default path may be absent.
var settings = Opt("--config") != null || File.Exists(configPath)
	? SavedSettings.Read(JsonDocument.Parse(File.ReadAllText(configPath)).RootElement, jobName) : null;
if (settings?.ActionAhead is { } ahead)
	Game.ActionAhead = ahead;
Console.WriteLine(settings == null ? "RSR config: none, rotation defaults"
	: $"RSR config: {configPath} ({jobName}: {settings.Rotation(rotationType.FullName!)?.EnumerateObject().Count() ?? 0} {rotationType.Name} options, {settings.Actions?.EnumerateObject().Count() ?? 0} action settings)");

var phases = Phases(timeline, profile);
var runs = new List<(double Total, Dictionary<string, double> ByAction, double[] ByPhase)>();
// P2 Usurper / P3 Oracle end on a timer and only check HP <= 20%: the player's damage moves the HP at the end of the window.
var hpChecks = new (string Name, uint BaseId, double MaxHp)[] { ("P2 Usurper", 0x459F, 25151231), ("P3 Oracle", 0x45A7, 30909445) }
	.Select(c => (c.Name, c.MaxHp, Actor: timeline.Actors.FirstOrDefault(a => a.BaseId == c.BaseId))).Where(c => c.Actor != null).ToList();
var checkWindows = hpChecks.Select(c => (Start: c.Actor!.Spans[0][0], End: c.Actor.Spans[^1][1])).ToList();
var checkDamage = new List<double[]>();
var ctFinaleRuns = 0;
var observedTargetOnly = args.Contains("--observed-target-only");
var observedWorldOnly = args.Contains("--observed-world-only");
Console.WriteLine(observedWorldOnly ? "World observation: reached samples only; unknown plan/downtime and geometry; remaining model assumptions apply" : observedTargetOnly
	? "Target selection: reached observations only (other model forecasts unchanged)"
	: "Target selection: legacy oracle fallback");
for (var seed = seedStart; seed < seedStart + seeds; seed++)
{
	Game.Reset(timeline, NewJob(), seed, observedTargetOnly, observedWorldOnly);
	var rotation = (CustomRotation)Activator.CreateInstance(rotationType)!;
	ApplyConfig(rotation, jobName, rotationType.FullName!);
	if (args.Contains("--manafont-unblocked") && jobName == "BLM") BlackMageRotation.ManafontPvE.Setting.StatusProvide = null; // experiment: Manafont no longer refuses while Thunderhead is held
	foreach (var set in args.Where(x => x.Contains('=') && !x.StartsWith("--"))) // NAME=value: a rotation setting for this run
	{
		var prop = rotation.GetType().GetProperty(set.Split('=')[0], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
		prop.SetValue(rotation, prop.PropertyType.IsEnum ? Enum.Parse(prop.PropertyType, set.Split('=')[1]) : Convert.ChangeType(set.Split('=')[1], prop.PropertyType, CultureInfo.InvariantCulture));
	}
	var resources = args.Contains("--resource-report") && jobName == "MCH" ? new MchResourceReport(timeline, seed) : null;
	Driver.Run(rotation, seed, replayUtilities && jobName == "BRD", resources == null ? null : resources.Step);
	if (checkCtCodas && BardCtCheck.Validate(timeline, seed)) ctFinaleRuns++;
	var byPhase = phases.Select(p => Game.DamageEvents.Where(e => e.Time >= p.Start && e.Time < p.End).Sum(e => e.Damage)).ToArray();
	checkDamage.Add(checkWindows.Select(w => Game.DamageEvents.Where(e => e.Time >= w.Start && e.Time < w.End).Sum(e => e.Damage)).ToArray());
	runs.Add((Game.DamageEvents.Sum(e => e.Damage), Game.DamageByAction.GroupBy(kv => Norm(kv.Key)).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value)), byPhase));
	if (seedReport)
		Console.WriteLine("SEED " + JsonSerializer.Serialize(new { seed, total = runs[^1].Total / timeline.Duration,
			phase = byPhase, byAction = runs[^1].ByAction,
			casts = Game.Casts.Select(c => new { time = c.Time, action = c.Action, target = c.Target, damage = c.Damage }),
			applications = Game.DamageApplications }));
	if (trace && seed == seedStart)
	{
		foreach (var (t, a, target, damage) in Game.Casts) Console.WriteLine($"  {t,7:F2} {a}{(target == null ? "" : " -> " + target)}{(damage > 0 ? $"  {damage:F0}" : "")}");
	}
}

if (checkCtCodas)
{
	if (ctFinaleRuns == 0) throw new InvalidOperationException("No seed executed the corrected CT Finale path.");
	Console.WriteLine($"BRD CT outcomes: {seeds} seeds passed; {ctFinaleRuns} executed CT Finale/Encore (three P5 Codas, burst windows and song coverage preserved).");
}

// The log on the same scale: each hit with its crit/DH luck swapped for the expected value, in the job's potency units.
var log = LogTotals(NewJob().LogPotency(timeline));
if (seedReport)
	Console.WriteLine("REFERENCE " + JsonSerializer.Serialize(new { total = log.Total / timeline.Duration,
		phase = phases.Select(p => log.ByPhase(p.Start, p.End)) }));
var sim = runs.Average(r => r.Total);
Console.WriteLine();
Console.WriteLine($"{"",-14}{"Sim",10}{"Log",10}{"Diff",8}   (potency/s, expected crits; sim = mean of {seeds} seeds, sd {Sd(runs.Select(r => r.Total / timeline.Duration)):F1})");
Row("Whole fight", sim / timeline.Duration, log.Total / timeline.Duration);
for (var i = 0; i < phases.Count; i++)
{
	var (name, start, end) = phases[i];
	Row($"{name} {start:F0}-{end:F0}", runs.Average(r => r.ByPhase[i]) / (end - start), log.ByPhase(start, end) / (end - start));
}
Console.WriteLine();
Console.WriteLine($"{"Action",-22}{"Sim",10}{"Log",10}{"Diff",10}   (total potency, top 15)");
foreach (var name in runs.SelectMany(r => r.ByAction.Keys).Concat(log.ByAction.Keys).Distinct()
	.OrderByDescending(n => Math.Max(runs.Average(r => r.ByAction.GetValueOrDefault(n)), log.ByAction.GetValueOrDefault(n))).Take(15))
{
	var s = runs.Average(r => r.ByAction.GetValueOrDefault(name));
	var l = log.ByAction.GetValueOrDefault(name);
	Console.WriteLine($"{name,-22}{s,10:F0}{l,10:F0}{s - l,10:F0}");
}
if (profile.CheckRange) Console.WriteLine($"\n{profile.Name}: {Game.OutOfRange:F1}s with nothing in range (last seed).");
// HP at the end of each timed phase: the log's, moved by the sim's difference in damage over the window (real damage per potency
// from the log's own hits). Only this player's damage changes; the party's is the log's.
if (hpChecks.Count > 0)
{
	Console.WriteLine();
	Console.WriteLine($"{"HP check",-12}{"Log HP",9}{"Sim HP",9}{"Slack",9}  (limit 20%; slack in HP points, + passes)");
	for (var i = 0; i < hpChecks.Count; i++)
	{
		var (name, maxHp, actor) = hpChecks[i];
		var (a, b) = checkWindows[i];
		var logHp = actor!.Hp.Where(h => h[0] <= b).Select(h => (double)h[1]).LastOrDefault(double.NaN);
		var logPot = log.ByPhase(a, b);
		var real = timeline.LoggedHits.Where(h => h[0].GetSingle() >= a && h[0].GetSingle() < b).Sum(h => h[2].GetDouble());
		var delta = checkDamage.Average(d => d[i]) - logPot;
		var simHp = logHp - delta * (real / logPot) / maxHp;
		Console.WriteLine($"{name,-12}{logHp,9:P2}{simHp,9:P2}{(0.20 - simHp) * 100,8:F2}   {(simHp <= 0.20 ? "pass" : "FAIL")}");
	}
}
return 0;

void Row(string name, double s, double l) => Console.WriteLine($"{name,-14}{s,10:F1}{l,10:F1}{(s - l) / l,8:P1}");

static double Sd(IEnumerable<double> xs)
{
	var list = xs.ToList();
	var mean = list.Average();
	return Math.Sqrt(list.Sum(x => (x - mean) * (x - mean)) / Math.Max(1, list.Count - 1));
}

// Copies the user's RSR settings: the rotation's [RotationConfig] properties and the per-action configs (enabled, AoE count, TTK, refresh).
void ApplyConfig(object rotation, string job, string rotationType)
{
	if (settings == null) return;
	if (settings.Rotation(rotationType) is { } values)
	{
		foreach (var prop in rotation.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
			.Where(p => p.GetCustomAttribute<RotationConfigAttribute>() != null && p.CanWrite))
		{
			if (!values.TryGetProperty(prop.Name, out var v)) continue;
			var text = v.ToString();
			// RotationConfigBase: an enum is saved by name or by its [Description].
			object value = prop.PropertyType.IsEnum ? (prop.PropertyType.GetFields(BindingFlags.Public | BindingFlags.Static)
					.FirstOrDefault(f => f.Name == text || f.GetCustomAttribute<DescriptionAttribute>()?.Description == text)?.GetValue(null)
					?? throw new InvalidDataException($"{prop.Name}: no {prop.PropertyType.Name} '{text}'"))
				: prop.PropertyType == typeof(bool) ? bool.Parse(text)
				: prop.PropertyType == typeof(float) ? float.Parse(text, CultureInfo.InvariantCulture)
				: text;
			prop.SetValue(rotation, value);
		}
	}
	if (settings.Actions != null)
	{
		var jobRotation = job == "MCH" ? typeof(MachinistRotation) : job == "BLM" ? typeof(BlackMageRotation) : typeof(BardRotation);
		foreach (var prop in jobRotation.GetProperties(BindingFlags.Static | BindingFlags.Public).Where(p => p.PropertyType == typeof(IBaseAction)))
		{
			var action = (BaseAction)prop.GetValue(null)!;
			var gameId = job == "MCH" ? Machinist.GameId(action.ActionId) : job == "BLM" ? BlackMage.GameId(action.ActionId) : Bard.GameId(action.ActionId);
			if (settings.Action(gameId) is not { } c) continue;
			// BaseAction.Config: a stored AoE or refresh count only stands while the rotation's default it was set against is unchanged.
			byte? Applied(string name) => c.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetByte() : null;
			var defaults = action.Setting.CreateConfig?.Invoke() ?? new ActionConfig();
			action.Config.IsEnabled = c.GetProperty("IsEnabled").GetBoolean();
			action.Config.TimeToKill = c.GetProperty("TimeToKill").GetSingle();
			action.Config.AoeCount = c.GetProperty("AoeResetDone").GetBoolean() && Applied("AppliedDefaultAoeCount") == defaults.AoeCount
				? c.GetProperty("AoeCount").GetByte() : defaults.AoeCount;
			action.Config.StatusRefreshGcdCount = Applied("AppliedDefaultStatusRefreshGcdCount") == defaults.StatusRefreshGcdCount
				? c.GetProperty("StatusRefreshGcdCount").GetByte() : defaults.StatusRefreshGcdCount;
		}
	}
}

// Phases by the first appearance of each phase's boss.
static List<(string Name, float Start, float End)> Phases(Timeline t, FightProfile profile)
{
	var starts = profile.Phases
		.Select(p => (p.Name, Start: t.Actors.Where(a => p.BaseIds.Contains(a.BaseId)).Select(a => a.Spans[0][0]).DefaultIfEmpty(float.NaN).Min()))
		.Where(p => !float.IsNaN(p.Start)).ToList();
	return starts.Select((p, i) => (p.Name, i == 0 ? 0f : p.Start, i + 1 < starts.Count ? starts[i + 1].Start : t.Duration)).ToList();
}

static string Norm(string name) => name.Replace(" ", "").Replace("'", "");

static (double Total, Dictionary<string, double> ByAction, Func<float, float, double> ByPhase) LogTotals(List<(float T, string Name, double P)> hits)
	=> (hits.Sum(h => h.P), hits.GroupBy(h => Norm(h.Name)).ToDictionary(g => g.Key, g => g.Sum(h => h.P)),
		(a, b) => hits.Where(h => h.T >= a && h.T < b).Sum(h => h.P));

internal static class Driver
{
	// Opt-in sensitivity run: carry modeled resolved actors in receipts. Still synchronous, not
	// evidence that the native queue and status propagation behave like FightSim.
	internal static bool IncludeReceiptTargets { get; set; }
	// Steps the fight: the GCD when it is ready, otherwise a weave, the way CustomRotation.Invoke picks between them.
	public static void Run(CustomRotation rotation, int seed, bool replayUtilities, Action? afterStep = null, Func<bool>? scripted = null)
	{
		const float dt = 0.02f;
		var noGcd = BaseAction.Create(ActionID.None, (ref ActionSetting _) => { }); // CustomRotation passes AddlePvE when there is no GCD
		var weaves = RotationSolver.Engine.State.DataCenter.Weaves = new();
		var utility = replayUtilities ? new UtilityWeaveReplay(Game.Timeline) : null;
		ushort sourceSequence = 0;
		uint effectSequence = 0;
		bool Use(IAction action, bool nativeUtility = false)
		{
			var isGcd = action is BaseAction a && Game.Job.Spec(Game.Job.Adjusted(a.ActionId)).IsGcd;
			var sequence = ++sourceSequence;
			var target = IncludeReceiptTargets && action is IBaseAction targeted ? targeted.Target.Target?.GameObjectId ?? 0UL : 0UL;
			var accepted = weaves.TryUse(true, isGcd, false, action.ID, () =>
			{
				Game.Execute(action);
				if (!isGcd) weaves.RecordRequest(action.ID, sequence, Game.Now, target, rawRequestedId: action.ID);
				return true;
			}, utility?.Reserved ?? 0, nativeUtility, Game.Now);
			if (accepted) weaves.Record(isGcd, action.ID, ++effectSequence, sequence, Game.Now, target);
			return accepted;
		}
		IAction? queued = null; // ActionHelper.CanUseGCD: within the action-ahead window RSR presses the GCD and the game queues it
		while (Game.Now < Game.Timeline.Duration)
		{
			Game.Step(Math.Min(dt, Game.Timeline.Duration - Game.Now));
			afterStep?.Invoke();
			if (!Game.InCombat || Game.Locked) { queued = null; continue; }
			// A test replaying what a real pull did: it presses the actions itself and the rotation waits.
			if (scripted?.Invoke() == true) { queued = null; continue; }
			if (Game.AnimationLock > 0f) continue;
			var gcd = rotation.NextGcd();
			if (utility != null) utility.HasGcd = gcd != null;
			weaves.RefreshIdleWindow(gcd != null, Game.GcdTotal, Game.Now);
			if (utility?.Due() is { } nativeUtility && Use(nativeUtility, true))
			{
				utility.Executed(nativeUtility.ActionId);
				continue;
			}
			if (queued != null)
			{
				if (Game.GcdRemain > 0f || (utility?.HoldGcd == true && !weaves.Exhausted)) continue;
				// The game drops a queued action whose target is gone.
				if (queued is BaseAction q && (q.Target.Target is not { } t || Game.InRange(t))) Use(queued);
				queued = null;
				continue;
			}
			if (gcd != null && !Game.CastPending && (utility?.HoldGcd != true || weaves.Exhausted) && Game.GcdRemain <= Game.GcdTotal * Game.ActionAhead)
			{
				queued = gcd;
				continue;
			}
			var ability = rotation.NextAbility(gcd ?? noGcd);
			if (ability != null) Use(ability);
		}
		utility?.Validate(seed);
	}
}
