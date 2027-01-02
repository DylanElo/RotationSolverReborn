using ECommons.ExcelServices;
using System.Collections.Concurrent;

namespace RotationSolver.Configuration;

internal partial class Configs
{
	/// <summary>
	/// Gets the configuration values owned by a specific rotation for a specific job.
	/// </summary>
	/// <param name="job">The job that owns the configuration values.</param>
	/// <param name="rotationChoice">The full type name of the rotation that owns the values.</param>
	/// <returns>The rotation's persisted configuration values.</returns>
	internal ConcurrentDictionary<string, string> GetRotationConfigurations(Job job, string rotationChoice)
	{
		var rotations = _rotationConfigurationsDict.GetOrAdd(job, static _ => new());
		if (rotations.TryGetValue(rotationChoice, out var configurations))
		{
			return configurations;
		}

		var created = new ConcurrentDictionary<string, string>();
		// Churin MCH moved namespaces in a1013370d. These exact boolean properties
		// have the same defaults and use sites on both sides of the rename.
		// Only seed a never-created canonical bucket. An existing (even empty)
		// bucket may be a deliberate reset, so its contents remain authoritative.
		// Retain the entire old dictionary for review/rollback; don't copy unknown
		// properties or infer intent from renamed/similarly named rotation classes.
		if (job == Job.MCH
			&& rotationChoice == "RotationSolver.Rotations.Ranged.Machinist.ChurinMCH"
			&& rotations.TryGetValue("RotationSolver.ExtraRotations.Ranged.ChurinMCH", out var retired))
		{
			foreach (var key in new[] { "BioMove", "WildfireBoss" })
			{
				if (retired.TryGetValue(key, out var value) && bool.TryParse(value, out _))
				{
					created.TryAdd(key, value);
				}
			}
		}

		configurations = rotations.GetOrAdd(rotationChoice, created);
		if (ReferenceEquals(configurations, created) && !created.IsEmpty)
		{
			Save();
		}

		return configurations;
	}
}
