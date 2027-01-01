using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Execute the actual detour routes plus actual original and receipt observer bodies. Native hook,
// object helpers, selection and logging are explicit test doubles; no live client.
internal static class NativeInvocationFaultCheck
{
    internal static int Run()
    {
        var path=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../RotationSolver/Updaters/ActionQueueManager.cs"));
        var source=File.ReadAllText(path);
        Console.WriteLine($"SOURCE ActionQueueManager {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))}");
        var cls=CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c=>c.Identifier.ValueText=="ActionQueueManager");
        string[] names=["UseActionDetour","UseOriginal","UseActionLocationDetour","ObserveAccepted","LogNativeInvocationFailure"];
        string methods=string.Join("\n",cls.Members.OfType<MethodDeclarationSyntax>().Where(m=>names.Contains(m.Identifier.ValueText)));
        string boundary=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"NativeInvocationBoundary.cs.txt"));
        var generated=boundary+"\ninternal static unsafe partial class ActionQueueManager {"+methods+"}\n";
        var refs=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p=>MetadataReference.CreateFromFile(p));
        var compilation=CSharpCompilation.Create("NativeInvocationFaultScenarios",[CSharpSyntaxTree.ParseText(generated)],refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,allowUnsafe:true,nullableContextOptions:NullableContextOptions.Enable));
        using var stream=new MemoryStream(); var result=compilation.Emit(stream);
        if(!result.Success)
        {
            foreach(var diagnostic in result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)) Console.Error.WriteLine(diagnostic);
            return 2;
        }
        stream.Position=0; var assembly=AssemblyLoadContext.Default.LoadFromStream(stream);
        return (int)assembly.GetType("InvocationScenarios")!.GetMethod("Run",BindingFlags.Public|BindingFlags.Static)!.Invoke(null,null)!;
    }
}
