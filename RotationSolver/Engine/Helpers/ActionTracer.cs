using ECommons.DalamudServices;
using ECommons.Logging;
using System.Text;

namespace RotationSolver.Engine.Helpers;

internal static class ActionTracer
{
	private const long MaxFileSizeBytes = 5 * 1024 * 1024; // 5 MB

	private const int MaxRetainedFiles = 10;

	private static StreamWriter? _writer;
	private static readonly object _lock = new();
	private static long _frameCounter;
	private static string? _traceDirectory;
	private static string? _currentFilePath;
	private static readonly StringBuilder _currentFrame = new();

	internal static string? CurrentFilePath => _currentFilePath;

	internal static string? TraceDirectory => _traceDirectory;

	internal static string? LastFrameSummary { get; private set; }

	internal static bool Enabled;

	internal static bool MirrorToPluginLog;

	/// <summary>
	/// Logs every evaluation including the two outcomes that dominate the file - an action being
	/// on cooldown or failing its basic check - plus a TRY line per evaluation that its own
	/// REJECT/ACCEPT immediately restates. Those accounted for over 90% of a real 7-minute pull,
	/// which rolled the 5 MB file ten times and pruned the start of the fight before it finished.
	/// Off by default so a whole pull fits in one file; turn it on only to debug the tracer itself.
	/// </summary>
	internal static bool Verbose;

	internal static bool Suppressed { get; set; }

	internal static void Init()
	{
		try
		{
			_traceDirectory = Path.Combine(Svc.PluginInterface.ConfigDirectory.FullName, "Traces");
		}
		catch (Exception ex)
		{
			PluginLog.Warning($"[ActionTracer] Init failed to resolve trace directory: {ex.Message}");
			_traceDirectory = null;
		}
	}

	internal static void Shutdown()
	{
		lock (_lock)
		{
			try
			{
				_writer?.Flush();
				_writer?.Dispose();
			}
			catch (Exception ex)
			{
				PluginLog.Warning($"[ActionTracer] Shutdown error: {ex.Message}");
			}
			finally
			{
				_writer = null;
				_currentFilePath = null;
			}
		}
	}

	internal static void ClearTrace()
	{
		string? dir;
		lock (_lock)
		{
			dir = _traceDirectory;
			try
			{
				_writer?.Flush();
				_writer?.Dispose();
			}
			catch (Exception ex)
			{
				PluginLog.Warning($"[ActionTracer] ClearTrace dispose error: {ex.Message}");
			}
			finally
			{
				_writer = null;
				_currentFilePath = null;
				_currentFrame.Clear();
				LastFrameSummary = null;
				_frameCounter = 0;
			}
		}

		if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
		{
			return;
		}

		foreach (var path in Directory.EnumerateFiles(dir, "actiontrace_*.log"))
		{
			try
			{
				File.Delete(path);
			}
			catch (Exception ex)
			{
				PluginLog.Warning($"[ActionTracer] ClearTrace delete failed for '{path}': {ex.Message}");
			}
		}
	}

	internal static bool HasAnyTraceFiles()
	{
		if (string.IsNullOrEmpty(_traceDirectory) || !Directory.Exists(_traceDirectory))
		{
			return false;
		}

		try
		{
			foreach (var _ in Directory.EnumerateFiles(_traceDirectory, "actiontrace_*.log"))
			{
				return true;
			}
			return false;
		}
		catch
		{
			return false;
		}
	}

	internal static void BeginFrame()
	{
		if (!Enabled)
		{
			return;
		}

		var n = Interlocked.Increment(ref _frameCounter);
		lock (_lock)
		{
			_currentFrame.Clear();
		}
		Write($"---- frame {n} ----");
	}

	internal static void EndFrame(IAction? chosen)
	{
		if (!Enabled)
		{
			return;
		}

		Write($"=> chose {Format(chosen)}");
		lock (_lock)
		{
			LastFrameSummary = _currentFrame.ToString();
			try
			{
				_writer?.Flush();
			}
			catch (Exception ex)
			{
				PluginLog.Warning($"[ActionTracer] flush failed: {ex.Message}");
			}
		}
	}

	internal static void Try(IBaseAction a)
	{
		if (!Enabled || Suppressed || !Verbose)
		{
			return;
		}

		Write($"TRY    {Format(a)}");
	}

	internal static bool Reject(IBaseAction a, string reason)
	{
		if (!Enabled || Suppressed)
		{
			return false;
		}

		// Must still return false either way - callers use this as the CanUse result, not just as
		// a log call. Only the writing is suppressed.
		if (!Verbose && (reason == "Cooldown" || reason == "BasicCheck"))
		{
			return false;
		}

		Write($"REJECT {Format(a)} {reason}");
		return false;
	}

	/// <summary>Free-form diagnostic line, written only while verbose tracing (e.g. a rotation's own gate inputs), or whenever tracing with <paramref name="always"/> (rare state changes).</summary>
	internal static void Note(string text, bool always = false)
	{
		if (Enabled && (Verbose || always))
		{
			Write($"NOTE   {text}");
		}
	}

	internal static void Accept(IBaseAction a)
	{
		if (!Enabled || Suppressed)
		{
			return;
		}

		Write($"ACCEPT {Format(a)}");
	}

