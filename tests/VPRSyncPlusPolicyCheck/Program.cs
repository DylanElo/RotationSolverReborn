using System.Reflection;
using System.Runtime.CompilerServices;
using System.Reflection.Emit;
using System.Runtime.Loader;

// Regression cover for VPR_SyncPlus.
if (args.Length != 1)
{
	Console.Error.WriteLine("Usage: VPRSyncPlusPolicyCheck <RotationSolver.dll>");
	return 2;
}

var assemblyPath = Path.GetFullPath(args[0]);
var assemblyDirectory = Path.GetDirectoryName(assemblyPath)!;
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
	var dependency = Path.Combine(assemblyDirectory, $"{name.Name}.dll");
	if (File.Exists(dependency)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(dependency);
    var hooks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "addon", "Hooks", "dev", $"{name.Name}.dll");
    return File.Exists(hooks) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(hooks) : null;
};

var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
const string ns = "RotationSolver.RebornRotations.Melee.";
var scheduler = assembly.GetType($"{ns}VPRSyncPlusScheduler", true)!;
var policy = assembly.GetType($"{ns}VPRSyncPlusPolicy", true)!;
var snapshotType = assembly.GetType($"{ns}VPRSyncPlusSnapshot", true)!;
var decisionType = assembly.GetType($"{ns}VPRSyncPlusDecision", true)!;
var gateType = assembly.GetType($"{ns}VPRSyncPlusBurstGate", true)!;
var planType = assembly.GetType($"{ns}VPRSyncPlusResourcePlan", true)!;

var free = Enum.Parse(gateType, "Free");
var hold = Enum.Parse(gateType, "Hold");
var commit = Enum.Parse(gateType, "Commit");
var spend = Enum.Parse(planType, "Spend");
var bank = Enum.Parse(planType, "Bank");

static MethodInfo Method(Type owner, string name)
	=> owner.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)
		?? throw new MissingMethodException(owner.FullName, name);

var evaluate = Method(scheduler, "Evaluate");
var snapshotCtor = snapshotType.GetConstructors().Single();
var gateProp = decisionType.GetProperty("Burst")!;
var planProp = decisionType.GetProperty("Resources")!;
var reasonProp = decisionType.GetProperty("Reason")!;

var failures = 0;

void Check(string name, object? expected, object? actual)
{
	if (Equals(expected, actual))
	{
		Console.WriteLine($"PASS {name}: {actual}");
		return;
	}

	failures++;
	Console.Error.WriteLine($"FAIL {name}: expected {expected}, got {actual}");
}

object Snapshot(
	bool autoBurst = true,
	bool reserved = false,
	bool synchronizeParty = true,
	bool requireLiveParty = false,
	bool burstReady = true,
	bool burstReadySoon = true,
	float burstHeldFor = 0f,
	bool timelineActive = false,
	float downtimeIn = float.MaxValue,
	float vulnerableIn = float.MaxValue,
	float vulnerableEndIn = float.MaxValue,
	bool partyBurstActive = false,
	bool fullPartyBurstActive = false,
	float secondsInPartyBurst = 0f,
	float? predictedPartyBurstIn = null,
	float payloadWindow = 9.5f,
	float maximumHold = 30f,
	float overlapWait = 6f,
	float lookAhead = 8f,
	bool freeReawaken = false, int serpentOffering = 50, bool irePoolSoon = false, bool freeTokenExpiring = false)
	=> snapshotCtor.Invoke([
		autoBurst,
		reserved,
		synchronizeParty,
		requireLiveParty,
		burstReady,
		burstReadySoon,
		burstHeldFor,
		timelineActive,
		downtimeIn,
		vulnerableIn,
		vulnerableEndIn,
		partyBurstActive,
		fullPartyBurstActive,
		secondsInPartyBurst,
		predictedPartyBurstIn,
		payloadWindow,
		maximumHold,
		overlapWait,
		lookAhead,
		freeReawaken, serpentOffering, irePoolSoon, freeTokenExpiring,
	]);

void CheckDecision(
	string name,
	object snapshot,
	object expectedGate,
	object expectedPlan,
	string expectedReasonSubstring)
{
	var decision = evaluate.Invoke(null, [snapshot])!;
	var actualGate = gateProp.GetValue(decision);
	var actualPlan = planProp.GetValue(decision);
	var actualReason = (string)reasonProp.GetValue(decision)!;

	Check($"{name} [gate]", expectedGate, actualGate);
	Check($"{name} [plan]", expectedPlan, actualPlan);
	if (!actualReason.Contains(expectedReasonSubstring, StringComparison.OrdinalIgnoreCase))
	{
		failures++;
		Console.Error.WriteLine($"FAIL {name} [reason]: expected substring '{expectedReasonSubstring}', got '{actualReason}'");
	}
	else
	{
		Console.WriteLine($"PASS {name} [reason]: {actualReason}");
	}
}

// 1. Core Scheduler Decisions
CheckDecision("AutoBurst disabled results in Free/Spend",
	Snapshot(autoBurst: false), free, spend, "burst is off");

CheckDecision("Reserved state holds for dungeon boss",
	Snapshot(reserved: true), hold, bank, "reserved for the next boss");

