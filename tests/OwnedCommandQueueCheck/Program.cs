using RotationSolver.Engine.Helpers;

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
Console.WriteLine($"PASS: {checks} command ownership and revocation checks");
