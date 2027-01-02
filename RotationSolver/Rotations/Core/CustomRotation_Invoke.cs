using ECommons.Logging;

namespace RotationSolver.Rotations;

public partial class CustomRotation
{
	public void ProcessFrame() => TryProcessFrame();

	internal bool TryProcessFrame()
	{
		if (!IsEnabled)
		{
			return true;
		}

		ActionTracer.Suppressed = true;
		try
		{
			ActiveDutyRotation?.OnFrameUpdate();
			OnFrameUpdate();
			return true;
		}
		catch (Exception ex)
		{
			LogErrorOnce($"Exception in OnFrameUpdate method: {ex.Message}");
			return false;
		}
		finally
		{
			ActionTracer.Suppressed = false;
			IBaseAction.ResetOverrides();
		}
	}

	/// <inheritdoc/>
	public bool TryInvoke(out IAction? newAction, out IAction? gcdAction)
	{
		newAction = gcdAction = null;
		if (!IsEnabled)
		{
			return false;
		}

		try
		{
			UpdateInfo();
			UpdatePreview();

			CountingOfLastUsing = CountingOfCombatTimeUsing = 0;
			newAction = Invoke(out gcdAction);
			if (newAction != null && DataCenter.IsBlockedByWeaveLimit(newAction))
				newAction = gcdAction;

			try
			{
				uint gcdId = 0;
				if (gcdAction is IBaseAction ib)
				{
					gcdId = ib.AdjustedID;
				}

				if (gcdId != _lastNextGCDId)
				{
					_lastNextGCDId = gcdId;
					_lastNextGCDChange = DateTime.Now;
				}
			}
			catch
			{

			}
			if (InCombat || CountOfTracking == 0)
			{
				AverageCountOfLastUsing =
					((AverageCountOfLastUsing * CountOfTracking) + CountingOfLastUsing)
					/ ++CountOfTracking;
				MaxCountOfLastUsing = Math.Max(MaxCountOfLastUsing, CountingOfLastUsing);

				AverageCountOfCombatTimeUsing =
					((AverageCountOfCombatTimeUsing * (CountOfTracking - 1)) + CountingOfCombatTimeUsing)
					/ CountOfTracking;
				MaxCountOfCombatTimeUsing = Math.Max(MaxCountOfCombatTimeUsing, CountingOfCombatTimeUsing);
			}

			if (!IsValid)
			{
				IsValid = true;
			}
		}
		catch (Exception? ex)
		{
			newAction = gcdAction = null;
			WhyNotValid = "Failed to invoke the next action, please contact support.";

			while (ex != null)
			{
				if (!string.IsNullOrEmpty(ex.Message))
				{
					WhyNotValid += "\n" + ex.Message;
				}

				if (!string.IsNullOrEmpty(ex.StackTrace))
				{
					WhyNotValid += "\n" + ex.StackTrace;
				}

				ex = ex.InnerException;
			}

			LogErrorOnce(WhyNotValid);

			IsValid = false;
		}
		finally
		{
			IBaseAction.ResetOverrides();
		}

		return newAction != null;
	}

	private string? _lastLoggedError;

	private void LogErrorOnce(string message)
	{
		if (message == _lastLoggedError)
		{
			return;
		}

		_lastLoggedError = message;
		PluginLog.Error(message);
	}

	private void UpdatePreview()
	{
		if (!DataCenter.DrawingActions)
		{
			return;
		}

		IBaseAction.ActionPreview = true;
		try
		{
			UpdateActions(Role);
		}
		catch (Exception ex)
		{
			LogErrorOnce($"Failed to preview the actions: {ex}");
		}
		finally
		{
			IBaseAction.ActionPreview = false;
			IBaseAction.ResetOverrides();
		}
	}

	private void UpdateActions(JobRole role)
	{
		ActionMoveForwardGCD = MoveForwardGCD(out var act) ? act : null;

		UpdateHealingActions(role, out _);
		UpdateDefenseActions(out _);
		UpdateDispelAndRaiseActions(role, out _);
		UpdatePositionalActions(role, out _);
		UpdateMovementActions(out _);
	}

	private void UpdateHealingActions(JobRole role, out IAction? act)
	{
		act = null;

		try
		{
			if (!DataCenter.HPNotFull && role == JobRole.Healer)
			{
				ActionHealAreaGCD = ActionHealAreaAbility = ActionHealSingleGCD = ActionHealSingleAbility = null;
			}
			else
			{
				ActionHealAreaGCD = HealAreaGCD(out act) ? act : null;
				ActionHealSingleGCD = HealSingleGCD(out act) ? act : null;

				ActionHealAreaAbility = HealAreaAbility(AddlePvE, out act) ? act : null;
				ActionHealSingleAbility = HealSingleAbility(AddlePvE, out act) ? act : null;
			}
		}
		catch (Exception ex)
		{
			PluginLog.Error($"Exception in UpdateHealingActions method: {ex.Message}");
			ActionHealAreaGCD = ActionHealAreaAbility = ActionHealSingleGCD = ActionHealSingleAbility = null;
		}
	}

	private void UpdateDefenseActions(out IAction? act)
	{
		IBaseAction.TargetOverride = TargetType.BeAttacked;
		ActionDefenseAreaGCD = DefenseAreaGCD(out act) ? act : null;
		ActionDefenseSingleGCD = DefenseSingleGCD(out act) ? act : null;
		IBaseAction.TargetOverride = null;

		try
		{
			ActionDefenseAreaAbility = DefenseAreaAbility(AddlePvE, out act) ? act : null;
			ActionDefenseSingleAbility = DefenseSingleAbility(AddlePvE, out act) ? act : null;
		}
		catch (MissingMethodException ex)
		{
			_ = BasicWarningHelper.AddSystemWarning($"Exception in UpdateDefenseActions method: {ex.Message}");
			ActionDefenseAreaAbility = ActionDefenseSingleAbility = null;
		}
	}

