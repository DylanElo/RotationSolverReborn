using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace RotationSolver.Engine.Data
{
    // Only identity equality matters in these tests.
    public enum ActionID : uint
    {
        DrillPvE = 1, TacticianPvE, DismantlePvE, TroubadourPvE, NaturesMinnePvE, TheWardensPaeanPvE,
        WildfirePvE, HyperchargePvE, BattleVoicePvE, RadiantFinalePvE, RagingStrikesPvE
    }
}
namespace ECommons.ExcelServices { public enum Job { MCH, BRD, Other } }
namespace ECommons.GameHelpers { public static class Player { public static float AnimationLock; } }
namespace RotationSolver.Engine
{
    public static class Service { public static Config Config = new(); }
    public class Config { public bool UseBmrPlan; }
    public static unsafe class ActionIdHelper
    {
        private static readonly RecastDetail* Detail = (RecastDetail*)NativeMemory.AllocZeroed((nuint)sizeof(RecastDetail));
        public static bool MissingDetail, Cooling;
        public static RecastDetail* GetCoolDownDetail(byte group) => MissingDetail ? null : Detail;
        public static bool IsCoolingDown(ActionID action) => Cooling;
        public static bool IsCoolingDownGroup(byte group) => Cooling;
        public static void Recast(float total, float elapsed, bool active) => *Detail = new() { Total = total, Elapsed = elapsed, IsActive = active };
    }
}
namespace RotationSolver.Engine.State
{
    public static class DataCenter
    {
        public static int Level = 100;
        public static int PlayerSyncedLevel() => Level;
        public static float DefaultGCDRemain, DefaultGCDElapsed, DefaultGCDTotal = 2.5f;
        public static float GCDTime(uint count,float offset) => count * DefaultGCDTotal + offset;
        public static bool InCombat;
        public static AutoStatus CommandStatus;
    }
}
namespace RotationSolver.Engine.Actions
{
    public interface IBaseAction { Info Info {get;} GameAction Action {get;} }
    public sealed class FakeAction : IBaseAction { public Info Info {get;} = new(); public GameAction Action {get;} = new(); }
    public sealed class Info { public uint AdjustedID = (uint)ActionID.DrillPvE; public bool IsGeneralGCD, IsRealGCD; }
    public sealed class GameAction { public byte GetCoolDownGroup() => 7; }
}
namespace FFXIVClientStructs.FFXIV.Client.Game
{
    public enum ActionType { Action }
    public struct RecastDetail { public float Total, Elapsed; public bool IsActive; }
    public unsafe struct ActionManager
    {
        private static readonly ActionManager* Manager = (ActionManager*)NativeMemory.AllocZeroed((nuint)sizeof(ActionManager));
        public static bool Missing;
        public static ushort NativeCharges, Full = 3, Synced = 1;
        public static int Millis = 20000;
        public static ActionManager* Instance() => Missing ? null : Manager;
        public static ushort GetMaxCharges(uint action,uint level) => level >= 100 ? Full : Synced;
        public ushort GetCurrentCharges(uint action) => NativeCharges;
        public static int GetAdjustedRecastTime(ActionType type,uint action) => Millis;
    }
}
namespace Dalamud.Plugin.Ipc
{
    public interface ICallGateSubscriber<T> { void Subscribe(Action callback); void Unsubscribe(Action callback); }
}
namespace ECommons.DalamudServices
{
    public static class Svc { public static FakePluginInterface PluginInterface = new(); }
    public sealed class FakePluginInterface
    {
        public bool Missing;
        public Gate Gate = new();
        public Dalamud.Plugin.Ipc.ICallGateSubscriber<T> GetIpcSubscriber<T>(string endpoint)
        {
            if (Missing) throw new InvalidOperationException("Endpoint absent");
            if (endpoint != "BossModReborn.Plan.ActionsChanged" || typeof(T) != typeof(object)) throw new Exception("Unexpected endpoint");
            return (Dalamud.Plugin.Ipc.ICallGateSubscriber<T>)(object)Gate;
        }
    }
    public sealed class Gate : Dalamud.Plugin.Ipc.ICallGateSubscriber<object>
    {
        public Action? Received;
        public bool ThrowSubscribe, ThrowUnsubscribe;
        public void Subscribe(Action callback)
        {
            if (ThrowSubscribe) throw new InvalidOperationException("Subscribe failed");
            Received += callback;
        }
        public void Unsubscribe(Action callback)
        {
            if (ThrowUnsubscribe) throw new InvalidOperationException("Unsubscribe failed");
            Received -= callback;
        }
        public void Raise() => Received?.Invoke();
    }
}
namespace ECommons.Logging { public static class PluginLog { public static void LogDebug(string message) {} } }
namespace ECommons.EzIpcManager
{
    public enum SafeWrapper { AnyException }
    public sealed class EzIPCDisposalToken {}
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class EzIPCAttribute(string name, bool optional) : Attribute
    { public string Name => name; public bool Optional => optional; }
    public static class EzIPC
    {
        public static bool Unbound;
        public static Func<float,string> Reply = _ => "";
        public static Func<int> Version = () => 0;
        public static int Reads;
        private static string Plan(float horizon) { Reads++; return Reply(horizon); }
        private static int Handoff() => Version();
        public static EzIPCDisposalToken[] Init(Type type,string plugin,SafeWrapper wrapper)
        {
            if (plugin != "BossModReborn") throw new Exception("Unexpected plugin");
            if (Unbound) return [];
            // Production declares readonly delegates. Mirror the binding mechanism during
            // the type initializer without modifying or copying the production source.
            foreach (var (field, value) in new (string, Delegate)[]
            {
                ("GetUpcomingActions", (Func<float,string>)Plan),
                ("MchWeaveHandoffVersion", (Func<int>)Handoff)
            })
            {
                var info = type.GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!;
                var bind = new DynamicMethod("Bind", null, [typeof(Delegate)], type, true);
                var il = bind.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, info.FieldType);
                il.Emit(OpCodes.Stsfld, info);
                il.Emit(OpCodes.Ret);
                bind.CreateDelegate<Action<Delegate>>()(value);
            }
            return [new()];
        }
    }
}
namespace RotationSolver.Integrations.IPC
{
    internal static class IPCSubscriber_Common
    {
        public static bool Ready;
        public static int Disposed;
        public static bool IsReady(string name) => Ready && name == "BossModReborn";
        public static void DisposeAll(ECommons.EzIpcManager.EzIPCDisposalToken[] tokens) => Disposed += tokens.Length;
    }
}