CheckDecision("Live party burst commits Reawaken",
	Snapshot(partyBurstActive: true, fullPartyBurstActive: true), commit, spend, "raid buffs are up");

CheckDecision("Partial party burst waits for overlap",
	Snapshot(partyBurstActive: true, fullPartyBurstActive: false, secondsInPartyBurst: 1f, overlapWait: 6f),
	hold, bank, "waiting for the rest");

CheckDecision("Partial party burst commits once overlap wait expires",
	Snapshot(partyBurstActive: true, fullPartyBurstActive: false, secondsInPartyBurst: 7f, overlapWait: 6f),
	commit, spend, "raid buffs are up");

CheckDecision("Imminent downtime dumps and withholds Reawaken",
	Snapshot(timelineActive: true, downtimeIn: 5f, payloadWindow: 9.5f),
	hold, spend, "downtime too close");

CheckDecision("Downtime remains infeasible when strategic lease has expired",
	Snapshot(timelineActive: true, downtimeIn: 5f, payloadWindow: 9.5f, burstHeldFor: 35f, maximumHold: 30f),
	hold, spend, "downtime too close");

CheckDecision("Predicted party burst holds and banks gauge",
	Snapshot(predictedPartyBurstIn: 5f, lookAhead: 8f),
	hold, bank, "raid buffs predicted");

// 2. Pure Policy Checks
var shouldUseReawaken = Method(policy, "ShouldUseReawaken");
Check("Reawaken allowed when committed, buffs valid, target alive", true,
	shouldUseReawaken.Invoke(null, [true, true, true, true, false, true, false, false]));
Check("Reawaken blocked when Swiftscaled drops mid-burst", false,
	shouldUseReawaken.Invoke(null, [true, true, false, true, false, true, false, false]));
Check("Reawaken blocked when Hunter's Instinct drops mid-burst", false,
	shouldUseReawaken.Invoke(null, [true, true, true, false, false, true, false, false]));
Check("Reawaken blocked when downtime is within execution window (< 9.5s)", false,
	shouldUseReawaken.Invoke(null, [true, true, true, true, false, true, true, true]));
var wantsEntry = decisionType.GetProperty("WantsReawaken", BindingFlags.Instance | BindingFlags.NonPublic)!;
var urgentEntry = decisionType.GetProperty("UrgentEntry")!;
var poolProp = decisionType.GetProperty("PaidGaugePool")!;
var optionalWait = decisionType.GetProperty("VoluntaryHold", BindingFlags.Instance | BindingFlags.NonPublic)!;
var capped = evaluate.Invoke(null,[Snapshot(predictedPartyBurstIn:5f, serpentOffering:100)])!;
Check("scheduler explicitly authorizes urgent capped paid use", true, wantsEntry.GetValue(capped));
Check("capped paid entry is not a strategic wait", false, optionalWait.GetValue(capped));
Check("paid cap is an urgent entry, not unrelated resource authorization", true, urgentEntry.GetValue(capped));
Check("Reawaken feasibility admits scheduler-authorized capped paid use", true,
    shouldUseReawaken.Invoke(null,[wantsEntry.GetValue(capped),true,true,true,false,true,false,false]));

var shouldUseSerpentsIre = Method(policy, "ShouldUseSerpentsIre");
Check("Serpent's Ire allowed with room for its coil", true,
	shouldUseSerpentsIre.Invoke(null, [true, true, true]));
Check("Serpent's Ire blocked when coils are full", false,
	shouldUseSerpentsIre.Invoke(null, [true, false, true]));


