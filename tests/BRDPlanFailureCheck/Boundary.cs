// Exact BRD_Plan source is linked; these doubles expose only its external inputs.
public enum CombatType { PvE }
[AttributeUsage(AttributeTargets.Class)] public sealed class RotationAttribute(string name, CombatType combat) : Attribute { public string GameVersion { get; set; } = ""; public string Description { get; set; } = ""; }
[AttributeUsage(AttributeTargets.Class)] public sealed class SourceCodeAttribute : Attribute { public string Path { get; set; } = ""; }
public static class DataCenter { public static float CombatTimeRaw; }
namespace RotationSolver.Integrations.IPC
{
    public readonly record struct BMRPlannedAction(string TrackName, string ModuleType, float ActivationIn, float WindowEndIn, string OptionName);
    public static class BMRPlan_IPCSubscriber
    {
        public static bool IsEnabled = true;
        public static int PlanVersion = 1;
        public static List<BMRPlannedAction>? Response;
        public static List<BMRPlannedAction>? GetUpcomingPlannedActions(float lookAhead) => Response;
    }
}
namespace RotationSolver.Rotations.Ranged.Bard
{
    public abstract class BRD_Reborn
    {
        public static bool InCombat = true;
        public static bool PartyBurstStarted;
        public static bool DefaultPotion;
        private protected virtual bool PlanWindowOpen => false;
        private protected virtual bool HoldBurst => false;
        private protected virtual float PlannedBurstIn => 0;
        private protected virtual bool PotionNow => DefaultPotion;
        private protected virtual bool PotionBeforeBurst => false;
        private protected static Voice BattleVoicePvE { get; } = new();
        private protected sealed class Voice { public VoiceCooldown Cooldown { get; } = new(); }
        private protected sealed class VoiceCooldown { public bool WillHaveOneCharge(float input) => true; }
    }
}
