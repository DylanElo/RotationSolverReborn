using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Numerics;
using BossMod;
using BossMod.Autorotation;
using Cast = BossMod.Dawntrail.Savage.M11STheTyrant.AID;

internal static class Program
{
    private static int Main(string[] args)
    {
        if(args.Length!=2) throw new ArgumentException("Provide expected BossModReborn.dll SHA256 and output JSON path.");
        var dependencies=Environment.GetEnvironmentVariable("BMR_DEPENDENCIES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"XIVLauncher","addon","Hooks","dev");
        AssemblyLoadContext.Default.Resolving+=(_,name)=>{
            var path=Path.Combine(dependencies,name.Name+".dll");
            return File.Exists(path)?AssemblyLoadContext.Default.LoadFromAssemblyPath(path):null;
        };
        return Run(args[0],args[1]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string expectedHash,string output)
    {
        // Offline public producer Capture method against the exact supplied compiled DLL.
        var path=typeof(BossModule).Assembly.Location;
        var sha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        if(!string.Equals(sha,expectedHash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected native producer DLL hash: "+sha);
        Service.Config.Initialize();
        Service.LogHandlerDebug=_=>{};
        var info=BossModuleRegistry.RegisteredModules.Values.Single(x=>x.ModuleType.Name=="M11STheTyrant");
        var world=new WorldState(TimeSpan.TicksPerSecond,"offline-plan-occurrence-wire");
        world.CurrentZone=123;world.CurrentCFCID=456;
        world.Frame.Timestamp=new DateTime(2027,1,1,0,0,0,DateTimeKind.Utc);
        Actor Create(ulong id,uint oid,int spawn,ActorType type,Class job)
        {
            world.Execute(new ActorState.OpCreate(id,oid,spawn,0,"synthetic",0,type,job,100,
                new Vector4(100,0,100,0),1,new(100,100,0,10000,10000),true,type==ActorType.Player,0,0,0));
            return world.Actors.Find(id)!;
        }
        var boss=Create(0x100,info.PrimaryActorOID,2,ActorType.Enemy,Class.None);
        using var module=info.ModuleFactory(world,boss);
        var player=Create(0x1000,0,8,ActorType.Player,Class.MCH);
        world.Execute(new PartyState.OpModify(0,new(1,player.InstanceID,false)));

        var builder=new StateMachineBuilder(module);
        const uint anchor=0x50130;
        builder.SimplePhase(0,_=>{
            builder.CastStartMulti(anchor,new[]{Cast.TwoWayFireballStart,Cast.FourWayFireballStart},7);
            builder.SimpleState(anchor+1,2.6f,"Tethers");
        },"offline public state slice");
        var sm=module.StateMachine;
        sm.Phases.Clear();sm.Phases.AddRange(builder.Build().Phases);sm.Start(world.CurrentTime);
        world.Frame.Timestamp=world.Frame.Timestamp.AddSeconds(22);
        world.Frame.Index=4;world.Frame.QPC=220_000_000;
        sm.Update(world.CurrentTime);

        var definition=new RotationModuleDefinition("test","test","test","test",RotationModuleQuality.Ok,new BitMask(~0ul),100);
        var track=new StrategyConfigTrack(typeof(GenericUtility.SimpleOption),"Dismantle","Dismantle",0);
        track.Options.Add(new("None",""));track.Options.Add(new("Use",""));
        track.AssociatedActions.Add(ActionID.MakeSpell(BossMod.MCH.AID.Dismantle));
        definition.Configs.Add(track);
        var plan=new Plan("synthetic",module.GetType()){Class=Class.MCH,Level=100,Executor=PlanExecutor.Automatic};
        Plan.Entry At(float offset,float length)=>new(new StrategyValueTrack{Option=1}){StateID=anchor,TimeSinceActivation=offset,WindowLength=length};
        plan.Modules.Add(new(typeof(ClassMCHUtility),definition,null!,[[At(4.5f,3)]],[new StrategyValueTrack()]));
        var execution=new PlanExecution(module,plan);
        var provider=Guid.NewGuid();
        // Synthetic observation of already evaluated routing policy. No RSR call or native attempt.
        var policy=new PlanOccurrenceObservationV1.OwnerPolicySample(execution.ObservationIdentity,
            world.Frame.Index,world.Frame.QPC,world.CurrentTime.Ticks,sm.ObservationIdentity,sm.ActivationSequence,sm.TransitionSequence,
            0,player.InstanceID,player.SpawnIndex,(uint)player.Class,plan.Executor,false,false,false,true);
        var snapshot=PlanOccurrenceObservationV1.Capture(provider,world,module,execution,false,0,player,policy,60);
        if(snapshot.Availability!="ActiveState"||snapshot.State?.CurrentStateOverdue!=true
            ||snapshot.Entries.Single().Stage!="SelectedActive") throw new Exception("Unanticipated native test capture");
        var options=Serialization.BuildSerializationOptions();options.WriteIndented=false;
        File.WriteAllText(output,JsonSerializer.Serialize(snapshot,options));
        Console.WriteLine($"Captured actual compiled producer SHA256 {sha}; synthetic active/overdue scope; no game action");
        return 0;
    }
}