	private void UpdateDispelAndRaiseActions(JobRole role, out IAction? act)
	{
		act = null;

		IBaseAction.TargetOverride = TargetType.Dispel;
		ActionDispelStancePositionalGCD = role switch
		{
			JobRole.Healer => DataCenter.DispelTarget != null && DispelGCD(out act) ? act : null,
			_ => null,
		};
		IBaseAction.TargetOverride = null;

		IBaseAction.TargetOverride = TargetType.Death;
		ActionRaiseShirkGCD = role switch
		{
			JobRole.Healer => DataCenter.DeathTarget != null && RaiseSpell(out act, true) ? act : null,
			_ => null,
		};
		IBaseAction.TargetOverride = null;
	}

	private void UpdatePositionalActions(JobRole role, out IAction? act)
	{
		act = null;

		ActionDispelStancePositionalAbility = role switch
		{
			JobRole.Melee => TrueNorthPvE.CanUse(out act) ? act : null,
			JobRole.Tank => TankStance?.CanUse(out act) ?? false ? act : null,
			_ => null,
		};

		ActionRaiseShirkAbility = role switch
		{
			JobRole.Tank => ShirkPvE.CanUse(out act) ? act : null,
			_ => null,
		};

		ActionAntiKnockbackAbility = AntiKnockback(role, AddlePvE, out act) ? act : null;
	}

	private void UpdateMovementActions(out IAction? act)
	{
		IBaseAction.TargetOverride = TargetType.Move;
		var movingTarget = MoveForwardAbility(AddlePvE, out act);
		IBaseAction.TargetOverride = null;
		ActionMoveForwardAbility = movingTarget ? act : null;

		ActionMoveBackAbility = MoveBackAbility(AddlePvE, out act) ? act : null;
		ActionSpeedAbility = SpeedAbility(AddlePvE, out act) ? act : null;
	}

	private IAction? Invoke(out IAction? gcdAction)
	{
		gcdAction = null;

		IBaseAction.ShouldEndSpecial = false;
		IBaseAction.IgnoreClipping = true;

		try
		{
			BeginGcdSelection();
			var countDown = Service.CountDownTime;
			if (countDown > 0 && !DataCenter.InCombat)
			{
				return CountDownAction(countDown);
			}

			IBaseAction.TargetOverride = null;

			gcdAction = GCD();
			// Some older job selectors nominate a stance/resource ability through GeneralGCD.
			// It is not a GCD receipt, nor a legal fallback when the weave budget is full.
			IAction? stanceAbility = null;
			if (gcdAction is IBaseAction nominated && !nominated.Info.IsRealGCD && IsGcdNominatedAbility(nominated))
			{
				stanceAbility = nominated;
				gcdAction = null;
				if (DataCenter.DefaultGCDRemain <= 0f && DataCenter.IsBlockedByWeaveLimit(nominated))
				{
					IBaseAction.ResetOverrides();
					IBaseAction.IgnoreClipping = true;
					if (TryRecoverGcdNominatedAbility(nominated, out var fallback)
						&& fallback is IBaseAction real && real.Info.IsRealGCD && !DataCenter.IsBlockedByWeaveLimit(real))
					{
						gcdAction = real;
					}
				}
			}
			DataCenter.RefreshWeaveBudget(gcdAction != null);
			IBaseAction.IgnoreClipping = false;

			IBaseAction.TargetOverride = null;
			IBaseAction.ShouldEndSpecial = false;

			IBaseAction.AutoHealCheck = false;

			if (gcdAction != null)
			{
				return ActionHelper.CanUseGCD ? gcdAction : Ability(gcdAction, out var ability) ? ability : gcdAction;
			}
			else
			{
				// Keep stance context for ability policy without publishing it as a real GCD.
				if (stanceAbility != null)
				{
					if (!DataCenter.IsBlockedByWeaveLimit(stanceAbility))
						return ActionHelper.CanUseGCD ? stanceAbility : Ability(stanceAbility, out var preferred) ? preferred : stanceAbility;
					// The old overdue-GCD branch never evaluated a second ability here.
					// Don't create a new repeated ability nomination when recovery was vetoed.
					if (DataCenter.DefaultGCDRemain <= 0f)
						return null;
				}
				IBaseAction.IgnoreClipping = true;
				var selectedAbility = Ability(AddlePvE, out var ability) ? ability : null;
				if (TryRecoverVoluntaryGcdHold(selectedAbility, out var recovery))
				{
					gcdAction = recovery;
					return recovery;
				}
				return selectedAbility;
			}
		}
		catch (Exception ex)
		{
			LogErrorOnce($"Exception in Invoke method: {ex.Message}");
			return null;
		}
		finally
		{
			IBaseAction.ResetOverrides();
		}
	}

	// Opt-in: other rotations and their deliberate GCD holds are unchanged.
	protected virtual bool IsGcdNominatedAbility(IBaseAction action) => false;
	protected virtual bool TryRecoverGcdNominatedAbility(IBaseAction action, out IAction? gcd)
	{
		gcd = null;
		return false;
	}

	// Defaults leave other jobs and their deliberate GCD holds unchanged.
	protected virtual void BeginGcdSelection() { }
	protected virtual bool TryRecoverVoluntaryGcdHold(IAction? selectedAbility, out IAction? gcd)
	{
		gcd = null;
		return false;
	}

	/// <summary>
	/// The action in countdown.
	/// </summary>
	/// <param name="remainTime"></param>
	/// <returns></returns>
	protected virtual IAction? CountDownAction(float remainTime)
	{
		return null;
	}
}
