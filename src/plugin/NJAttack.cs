#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using AssettoServer.Server;
using AssettoServer.Server.Ai;
using AssettoServer.Shared.Model;
using Microsoft.Extensions.Hosting;
using Serilog;
namespace NJAttack;
public sealed class Attack(ACServer server,EntryCarManager manager,SessionManager sessions):IHostedService {
    public Task StartAsync(CancellationToken ct){server.Update+=Update;Log.Information("[Attack] enabled");return Task.CompletedTask;}
    public Task StopAsync(CancellationToken ct){server.Update-=Update;return Task.CompletedTask;}
    const System.Reflection.BindingFlags Internal=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    readonly List<AiState> cars=new();
    readonly System.Reflection.MethodInfo find=typeof(AiState).GetMethod("FindClosestRaceObstacle",Internal)!;
    readonly System.Reflection.MethodInfo begin=typeof(AiState).GetMethod("TryBeginRaceOvertake",Internal)!;
    readonly System.Reflection.MethodInfo passed=typeof(AiState).GetMethod("IsBeingPassed",Internal)!;

    readonly long[] lastTry=new long[256];
    long lastTick;
    readonly long[] active=new long[256],left=new long[256];
    readonly float[] entrySpeed=new float[256];
    static readonly Action<AiState,float> target=typeof(AiState).GetProperty("TargetSpeed")!.GetSetMethod(true)!.CreateDelegate<Action<AiState,float>>();
    static T Read<T>(object val,string key)=>(T)val.GetType().GetProperty(key)!.GetValue(val)!;
    // Keep the native pass corridor, merging and contact checks in control.
    // This service only requests additional native pass decisions and an AI throttle lift.
    // Do not change vehicle physics, player controls, position or speed. Never intervene
    // near a player, in a formation lap or while the original planner requires braking.
    internal static bool FormationActive;
    bool disabled;
    bool HumanNear(AiState ai){
        foreach(var other in manager.EntryCars){
            if(other.AiControlled||other.Client?.HasSentFirstUpdate!=true||other.IsSpectator)continue;
            if(Vector3.DistanceSquared(other.Status.Position,ai.Status.Position)<70*70)return true;
        }
        return false;
    }
    void Update(ACServer s,EventArgs e){
        if(disabled||FormationActive)return;
        try{Tick();}
        catch(Exception ex){disabled=true;Log.Warning(ex,"[Attack] using original pass planner");}
    }
    void Tick(){
        var state=sessions.CurrentSession;long now=sessions.ServerTimeMilliseconds;
        if(state==null||state.Configuration.Type!=SessionType.Race||state.SessionTimeMilliseconds<6500||
           state.IsStoppedByRaceControl||now-lastTick<30)return;
        lastTick=now;
        cars.Clear();foreach(var car in manager.EntryCars)if(car.AiControlled)car.GetInitializedStates(cars);
        foreach(var actor in cars){
            if(actor.OvertakeTargetSessionId is not byte key||actor.EntryCar.RaceAggression<.8f||actor.CurrentSpeed<35||actor.InitialMaxSpeed<48)continue;
            AiState? front=null;
            foreach(var candidate in cars)if(candidate.EntryCar.SessionId==key){front=candidate;break;}
            if(front==null||front.IsOvertaking||front.CurrentSpeed<35||front.InitialMaxSpeed<48)continue;
            if(now-active[key]>750){left[key]=now;entrySpeed[key]=front.CurrentSpeed;}
            active[key]=now;
            float apart=Math.Abs(front.PhysicalLateralOffsetMeters-actor.PhysicalLateralOffsetMeters);
            if(apart>1.5f&&now-left[key]<4000&&!HumanNear(front)&&!HumanNear(actor)
                &&Vector3.DistanceSquared(actor.Status.Position,front.Status.Position)<36*36
                && Math.Abs(front.SteeringAngleRadians)<.072f){
                float v=Math.Max(entrySpeed[key]*.90f,front.CurrentSpeed-.24f);
                if(front.TargetSpeed>v)target(front,v);
            }
        }
        foreach(var car in cars){
            byte id=car.EntryCar.SessionId;
            if(car.EntryCar.RaceAggression<.65f||car.CurrentSpeed<19||car.InitialMaxSpeed<45)continue;
            if(car.IsOvertaking||car.TargetSpeed<car.CurrentSpeed)continue;
            float gap=car.ClosestAiObstacleDistance;
            if(gap<8.1f||gap>27||now-lastTry[id]<550||Math.Abs(car.SteeringAngleRadians)>.05f)continue;
            lastTry[id]=now;
            object? obs=find.Invoke(car,null);if(obs==null)continue;
            float dist=Read<float>(obs,"ClearanceMeters");
            if(dist<8.1||dist>27||Read<bool>(obs,"IsStoppedCluster"))continue;
            var part=Read<object>(obs,"Participant");
            if(Read<int>(obs,"ClusterSize")!=1||Read<float>(part,"Speed")>car.CurrentSpeed+1.0f||
               Read<float>(part,"Speed")<16||(bool)passed.Invoke(car,new object[]{false})!)continue;
            begin.Invoke(car,new object[]{obs,false});
        }
    }
}