using RotationSolver.Engine.Helpers;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

var queue = new OwnedCommandQueue<string, ulong?>();
var checks = 0;
void Check(string name, bool value)
{
    if (!value) throw new Exception(name);
    checks++;
}
var generation = queue.Generation;
queue.AddManual(100, "manual", 42, 20);
Check("plan can create independent intent for same action", queue.AddPlan(generation, 100, 100, "plan", null, 12));
Check("explicit manual target remains authoritative", queue.Peek(10)?.Action == "manual" && queue.GetTarget(100, 10) == 42);
queue.InvalidatePlans();
Check("reset preserves manual intent and target", queue.Peek(10)?.Action == "manual" && queue.GetTarget(100, 10) == 42);
Check("stale generation cannot enqueue", !queue.AddPlan(generation, 200, 200, "old plan", null, 25));
Check("manual expires normally", queue.Peek(21) == null);

generation = queue.Generation;
queue.AddPlan(generation, 200, 201, "adjusted", null, 40);
Check("plan resolves original vs adjusted id", queue.Peek(30)?.Action == "adjusted");
queue.RetainPlans(generation, new Dictionary<uint, double>());
Check("no longer delegated plan gets revoked", queue.Peek(30) == null);
queue.AddPlan(generation, 200, 201, "adjusted", null, 40);
queue.RetainPlans(generation, new Dictionary<uint, double> { [200] = 33 });
Check("shortened plan window expires at updated bound", queue.Peek(34) == null);

queue.AddPlan(generation, 400, 401, "plan", null, 50);
queue.AddManual(401, "manual", 123, 32);
Check("manual wins on same actual id even if plan deadline sooner/later", queue.Peek(31)?.Action == "manual");
Check("expired manual does not suppress valid plan", queue.Peek(33)?.Action == "plan");
Check("expired target is not inherited by plan", queue.GetTarget(401, 33) == null);

queue.AddPlan(generation, 500, 501, "earlier", null, 37);
Check("distinct plan and manual actions remain deadline ordered", queue.Peek(34)?.Action == "earlier");
queue.InvalidatePlans();
Check("invalidation removes all plan entries", queue.Peek(34) == null);
Check("stale retain does not affect new generation", queue.AddPlan(queue.Generation, 501, 501, "fresh", null, 50));
queue.RetainPlans(generation, new Dictionary<uint,double>());
Check("stale retain is ignored", queue.Peek(35)?.Action == "fresh");
queue.AddManual(999, "manual", 999, 36);
Check("unrelated current manual wins earlier deadline", queue.Peek(35)?.Action == "manual");
queue.Remove(queue.Peek(35)!);
Check("removing selected manual leaves unrelated plan", queue.Peek(35)?.Action == "fresh");
var expiredQueue = new OwnedCommandQueue<string, ulong?>();
expiredQueue.AddPlan(expiredQueue.Generation, 123, 123, "expired", null, 10);
Check("expired pending lease is not a transient retry", expiredQueue.RetainPlans(expiredQueue.Generation,
    new Dictionary<uint, double>(), new HashSet<uint> { 123 }, 11).Count == 0);
var suspended = new OwnedCommandQueue<string, ulong?>();
suspended.AddManual(900, "manual", null, 80);
suspended.AddPlan(suspended.Generation, 101, 101, "valid", null, 30);
suspended.AddPlan(suspended.Generation, 102, 102, "expired", null, 12);
suspended.AddPlan(suspended.Generation, 103, 103, "selected", null, 50);
suspended.MarkPotentialSelection(103, 20);
Check("suspend returns original deadline solely for safe unselected lease",
    suspended.SuspendPlans(suspended.Generation, 20).SequenceEqual(new Dictionary<uint,double>{{101,30}}));
Check("suspend leaves manual intact and revokes every plan", suspended.Peek(20)?.Action == "manual");
PlanUpdaterBoundary.Run(Check);
if (args.Length == 1)
{
    var path = Path.GetFullPath(args[0]);
    AssemblyLoadContext.Default.Resolving += (_, name) =>
    {
        var dep = Path.Combine(Path.GetDirectoryName(path)!, name.Name + ".dll");
        if (!File.Exists(dep)) dep = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "addon", "Hooks", "dev", name.Name + ".dll");
        return File.Exists(dep) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(dep) : null;
    };
    var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    MethodInfo Method(string type, string method) => assembly.GetType(type, true)!.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
    const string data = "RotationSolver.Engine.State.DataCenter";
    const string updater = "RotationSolver.Updaters.BMRPlanUpdater";
    const string actionUpdater = "RotationSolver.Updaters.ActionUpdater";
    bool CallsNamed(string type, string method, string name) => Calls(Method(type, method)).Any(m => m.Name == name);
    Check("compiled manual entry path writes explicit owner", CallsNamed(data, "AddCommandAction", "AddManual"));
    Check("compiled plan entry path writes plan owner", CallsNamed(data, "AddBmrCommandAction", "AddPlan"));
    Check("compiled selector reads tested queue", CallsNamed(data, "get_CommandNextAction", "Peek"));
    Check("compiled target accessor reads tested queue", CallsNamed(data, "GetCommandTarget", "GetTarget"));
    Check("compiled unreadable plan path revokes actual owned leases", CallsNamed(updater, "OnPollFailure", "SuspendBmrCommands") && CallsNamed(data, "SuspendBmrCommands", "SuspendPlans"));
    Check("compiled plan reset invalidates owned commands", CallsNamed(data, "ResetBmrPlanData", "InvalidateBmrCommands"));
    Check("compiled plan change callback invalidates queued commands", CallsNamed(updater, "OnActionsChanged", "InvalidateBmrCommands"));
    Check("compiled updater reset revokes plan commands", CallsNamed(updater, "Reset", "InvalidateBmrCommands"));
    Check("compiled updater routes plan command to dedicated owner", CallsNamed(updater, "QueueActiveActions", "AddBmrCommandAction") && !CallsNamed(updater, "QueueActiveActions", "AddCommandAction"));
    Check("compiled updater revokes no-longer-active commands", CallsNamed(updater, "QueueActiveActions", "RetainBmrCommands"));
    Check("compiled selector marks possibly submitted plan leases", CallsNamed(actionUpdater, "UpdateNextAction", "MarkBmrCommandSelection"));
    Check("compiled selection callback marks actual owned queue", CallsNamed(data, "MarkBmrCommandSelection", "MarkPotentialSelection"));
    Check("compiled generation is checked before queueing", CallsNamed(updater, "Update", "get_BmrCommandGeneration") && CallsNamed(updater, "Update", "QueueActiveActions"));
}

Console.WriteLine($"PASS: {checks} command ownership and revocation checks");

static List<MethodBase> Calls(MethodInfo method)
{
    var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => unchecked((ushort)o.Value));
    var il = method.GetMethodBody()!.GetILAsByteArray()!;
    var calls = new List<MethodBase>();
    for (var i = 0; i < il.Length;)
    {
        ushort code = il[i++];
        if (code == 0xfe) code = (ushort)(0xfe00 | il[i++]);
        var op = opcodes[code];
        if (op.OperandType == OperandType.InlineMethod) calls.Add(method.Module.ResolveMethod(BitConverter.ToInt32(il, i))!);
        i += op.OperandType switch { OperandType.InlineNone => 0, OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1, OperandType.InlineVar => 2, OperandType.InlineI8 or OperandType.InlineR => 8, OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i), _ => 4 };
    }
    return calls;
}
