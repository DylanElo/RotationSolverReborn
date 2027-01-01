using System.Reflection;
using ECommons.DalamudServices;
using ECommons.EzIpcManager;
using ECommons.Logging;
using RotationSolver.Integrations.IPC;

// Main is the deterministic fake framework thread. Worker calls must not read/write/parse
// before it services their queued callbacks. Any off-thread operation fails in the stub.
var framework = Svc.Framework;
var store = new ConfigStore();
ConfigStore.Instance = store;
using var ipc = new ConfigIpc();
var checks = 0;
void Check(string name, bool condition)
{
    if (!condition) throw new Exception(name);
    checks++;
}
Task<T> StartWorker<T>(Func<T> work) => Task.Factory.StartNew(work, CancellationToken.None,
    TaskCreationOptions.LongRunning, TaskScheduler.Default);
T Join<T>(Task<T> work) => work.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
void WaitForPending(int expected, params Task[] workers)
{
    if (!SpinWait.SpinUntil(() => framework.Pending >= expected || workers.Any(w => w.IsCompleted), TimeSpan.FromSeconds(10)))
        throw new Exception("Worker did not queue framework call");
    foreach (var worker in workers.Where(w => w.IsCompleted)) worker.GetAwaiter().GetResult();
    if (framework.Pending < expected) throw new Exception("Worker returned without required framework call");
}
T Worker<T>(Func<T> work, Action? beforePump = null)
{
    var worker = StartWorker(work);
    WaitForPending(1, worker);
    beforePump?.Invoke();
    framework.PumpOne();
    return Join(worker);
}

bool LastCall(string operation, string? owner, string? path, object? value)
{
    var call = store.Calls[^1];
    return call.Operation == operation && call.Owner == owner && call.Path == path && object.Equals(call.Value, value);
}

Check("original IPC prefix", EzIPC.Prefix == "RotationSolverReborn");
var registrations = new (string Method, string Endpoint, Type Result, Type[] Parameters)[]
{
    ("Get", "Config.Get", typeof(string), [typeof(string)]),
    ("Set", "Config.Set", typeof(bool), [typeof(string), typeof(string)]),
    ("SetTemporary", "Config.SetTemporary", typeof(bool), [typeof(string), typeof(string), typeof(string)]),
    ("ClearTemporary", "Config.ClearTemporary", typeof(int), [typeof(string)]),
    ("Reset", "Config.Reset", typeof(bool), [typeof(string)]),
};
foreach (var entry in registrations)
{
    var method = typeof(ConfigIpc).GetMethod(entry.Method)!;
    Check("endpoint/signature preserved: " + entry.Endpoint, method.GetCustomAttribute<EzIPC>()?.Name == entry.Endpoint
        && method.ReturnType == entry.Result && method.GetParameters().Select(p => p.ParameterType).SequenceEqual(entry.Parameters));
}
Check("changed event preserved", typeof(ConfigIpc).GetField("ConfigChanged")?.GetCustomAttribute<EzIPCEvent>()?.Name == "Config.Changed");

Check("inline Get reads without queue", ipc.Get("example") == "null" && framework.Scheduled == 0);
Check("inline Set preserves synchronous result", ipc.Set("example", "first") && framework.Scheduled == 0);
Check("worker Get schedules store/schema/read/format", Worker(() => ipc.Get("example")) == "first");
Check("worker Set schedules all inputs and mutation", Worker(() => ipc.Set("example", "worker")) && store.Config["example"]?.ToString() == "worker");
Check("worker SetTemporary forwards owner and return", Worker(() => ipc.SetTemporary("owner-a", "example", "override"))
    && LastCall("temporary", "owner-a", "example", "override"));
Check("worker ClearTemporary forwards owner/count", Worker(() => ipc.ClearTemporary("owner-a")) == 3
    && LastCall("clear", "owner-a", null, null));
Check("worker Reset schedules store/schema mutation", Worker(() => ipc.Reset("example")) && !store.Config.ContainsKey("example"));

var parsingBeforeNull = ConfigValues.Parses;
var scheduledBeforeNull = framework.Scheduled;
Check("raw null Set rejects before parser or scheduler", !Join(StartWorker(() => ipc.Set("example", null)))
    && ConfigValues.Parses == parsingBeforeNull && framework.Scheduled == scheduledBeforeNull);
Check("raw null temporary rejects before parser or scheduler", !Join(StartWorker(() => ipc.SetTemporary("owner", "example", null)))
    && ConfigValues.Parses == parsingBeforeNull && framework.Scheduled == scheduledBeforeNull);
Check("literal null is still handed to schema parser", Worker(() => ipc.Set("example", "null"))
    && ConfigValues.Parses == parsingBeforeNull + 1 && store.Calls[^1].Value is null);
var callsBeforeInvalid = store.Calls.Count;
Check("invalid parsed value fails without mutation", !Worker(() => ipc.Set("example", "bad")) && store.Calls.Count == callsBeforeInvalid);
Check("missing path Get returns null", Worker(() => ipc.Get("missing")) is null);
Check("missing path Set returns false", !Worker(() => ipc.Set("missing", "unchecked")));
Check("missing path SetTemporary returns false", !Worker(() => ipc.SetTemporary("owner", "missing", "unchecked")));
Check("missing path Reset returns false", !Worker(() => ipc.Reset("missing")));
store.SetResult = false;
Check("store rejects Set and return false propagates", !Worker(() => ipc.Set("example", "valid")));
store.SetResult = true;
store.TemporaryResult = false;
Check("store rejects temporary and return false propagates", !Worker(() => ipc.SetTemporary("owner", "example", "valid")));
store.TemporaryResult = true;

