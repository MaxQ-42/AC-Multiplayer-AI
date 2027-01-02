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
    readonly System.Reflection.MethodInfo line=typeof(AiState).GetMethod("NeedsRacingLineAhead",Internal)!;
    internal static NJFormation.DriverGuide? Drivers;
    int requested,accepted;
    // Budget enough time to get a complete car clear and return before
    // turn-in. The original planner still owns traffic and corridor checks.
    static float ClearDistance(float v,float delta,float gap,float aggression){
        float passing=(gap+7)/Math.Max(.25f,delta);
        if(passing>4.8f+aggression*3.1f)return float.PositiveInfinity;
        float seconds=Math.Max(2.2f,passing)+1.18f-.40f*aggression;
        return v*seconds+12;
    }
    long lastTick;
    readonly bool daytona=NJFormation.Banking.MatchesCourse();
    static readonly System.Reflection.FieldInfo cooldown=typeof(AiState).GetField("_passCooldownUntil",Internal)!;
    // Allow emergency obstacle avoidance. A voluntary move ahead of the
    // Daytona bus stop needs room to gain a full car length, return and brake.
    bool Approach(AiState car,long now){
        if(!daytona||car.IsOvertaking||car.CurrentSpeed<35)return false;
        if(car.EntryCar.GetRaceAiStateSnapshot() is not {} state)return false;
        if(state.LapProgress is not double fraction)return false;
        double at=fraction*5701;
        if(at<2850||at>3990)return false;
        double v=car.CurrentSpeed,braking=Math.Max(0,(v*v-40*40)/(2*15d));
        double available=3770-at-braking;
        if(available>v*5.5+30)return false;
        long pending=(long)cooldown.GetValue(car)!;
        if(pending<now+150)cooldown.SetValue(car,now+350L);
        return true;
    }
    static T Read<T>(object val,string key)=>(T)val.GetType().GetProperty(key)!.GetValue(val)!;
    // Keep the native pass corridor, merging and contact checks in control.
    // This service only requests additional native pass decisions.
    // Do not change vehicle physics, player controls, position or speed. Never intervene
    // near a player, in a formation lap or while the original planner requires braking.
    internal static bool FormationActive;
    bool disabled;
    bool HumanNear(AiState ai){
        foreach(var other in manager.EntryCars){
            if(other.AiControlled||other.Client?.HasSentFirstUpdate!=true||other.IsSpectator)continue;
            if(Vector3.DistanceSquared(other.Status.Position,ai.Status.Position)<45*45)return true;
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
        if(state==null||state.Configuration.Type!=SessionType.Race||state.SessionTimeMilliseconds<5200||
           state.IsStoppedByRaceControl||now-lastTick<30)return;
        lastTick=now;
        cars.Clear();foreach(var car in manager.EntryCars)if(car.AiControlled)car.GetInitializedStates(cars);
        foreach(var car in cars){
            if(state.Results?[car.EntryCar.SessionId].HasCompletedLastLap==true||Approach(car,now)||HumanNear(car))continue;
            byte id=car.EntryCar.SessionId;
            float aggression=car.EntryCar.RaceAggression;
            if(aggression<.45f||car.CurrentSpeed<19||car.InitialMaxSpeed<38)continue;
            if(Drivers?[id] is {Available:true} driver){
                int at=car.CurrentSplinePointId;
                bool flatBank=Math.Abs(car.SteeringAngleRadians)<.022f&&car.CurrentSpeed>55f;
                if((uint)at>=driver.Route.Caution.Length||driver.Route.Caution[at]||(driver.Load>.39f&&!flatBank))continue;
            }
            if(car.IsOvertaking||car.TargetSpeed<car.CurrentSpeed-.8f)continue;
            float gap=car.ClosestAiObstacleDistance;
            if(gap<6.5f||gap>51||now-lastTry[id]<640-450*aggression||Math.Abs(car.SteeringAngleRadians)>.05f)continue;
            lastTry[id]=now;
            object? obs=find.Invoke(car,null);if(obs==null)continue;
            float dist=Read<float>(obs,"ClearanceMeters");
            if(dist<6.5f||dist>51||Read<bool>(obs,"IsStoppedCluster"))continue;
            var part=Read<object>(obs,"Participant");
            var leadAi=Read<AiState?>(part,"AiState");
            float leadSpeed=Read<float>(part,"Speed");
            if(Read<int>(obs,"ClusterSize")!=1||leadSpeed>car.CurrentSpeed+1.0f||
               leadSpeed<16||(leadAi!=null&&leadAi.TargetSpeed<leadAi.CurrentSpeed-1.2f)||
               (bool)passed.Invoke(car,new object[]{false})!)continue;
            // Do not make the other car lift to manufacture an overtake.
            float closing=car.CurrentSpeed-leadSpeed;
            float wake=NJFormation.TyreResponse.Wake[id];
            bool fasterCar=false;
            if(car.EntryCar.RaceVehicleProfile is {} ownP&&leadAi?.EntryCar.RaceVehicleProfile is {} leadP&&
               ownP.MassKg>100&&leadP.MassKg>100)
                fasterCar=ownP.PowerKw/ownP.MassKg>leadP.PowerKw/leadP.MassKg*1.03f;
            bool draftAttack=dist<=19.5f&&closing>=-.10f&&(wake>=.28f||fasterCar);
            if(!draftAttack&&(closing<.70f||dist>Math.Min(51,10+closing*(4+3.7f*aggression))))continue;
            float effClosing=draftAttack?Math.Max(closing,1.5f):closing;
            float ahead=ClearDistance(car.CurrentSpeed,effClosing,dist,aggression);
            if(!float.IsFinite(ahead)||(bool)line.Invoke(car,new object?[]{ahead,null})!)continue;
            requested++;
            if((bool)begin.Invoke(car,new object[]{obs,false})!){
                accepted++;lastTry[id]=now+900;
                Log.Debug("[Attack] extra request {Requests} accepted {Accepted} at {Gap} m",requested,accepted,(int)dist);
            }
        }
    }
}
