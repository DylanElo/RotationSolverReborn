namespace ECommons.DalamudServices;

// Only the external IPC transport is stubbed. The reader and decoder are linked production source.
internal static class Svc
{
    internal static FakePluginInterface PluginInterface { get; } = new();
}
internal sealed class FakePluginInterface
{
    internal int Bindings;
    internal string? Endpoint;
    internal FakeSubscriber Subscriber { get; } = new();
    public FakeSubscriber GetIpcSubscriber<TArg, TRet>(string endpoint)
    {
        ++Bindings;
        Endpoint = endpoint;
        return Subscriber;
    }
}
internal sealed class FakeSubscriber
{
    public bool HasFunction { get; set; }
    internal int Invocations;
    public string InvokeFunc(float _) { ++Invocations; throw new InvalidOperationException("simulated transport failure"); }
}
