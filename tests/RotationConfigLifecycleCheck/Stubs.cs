using System.Collections.Concurrent;

namespace RebornMaterial
{
	internal record M3Segment(string Label);
}

namespace ECommons.ExcelServices
{
	internal enum Job : byte
	{
		MCH,
		GLA,
	}
}

namespace ECommons.Logging
{
	internal static class PluginLog
	{
		internal static void Error(string message)
		{
		}

		internal static void Warning(string message) { }
		internal static void Debug(string message) { }
		internal static void Information(string message) { }
	}
}

namespace RotationSolver.Engine
{
	internal static class DataCenter
	{
		internal static Job Job { get; set; } = Job.MCH;
	}

	internal static class Service
	{
		internal static Configuration.Configs Config { get; set; } = new();
	}
}

namespace RotationSolver.Engine.State
{
	internal static class DataCenter
	{
		internal static Job Job { get => Engine.DataCenter.Job; set => Engine.DataCenter.Job = value; }
	}
}

namespace RotationSolver.Configuration
{
	[ConfigNode("rotations")]
	internal partial class Configs
	{
        // Matches the generated JobChoiceConfig container. No real user config is used.
        internal const int CurrentVersion = 12;
        [NotSetting]
        public int Version { get; set; } = CurrentVersion;
        internal void UpdateSpacingDefault() { }
        internal void NormalizeWindowAppearance() { }
        public void Save()
        {
            if (ConfigStore.Instance is { } store && ReferenceEquals(store.Config, this)) store.MarkChanged();
        }
        [JsonProperty]
		private ConcurrentDictionary<Job, ConcurrentDictionary<string, ConcurrentDictionary<string, string>>> _rotationConfigurationsDict = new();
        internal ConcurrentDictionary<Job, ConcurrentDictionary<string, ConcurrentDictionary<string, string>>> RotationConfigurationsScopes => _rotationConfigurationsDict;

		internal string RotationChoice { get; set; } = string.Empty;

        [JobChoiceConfig, Node("rotations"), JsonIgnore]
		public ConcurrentDictionary<string, string> RotationConfigurations
        {
            get => GetRotationConfigurations(Engine.DataCenter.Job, RotationChoice);
            set => _rotationConfigurationsDict.GetOrAdd(Engine.DataCenter.Job, static _ => new())[RotationChoice] = value;
        }

		internal ConcurrentDictionary<string, ConcurrentDictionary<string, string>> DutyRotationConfigurations { get; } = [];
	}
}

namespace RotationSolver.Rotations
{
	public interface ICustomRotation
	{
	}
}

namespace RotationSolver.Rotations.Duties
{
	public class DutyRotation
	{
		public enum PhantomJob : byte
		{
			None,
		}
	}
}

namespace RotationSolver.Configuration
{
    internal sealed class ConditionBoolean { public bool Value { get; set; } }
    internal record struct Vector2Int(int X, int Y);
}

namespace RotationSolver.Engine.Data
{
    public enum ActionID : uint { None }
}

namespace Dalamud.Interface.ImGuiNotification
{
    internal enum NotificationType { Warning }
    internal sealed class Notification
    {
        public string Title { get; set; } = "";
        public string Content { get; set; } = "";
        public string MinimizedText { get; set; } = "";
        public NotificationType Type { get; set; }
        public TimeSpan InitialDuration { get; set; }
    }
}

namespace ECommons.DalamudServices
{
    internal static class Svc
    {
        internal static Notifications NotificationManager { get; } = new();
        internal sealed class Notifications { public void AddNotification(Dalamud.Interface.ImGuiNotification.Notification n) { } }
    }
}
