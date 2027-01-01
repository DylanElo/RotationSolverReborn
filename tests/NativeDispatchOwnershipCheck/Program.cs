using RotationSolver.Engine.Helpers;
using O = RotationSolver.Engine.Helpers.NativeDispatchOwnership;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

const uint Wf = 2878, Barrel = 7414, Detonator = 16766, Territory = 1321;
const ulong Actor = 0x40001234, Target = 0x4000ABCD;
nuint manager = 123;
var logicalAction = new object();
var budget = new WeaveBudget();
var checks = 0;
void Check(string name, bool condition)
{
    if (!condition) throw new Exception(name);
    checks++;
}
O.Scope Begin(uint id = Wf)
{
    var result = O.Begin(logicalAction, id, Actor, Territory, budget.SessionGeneration, 100);
    if (result == null) throw new Exception("Scope fixture did not begin");
    return result;
}
void ObservedNative(uint id = Wf, ulong target = Target, ushort before = 400, ushort seq = 401, uint adjusted = Wf,
    bool record = true, bool used = true)
{
    Check("fixture arms exact selected native call", O.Prepare(logicalAction, manager, id, target, before, 100.01));
    using (O.EnterHook(manager, 1, id, target, false))
    {
        if (record) budget.RecordRequest(adjusted, seq, 100.02, target, id);
        O.ObserveAccepted(manager, 1, id, target, before, seq, 100.02);
    }
    O.ObserveReturn(used, seq, 100.03);
}
WeaveBudget.DispatchProof? Finish(O.Scope scope, bool used = true, ulong actor = Actor, uint territory = Territory, nuint? finalManager = null, ushort finalSequence = 401)
    => scope.Finish(used, finalManager ?? manager, finalSequence, actor, territory, budget.SessionGeneration, 100.04);
void Clear() { budget.Reset(); Check("dispatch stack released", !O.HasScope); }

using (var scope = Begin())
{
    ObservedNative();
    var proof = Finish(scope);
    Check("exact direct request produces a single observable owner", proof is { Sequence: 401, RawActionId: Wf, WireTarget: Target });
    Check("proof still cannot claim the native effect", budget.TryGetReceipt(401, out var pending) && !pending.Confirmed && pending.Owner == null);
    Check("attaching proof changes no weave occupancy", budget.Used == 1 && budget.AttachDispatchProof(proof!.Value) && budget.Used == 1);
    Check("exact receipt stores observation identity", budget.TryGetReceipt(401, out var owned) && owned.Owner == proof);
    Check("dispatch proof can be published once", Finish(scope) == null && !budget.AttachDispatchProof(proof!.Value));
    budget.Record(false, Wf, 500, 401, 100.3, Target);
    Check("later native effect separately confirms and preserves owner", budget.TryGetReceipt(401, out var confirmed) && confirmed.Confirmed && confirmed.Owner == proof);
    budget.Record(true, 100, 501, 402, 101);
    Check("new GCD does not relabel original ownership", budget.TryGetReceipt(401, out var old) && old.Owner == proof && budget.Used == 0);
}
Clear();

using (var scope = Begin(Barrel))
{
    ObservedNative(Barrel, Actor, adjusted: Barrel);
    var proof = Finish(scope);
    Check("Barrel observes self wire actor, not an implied hostile", proof is { LogicalActionId: Barrel, WireTarget: Actor });
}
Clear();

using (var scope = Begin())
{
    // Existing hook normalizes post-call ID to transformed Detonator. Raw request stays Wildfire.
    ObservedNative(adjusted: Detonator);
    var proof = Finish(scope);
    Check("transformed post-call ID cannot erase original wire ownership", proof is { RawActionId: Wf } && budget.AttachDispatchProof(proof.Value));
}
Clear();

using (var scope = Begin())
{
    Check("effect-first native path arms", O.Prepare(logicalAction, manager, Wf, Target, 400, 100.01));
    using (O.EnterHook(manager, 1, Wf, Target, false))
    {
        budget.Record(false, Wf, 500, 401, 100.015, Target);
        budget.RecordRequest(Wf, 401, 100.02, Target, Wf);
        O.ObserveAccepted(manager, 1, Wf, Target, 400, 401, 100.02);
    }
    O.ObserveReturn(true, 401, 100.03);
    var proof = Finish(scope);
    Check("effect-first keeps independent native confirmation and observed owner", proof != null && budget.AttachDispatchProof(proof.Value) && budget.TryGetReceipt(401, out var r) && r.Confirmed && r.Owner == proof);
}
Clear();

