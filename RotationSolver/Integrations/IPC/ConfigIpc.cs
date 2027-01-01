using ECommons.DalamudServices;
using ECommons.EzIpcManager;
using ECommons.Logging;

namespace RotationSolver.Integrations.IPC;

internal sealed class ConfigIpc : IDisposable
{
	private readonly EzIPCDisposalToken[] _tokens;
	private int _disposed;

	[EzIPCEvent("Config.Changed")]
	public Action<string> ConfigChanged = null!;

	public ConfigIpc()
	{
		_tokens = EzIPC.Init(this, "RotationSolverReborn");
		ConfigStore.Changed += OnChanged;
	}

	[EzIPC("Config.Get")]
	public string? Get(string path)
		=> OnFrameworkThread<string?>(() => ConfigStore.Instance is { } store && ConfigSchema.FindPath(path) is { } setting
			? ConfigValues.Format(setting.Get(store.Config)) : null, null);

	[EzIPC("Config.Set")]
	public bool Set(string path, string? value)
		=> value != null && OnFrameworkThread(() => ConfigStore.Instance is { } store && ConfigSchema.FindPath(path) is { } setting
			&& ConfigValues.TryParse(setting, value, out var parsed, out _) && store.Set(setting, parsed), false);

	[EzIPC("Config.SetTemporary")]
	public bool SetTemporary(string owner, string path, string? value)
		=> value != null && OnFrameworkThread(() => ConfigStore.Instance is { } store && ConfigSchema.FindPath(path) is { } setting
			&& ConfigValues.TryParse(setting, value, out var parsed, out _) && store.SetTemporary(owner, setting, parsed), false);

	[EzIPC("Config.ClearTemporary")]
	public int ClearTemporary(string owner)
		=> OnFrameworkThread(() => ConfigStore.Instance?.ClearTemporary(owner) ?? 0, 0);

	[EzIPC("Config.Reset")]
	public bool Reset(string path)
		=> OnFrameworkThread(() =>
		{
			if (ConfigStore.Instance is not { } store || ConfigSchema.FindPath(path) is not { } setting)
			{
				return false;
			}

			store.Reset(setting);
			return true;
		}, false);

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		ConfigStore.Changed -= OnChanged;
		foreach (var token in _tokens)
		{
			token.Dispose();
		}
	}

	private T OnFrameworkThread<T>(Func<T> action, T unavailable)
	{
		if (Volatile.Read(ref _disposed) != 0)
		{
			return unavailable;
		}

		var framework = Svc.Framework;
		bool Unavailable() => Volatile.Read(ref _disposed) != 0 || framework.IsFrameworkUnloading;
		T Execute() => Unavailable() ? unavailable : action();
		if (Unavailable())
		{
			return unavailable;
		}

		// Config.Changed handlers may call a config IPC back synchronously on this thread.
		// A worker call keeps the IPC's synchronous result; its caller must not block the framework thread.
		// Do not time out a scheduled mutation and return a false success/failure while it can still execute.
		return framework.IsInFrameworkUpdateThread ? Execute() : framework.RunOnFrameworkThread(Execute).GetAwaiter().GetResult();
	}

	private void OnChanged(string path)
	{
		if (Volatile.Read(ref _disposed) != 0)
		{
			return;
		}

		try
		{
			ConfigChanged?.Invoke(path);
		}
		catch (Exception e)
		{
			PluginLog.Debug($"[Config] Config.Changed IPC subscribers failed: {e.Message}");
		}
	}
}