// Real reset method and inherited hook wiring, not only standalone boolean policies.
var resetPolicy = Method(policy, "ShouldResetEncounter");
Check("new fight detected even without an out-of-combat frame", true, resetPolicy.Invoke(null, [300f, 1f, true]));
Check("combat exit resets learned windows", true, resetPolicy.Invoke(null, [300f, 300f, false]));
Check("normal combat preserves learned windows", false, resetPolicy.Invoke(null, [10f, 11f, true]));
Check("idle frames do not repeatedly reset", false, resetPolicy.Invoke(null, [0f, 0f, false]));
var rotation = assembly.GetType($"{ns}VPR_SyncPlus", true)!;
var instance = RuntimeHelpers.GetUninitializedObject(rotation);
var cadence = assembly.GetType($"{ns}VPRSyncPlusCadence", true)!;
const BindingFlags cadenceInstance = BindingFlags.Instance | BindingFlags.NonPublic;
var empty = cadence.GetProperty("Empty", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
var observe = cadence.GetMethod("Observe", cadenceInstance)!;
var expectedIn = cadence.GetMethod("ExpectedIn", cadenceInstance)!;
object Observe(object state, float onset, bool significant = true) => observe.Invoke(state, [onset, significant, 120f])!;
object? Expected(object state, float now) => expectedIn.Invoke(state, [now, 120f, 30f]);
object? CadenceValue(object state, string name) => cadence.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(state);
var first = Observe(empty, 10f);
Check("first significant onset becomes an anchor", 10f, CadenceValue(first, "StableAt"));
Check("ordinary cadence predicts the next actual cycle", 10f, Expected(first, 120f));
Check("non-significant solo observation cannot alter cadence", first, Observe(first, 170f, false));
Check("duplicate same-burst edges never dispute cadence", first, Observe(first, 30f));
Check("skipped cycle preserves cadence", 250f, CadenceValue(Observe(first, 250f), "StableAt"));
Check("skipped cycle preserves observed cycle index", 3, CadenceValue(Observe(first, 250f), "Cycle"));
var disputed = Observe(first, 170f);
Check("one shifted actual onset keeps original anchor as reference", 10f, CadenceValue(disputed, "StableAt"));
Check("one shifted actual onset becomes candidate", 170f, CadenceValue(disputed, "CandidateAt"));
Check("disputed anchor suppresses forecast", null, Expected(disputed, 185f));
Check("duplicate/early unrelated significant onset cannot replace candidate", disputed, Observe(disputed, 209f));
Check("disputed anchor never revives purely by elapsed time", null, Expected(disputed, 321f));
var adopted = Observe(disputed, 290f);
Check("second consistent shifted onset re-acquires cadence", 290f, CadenceValue(adopted, "StableAt"));
Check("newly reacquired cadence predicts from new epoch", 5f, Expected(adopted, 405f));
Check("continued shifted cadence advances normally", 410f, CadenceValue(Observe(adopted, 410f), "StableAt"));
var oldConfirmed = Observe(disputed, 250f);
Check("old epoch confirmed after an isolated outlier", 250f, CadenceValue(oldConfirmed, "StableAt"));
Check("old epoch confirmation clears candidate", -1f, CadenceValue(oldConfirmed, "CandidateAt"));
var expired = Observe(disputed, 330f);
Check("expired candidate requires fresh corroboration", 330f, CadenceValue(expired, "CandidateAt"));
Check("expired candidate cannot supply a forecast", null, Expected(expired, 340f));
Check("older observations cannot rewind cadence state", adopted, Observe(adopted, 250f));
var cadenceField = rotation.GetField("_partyCadence", cadenceInstance)!;
cadenceField.SetValue(instance, disputed);
var cadenceObserved = rotation.GetField("_cadenceObservedBuffs", cadenceInstance)!;
cadenceObserved.SetValue(instance, Activator.CreateInstance(cadenceObserved.FieldType));
rotation.GetMethod("ResetPartyBurstAnchor", cadenceInstance)!.Invoke(instance, null);
Check("actual tracker clears both stable and unconfirmed anchor on reset", empty, cadenceField.GetValue(instance));
Check("next opener after reset establishes new anchor", 10f, CadenceValue(Observe(cadenceField.GetValue(instance)!, 10f), "StableAt"));
Check("actual predictor invokes tested cadence contract", true,
    Calls(rotation.GetProperty("SecondsUntilExpectedPartyBurst", cadenceInstance)!.GetGetMethod(true)!).Contains("ExpectedIn"));
Check("learned-window scorer consults disputed cadence", true,
    Calls(rotation.GetMethod("LearnedBurstWindows", cadenceInstance)!).Contains("get_IsDisputed"));
Check("territory reset clears cadence immediately", true,
    Calls(rotation.GetMethod("OnTerritoryChanged", BindingFlags.Instance | BindingFlags.Public)!).Contains("ResetPartyBurstAnchor"));
var trackerCalls = Calls(rotation.GetMethod("UpdateBurstTracker", BindingFlags.Instance | BindingFlags.NonPublic)!);
Check("target-based Decision tracker does not mutate cadence", false, trackerCalls.Contains("Observe") || trackerCalls.Contains("ResetPartyBurstAnchor"));
Check("live tracker invokes the clock-reset predicate", true, trackerCalls.Contains("ShouldResetEncounter"));
var observationCalls = Calls(rotation.GetMethod("ObservePartyCadence", cadenceInstance)!);
Check("actual invocation observation invokes significant-onset contract", true, observationCalls.Contains("Observe"));
Check("cadence observation owns clock-reset and independent scan", true, observationCalls.Contains("ShouldResetEncounter") && observationCalls.Contains("ResetPartyBurstAnchor") && observationCalls.Contains("Scan"));
Check("UpdateInfo invokes actual cadence observation", true, Calls(rotation.GetMethod("UpdateInfo", cadenceInstance)!).Contains("ObservePartyCadence"));
var invocation = rotation.BaseType!.GetMethod("TryInvoke", BindingFlags.Instance | BindingFlags.Public)!;
var invocationCalls = Calls(invocation).ToList();
Check("native invocation observes before preview", true, invocationCalls.IndexOf("UpdateInfo") >= 0 && invocationCalls.IndexOf("UpdateInfo") < invocationCalls.IndexOf("UpdatePreview"));
var baseRotation = rotation.BaseType!;
var gcdCalls = Calls(baseRotation.GetMethod("GeneralGCD", BindingFlags.Instance | BindingFlags.NonPublic)!);

Check("base Reawaken consults candidate hook", true, gcdCalls.Contains("TryUseReawaken"));
Check("base Fury consults candidate hook on every candidate path", true, gcdCalls.Count(n => n == "TryUseUncoiledFury") >= 6);
foreach (var actionHook in new[] { "TryUseReawaken", "TryUseUncoiledFury" })
{
    var hook = rotation.GetMethod(actionHook, BindingFlags.Instance | BindingFlags.NonPublic)!;
    Check("Sync owns " + actionHook, rotation, hook.DeclaringType);
    var hookCalls = Calls(hook);
    Check(actionHook + " retains native eligibility and candidate policy", true,
        hookCalls.Contains("CanUse") && hookCalls.Contains("CandidateAllowsBurst"));
}
Check("base Ire consults the override", true,
    Calls(baseRotation.GetMethod("AttackAbility", BindingFlags.Instance | BindingFlags.NonPublic)!).Contains("get_AllowSerpentsIre"));
foreach (var gateName in new[] { "AllowReawaken", "AllowSerpentsIre", "AllowUncoiledFury" })
    Check("Sync owns " + gateName, rotation, rotation.GetProperty(gateName, BindingFlags.Instance | BindingFlags.NonPublic)!.DeclaringType);
Check("scheduler-approved capped gauge does not skip upkeep safety", false,
    shouldUseReawaken.Invoke(null, [true, true, false, true, false, true, false, false]));
Check("scheduler-approved capped gauge does not skip downtime safety", false,
    shouldUseReawaken.Invoke(null, [true, true, true, true, false, true, true, true]));
var pool = Method(policy, "ShouldPoolGauge");
Check("save paid Reawaken for approaching Ire", true, pool.Invoke(null, [true, false, false, 50, true, null, false]));
Check("free Reawaken is not banked by paid-gauge rule", false, pool.Invoke(null, [true, false, true, 50, true, null, false]));
Check("live buffs release banked gauge", false, pool.Invoke(null, [true, true, false, 50, true, null, false]));
Check("100 gauge can be spent", false, pool.Invoke(null, [true, false, false, 100, true, null, false]));
Check("personal mode does not pool for party", false, pool.Invoke(null, [false, false, false, 50, true, null, false]));
Check("distant burst allows filler Reawaken", false, pool.Invoke(null, [true, false, false, 50, false, 70f, false]));
var fury = Method(policy, "ShouldSpendUncoiledFury");
Check("Fury is held in melee before buffs", false, fury.Invoke(null, [true, false, 2, 3, true, false]));
Check("full coils cannot be held", true, fury.Invoke(null, [true, false, 3, 3, true, false]));
Check("Fury preserves ranged uptime", true, fury.Invoke(null, [true, false, 2, 3, false, false]));
Check("Fury spends inside live buffs", true, fury.Invoke(null, [true, true, 2, 3, true, false]));

// Sugar Riot: 80 gauge + free Reawaken, then staggered Embolden/Searing Light.
var burstWindow = Method(policy, "PlannedBurstWindow");
Check("third affordable sequence does not force the full pool into the current combo window", 21.5f,
    burstWindow.Invoke(null, [true, 100, 9.5f, 2.5f]));
var openerMedicine = Method(policy, "ShouldUseOpenerMedicine");
Check("opener potion around the third GCD", true, openerMedicine.Invoke(null, [true, true, 7f, true, false]));
Check("opener potion waits for the third GCD", false, openerMedicine.Invoke(null, [true, true, 3f, true, false]));
Check("opener potion goes early before the first Reawaken", true, openerMedicine.Invoke(null, [true, true, 3f, true, true]));
Check("opener potion waits for Serpent's Ire", false, openerMedicine.Invoke(null, [true, true, 7f, false, false]));
Check("opener potion does not fire later in the fight", false, openerMedicine.Invoke(null, [true, true, 125f, true, false]));
Check("opener potion can be turned off", false, openerMedicine.Invoke(null, [false, true, 7f, true, false]));

var releasePotion = Method(policy, "ShouldReleasePotion");
Check("Light paid burst fits nonoverlapping potion window", true,
    releasePotion.Invoke(null, [false,50,44f,16.75f,1000f,1000f,9.5f]));
Check("no potion keeps raid pooling", false,
    releasePotion.Invoke(null, [false,50,44f,0f,1000f,1000f,9.5f]));
Check("short potion cannot justify incomplete payload", false,
    releasePotion.Invoke(null, [false,50,44f,4f,1000f,1000f,9.5f]));
Check("overlapping potion and upcoming raid window retains pooling", false,
    releasePotion.Invoke(null, [false,50,8f,20f,1000f,1000f,9.5f]));
Check("free token cannot claim potion release of paid gauge", false,
    releasePotion.Invoke(null, [true,100,44f,20f,1000f,1000f,9.5f]));
Check("unknown future raid window preserves existing decision", false,
    releasePotion.Invoke(null, [false,50,null,30f,1000f,1000f,9.5f]));
Check("imminent downtime vetoes potion release", false,
    releasePotion.Invoke(null, [false,50,44f,30f,1000f,5f,9.5f]));
Check("short target lifetime vetoes potion release", false,
    releasePotion.Invoke(null, [false,50,44f,30f,5f,1000f,9.5f]));
var finishCombo = Method(policy, "ShouldFinishNormalCombo");
var delayVice = Method(policy, "ShouldDelayViceCombo");
var overlap = Method(policy, "EffectiveOverlapWait");
foreach (var gcd in new[] { 2.08f, 2.14f, 2.5f })
{
	var pair = (float)burstWindow.Invoke(null, [true, 80, 9.5f, gcd])!;
	Check($"{gcd}: Ire plus 80 gauge budgets both payloads", 19f + gcd, pair);
	Check($"{gcd}: paid double at cap also budgets both", pair,
		burstWindow.Invoke(null, [false, 100, 9.5f, gcd]));
	Check($"{gcd}: opener free use with no gauge is single", 9.5f,
		burstWindow.Invoke(null, [true, 0, 9.5f, gcd]));
	Check($"{gcd}: after first free use, 80 gauge budgets one", 9.5f,
		burstWindow.Invoke(null, [false, 80, 9.5f, gcd]));
	var wait = (float)overlap.Invoke(null, [19.8f, pair, 6f])!;
	Check($"{gcd}: do not spend six seconds of a double-burst buff", 0f, wait);
	CheckDecision($"{gcd}: staggered raid buff releases the pair immediately",
		Snapshot(partyBurstActive: true, overlapWait: wait), commit, spend, "raid buffs are up");
	Check($"{gcd}: combo at 16s must finish before the pair", true,
		finishCombo.Invoke(null, [true, 16f, pair, gcd]));
	Check($"{gcd}: fresh 28s combo survives the pair", false,
		finishCombo.Invoke(null, [true, 28f, pair, gcd]));
	Check($"{gcd}: completed combo does not block burst", false,
		finishCombo.Invoke(null, [false, 8f, pair, gcd]));
	Check($"{gcd}: expired combo does not deadlock burst", false,
		finishCombo.Invoke(null, [true, 0f, pair, gcd]));
	Check($"{gcd}: short hold must not start Vicewinder", true,
		delayVice.Invoke(null, [true, true, false, 2f, 3f * gcd + 1f, true, true]));
	Check($"{gcd}: live partial buffs must not start Vicewinder", true,
		delayVice.Invoke(null, [true, true, true, null, 3f * gcd + 1f, true, true]));
}
Check("single burst still permits a useful partial-overlap wait", 6f,
	overlap.Invoke(null, [19.8f, 9.5f, 6f]));
Check("distant burst allows Vicewinder", false,
	delayVice.Invoke(null, [true, true, false, 30f, 8f, true, false]));
Check("unknown future buffs do not indefinitely hold Vicewinder", false,
	delayVice.Invoke(null, [true, true, false, null, 8f, true, true]));
Check("Vicewinder may restore short personal buffs", false,
	delayVice.Invoke(null, [true, true, true, null, 8f, false, true]));
Check("no Reawaken resource does not block Vicewinder", false,
	delayVice.Invoke(null, [true, false, true, null, 8f, true, true]));
Check("personal burst mode keeps normal Vicewinder behavior", false,
	delayVice.Invoke(null, [false, true, true, null, 8f, true, false]));
Check("slightly late predicted buff still prevents Vice lockout during hold", true,
	delayVice.Invoke(null, [true, true, false, -1f, 8f, true, true]));
Check("expired hold releases Vicewinder when predicted buffs never arrived", false,
	delayVice.Invoke(null, [true, true, false, -31f, 8f, true, false]));
Check("both ST and AOE Vice entry paths consult the Sync candidate hook", 4,
	gcdCalls.Count(n => n == "TryUseViceCombo"));
foreach (var gateName in new[] { "AllowReawaken", "AllowUncoiledFury", "AllowViceCombo" })
	Check("combo deadline reaches " + gateName, true,
		Calls(rotation.GetProperty(gateName, BindingFlags.Instance | BindingFlags.NonPublic)!.GetMethod!)
			.Contains("get_FinishNormalCombo"));
Check("overlap calculation reads planned burst length", true,
	Calls(rotation.GetMethod("EvaluateBurstDecision", BindingFlags.Instance | BindingFlags.NonPublic)!)
		.Contains("get_PlannedBurstWindow"));
Check("actual burst-length property invokes tested policy", true,
	Calls(rotation.GetProperty("PlannedBurstWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.GetMethod!)
		.Contains("PlannedBurstWindow"));
Check("actual combo deadline invokes tested policy", true,
	Calls(rotation.GetProperty("FinishNormalCombo", BindingFlags.Instance | BindingFlags.NonPublic)!.GetMethod!)
		.Contains("ShouldFinishNormalCombo"));
Check("actual Vice entry invokes tested policy", true,
	Calls(rotation.GetProperty("AllowViceCombo", BindingFlags.Instance | BindingFlags.NonPublic)!.GetMethod!)
		.Contains("ShouldDelayViceCombo"));

// Normal combo has time, but the independent finisher venom does not.
var deadline = Method(policy, "ComboDeadline");
Check("5:00 Vice entry protects venom with only five seconds left", true,
	finishCombo.Invoke(null, [true, deadline.Invoke(null, [27.9f, 5.36f]), 9.5f, 2.14f]));
Check("venom deadline takes precedence over a fresh combo", 5.36f,
	deadline.Invoke(null, [27.9f, 5.36f]));
Check("normal timer still takes precedence when sooner", 4f,
	deadline.Invoke(null, [4f, 50f]));
Check("no venom preserves normal combo deadline", 28f,
	deadline.Invoke(null, [28f, 0f]));
Check("fresh venom and combo allow a single detour", false,
	finishCombo.Invoke(null, [true, deadline.Invoke(null, [28f, 55f]), 9.5f, 2.14f]));
Check("expired combo cannot deadlock on a remaining venom", false,
	finishCombo.Invoke(null, [true, deadline.Invoke(null, [0f, 5f]), 9.5f, 2.14f]));
Check("live combo gate shares the planner's combined deadline", true,
    Calls(rotation.GetProperty("FinishNormalCombo", BindingFlags.Instance | BindingFlags.NonPublic)!.GetMethod!).Contains("get_NormalComboRemaining"));
var finishCalls = Calls(rotation.GetProperty("NormalComboRemaining", BindingFlags.Instance | BindingFlags.NonPublic)!.GetMethod!);
Check("live combo protection reads status duration", true, finishCalls.Contains("PlayerStatusTime"));
Check("live combo protection uses combined deadline", true, finishCalls.Contains("ComboDeadline"));

CheckDecision("6:02 free Ire with predicted Litany in 12 seconds waits",
	Snapshot(predictedPartyBurstIn: 12f, freeReawaken: true), hold, bank, "raid buffs predicted");
CheckDecision("funded paid Reawaken explicitly waits beyond the eight-second general planning horizon",
	Snapshot(predictedPartyBurstIn: 12f,serpentOffering:50), hold, spend, "banking paid Reawaken gauge");
CheckDecision("unfunded gauge does not request an entry hold merely from paid pooling",
	Snapshot(predictedPartyBurstIn:12f,serpentOffering:40,burstReady:false,burstReadySoon:false),commit,spend,"no reason to wait");
CheckDecision("free opener with no learned prediction is not stalled",
	Snapshot(freeReawaken: true), commit, spend, "no reason to wait");
CheckDecision("free Ire in personal mode ignores predictions",
	Snapshot(synchronizeParty: false, predictedPartyBurstIn: 12f, freeReawaken: true), commit, spend, "no party sync");
CheckDecision("free Ire does not wait for a distant future cycle",
	Snapshot(predictedPartyBurstIn: 60f, freeReawaken: true), commit, spend, "no reason to wait");
CheckDecision("late Litany still arrives within the bounded hold",
	Snapshot(predictedPartyBurstIn: -10f, burstHeldFor: 24f, freeReawaken: true), hold, bank, "raid buffs predicted");
CheckDecision("missing Litany cannot extend the hold ceiling",
	Snapshot(predictedPartyBurstIn: -18f, burstHeldFor: 30f, freeReawaken: true), commit, spend, "hold ceiling reached");
CheckDecision("actual Litany releases held Ire",
	Snapshot(partyBurstActive: true, fullPartyBurstActive: true, freeReawaken: true), commit, spend, "raid buffs are up");
CheckDecision("last full window before downtime still wins over an Ire hold",
	Snapshot(timelineActive: true, downtimeIn: 12f, predictedPartyBurstIn: 12f, freeReawaken: true),
	commit, spend, "last full window before downtime");
Check("free Reawaken at 100 gauge cannot claim to spend that gauge", false,
	shouldUseReawaken.Invoke(null, [false, true, true, true, false, true, false, false]));
Check("expiring free token can still be released by the commit override", true,
	shouldUseReawaken.Invoke(null, [true, true, true, true, false, true, false, false]));
Check("free token still respects actual imminent downtime", false,
	shouldUseReawaken.Invoke(null, [true, true, true, true, false, true, true, true]));
Check("live Reawaken gate consumes effective scheduler intent", true,
	Calls(rotation.GetProperty("ShouldUseReawaken", BindingFlags.Instance | BindingFlags.NonPublic)!.GetMethod!)
		.Contains("get_WantsReawaken"));
Check("live snapshot provides free-token state", true,
	Calls(rotation.GetMethod("BuildSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!)
		.Contains("get_HasReadyToReawaken"));
Check("actual scheduler uses the shared baseline snapshot", true,
    Calls(rotation.GetMethod("EvaluateBurstDecision", BindingFlags.Instance | BindingFlags.NonPublic)!).Contains("BuildSnapshot"));

// Compose the scheduler's release with the real paid-gauge veto.
var forceProp = decisionType.GetProperty("ForceRelease")!;
var finalWindow = evaluate.Invoke(null, [Snapshot(timelineActive: true, downtimeIn: 12f)])!;
var forced = (bool)forceProp.GetValue(finalWindow)!;
Check("last safe window carries an explicit release", true, forced);
Check("ordinary Ire pooling cannot veto last safe Reawaken", false,
    pool.Invoke(null, [true, false, false, 50, true, null, forced]));
Check("release still cannot bypass target or upkeep gates", false,
    shouldUseReawaken.Invoke(null, [true, true, false, true, false, true, true, false]));
var holdObservationType = assembly.GetType($"{ns}VPRSyncPlusHoldObservation", true)!;
var emptyHold = holdObservationType.GetProperty("Empty",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
var recordCandidate = holdObservationType.GetMethod("Note",cadenceInstance)!;
var advanceLease = holdObservationType.GetMethod("AdvanceLease",cadenceInstance)!;
object Note(object prior,float now,bool preview,bool admitted,bool deferred) => recordCandidate.Invoke(prior,[now,preview,admitted,deferred])!;
float Lease(object prior,float started,float now,bool ready) => (float)advanceLease.Invoke(prior,[started,now,ready])!;
var firstDenied=Note(emptyHold,100f,false,false,true);
Check("actual eligible strategic denial preserves observation timestamp",100f,holdObservationType.GetProperty("FirstDeferredAt")!.GetValue(firstDenied));
Check("preview denial never creates invocation evidence",emptyHold,Note(emptyHold,100f,true,false,true));
Check("physical/native rejection alone never creates invocation evidence",emptyHold,Note(emptyHold,100f,false,false,false));
Check("duplicate candidate denials preserve earliest receipt",firstDenied,Note(firstDenied,100.1f,false,false,true));
var rejectedThenApproved=Note(firstDenied,100.1f,false,true,false);
var approvedThenRejected=Note(Note(emptyHold,100.1f,false,true,false),100f,false,false,true);
Check("candidate order yields identical provisional observation",rejectedThenApproved,approvedThenRejected);
Check("discarded candidate denial cannot create budget after alternate recommendation",-1f,Lease(rejectedThenApproved,-1f,101f,true));
Check("same funded episode preserves a committed lease despite new recommendation",90f,Lease(rejectedThenApproved,90f,101f,true));
Check("mere funded readiness does not begin a wait lease",-1f,Lease(emptyHold,-1f,100f,true));
float heldAt = Lease(firstDenied,-1f,100.1f,true);
Check("first candidate rejection timestamp committed only at next ready observation",100f,heldAt);
object previousGate = hold;
foreach (var now in new[] { 129.9f, 130f, 130.1f, 132.2f }) {
    heldAt = Lease(emptyHold,heldAt,now,true);
    var decision = evaluate.Invoke(null, [Snapshot(requireLiveParty: true, burstHeldFor: now-heldAt)])!;
    previousGate = gateProp.GetValue(decision)!;
    Check($"{now}: no cast preserves original hold clock", 100f, heldAt);
    Check($"{now}: release remains available after blocked frame", now < 130 ? hold : commit, previousGate);
    if (now >= 130) Check($"{now}: ceiling release bypasses ordinary pooling", false,
        pool.Invoke(null, [true, false, false, 50, true, null, forceProp.GetValue(decision)]));
}
Check("actual observed Reawaken entry clears consumed lease", -1f, Lease(firstDenied,heldAt,133f,false));
Check("stale pending evidence cannot start before receipt time",-1f,Lease(firstDenied,-1f,99f,true));
var leaseCalls = Calls(rotation.GetMethod("ObserveReadyEpisode", cadenceInstance)!);
Check("actual invocation observes tested hold/ready lifecycle", true, leaseCalls.Contains("AdvanceLease") && leaseCalls.Contains("get_HasReawakenedActive"));
Check("actual invocation observes the lease before previews", true, Calls(rotation.GetMethod("UpdateInfo",cadenceInstance)!).Contains("ObserveReadyEpisode"));
Check("target decision getter cannot own readiness lease", false, trackerCalls.Contains("AdvanceLease"));
var actualSelectionCalls=Calls(rotation.GetMethod("TryUseReawaken",cadenceInstance)!);
Check("native candidate selection records preview-qualified provisional evidence",true,actualSelectionCalls.Contains("get_ActionPreview")&&actualSelectionCalls.Contains("Note"));
Check("candidate evaluation scope never commits lease or records observation",false,Calls(rotation.GetMethod("CandidateAllowsBurst",cadenceInstance)!).Any(x=>x is "AdvanceLease" or "Note"));
Check("final action gate has no independent strategic paid-gauge veto", false,
    Calls(rotation.GetProperty("AllowReawaken",cadenceInstance)!.GetMethod!).Contains("ShouldPoolGauge"));

// Sequential as-of input: actual prior eligible denial, fixed funded resources,
// sliding learned window cannot extend lease, no assumed future target lifetime.
var epoch = Lease(firstDenied,-1f,100.1f,true);
foreach (var now in new[]{100.1f,109f,125f,129.9f,130f,135f}) {
    epoch = Lease(emptyHold,epoch,now,true);
    var d = evaluate.Invoke(null,[Snapshot(burstHeldFor:now-epoch, predictedPartyBurstIn:45f, serpentOffering:60)])!;
    Check($"{now}: earliest actual voluntary defer remains",100f,epoch);
    Check($"{now}: explicit paid hold only within lease",now<130f,optionalWait.GetValue(d));
    Check($"{now}: optional paid delay becomes bounded entry request",now>=130f,wantsEntry.GetValue(d));
    Check($"{now}: no separate paid-gauge veto after ceiling",now<130f,poolProp.GetValue(d));
    Check($"{now}: paid-only policy preserves flexible-resource spend",spend,planProp.GetValue(d));
}
var infeasible = evaluate.Invoke(null,[Snapshot(burstHeldFor:35f, timelineActive:true,downtimeIn:5f,serpentOffering:60,irePoolSoon:true)])!;
Check("expired lease cannot authorize a known shorter availability window",false,wantsEntry.GetValue(infeasible));
Check("infeasible window is not voluntary wait",false,optionalWait.GetValue(infeasible));
var returned = evaluate.Invoke(null,[Snapshot(burstHeldFor:40f,predictedPartyBurstIn:12f,serpentOffering:60)])!;
Check("return with no observed constraint retains expired episode",true,wantsEntry.GetValue(returned));
Check("authorization does not prove native eligibility",false,shouldUseReawaken.Invoke(null,[wantsEntry.GetValue(returned),true,true,true,false,false,false,false]));
Check("observed entry / no funded resource resets the lease",-1f,Lease(firstDenied,epoch,141f,false));
Check("clock rollback does not reuse later ready episode",-1f,Lease(emptyHold,epoch,1f,true));
var freeUrgent = evaluate.Invoke(null,[Snapshot(predictedPartyBurstIn:20f,freeReawaken:true,freeTokenExpiring:true,serpentOffering:100)])!;
Check("expiring token is an explicit urgent entry",true,wantsEntry.GetValue(freeUrgent));
Check("urgent entry is not a voluntary wait",false,optionalWait.GetValue(freeUrgent));
var freeBank = evaluate.Invoke(null,[Snapshot(predictedPartyBurstIn:20f,freeReawaken:true,serpentOffering:100)])!;
Check("funded gauge cap cannot spend paid gauge through free token",false,wantsEntry.GetValue(freeBank));
var shortUrgent = evaluate.Invoke(null,[Snapshot(timelineActive:true,downtimeIn:3f,freeReawaken:true,freeTokenExpiring:true,serpentOffering:100)])!;
Check("expiring token cannot authorize impossible entry",false,wantsEntry.GetValue(shortUrgent));

var secondMedicine = Method(policy, "ShouldUseSecondMedicine");
Check("later potion allowed before selected executable Reawaken", true,
	secondMedicine.Invoke(null, [true, 360f, 360f, true, true, true]));
Check("later potion respects disabled setting", false,
	secondMedicine.Invoke(null, [false, 360f, 360f, true, true, true]));
Check("later potion respects earliest time", false,
	secondMedicine.Invoke(null, [true, 359f, 360f, true, true, true]));
Check("later potion respects burst reservation", false,
	secondMedicine.Invoke(null, [true, 360f, 360f, false, true, true]));
Check("later potion respects upkeep combo and gauge vetoes", false,
	secondMedicine.Invoke(null, [true, 360f, 360f, true, false, true]));
Check("ready gauge without selected Reawaken cannot trigger potion", false,
	secondMedicine.Invoke(null, [true, 360f, 360f, true, true, false]));
Check("no-target fallback cannot trigger later potion", false,
	secondMedicine.Invoke(null, [true, 360f, 360f, true, false, false]));
var emergencyCalls = Calls(rotation.GetMethod("EmergencyAbility", BindingFlags.Instance | BindingFlags.NonPublic)!);
foreach (var gate in new[] { "CandidateAllowsBurst", "ShouldUseSelectedBurstMedicine", "get_NoAbilityReady", "IsTheSameTo", "get_ReawakenPvE", "UseBurstMedicine" })
	Check($"live potion path retains {gate}", true, emergencyCalls.Contains(gate));
var selectedMedicineCalls = Calls(rotation.GetMethod("ShouldUseSelectedBurstMedicine", BindingFlags.Instance | BindingFlags.NonPublic)!);
foreach (var gate in new[] { "ShouldUseSecondMedicine", "get_AllowBurstMedicine", "get_AllowReawaken" })
    Check($"candidate potion policy retains {gate}", true, selectedMedicineCalls.Contains(gate));
Check("live potion action match does not use object equality", false, emergencyCalls.Contains("Equals"));
Check("live potion path no longer treats resource readiness as execution", false,
	emergencyCalls.Contains("get_ReawakenReady"));

Console.WriteLine();
if (failures > 0)
{
	Console.Error.WriteLine($"{failures} VPR Sync check(s) FAILED.");
	return 1;
}

Console.WriteLine("All VPR Sync checks passed.");
return 0;

// Decode operands so a coincidental byte in an IL constant cannot look like a method call.
static List<string> Calls(MethodInfo method)
{
    var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => unchecked((ushort)o.Value));
    var il = method.GetMethodBody()!.GetILAsByteArray()!;
    var calls = new List<string>();
    for (var i = 0; i < il.Length;)
    {
        ushort code = il[i++];
        if (code == 0xfe) code = (ushort)(0xfe00 | il[i++]);
        var op = opcodes[code];
        if (op.OperandType == OperandType.InlineMethod)
            calls.Add(method.Module.ResolveMethod(BitConverter.ToInt32(il, i))!.Name);
        i += op.OperandType switch
        {
            OperandType.InlineNone => 0,
            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2,
            OperandType.InlineI8 or OperandType.InlineR => 8,
            OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
            _ => 4,
        };
    }
    return calls;
}