// Simulated provider/store replacement before the framework services the worker's request.
var old = store;
var priorCalls = old.Calls.Count;
var previousParses = ConfigValues.Parses;
Check("Set resolves current store inside callback", Worker(() => ipc.Set("example", "after-restore"), () =>
{
    Check("no early parse", ConfigValues.Parses == previousParses);
    store = new ConfigStore();
    ConfigStore.Instance = store;
}) && old.Calls.Count == priorCalls && store.Config["example"]?.ToString() == "after-restore");
Check("Reset uses current store", Worker(() => ipc.Reset("example"), () =>
{
    old = store;
    priorCalls = old.Calls.Count;
    store = new ConfigStore();
    store.Config["example"] = "new";
    ConfigStore.Instance = store;
}) && old.Calls.Count == priorCalls && !store.Config.ContainsKey("example"));
Check("Get reads replacement, not captured store", Worker(() => ipc.Get("example"), () =>
{
    store = new ConfigStore();
    store.Config["example"] = "replacement";
    ConfigStore.Instance = store;
}) == "replacement");

// Both workers will block until the frame runs; neither may parse or mutate off-thread.
var parallelParses = ConfigValues.Parses;
var parallelCalls = store.Calls.Count;
var first = StartWorker(() => ipc.Set("example", "parallel-a"));
var second = StartWorker(() => ipc.SetTemporary("owner-p", "nested", "parallel-b"));
WaitForPending(2, first, second);
Check("parallel workers have not parsed or mutated yet", ConfigValues.Parses == parallelParses && store.Calls.Count == parallelCalls);
framework.PumpOne();
framework.PumpOne();
Check("both serialized operations succeed", Join(first) && Join(second) && ConfigValues.Parses == parallelParses + 2
    && store.Config["example"]?.ToString() == "parallel-a" && store.Config["nested"]?.ToString() == "parallel-b");

// Synchronous Config.Changed callback reading/writing back is inline, no posted nested wait.
string? observed = null;
bool nestedSet = false;
int callbacks = 0;
ipc.ConfigChanged = path =>
{
    callbacks++;
    if (path != "example") return;
    observed = ipc.Get(path);
    nestedSet = ipc.Set("nested", "reentrant");
};
var scheduledBeforeReentry = framework.Scheduled;
Check("reentrant Config.Changed call completes", Worker(() => ipc.Set("example", "event"))
    && observed == "event" && nestedSet && store.Config["nested"]?.ToString() == "reentrant"
    && callbacks == 2 && framework.Scheduled == scheduledBeforeReentry + 1 && PluginLog.Messages.Count == 0);

ConfigStore.Instance = null;
Check("missing store Get returns null", Worker(() => ipc.Get("example")) is null);
Check("missing store Set returns false", !Worker(() => ipc.Set("example", "value")));
Check("missing store SetTemporary returns false", !Worker(() => ipc.SetTemporary("owner", "example", "value")));
Check("missing store ClearTemporary returns zero", Worker(() => ipc.ClearTemporary("owner")) == 0);
Check("missing store Reset returns false", !Worker(() => ipc.Reset("example")));
ConfigStore.Instance = store;

// Simulate unload before execution, not cancellation of an already-running action.
var unloadCalls = store.Calls.Count;
var unloadParses = ConfigValues.Parses;
Check("queued worker mutation refused as framework unloads", !Worker(() => ipc.Set("example", "too-late"),
    () => framework.IsFrameworkUnloading = true) && store.Calls.Count == unloadCalls && ConfigValues.Parses == unloadParses);
var scheduledWhileUnloading = framework.Scheduled;
Check("unloading rejects new calls without posting", Join(StartWorker(() => ipc.Get("example"))) is null
    && !ipc.Set("example", "late") && !ipc.SetTemporary("owner", "example", "late")
    && ipc.ClearTemporary("owner") == 0 && !ipc.Reset("example") && framework.Scheduled == scheduledWhileUnloading);
framework.IsFrameworkUnloading = false; // fake only; real framework isn't restarted in place

var token = EzIPC.LastToken!;
var disposedCalls = store.Calls.Count;
var disposedParses = ConfigValues.Parses;
var queuedAtDispose = StartWorker(() => ipc.Set("example", "late-after-dispose"));
WaitForPending(1, queuedAtDispose);
ipc.Dispose();
framework.PumpOne();
Check("queued invocation sees provider disposal before mutation", !Join(queuedAtDispose)
    && store.Calls.Count == disposedCalls && ConfigValues.Parses == disposedParses);
var scheduledAfterDispose = framework.Scheduled;
Check("disposed provider refuses new requests without scheduling", Join(StartWorker(() => ipc.Get("example"))) is null
    && !ipc.Set("example", "late") && !ipc.SetTemporary("owner", "example", "late")
    && ipc.ClearTemporary("owner") == 0 && !ipc.Reset("example") && framework.Scheduled == scheduledAfterDispose);
var lastCallbacks = callbacks;
ConfigStore.Publish("example");
ipc.Dispose();
Check("dispose detaches callback and is idempotent", callbacks == lastCallbacks && token.Disposals == 1);
Console.WriteLine($"PASS: {checks} exact-source ConfigIpc framework-boundary checks (stubbed scheduler/store; not native concurrency proof)");
