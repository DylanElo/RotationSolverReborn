using Dalamud.Game.Command;
using ECommons.DalamudServices;

namespace RotationSolver.Commands
{
	public static partial class RSCommands
	{
		private static readonly HashSet<string> _registeredCommands = [];
		private static volatile bool _commandsEnabled;

		internal static void Enable()
		{
			Disable();
			_commandsEnabled = true;
			DataCenter.OnSpecialTypeChanged = specialType => _specialString = specialType.ToSpecialString();

			var helpMessage = $"{UiString.Commands_Rotation.GetDescription()}\n"
				+ $"{Service.COMMAND} Auto → {UiString.Commands_Start.GetDescription()}\n"
				+ $"{Service.COMMAND} Off → {UiString.Commands_Off.GetDescription()}";

			// Auto and Off are arguments handled by OnCommand, not separate command names.
			foreach (var command in new[] { Service.COMMAND, Service.ALTCOMMAND })
			{
				if (Svc.Commands.AddHandler(command, new CommandInfo(OnCommand)
				{
					HelpMessage = command == Service.COMMAND ? helpMessage : $"{UiString.Commands_Rotation.GetDescription()}\n",
					ShowInHelp = true,
				}))
				{
					_registeredCommands.Add(command);
				}
			}
		}

		internal static void Disable()
		{
			_commandsEnabled = false;
			started = false;
			InvalidatePendingTargetDelay();
			foreach (var command in _registeredCommands)
			{
				_ = Svc.Commands.RemoveHandler(command);
			}
			_registeredCommands.Clear();
		}

		private static void OnCommand(string command, string arguments)
		{
			DoOneCommand(arguments ?? string.Empty);
		}

		private static void DoOneCommand(string command)
		{
			command = (command ?? string.Empty).Trim();

			if (command.Length == 0)
			{
				RotationSolverPlugin.OpenConfigWindow();
				return;
			}

			if (command.Equals("cfg", StringComparison.OrdinalIgnoreCase) || command.StartsWith("cfg ", StringComparison.OrdinalIgnoreCase))
			{
				if (ConfigStore.Instance is { } store)
				{
					foreach (var line in ConfigCommand.Run(store, command[3..].Trim()))
					{
						Svc.Chat.Print(line);
					}
				}
				return;
			}

			if (string.Equals(command, "cancel", StringComparison.OrdinalIgnoreCase))
			{
				command = "off";
			}

			if (TryGetOneEnum<StateCommandType>(command, out var stateType))
			{
				var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
				var index = -1;

				if (parts.Length > 1)
				{
					var value = parts[1];
					if (int.TryParse(value, out var parsedIndex))
					{
						index = parsedIndex;
					}
					else if (Enum.TryParse<TargetingType>(value, true, out var targetingTypeSet))
					{
						var idx = Service.Config.TargetingTypes.IndexOf(targetingTypeSet);
						if (idx >= 0)
						{
							Service.Config.TargetingIndex = idx;
							if (Service.Config.ShowToggledSettingInChat)
							{
								Svc.Chat.Print($"Set current TargetingType to {targetingTypeSet}.");
							}
							index = idx;
						}
						else
						{
							Svc.Chat.PrintError($"{targetingTypeSet} is not in the TargetingTypes list.");
							return;
						}
					}
				}

				DoStateCommandType(stateType, index);
			}
			else if (TryGetOneEnum<SpecialCommandType>(command, out var specialType))
			{
				DoSpecialCommandType(specialType);
			}
			else if (TryGetOneEnum<OtherCommandType>(command, out var otherType))
			{
				var extraCommand = command[otherType.ToString().Length..].Trim();
				DoOtherCommand(otherType, extraCommand);
			}
			else
			{
				RotationSolverPlugin.OpenConfigWindow();
			}
		}

		private static bool TryGetOneEnum<T>(string command, out T type) where T : struct, Enum
		{
			type = default;

			if (string.IsNullOrWhiteSpace(command))
			{
				return false;
			}

			var spaceIdx = command.IndexOf(' ');
			var token = spaceIdx >= 0 ? command[..spaceIdx] : command;

			return token.Length > 0 && char.IsLetter(token[0]) && !token.Contains(',')
				&& Enum.TryParse(token, ignoreCase: true, out type) && Enum.IsDefined(type);
		}

		internal static string GetCommandStr(this Enum command, string extraCommand = "")
		{
			var cmdStr = $"{Service.COMMAND} {command}";
			if (!string.IsNullOrEmpty(extraCommand))
			{
				cmdStr += $" {extraCommand}";
			}
			return cmdStr;
		}
	}
}
