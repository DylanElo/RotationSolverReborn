using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Offline only: real arbitration/queue methods, fake native delegate and object/condition observations.
internal static class TargetOnlyAuthorityCheck
{
    internal static int Run(string[] args)
    {
        var root = Path.GetFullPath(args.SkipWhile(a => a != "--source").Skip(1).FirstOrDefault()
            ?? Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        SyntaxNode Read(string path)
        {
            var text = File.ReadAllText(Path.Combine(root, "RotationSolver", path));
            Console.WriteLine($"SOURCE {path} {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}");
            return CSharpSyntaxTree.ParseText(text).GetRoot();
        }
        string Methods(SyntaxNode node, params string[] names) => string.Join("\n", names.Select(name =>
            node.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name).ToString()));
        string Property(SyntaxNode node, string name) => node.DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.ValueText == name).ToString();
        string Field(SyntaxNode node, string name) => node.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name)).ToString();
        var queueManager = Read("Updaters/ActionQueueManager.cs");
        var updater = Read("Updaters/ActionUpdater.cs");
        var data = Read("Engine/State/DataCenter.cs");
        var bmr = Read("Engine/State/DataCenter.BMR.cs");
        var queue = Read("Engine/Helpers/OwnedCommandQueue.cs");
        var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TargetOnlyAuthorityBoundary.cs.txt"))
            + "\ninternal static unsafe partial class ActionQueueManager {"
            + Methods(queueManager, "UseActionDetour", "UseOriginal", "UseActionLocationDetour", "ObserveAccepted", "LogNativeInvocationFailure",
                "ShouldInterceptAction", "CanInterceptAction", "HandleInterceptedAction")
            + "}\ninternal static partial class ActionUpdater {" + Methods(updater, "CanDoAction", "CanQueueGcd") + "}\n"
            + "internal static partial class DataCenter {"
            + Field(data, "_nextActsLock") + Field(data, "CommandIntents")
            + Property(data, "CommandClock") + Property(data, "CommandNextAction")
            + Methods(data, "AddCommandAction", "GetCommandTarget")
            + Property(bmr, "BMRIsPositionSafe") + Methods(bmr, "IsMovementDestinationSafe") + "}\n"
            + queue.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "OwnedCommandQueue");
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("TargetOnlyAuthorityScenarios", [CSharpSyntaxTree.ParseText(code)], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            foreach (var diagnostic in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) Console.Error.WriteLine(diagnostic);
            return 2;
        }
        stream.Position = 0;
        var assembly = AssemblyLoadContext.Default.LoadFromStream(stream);
        return (int)assembly.GetType("TargetOnlyScenarios")!.GetMethod("Run")!.Invoke(null, [args.Contains("--target-only-movement-contract-diagnostic")])!;
    }
}
