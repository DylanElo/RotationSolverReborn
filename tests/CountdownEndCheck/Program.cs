using System.Reflection;
using System.Runtime.Loader;

if (args.Length != 1) throw new ArgumentException("Usage: CountdownEndCheck <RotationSolver.dll>");
var path = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
	var dependency = Path.Combine(Path.GetDirectoryName(path)!, $"{name.Name}.dll");
	if (!File.Exists(dependency)) dependency = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "addon", "Hooks", "dev", $"{name.Name}.dll");
	return File.Exists(dependency) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(dependency) : null;
};
var method = AssemblyLoadContext.Default.LoadFromAssemblyPath(path)
	.GetType("RotationSolver.Updaters.CountdownEnd", true)!
	.GetMethod("WasCancelled", BindingFlags.Static | BindingFlags.NonPublic)!;
var checks = 0;
void Check(string name, float lastRemaining, float secondsSince, bool inCombat, bool expected)
{
	var actual = (bool)method.Invoke(null, [lastRemaining, secondsSince, inCombat])!;
	if (actual != expected) throw new Exception($"{name}: expected {expected}, got {actual}");
	checks++;
}
Check("cancelled mid-countdown", 10f, 0.016f, false, true);
Check("cancelled during a stutter", 5f, 0.4f, false, true);
Check("cancelled late in the countdown", 0.5f, 0.016f, false, true);
Check("a normal last frame", 0.015f, 0.016f, false, false);
// 30 Dec, DMU pull 1: evaluations were 214ms apart at the pull and combat had started 0.36s before Engage.
Check("a stutter over Engage, in combat", 0.21f, 0.214f, true, false);
Check("a stutter over Engage, not yet in combat", 0.21f, 0.214f, false, false);
Check("a long freeze over Engage", 1.5f, 2f, false, false);
Check("the countdown vanishes once the fight is on", 5f, 0.016f, true, false);
Console.WriteLine($"PASS {checks} countdown end checks");