	internal static void ActionRequested(uint actionId, ushort sequence, bool rsr, int slots)
	{
		if (Enabled) Write($"REQUEST {(rsr ? "RSR" : "external")} action={actionId} sequence={sequence} slots={slots}");
	}

	internal static void ActionOwnerUnavailable(uint logicalAction, string reason)
	{
		if (Enabled) Write($"DISPATCH-OWNER unavailable logical={logicalAction} reason={reason}");
	}

	internal static void ActionOwnerObserved(in WeaveBudget.DispatchProof proof)
	{
		if (Enabled) Write(FormattableString.Invariant($"DISPATCH-OWNER token={proof.Token} session={proof.Session} logical={proof.LogicalActionId} raw={proof.RawActionId} target={proof.WireTarget:X} player={proof.PlayerActor:X} territory={proof.Territory} sequence={proof.Sequence} requestObservedAt={proof.RequestAt} completedAt={proof.ObservedAt}"));
	}

	internal static void ActionReceipt(ushort sequence, string observation, WeaveBudget budget)
	{
		if (!Enabled) return;
		if (sequence == 0 && budget.LastUnsequenced is { } u)
		{
			Write(FormattableString.Invariant($"RECEIPT {observation} thread={Environment.CurrentManagedThreadId} sequence=0 epoch={budget.Epoch} slots={budget.Used} action={u.ActionId} targetRaw={u.Target:X} inferredSequence={u.InferredSequence} basis={u.Disposition} at={u.At}"));
			return;
		}
		if (!budget.TryGetReceipt(sequence, out var r))
		{
			Write($"RECEIPT {observation} thread={Environment.CurrentManagedThreadId} sequence={sequence} epoch={budget.Epoch} slots={budget.Used} identity=unavailable");
			return;
		}
		Write(FormattableString.Invariant($"RECEIPT {observation} thread={Environment.CurrentManagedThreadId} sequence={sequence} currentEpoch={budget.Epoch} receiptEpoch={r.Epoch} slots={budget.Used} requested={r.RequestedId} rawRequested={r.RawRequestedId} observed={r.ObservedId} requestTargetRaw={r.RequestedTarget:X} effectTargetRaw={r.ObservedTarget:X} requestObservedAt={r.RequestObservedAt} effectObservedAt={r.EffectObservedAt} effectObserved={r.Confirmed} unsequencedEffectAt={r.UnsequencedEffectAt} unsequencedTargetRaw={r.UnsequencedTarget:X} gcd={r.IsGcd}"));
	}


	private static string Format(IAction? a) => a == null ? "<null>" : $"{a.Name}({a.ID})";

	private static void Write(string body)
	{
		var line = $"{DateTime.Now:HH:mm:ss.fff} {body}";

		lock (_lock)
		{
			_currentFrame.AppendLine(line);
			try
			{
				EnsureWriter();
				_writer?.WriteLine(line);

				if (_writer != null && _writer.BaseStream.Length >= MaxFileSizeBytes)
				{
					RolloverWriter();
				}
			}
			catch (Exception ex)
			{
				PluginLog.Warning($"[ActionTracer] write failed: {ex.Message}");
			}
		}

		if (MirrorToPluginLog)
		{
			PluginLog.Debug($"[ActionTracer] {line}");
		}
	}

	private static void RolloverWriter()
	{
		try
		{
			_writer?.WriteLine($"# rollover: file reached {MaxFileSizeBytes / (1024 * 1024)} MB, continuing in next file");
			_writer?.Flush();
			_writer?.Dispose();
		}
		catch (Exception ex)
		{
			PluginLog.Warning($"[ActionTracer] rollover dispose error: {ex.Message}");
		}
		finally
		{
			_writer = null;
			_currentFilePath = null;
		}
	}

	private static void EnsureWriter()
	{
		if (_writer != null || _traceDirectory == null)
		{
			return;
		}

		Directory.CreateDirectory(_traceDirectory);
		var path = Path.Combine(_traceDirectory, $"actiontrace_{DateTime.Now:yyyyMMdd_HHmmss_fff}.log");
		_writer = new StreamWriter(path, append: false) { AutoFlush = false };
		_writer.WriteLine($"# RotationSolverReborn action trace started {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} (max size {MaxFileSizeBytes / (1024 * 1024)} MB before rollover)");
		_currentFilePath = path;

		PruneOldFiles();
	}

	private static void PruneOldFiles()
	{
		if (string.IsNullOrEmpty(_traceDirectory))
		{
			return;
		}

		try
		{
			var files = new DirectoryInfo(_traceDirectory).GetFiles("actiontrace_*.log");
			var excess = files.Length - MaxRetainedFiles;
			if (excess <= 0)
			{
				return;
			}

			Array.Sort(files, static (a, b) => a.CreationTimeUtc.CompareTo(b.CreationTimeUtc));

			for (var i = 0; i < excess; i++)
			{
				try
				{
					files[i].Delete();
				}
				catch (Exception ex)
				{
					PluginLog.Warning($"[ActionTracer] prune failed for '{files[i].FullName}': {ex.Message}");
				}
			}
		}
		catch (Exception ex)
		{
			PluginLog.Warning($"[ActionTracer] prune enumeration failed: {ex.Message}");
		}
	}
}