using (O.EnterHook(manager, 1, Wf, Target, false))
{
    budget.RecordRequest(Wf, 401, 100.02, Target, Wf);
    O.ObserveAccepted(manager, 1, Wf, Target, 400, 401, 100.02);
}
Check("manual/external hook alone has no owner", budget.TryGetReceipt(401, out var external) && external.Owner == null);
Clear();

// The old ambient flag can be true for an action encountered inside another native-use delegate.
// It must never be treated as a causal owner even when raw action ID and wire target happen to match.
Check("ambient request flag scenario returns native delegate unchanged", budget.TryUse(true, false, false, Wf, () =>
{
    Check("ambient IsRsrRequest is true here without a selected ownership scope", budget.IsRsrRequest && !O.HasScope);
    using var hook = O.EnterHook(manager, 1, Wf, Target, false);
    budget.RecordRequest(Wf, 401, 100.02, Target, Wf);
    O.ObserveAccepted(manager, 1, Wf, Target, 400, 401, 100.02);
    return true;
}, now: 100));
Check("ambient flag cannot mint owner metadata", budget.TryGetReceipt(401, out var ambient) && ambient.Owner == null);
Clear();

using (var scope = Begin())
{
    Check("same action ID but different selected object cannot arm", !O.Prepare(new object(), manager, Wf, Target, 400, 100.01));
    Check("mismatched object cannot prove owner", Finish(scope) == null);
}
Clear();

foreach (var invalidTarget in new ulong[] { 0, 0xE0000000 })
{
    using (var scope = Begin())
    {
        Check("unspecified target cannot arm", !O.Prepare(logicalAction, manager, Wf, invalidTarget, 400, 100.01));
        Check("unspecified target no owner", Finish(scope) == null);
    }
    Clear();
}

foreach (var mode in new[] { "same nested", "different nested", "location nested", "wrong manager", "wrong target", "wrong action", "before mismatch", "zero sequence", "unchanged sequence", "native false", "outer false", "second prepare", "missing hook", "scope reentry", "changed actor", "changed territory", "reset generation", "later unhooked sequence", "manager replaced" })
{
    using (var scope = Begin())
    {
        Check("arm for adversarial scenario", O.Prepare(logicalAction, manager, Wf, Target, 400, 100.01));
        if (mode == "scope reentry")
            Check("nested selected dispatch has no owner scope", O.Begin(logicalAction, Wf, Actor, Territory, budget.SessionGeneration, 100.015) == null);
        if (mode == "second prepare")
            Check("second native preparation is not first selected dispatch", !O.Prepare(logicalAction, manager, Wf, Target, 400, 100.015));
        if (mode != "missing hook")
        {
            using (O.EnterHook(mode == "wrong manager" ? 124u : manager, 1, mode == "wrong action" ? Barrel : Wf, mode == "wrong target" ? Target + 1 : Target, false))
            {
                if (mode is "same nested" or "different nested" or "location nested")
                {
                    using var nested = O.EnterHook(manager, 1, mode == "different nested" ? Barrel : Wf, Target, mode == "location nested");
                    O.ObserveAccepted(manager, 1, Wf, Target, 400, 401, 100.02);
                }
                var seq = (ushort)(mode == "zero sequence" ? 0 : mode == "unchanged sequence" ? 400 : 401);
                budget.RecordRequest(Wf, seq, 100.02, Target, Wf);
                O.ObserveAccepted(manager, 1, Wf, Target, (ushort)(mode == "before mismatch" ? 399 : 400), seq, 100.02);
            }
        }
        O.ObserveReturn(mode != "native false", 401, 100.03);
        if (mode == "reset generation") budget.Reset();
        Check(mode + " cannot mint owned receipt", Finish(scope, mode != "outer false", mode == "changed actor" ? Actor + 1 : Actor, mode == "changed territory" ? Territory + 1 : Territory,
            mode == "manager replaced" ? manager + 1 : manager, (ushort)(mode == "later unhooked sequence" ? 402 : 401)) == null);
    }
    Clear();
}

using (var scope = Begin())
{
    ObservedNative(record: false);
    var proof = Finish(scope);
    Check("direct request observation alone isn't a persisted receipt", proof != null && !budget.AttachDispatchProof(proof.Value));
}
Clear();

using (var scope = Begin())
{
    ObservedNative();
    var proof = Finish(scope)!.Value;
    Check("stale or unrelated receipt cannot be attached by sequence only", !budget.AttachDispatchProof(proof with { RequestAt = 100.019 }));
    Check("foreign raw action cannot be attached", !budget.AttachDispatchProof(proof with { RawActionId = Barrel }));
    Check("foreign target cannot be attached", !budget.AttachDispatchProof(proof with { WireTarget = Actor }));
    budget.Reset();
    budget.RecordRequest(Wf, 401, 100.02, Target, Wf);
    Check("matching seq/raw/time in a new ledger generation is not original ownership", !budget.AttachDispatchProof(proof));
}
Clear();

