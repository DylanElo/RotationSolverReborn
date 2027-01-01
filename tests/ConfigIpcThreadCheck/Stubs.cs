global using RotationSolver.Configuration;
using System.Collections.Concurrent;
using ECommons.DalamudServices;

// Deliberately simple boundary doubles: every store/schema/parse/format operation asserts
// frame affinity. This does not model the real ConfigStore's persistence/override policy.
namespace ECommons.DalamudServices
{
    internal static class Svc
    {
        public static TestFramework Framework { get; } = new();
    }

    internal sealed class TestFramework
    {
        private readonly int _frameworkThread = Environment.CurrentManagedThreadId;
        private readonly ConcurrentQueue<Action> _pending = new();
        private int _scheduled;
        private volatile bool _unloading;
        public bool IsInFrameworkUpdateThread => Environment.CurrentManagedThreadId == _frameworkThread;
        public bool IsFrameworkUnloading { get => _unloading; set => _unloading = value; }
        public int Scheduled => Volatile.Read(ref _scheduled);
        public int Pending => _pending.Count;

        public void AssertFramework()
        {
            if (!IsInFrameworkUpdateThread) throw new InvalidOperationException("Config accessed outside framework thread");
        }

        public Task<T> RunOnFrameworkThread<T>(Func<T> work)
        {
            Interlocked.Increment(ref _scheduled);
            if (IsInFrameworkUpdateThread) return Task.FromResult(work());
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending.Enqueue(() =>
            {
                try { completion.SetResult(work()); }
                catch (Exception e) { completion.SetException(e); }
            });
            return completion.Task;
        }

        public void PumpOne()
        {
            AssertFramework();
            if (!_pending.TryDequeue(out var callback)) throw new InvalidOperationException("No scheduled framework work");
            callback();
        }
    }
}

namespace ECommons.EzIpcManager
{
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class EzIPC(string name) : Attribute
    {
        public string Name { get; } = name;
        public static string? Prefix { get; private set; }
        public static EzIPCDisposalToken? LastToken { get; private set; }
        public static EzIPCDisposalToken[] Init(object instance, string prefix)
        {
            Prefix = prefix;
            var token = new EzIPCDisposalToken();
            LastToken = token;
            return [token];
        }
    }

    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class EzIPCEvent(string name) : Attribute
    {
        public string Name { get; } = name;
    }

    internal sealed class EzIPCDisposalToken : IDisposable
    {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }
}

namespace ECommons.Logging
{
    internal static class PluginLog
    {
        public static List<string> Messages { get; } = [];
        public static void Debug(string message) => Messages.Add(message);
    }
}

namespace RotationSolver.Configuration
{
    internal sealed record ConfigSetting(string Path)
    {
        public object? Get(Dictionary<string, object?> values)
        {
            Svc.Framework.AssertFramework();
            return values.TryGetValue(Path, out var value) ? value : null;
        }
    }

    internal static class ConfigSchema
    {
        public static ConfigSetting? FindPath(string? path)
        {
            Svc.Framework.AssertFramework();
            return path is "example" or "nested" ? new(path) : null;
        }
    }

    internal static class ConfigValues
    {
        public static int Parses { get; private set; }
        public static bool TryParse(ConfigSetting setting, string value, out object? parsed, out string error)
        {
            Svc.Framework.AssertFramework();
            Parses++;
            error = value == "bad" ? "bad input" : "";
            parsed = value == "null" ? null : value;
            return error == "";
        }

        public static string Format(object? value)
        {
            Svc.Framework.AssertFramework();
            return value?.ToString() ?? "null";
        }
    }

    internal sealed class ConfigStore
    {
        private static ConfigStore? _instance;
        private readonly Dictionary<string, object?> _values = new();
        public static ConfigStore? Instance
        {
            get { Svc.Framework.AssertFramework(); return _instance; }
            set { Svc.Framework.AssertFramework(); _instance = value; }
        }
        public static event Action<string>? Changed;
        public Dictionary<string, object?> Config { get { Svc.Framework.AssertFramework(); return _values; } }
        public List<(string Operation, string? Owner, string? Path, object? Value)> Calls { get; } = [];
        public bool SetResult { get; set; } = true;
        public bool TemporaryResult { get; set; } = true;
        public int Cleared { get; set; } = 3;

        public bool Set(ConfigSetting setting, object? value)
        {
            Svc.Framework.AssertFramework();
            Calls.Add(("set", null, setting.Path, value));
            if (SetResult) { _values[setting.Path] = value; Changed?.Invoke(setting.Path); }
            return SetResult;
        }

        public bool SetTemporary(string owner, ConfigSetting setting, object? value)
        {
            Svc.Framework.AssertFramework();
            Calls.Add(("temporary", owner, setting.Path, value));
            if (TemporaryResult) { _values[setting.Path] = value; Changed?.Invoke(setting.Path); }
            return TemporaryResult;
        }

        public int ClearTemporary(string owner)
        {
            Svc.Framework.AssertFramework();
            Calls.Add(("clear", owner, null, null));
            return Cleared;
        }

        public void Reset(ConfigSetting setting)
        {
            Svc.Framework.AssertFramework();
            Calls.Add(("reset", null, setting.Path, null));
            _values.Remove(setting.Path);
            Changed?.Invoke(setting.Path);
        }

        public static void Publish(string path) => Changed?.Invoke(path);
    }
}
