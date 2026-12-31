using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;
using System.Runtime.Loader;

// Compiles the production FinalKillIn members against stand-in game objects: which deaths count as the fight's last.
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
var file = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "RotationSolver/Rotations/Core/CustomRotation_BMRTimeline.cs"))).GetCompilationUnitRoot();
var members = string.Join("\n", new[] { "FinalKillIn", "BiggerBossAlive", "FinalKill" }.Select(name => file.DescendantNodes().OfType<MemberDeclarationSyntax>()
    .Single(m => m is PropertyDeclarationSyntax p && p.Identifier.Text == name || m is MethodDeclarationSyntax f && f.Identifier.Text == name).ToString()));

var source = """
using System;
using System.Collections.Generic;

public class IBattleChara
{
    public uint BaseId, MaxHp, CurrentHp;
    public bool Boss = true;
    public float Ttk = 17f;
    public bool IsBossFromIcon() => Boss;
    public float GetTTK() => Ttk;
}
public static class Svc { public static List<IBattleChara> Objects = []; }
public static class DataCenter { public static bool IsInFRU, IsInDMU; }

public static class Rotation
{
    static IBattleChara? HostileTarget;
    static float BMRDowntimeIn = float.MaxValue;

    // PRODUCTION MEMBERS

    public static void Run()
    {
        var add = new IBattleChara { MaxHp = 8_143_975, CurrentHp = 3_418_752 };
        var boss = new IBattleChara { MaxHp = 74_265_520, CurrentHp = 55_955_186 };
        HostileTarget = add;
        Svc.Objects = [add, boss];
        Check(float.IsNaN(FinalKillIn), "an add dying while the boss is away is not the final kill");
        boss.CurrentHp = 0;
        Check(FinalKillIn == 17f, "a dead bigger boss changes nothing");
        boss.CurrentHp = 1; boss.Boss = false;
        Check(FinalKillIn == 17f, "a bigger enemy without the boss icon changes nothing");
        boss.Boss = true; boss.MaxHp = add.MaxHp;
        Check(FinalKillIn == 17f, "a boss of the same size changes nothing");
        boss.MaxHp = 74_265_520;
        HostileTarget = boss;
        Check(FinalKillIn == 17f, "the biggest boss dying is still the final kill");
        HostileTarget = add; add.BaseId = 0x45AF; DataCenter.IsInFRU = true;
        Check(FinalKillIn == 17f, "FRU keeps Pandora as its final kill");
        DataCenter.IsInFRU = false; DataCenter.IsInDMU = true;
        foreach (var oid in new uint[] { 0x4C30, 0x4C32, 0x4C34, 0x4C35, 0x482B })
        {
            add.BaseId = oid;
            // Isolate the phase guard from BiggerBossAlive so the test cannot pass for the wrong reason.
            boss.CurrentHp = 0;
            Check(float.IsNaN(FinalKillIn), $"DMU intermediate boss {oid:X} dying is not the final kill");
        }
        add.BaseId = 0x4C37; boss.CurrentHp = 0;
        Check(FinalKillIn == 17f, "DMU's last Kefka is the final kill");
        DataCenter.IsInDMU = false; add.Boss = false;
        Check(float.IsNaN(FinalKillIn), "a non-boss is never the final kill");
    }

    static void Check(bool pass, string name)
    {
        if (!pass) throw new Exception("FAIL " + name);
        Console.WriteLine("PASS " + name);
    }
}
""".Replace("// PRODUCTION MEMBERS", members);

var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
var compilation = CSharpCompilation.Create("FinalKillCompiled", [CSharpSyntaxTree.ParseText(source)], references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
using var stream = new MemoryStream();
var result = compilation.Emit(stream);
if (!result.Success) { foreach (var d in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) Console.Error.WriteLine(d); return 1; }
stream.Position = 0;
AssemblyLoadContext.Default.LoadFromStream(stream).GetType("Rotation")!.GetMethod("Run")!.Invoke(null, null);
return 0;