using (var scope = Begin())
{
    ObservedNative();
    var proof = Finish(scope)!.Value;
    Check("exact first owner attaches", budget.AttachDispatchProof(proof));
    budget.RecordRequest(Wf, 402, 100.025, Target, Wf);
    Check("one token cannot bind a second native receipt", !budget.AttachDispatchProof(proof with { Sequence = 402, RequestAt = 100.025 }));
}
Clear();

using (var scope = Begin())
{
    Check("armed scope is thread-local", O.Prepare(logicalAction, manager, Wf, Target, 400, 100.01));
    var t = new Thread(() =>
    {
        using var hook = O.EnterHook(manager, 1, Wf, Target, false);
        O.ObserveAccepted(manager, 1, Wf, Target, 400, 401, 100.02);
    });
    t.Start(); t.Join();
    O.ObserveReturn(true, 401, 100.03);
    Check("cross-thread observer cannot attest this selected native call", Finish(scope) == null);
}
Clear();

if (args.Length == 1)
{
    var path = Path.GetFullPath(args[0]);
    AssemblyLoadContext.Default.Resolving += (_,name) =>
    {
        var dep = Path.Combine(Path.GetDirectoryName(path)!, name.Name + ".dll");
        if (!File.Exists(dep)) dep = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "addon", "Hooks", "dev", name.Name + ".dll");
        return File.Exists(dep) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(dep) : null;
    };
    var asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    MethodBase Method(string type, string method)
        => asm.GetType(type, true)!.GetMethod(method, BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    bool Calls(string type, string method, string targetType, string targetMethod)
        => CallsMethod(Method(type,method), targetType, targetMethod);
    static bool CallsMethod(MethodBase method,string targetType,string targetMethod)
        => CalledMethods(method).Any(m=>m.DeclaringType?.Name==targetType && m.Name==targetMethod);
    const string data = "RotationSolver.Engine.State.DataCenter";
    const string act = "RotationSolver.Engine.Actions.BaseAction";
    const string hooks = "RotationSolver.Updaters.ActionQueueManager";
    const string owner = "NativeDispatchOwnership";
    var guard = Method(data,"TryUseWithinWeaveLimit");
    Check("compiled weave-admitted delegate is wired to selected execution scope",
        CalledMethods(guard).Any(m=>m.Name=="UseSelectedWithOwnershipObservation" ||
            m.DeclaringType?.Assembly==asm && m.Name.Contains("<TryUseWithinWeaveLimit>") &&
                CallsMethod(m,"DataCenter","UseSelectedWithOwnershipObservation")));
    Check("compiled selected action dispatch owns begin and exact proof attachment",
        Calls(data,"UseSelectedWithOwnershipObservation",owner,"Begin") &&
        Calls(data,"UseSelectedWithOwnershipObservation","Scope","Finish") &&
        Calls(data,"UseSelectedWithOwnershipObservation","WeaveBudget","AttachDispatchProof"));
    Check("compiled native targeted use arms and observes return",
        Calls(act,"Use",owner,"Prepare") && Calls(act,"Use",owner,"ObserveReturn"));
    Check("compiled ordinary native detour marks hook boundary", Calls(hooks,"UseActionDetour",owner,"EnterHook"));
    Check("compiled location detour detects nested/unowned native call", Calls(hooks,"UseActionLocationDetour",owner,"EnterHook"));
    Check("compiled accepted hook contributes exact raw request evidence",
        Calls(hooks,"ObserveAccepted",owner,"ObserveAccepted") &&
        Calls(hooks,"ObserveAccepted","WeaveBudget","RecordRequest"));
}

Console.WriteLine($"PASS: {checks} owner-scope/receipt checks, modeled native boundary only.");

static IEnumerable<MethodBase> CalledMethods(MethodBase method)
{
    var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => unchecked((ushort)o.Value));
    var il = method.GetMethodBody()!.GetILAsByteArray()!;
    for (var i = 0; i < il.Length;)
    {
        ushort code = il[i++];
        if (code == 0xfe) code = (ushort)(0xfe00 | il[i++]);
        var op = opcodes[code];
        if (op.OperandType == OperandType.InlineMethod) yield return method.Module.ResolveMethod(BitConverter.ToInt32(il, i))!;
        i += op.OperandType switch { OperandType.InlineNone => 0, OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1, OperandType.InlineVar => 2, OperandType.InlineI8 or OperandType.InlineR => 8, OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i), _ => 4 };
    }
}
