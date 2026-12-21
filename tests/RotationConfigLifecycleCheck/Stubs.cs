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

		internal static void Warning(string message)
		{
		}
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
		internal static Configuration.Configs Config { get; } = new();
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
	internal partial class Configs
	{
		private readonly Dictionary<Job, Dictionary<string, ConcurrentDictionary<string, string>>> _rotationConfigurationsDict = [];

		internal string RotationChoice { get; set; } = string.Empty;

		internal ConcurrentDictionary<string, string> RotationConfigurations
			=> GetRotationConfigurations(Engine.DataCenter.Job, RotationChoice);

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
