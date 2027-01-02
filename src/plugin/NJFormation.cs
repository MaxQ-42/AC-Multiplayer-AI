#nullable enable
using System;
using System.IO;
using System.Runtime.CompilerServices;
using AssettoServer.Shared.Network.Packets.Outgoing;
using System.Linq;
using System.Numerics;
using AssettoServer.Server.Ai.Physics;
using System.Globalization;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AssettoServer.Server;
using AssettoServer.Server.Ai;
using AssettoServer.Server.Configuration;
using AssettoServer.Server.Plugin;
using AssettoServer.Server.Weather;
using AssettoServer.Network.ClientMessages;
using AssettoServer.Shared.Model;
using Autofac;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace NJFormation;

public sealed class FormationModule : AssettoServerModule {
    protected override void Load(ContainerBuilder builder) {
        var fields=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"formation-662.txt")).Trim().Split('|');
        if(fields.Length!=12)throw new InvalidDataException("Invalid formation configuration");
        builder.RegisterDecorator<AssettoServer.Server.GeoParams.IGeoParamsProvider>((ctx,parameters,provider)=>{
            var cfg=ctx.Resolve<ACServerConfiguration>();
            if(!cfg.Server.RegisterToLobby&&cfg.Extra.NetworkBindAddress=="127.0.0.1")
                return new PrivateRoomLocation();
            return provider;
        });
        builder.RegisterType<ReturnLap>().As<IHostedService>().SingleInstance();
        if(fields[3]=="local")return;
        builder.RegisterType<Presentation>().As<IHostedService>().SingleInstance();
        NJAttack.Attack.FormationActive=(fields[3]=="1"||fields[3].StartsWith("2:",StringComparison.Ordinal));
        if((fields[3]=="1"||fields[3].StartsWith("2:",StringComparison.Ordinal)))builder.RegisterType<Formation>().As<IHostedService>().SingleInstance();
        if(fields[10]=="1" && fields[0]=="rt_daytona" && fields[11]=="layout_imsa_2026")
            builder.RegisterType<Banking>().As<IHostedService>().SingleInstance();
        if(fields[4]=="1")builder.RegisterType<NJAttack.Attack>().As<IHostedService>().SingleInstance();
        builder.RegisterType<GridRelease>().As<IHostedService>().SingleInstance();
        builder.RegisterType<MotionService>().As<IHostedService>().AsSelf().SingleInstance();
    }
}

// Recompute only the values sent for server-controlled race cars. The
// rigid-body origin, wheel colliders, tyre forces and human packets are untouched.
public sealed class Presentation(ACServer server,EntryCarManager manager,SessionManager sessions,RaceBotPhysicsWorld? physics=null,CSPServerExtraOptions? cspExtra=null):IHostedService {
    readonly List<AiState> active=new(40);
    delegate bool Probe(Vector3 point,out float height,out Vector3 normal,bool physicalOnly);
    Probe? sample;
    bool announced;
    TyreResponse? tyres;
    DriverGuide? guide;
    void AddSlipstreamRule(AssettoServer.Network.Tcp.ACTcpClient client,CSPServerExtraOptionsSendingEventArgs args){
        var text=args.Builder.ToString();
        if(!text.Contains("SLIPSTREAM_MULT",StringComparison.OrdinalIgnoreCase)){
            args.Builder.AppendLine();
            args.Builder.AppendLine("[EXTRA_RULES]");
            args.Builder.AppendLine("SLIPSTREAM_MULT = 1");
        }
    }
    public Task StartAsync(CancellationToken token){
        if(cspExtra!=null)cspExtra.CSPServerExtraOptionsSending+=AddSlipstreamRule;
        if(physics!=null){
            if(Banking.MatchesCourse()){
                try{
                    var m=typeof(RaceBotPhysicsWorld).GetMethod("TryGetTrackSurface",
                        System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                    sample=m?.CreateDelegate<Probe>(physics);
                }catch(Exception ex){Log.Warning(ex,"[AIView] four-wheel road sample unavailable");}
            }
            try{
                string flag=Path.Combine(AppContext.BaseDirectory,"formation-662.drive");
                bool advanced=File.Exists(flag)&&File.ReadAllText(flag).Trim()=="1";
                try{guide=DriverGuide.Open();NJAttack.Attack.Drivers=guide;}catch(Exception ex){Log.Warning(ex,"[Driver] original planner, driver hints skipped");}
                tyres=new TyreResponse(physics,advanced,guide);
            }catch(Exception ex){Log.Warning(ex,"[Drive] using original tyre response");}
            server.Update+=Output;
        }
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken token){if(cspExtra!=null)cspExtra.CSPServerExtraOptionsSending-=AddSlipstreamRule;server.Update-=Output;tyres?.Dispose();guide?.Close();NJAttack.Attack.Drivers=null;return Task.CompletedTask;}
    public static byte Wheel(float linear,float radius){
        if(!float.IsFinite(linear)||!float.IsFinite(radius)||radius<.12f||Math.Abs(linear)<.15f)return 100;
        float code=MathF.Log10(1+MathF.Abs(linear)/radius)*20;
        return (byte)(100+Math.Clamp((int)MathF.Round(code)*Math.Sign(linear),-99,99));
    }
    public static float Drop(float speed)=>.008f+.022f*Math.Clamp(speed*speed/(85f*85f),0,1);
    // Trim excessive network roll on banking. Retain normal body lean.
    // Sample both axles, skip kerbs, discontinuities and loss of support.
    // Always derive roll from the raw orientation, never a previous packet.
    void SeatOnBank(AiState ai,RaceBotPhysicsState state){
        var read=sample;
        if(read==null)return;
        var q=state.Orientation;
        Vector3 across=Vector3.Transform(Vector3.UnitX,q);
        if(MathF.Abs(across.Y)<.14f)return;
        Vector3 fwd=Vector3.Transform(Vector3.UnitZ,q);
        Vector3 centre=ai.Status.Position;
        float slope=0,weight=0;
        for(int axle=0;axle<2;axle++){
            Vector3 hub=centre+fwd*(axle==0?1.375f:-1.625f);
            var l=hub+across*.78f;var r=hub-across*.78f;
            if(!read(l,out var a,out var n,true)||!read(r,out var b,out var m,true)
               ||n.Y<.78f||m.Y<.78f||Vector3.Dot(n,m)<.985f
               ||l.Y-a is <.10f or >.46f||r.Y-b is <.10f or >.46f)return;
            float angle=MathF.Atan2(a-b,1.56f*MathF.Sqrt(Math.Max(0,1-across.Y*across.Y)));
            if(axle>0&&MathF.Abs(angle-slope)>.052f)return;
            slope+=angle;
            weight+=1;
        }
        float delta=slope/weight-MathF.Asin(Math.Clamp(across.Y,-1,1));
        float k=Math.Clamp((Math.Abs(across.Y)-.14f)*5,0,1);
        if(!float.IsFinite(delta)||MathF.Abs(delta)>.14f)return;
        float correction=k*(delta-Math.Clamp(delta,-.008f,.008f));
        float roll=MathF.Atan2(2*(q.W*q.Z+q.X*q.Y),1-2*(q.X*q.X+q.Z*q.Z));
        var rot=ai.Status.Rotation;rot.Z=-roll-correction;ai.Status.Rotation=rot;
    }
    // ApplyStatusTelemetry treats every negative physics sample as a pedal
    // press. Qualify light taps and bridge the short gaps between ABS pulses.
    // The car's motion, rain lights, indicators and human packets are independent.
    struct Lamp {
        internal AiState? owner;
        internal int spawn,recovery;
        internal long last,since,release;
        internal bool on;
    }
    readonly Lamp[] lamps=new Lamp[256];
    SessionState? lampSession;
    void BrakeLight(AiState ai,RaceBotPhysicsState state,long now){
        ref var lamp=ref lamps[ai.EntryCar.SessionId];
        var bits=ai.Status.StatusFlag;
        bool native=(bits&CarStatusFlags.BrakeLightsOn)!=0;
        float v=state.ForwardSpeed,d=-state.LongitudinalAcceleration;
        if(lamp.owner!=ai||lamp.spawn!=ai.SpawnCounter||lamp.recovery!=state.RecoveryCount||
           now<lamp.last||now-lamp.last>180||v<.8f||!float.IsFinite(d)){
            lamp=new Lamp{owner=ai,spawn=ai.SpawnCounter,recovery=state.RecoveryCount,last=now,on=native};
            return;
        }
        lamp.last=now;
        bool braking=native&&d>(lamp.on?.65f:1.35f);
        if(braking){
            if(lamp.since==0)lamp.since=now;
            if(d>=4||ai.TargetSpeed<v-.55f||now-lamp.since>=32)lamp.on=true;
            lamp.release=now+123;
        }else{
            lamp.since=0;
            if(now>=lamp.release||(now>=lamp.release-20&&d< -1.4f&&ai.Status.Gas>160))lamp.on=false;
        }
        ai.Status.StatusFlag=lamp.on?bits|CarStatusFlags.BrakeLightsOn:bits&~CarStatusFlags.BrakeLightsOn;
    }
    void Output(ACServer s,EventArgs e){
        try{
            active.Clear();
            foreach(var car in manager.EntryCars)
                if(car.AiControlled)car.GetInitializedStates(active);
            if(guide!=null){
                try{guide.Apply(active,sessions.ServerTimeMilliseconds);}
                catch(Exception ex){guide.Close();guide=null;NJAttack.Attack.Drivers=null;Log.Warning(ex,"[Driver] restored original planner");}
            }
            tyres?.MeasureWake(active,manager,sessions.ServerTimeMilliseconds,sessions.CurrentSession);
            if(lampSession!=sessions.CurrentSession){Array.Clear(lamps);lampSession=sessions.CurrentSession;}
            foreach(var ai in active){
                var car=ai.EntryCar;
                if(!car.AiControlled||physics==null||!physics.TryGetBotState(car.SessionId,out var state))continue;
                BrakeLight(ai,state,sessions.ServerTimeMilliseconds);
                bool oreca=car.Model is "yzd_oreca_07_imsa" or "yzd_oreca_07_2022" or "yzd_oreca_07_2021" or "yzd_oreca_07_2017";
                float v=state.ForwardSpeed;
                if(!float.IsFinite(v))continue;
                // Derive every sample from the unmodified physics output, even
                // on repeated sends of a single frozen or reconnected frame.
                if(oreca)ai.Status.Position=state.ProtocolPosition-Vector3.Transform(Vector3.UnitY*Drop(v),state.Orientation);
                if(oreca)SeatOnBank(ai,state);
                float radius=oreca?.355f:car.TyreDiameterMeters*.5f;
                if(radius<.15f||radius>.8f||!float.IsFinite(radius))continue;
                float steer=Math.Clamp(state.SteeringAngleRadians,-.58f,.58f);
                float side=oreca?Math.Clamp(MathF.Tan(steer)*.79f/3.01f,-.18f,.18f):0;
                float front=1/MathF.Cos(steer);
                var wheels=ai.Status.TyreAngularSpeed;
                wheels[0]=Wheel(v*(1+side)*front,radius);wheels[1]=Wheel(v*(1-side)*front,radius);
                wheels[2]=Wheel(v*(1+side),radius);wheels[3]=Wheel(v*(1-side),radius);
                if(!announced){
                    Log.Information("[AIView] rolling speeds active for {Count} AI, Oreca correction {Drop} mm",active.Count,oreca?1000*Drop(v):0);
                    announced=true;
                }
            }
        }catch(Exception ex){server.Update-=Output;guide?.Close();tyres?.Dispose();Log.Warning(ex,"[AIView] returning to original race telemetry");}
    }
}


// Server-side tyre response for the race-bot rigid bodies only. The native
// planner and suspension still own steering, brakes, friction and collision.
// No pose or network-packet offsets. Run once per actual suspension step.
internal sealed class TyreResponse : IDisposable {
    const System.Reflection.BindingFlags Hidden=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    readonly BepuPhysics.Simulation sim;
    readonly System.Collections.IDictionary bodies;
    readonly Func<object,byte> id;
    readonly Func<object,bool> bot,held;
    readonly Func<object,float> mass,accel;
    readonly Func<object,int> wheels,recovery;
    readonly Func<object,BepuPhysics.BodyHandle> handle;
    readonly Func<object,RaceBotPhysicsControl> control;
    readonly BepuPhysics.DefaultTimestepper step;
    sealed class Sample {
        public object? record;
        public Vector3 velocity,location;
        public int recovery;
        public float throttle,dragRelief,drag,blend,pedal,coast;
        public AiState? owner;
        public bool ready;
        public uint lap;
        public float seconds,peak,top,dragSaved,cutTime;
        public int upshifts;
        public int previousGear;
        public SessionState? session;
    }
    readonly Sample[] pass=Enumerable.Range(0,256).Select(_=>new Sample()).ToArray();
    static Func<object,T> Read<T>(Type type,string name){
        var arg=System.Linq.Expressions.Expression.Parameter(typeof(object),"x");
        var cast=System.Linq.Expressions.Expression.Convert(arg,type);
        var value=System.Linq.Expressions.Expression.Property(cast,name);
        return System.Linq.Expressions.Expression.Lambda<Func<object,T>>(value,arg).Compile();
    }
    readonly DriverGuide? drivers;
    readonly bool advanced;
    public TyreResponse(RaceBotPhysicsWorld world,bool advanced,DriverGuide? drivers){
        this.drivers=drivers;this.advanced=advanced;
        sim=(BepuPhysics.Simulation)typeof(RaceBotPhysicsWorld).GetField("_simulation",Hidden)!.GetValue(world)!;
        bodies=(System.Collections.IDictionary)typeof(RaceBotPhysicsWorld).GetField("_bodies",Hidden)!.GetValue(world)!;
        var type=bodies.GetType().GetGenericArguments()[1];
        id=Read<byte>(type,"SessionId");bot=Read<bool>(type,"IsBot");held=Read<bool>(type,"IsHeld");
        mass=Read<float>(type,"MassKg");accel=Read<float>(type,"LastLongitudinalAcceleration");
        handle=Read<BepuPhysics.BodyHandle>(type,"Handle");wheels=Read<int>(type,"GroundedWheelCount");
        recovery=Read<int>(type,"RecoveryCount");control=Read<RaceBotPhysicsControl>(type,"Control");
        step=(BepuPhysics.DefaultTimestepper)sim.Timestepper;
        step.BeforeCollisionDetection+=Forces;
        step.ConstraintsSolved+=Record;
        if(advanced)Log.Information("[Drive] tyre relaxation and axle load response active");
    }
    internal static readonly float[] Wake=new float[256];
    public void Dispose(){
        step.BeforeCollisionDetection-=Forces;
        step.ConstraintsSolved-=Record;
        Array.Clear(Wake);
    }
    void Fault(Exception ex){Dispose();Log.Warning(ex,"[Drive] restoring stock solver inputs");}
    // Read momentum after contacts so a crash, restart or human taking a
    // slot can never reapply an earlier car's lateral speed.
    void Record(float dt,BepuUtilities.IThreadDispatcher? dispatcher){
        try{
            foreach(object obj in bodies.Values){
                var mem=pass[id(obj)];
                mem.ready=false;
                if(!bot(obj)||held(obj)||wheels(obj)<3){mem.throttle=mem.blend=mem.pedal=mem.coast=0;drivers?[id(obj)]?.Reset();continue;}
                var body=sim.Bodies[handle(obj)];
                mem.record=obj;mem.velocity=body.Velocity.Linear;
                mem.location=body.Pose.Position;mem.recovery=recovery(obj);mem.ready=true;
            }
        }catch(Exception ex){Fault(ex);}
    }
    // Relative position along the mean heading of the two cars. A chord
    // measured against just one tangent invents a lane change on long arcs.
    internal static bool Relative(Vector3 f,Vector3 r,Vector3 other,out float along,out float across){
        float speed=other.Length();
        along=across=0;
        if(!(speed>2)||!float.IsFinite(speed)||Vector3.Dot(f,other)<speed*.89f)return false;
        var axis=Vector3.Normalize(f+other/speed);
        along=Vector3.Dot(r,axis);
        across=(r-along*axis).Length();
        return float.IsFinite(along+across);
    }
    readonly List<EntryCar> people=new(20);
    long previous;
    public void MeasureWake(List<AiState> cars,EntryCarManager manager,long now,SessionState? race){
        float dt=Math.Clamp((now-previous)*.001f,.001f,.1f);previous=now;
        people.Clear();
        foreach(var driver in manager.EntryCars)if(!driver.AiControlled)people.Add(driver);
        foreach(var ai in cars){
            byte sid=ai.EntryCar.SessionId;
            var mem=pass[sid];mem.dragRelief=mem.drag=0;Wake[sid]=0;
            uint lap=0;
            if(race?.Results!=null&&race.Results.TryGetValue(sid,out var result))lap=result.NumLaps;
            bool reset=mem.owner!=ai||mem.session!=race;
            if(reset||mem.lap!=lap){
                if(!reset&&lap>mem.lap)
                    Log.Information("[Tow] bot {Id} lap {Lap}, peak {Top:F1} km/h, effective draft {Seconds:F2} s, peak relief {Peak:F2} m/s2, integrated relief {Saved:F2} m/s, upshifts {Ups}, torque cut {Cut:F3} s",
                        sid,lap,mem.top*3.6f,mem.seconds,mem.peak,mem.dragSaved,mem.upshifts,mem.cutTime);
                mem.lap=lap;mem.session=race;mem.owner=ai;
                mem.seconds=mem.peak=mem.top=mem.dragSaved=mem.cutTime=0;mem.upshifts=0;
                if(reset){mem.coast=mem.blend=mem.pedal=0;mem.previousGear=0;}
            }
            if(NJAttack.Attack.FormationActive||!mem.ready||
                ai.EntryCar.RaceVehicleProfile is not {} profile||profile.TopSpeedMs<12||profile.MassKg<100||
                ai.EntryCar.GetRaceControlMode()!=RaceControlBotControlMode.Automatic){mem.blend=0;continue;}
            float speed=ai.CurrentSpeed,top=profile.TopSpeedMs;
            if(!float.IsFinite(speed)||speed<2){mem.blend=0;continue;}
            // Use the same wheel efficiency, drag law and low-speed blend as RaceBotVehicleDynamics.
            mem.drag=profile.PowerKw*820*speed*speed/(profile.MassKg*top*top*top)*Math.Clamp((speed-27.778f)*.1f,0,1);
            if(mem.previousGear>=2&&ai.Status.Gear==mem.previousGear+1)mem.upshifts++;
            mem.previousGear=ai.Status.Gear;
            mem.top=Math.Max(mem.top,speed);
            ai.Status.Gas=(byte)Math.Clamp((int)MathF.Round(mem.pedal*255),0,255);
            var p=ai.Status.Position;var v=ai.Status.Velocity;
            if(speed<24||v.LengthSquared()<400||Math.Abs(ai.SteeringAngleRadians)>.09f){mem.blend=0;continue;}
            var forward=Vector3.Normalize(v);
            float reach=Math.Clamp(14f+speed*1.05f,36f,110f);
            float best=0,second=0;
            void Consider(Vector3 at,Vector3 velocity){
                var r=at-p;
                if(r.LengthSquared()>reach*reach||!Relative(forward,r,velocity,out var d,out var side)||
                   d<4.6f||d>=reach||velocity.Length()<speed*.72f)return;
                float width=Math.Min(3.1f,2.05f+.012f*d);
                if(side>=width)return;
                float u=side/width;
                float lon=Math.Clamp((reach-d)/(reach-6f),0,1);
                float cover=(1-u*u)*lon*lon*(1+.65f*(1-lon));
                if(cover>best){second=best;best=cover;}
                else if(cover>second)second=cover;
            }
            foreach(var other in cars)if(other!=ai&&other.Initialized)Consider(other.Status.Position,other.Status.Velocity);
            foreach(var other in people)
                if(!other.AiControlled&&other.Client?.HasSentFirstUpdate==true&&!other.IsSpectator)
                    Consider(other.Status.Position,other.Status.Velocity);
            float total=Math.Min(1,best+.18f*second);
            // No wake energy stored after pulling out or overtaking the leader.
            mem.blend=total<=0?0:mem.blend+(total-mem.blend)*Math.Min(1,dt/.12f);
            Wake[sid]=mem.blend;
            mem.dragRelief=mem.drag*.32f*mem.blend;
        }
    }
    void Forces(float dt,BepuUtilities.IThreadDispatcher? dispatcher){
        if(!(dt>0&&dt<=.025f))return;
        try{
            foreach(object obj in bodies.Values){
                if(!bot(obj))continue;
                var mem=pass[id(obj)];
                if(!mem.ready||!ReferenceEquals(mem.record,obj)||mem.recovery!=recovery(obj)||held(obj))continue;
                var cmd=control(obj);
                if(cmd.Hold||cmd.Stop||cmd.ManualAcceleration.HasValue||cmd.ManualSteering.HasValue||
                    cmd.ReverseRecovery||cmd.CourseBoundaryErrorMeters>.04f){mem.throttle=0;continue;}
                var b=sim.Bodies[handle(obj)];
                if(Vector3.DistanceSquared(mem.location,b.Pose.Position)>1.44f)continue;
                var fwd=Vector3.Transform(Vector3.UnitZ,b.Pose.Orientation);
                var up=Vector3.Transform(Vector3.UnitY,b.Pose.Orientation);
                var right=Vector3.Cross(Vector3.UnitY,fwd);
                float kg=mass(obj),v=Vector3.Dot(b.Velocity.Linear,fwd),drive=accel(obj);
                if(!(v>2&&v<135&&up.Y>.72f&&kg>100&&kg<8000&&right.LengthSquared()>.7f)){
                    mem.throttle=0;continue;
                }
                right=Vector3.Normalize(right);
                var driver=drivers?[id(obj)];
                float pedal=driver?.Pedal(v,dt)??1;
                float allowed=Math.Max(0,(cmd.TargetSpeed-v)/dt);
                float wake=drive>=-.02f&&cmd.TargetSpeed>v?Math.Min(mem.dragRelief,allowed):0;
                // A shift interrupts engine torque. Aero drag still acts when torque is cut.
                float output=drive;
                mem.pedal=0;
                // Do not re-open the throttle between adjacent brake steps.
                // Real acceleration and the gas byte share this input.
                if(drive< -2.2f)mem.coast=.088f;
                else mem.coast=Math.Max(0,mem.coast-dt);
                if(drive>=0&&cmd.TargetSpeed>v&&!NJAttack.Attack.FormationActive){
                    if(mem.coast>0&&cmd.TargetSpeed-v<1.1f)
                        pedal*=Math.Max(0,1-mem.coast*19);
                    pedal*=Math.Clamp((cmd.TargetSpeed-v)/.12f,.08f,1);
                    float engine=drive+mem.drag;
                    if(mem.owner?.EntryCar.RaceVehicleProfile is {} p&&mem.drag>0&&v>38){
                        // The native target follower falls back to launch acceleration
                        // if the requested increment is less than one physics step.
                        engine=Math.Min(engine,p.PowerKw*820f/(p.MassKg*v));
                    }
                    output=Math.Min(drive+allowed,engine*pedal-mem.drag+wake);
                    mem.pedal=pedal;
                    if(wake>0.005f){
                        mem.seconds+=dt;mem.peak=Math.Max(mem.peak,wake);mem.dragSaved+=wake*dt;
                    }
                    if(driver!=null)mem.cutTime+=driver.CutFraction*dt;
                }
                if(!advanced){
                    float adjust=output-drive;
                    if(Math.Abs(adjust)>1e-4f)b.ApplyLinearImpulse(fwd*(adjust*dt*kg));
                    continue;
                }
                // Keep a fraction of real pre-correction lateral momentum.
                // Implicit tyre relaxation: preserve only what the instantaneous
                // velocity alignment just took away. Never steer into a slide.
                float prev=Vector3.Dot(mem.velocity,right);
                float current=Vector3.Dot(b.Velocity.Linear,right);
                float grip=Math.Clamp(cmd.LateralGripG,.4f,4)*9.81f;
                float removed=prev-current;
                float speedFactor=Math.Clamp((v-4)/12,0,1);
                float tau=.012f+.021f*speedFactor;
                float restitution=0;
                if(prev*removed>0&&Math.Abs(removed)<grip*dt*1.2f&&Math.Abs(prev)<1.2f){
                    float wanted=Math.Min(.60f,Math.Abs(prev)*tau/(tau+dt))*speedFactor;
                    float keep=Math.Clamp(wanted-Math.Abs(current),0,Math.Abs(removed));
                    restitution=MathF.CopySign(keep,prev);
                }
                // Throttle torque may rise gradually after a lift. Never add
                // power, prolong throttle, or delay the planner's braking.
                float torque=output>0?Math.Min(output,mem.throttle+dt*28f):output;
                mem.throttle=Math.Max(0,torque);
                var delta=right*restitution+fwd*((torque-drive)*dt)*Math.Clamp((v-2)/4,0,1);
                float ay=Math.Clamp((current+restitution-prev)/dt,-grip,grip);
                // Apply the contact-patch moment to the chassis, allowing the
                // existing four wheel springs and dampers to accept the load.
                var moment=Vector3.Cross(-up*.085f,kg*dt*(right*ay+fwd*torque));
                if(!float.IsFinite(delta.LengthSquared()+moment.LengthSquared()))continue;
                b.ApplyLinearImpulse(delta*kg);
                b.ApplyAngularImpulse(moment);
            }
        }catch(Exception ex){Fault(ex);}
    }
}

// The server is the only authority. No incoming network commands, voting or remote toggles.
[OnlineEvent(Key="ACMAI_Formation_671")]
public sealed class Notice:OnlineEvent<Notice>{
    [OnlineEventField(Name="sector")] public byte Sector;
    [OnlineEventField(Name="lane")] public byte Lane;
    [OnlineEventField(Name="stage")] public byte Stage;
    [OnlineEventField(Name="spacing")] public byte Spacing;
    [OnlineEventField(Name="crossed")] public byte Crossed;
    [OnlineEventField(Name="remaining")] public uint Remaining;
    [OnlineEventField(Name="progress")] public byte Progress;
    [OnlineEventField(Name="grid")] public byte Grid;
    [OnlineEventField(Name="gap")] public ushort Gap;
    [OnlineEventField(Name="ahead")] public byte Ahead;
    [OnlineEventField(Name="phase")] public byte Phase;
    [OnlineEventField(Name="pace")] public byte Pace;
    [OnlineEventField(Name="slot")] public byte Slot;
    [OnlineEventField(Name="speed")] public byte Speed;
}

public sealed class Pacer {
    public bool Short {get;set;}
    public int Cruise {get;}
    public double Length {get;}
    public int Phase {get;private set;}
    public double Progress {get;private set;}
    public double Pace {get;private set;}
    public double Spacing {get;private set;}=13;
    public byte Stage {get;private set;}
    public bool Released=>Phase==4;
    public bool Free {get;private set;}
    public double Signal {get;}
    public double Remaining=>Math.Max(0,(1-Progress)*Length);
    public bool Legacy=>style==3;
    readonly int style,entry,pack,line;
    readonly double gather,ready,launch,greenSpeed;
    readonly bool daytona;
    public Pacer(int cruise,double length,int mode=3,int roll=110,int close=80,int sprint=165,int signal=0,bool bank=false){
        if(cruise<50||cruise>210||length<250||length>300000||mode<1||mode>3||
            roll<50||roll>180||close<50||close>160||sprint<close||sprint>240||signal<0||signal>400)
            throw new ArgumentOutOfRangeException();
        style=mode;Cruise=cruise;Length=length;entry=roll;pack=close;line=sprint;daytona=bank;
        gather=Math.Min(1250,Length*.26);
        ready=Math.Min(420,Length*.095);
        Signal=Legacy?0:Math.Min(signal,Length*.055);
        // IMSA: lead into the green in both full and sector starts.
        // Derive a continuous speed envelope from remaining road, not an
        // instantaneous speed jump. WEC holds a steady rolling pace.
        launch=style==1?Signal+Math.Min(215,Math.Max(0,ready-Signal)):Signal;
        greenSpeed=launch>Signal?Math.Min(line,Math.Min(pack+40,
            Math.Sqrt(pack*pack+2*1.95*12.96*(launch-Signal)))):pack;
        Pace=Legacy?cruise:roll;
    }
    static double Blend(double f){f=Math.Clamp(f,0,1);return f*f*(3-2*f);}
    static double Mix(double a,double b,double f)=>a+(b-a)*Blend(f);
    public void Release(bool force=true){Phase=4;Stage=6;Free=force||Legacy;Pace=0;}
    public void Step(long elapsed,double leader,uint laps){
        if(Released)return;
        if(double.IsFinite(leader))Progress=Math.Max(Progress,leader);
        if(elapsed<0){Phase=0;return;}
        double left=Remaining;
        if(Legacy){
            double end=Math.Min(300,Length*.08);
            Pace=Cruise-(Cruise-Math.Min(Cruise,80))*Math.Clamp((gather-left)/Math.Max(1,gather-end),0,1);
            Phase=left<=end?3:left<=gather?2:1;
            Stage=(byte)(Phase==1?1:Phase==2?3:4);
            Spacing=Phase>=2?9.5:13;
        }else{
            Phase=left<=ready?3:left<=gather?2:1;
            double build=Blend(Progress/.085);
            double cruise=entry+(Cruise-entry)*build;
            Stage=(byte)(Progress<.08?0:1);
            if(daytona){
                // Roll through the infield, gain speed on the banking, settle
                // ahead of the Le Mans chicane, then gather on the final arc.
                double bank=Blend((Progress-.395)/.075);
                cruise=entry+(Cruise-entry)*bank;
                if(Progress<.385)Stage=0;
                if(Progress>=.58){
                    double trim=Math.Min(Cruise,Math.Min(125,entry));
                    cruise=Mix(cruise,trim,(Progress-.58)/.064);
                    cruise=Mix(cruise,Math.Min(Cruise,entry+22),(Progress-.705)/.065);
                    Stage=(byte)(Progress<.71?2:1);
                }
            }
            double merge=Blend((gather-left)/Math.Max(1,gather-ready));
            Pace=cruise+(pack-cruise)*merge;
            Spacing=14.5-4*merge;
            if(Phase==2)Stage=3;
            if(Phase==3)Stage=4;
            // Only IMSA leads into the signal. WEC stays steady until lights out.
            if(left<=launch && launch>Signal){
                double fraction=Math.Clamp((launch-left)/(launch-Signal),0,1);
                Pace=Math.Sqrt(pack*pack+(greenSpeed*greenSpeed-pack*pack)*fraction);Stage=5;
            }
        }
        // Let the back rows clear their grid boxes before asking the pole car
        // for cruising speed, especially when the timing gate is in a chicane.
        // Start from elapsed time even if the sector starts *inside* the
        // gathering zone. A phase transition is never a throttle command.
        if(elapsed<32000)Pace=Math.Min(Pace,Mix(36,Math.Max(Math.Max(Cruise,entry),Math.Max(pack,greenSpeed)),(elapsed-4200)/27800d));
        if(Short&&PairedGrid&&Phase==1){Phase=2;Stage=3;}
        if(laps>=1||Progress>=1.0001||Signal>0&&left<=Signal)Release(false);
        if(elapsed>=Math.Max(90000,45000+Length*3600/Math.Min(Math.Min(Cruise,80),Math.Min(entry,pack))*2.25))Release();
    }
    // Same staggered pattern as the local RollingStart guide: 9 m free
    // gap + 5 m car length, with a half-row offset in the second file.
    public const double Row=14;
    public double Align(int index,double car){
        if(Free||car>=1)return 0;
        if(Short&&PairedGrid)return 1;
        if(Phase<2)return 0;
        double zone=Math.Min(gather-Remaining,Length*(car-(daytona?.729:0)));
        double start=Math.Min(30,index*1.25);
        return Blend((zone-start)/(145-start));
    }
    public bool PairedGrid {get;set;}
    public double Close=>Short&&PairedGrid?1:Phase<2?0:Blend((gather-Remaining-125)/Math.Max(100,gather*.56));
    public double Interval(double align)=>Spacing+(Row*.5-Spacing)*Close*align;
    internal void SetReference(double value){Pace=value;}
    public double GapTarget(int index,double leader,double car,double front=-99,bool paired=false){
        if(Released){
            if(Free||car>=1)return double.PositiveInfinity;
            // Light is green. Ramp the ceiling over each car's run to the
            // line, never change its actual acceleration, power or position.
            double run=Math.Clamp(1-(1-car)*Length/Math.Max(1,Signal),0,1);
            return Math.Sqrt(greenSpeed*greenSpeed+(line*line-greenSpeed*greenSpeed)*run);
        }
        double interval=Interval(Align(index,car));
        double desired=paired?interval*2:Spacing;
        double delta=(leader-car)*Length-index*interval;
        double headroom=Phase>=2?29:Legacy?16:24;
        if(delta>24)headroom+=Math.Min(32,(delta-24)*.42);
        double cap=index==0?Pace:Pace+Math.Clamp(delta*(Legacy?1.2:.68),-Pace*(Legacy?.70:.32),headroom);
        if(index!=0&&front>car){
            double gap=(front-car)*Length;
            // A side-by-side pair can swap its spline order. Negative signed
            // gaps are never grounds for braking; actual obstacles remain under
            // the native collision and following controller.
            if(gap<desired)cap=Math.Min(cap,Math.Max(Pace*.76,Pace+(gap-desired)*2.1));
            else if(!Legacy)cap=Math.Min(cap,Pace+5+1.35*(gap-desired));
        }
        if(daytona&&!Legacy){
            double bend=Blend((car-.115)/.035)*Blend((.215-car)/.028);
            cap=Math.Min(cap,Mix(232,105,bend));
            double stop=Blend((car-.588)/.057)*Blend((.732-car)/.028);
            cap=Math.Min(cap,Mix(232,125,stop));
        }
        // No backward step in the head car's acceleration at GREEN. A row
        // farther back should not be faster than the next row on release.
        if(Stage==5&&delta<25)cap=Math.Min(cap,Pace+Math.Clamp((Remaining-Signal)*.18,0,24));
        return Math.Clamp(cap,10,Legacy?Math.Min(165,Cruise+12):232);
    }
}
public sealed class Formation(ACServer server,EntryCarManager manager,SessionManager sessions,
    CSPServerScriptProvider scripts,WeatherManager weather,ACServerConfiguration config):IHostedService {
    readonly Dictionary<AiState,float> originals=new();
    readonly Dictionary<AiState,long> passAfter=new();
    static readonly System.Reflection.FieldInfo cooldown=typeof(AiState).GetField("_passCooldownUntil",
        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
        ??throw new MissingFieldException("Unsupported AI pass timer");
    readonly List<AiState> scratch=new();
    readonly double[] prev=new double[256],positions=new double[256];
    readonly bool[] seen=new bool[256],current=new bool[256];
    SessionState? session;
    byte[] order=Array.Empty<byte>();
    Pacer pacer=null!;
    byte gridId;
    int cruise,meters,lastPhase=-1,mode,roll,pack,line,zone,lastStage=-1;
    bool daytona;
    Pacer NewPacer()=>new Pacer(cruise,meters,mode,roll,pack,line,zone,daytona);
    long lastNotice=-5000,lastTick=-1000,greenAt;
    string sessionKey="";
    static string StateFile=>Path.Combine(AppContext.BaseDirectory,"formation-662.state");
    static string GoFile=>Path.Combine(AppContext.BaseDirectory,"formation-662.go");
    long checkGo;
    void Publish(int phase){
        try{File.WriteAllText(StateFile,sessionKey+"|"+phase);}
        catch(IOException){ /* the automatic flag is independent of the optional host control */ }
        catch(UnauthorizedAccessException){}
    }
    bool HostGreen(long now){
        if(now<checkGo)return false;checkGo=now+250;
        try{return File.Exists(GoFile)&&File.ReadAllText(GoFile)==sessionKey;}
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    SessionState? failedSession,pending;
    byte[]? candidate;
    long pendingSince;
    bool done;
    // SessionManager exposes CurrentSession before it has populated Grid.
    // NJFixedGrid may reorder it during SessionChanged. Wait for two matching
    // snapshots on separate ticks before arming the new start.
    bool GridReady(SessionState state,long now){
        if(!ReferenceEquals(pending,state)){
            if(session!=null){Restore();Publish(4);session=null;}
            pending=state;pendingSince=now;candidate=null;
            NJAttack.Attack.FormationActive=true;
            Log.Information("[Formation] waiting for stable race grid");
            return false;
        }
        if(now-pendingSince<100)return false;
        byte[]? slots=null;
        try{
            var grid=state.Grid;
            if(grid!=null)slots=grid.Where(c=>c!=null&&!c.IsSpectator).Select(c=>c.SessionId).ToArray();
        }catch(InvalidOperationException){candidate=null;return false;}
        var available=manager.EntryCars.Where(c=>!c.IsSpectator).Select(c=>c.SessionId).ToArray();
        bool missing=slots==null||slots.Length==0||slots.Length!=available.Length||
            slots.Distinct().Count()!=slots.Length||slots.Except(available).Any();
        if(missing){
            candidate=null;
            if(now-pendingSince<2500||available.Length==0||state.SessionTimeMilliseconds< -2000)return false;
            slots=available;
            Log.Warning("[Formation] missing grid at countdown end, using configured slots");
        }else if(candidate==null||!candidate.SequenceEqual(slots!)){
            candidate=slots;return false;
        }
        if(!ReferenceEquals(state,sessions.CurrentSession))return false;
        Begin(state,slots!);
        pending=null;candidate=null;
        return true;
    }
    // Public speed properties have non-public setters in this server build.
    // Bind once, and fail at startup on a version mismatch. Never modify human controls.
    static Action<AiState,float> Setter(string name)=>typeof(AiState).GetProperty(name)!
        .GetSetMethod(true)!.CreateDelegate<Action<AiState,float>>();
    static readonly Action<AiState,float> initial=Setter("InitialMaxSpeed"),
        ceiling=Setter("MaxSpeed"),target=Setter("TargetSpeed");
    public Task StartAsync(CancellationToken ct){
        string path=Path.Combine(AppContext.BaseDirectory,"formation-662.txt");
        var fields=File.ReadAllText(path).Trim().Split('|');
        if(fields.Length!=12||fields[0]!=config.Server.Track.Split('/').Last())throw new InvalidDataException("Formation setting does not match selected track");
        var split=fields[3].Split(':');
        shortMode=split[0]=="2";
        if(shortMode){
            if(split.Length!=3||!int.TryParse(split[1],out sector)||sector<2||sector>65
               ||!int.TryParse(split[2],out int unit)||unit<10000||unit>=990000)
                throw new InvalidDataException("Invalid timing gate");
            startFraction=unit*.000001f;
        }
        cruise=int.Parse(fields[1],CultureInfo.InvariantCulture);
        meters=int.Parse(fields[2],CultureInfo.InvariantCulture);
        mode=int.Parse(fields[5],CultureInfo.InvariantCulture);roll=int.Parse(fields[6],CultureInfo.InvariantCulture);
        pack=int.Parse(fields[7],CultureInfo.InvariantCulture);line=int.Parse(fields[8],CultureInfo.InvariantCulture);
        zone=int.Parse(fields[9],CultureInfo.InvariantCulture);
        bankRoute=Banking.MatchesCourse();
        daytona=fields[0]=="rt_daytona"&&fields[11]=="layout_imsa_2026";
        pacer=NewPacer();pacer.Short=shortMode;pacer.PairedGrid=shortMode&&meters*(1-startFraction)<=Math.Min(1250,meters*.26)&&(!daytona||startFraction>=.729f);lastStage=-1;
        _=initial.Method;
        _=Notice.PacketType;
        scripts.AddScript(Hud,"formation-671.lua");
        server.Update+=Update;
        Log.Information("[Formation] host enabled. Cruise {Cruise} km/h, {Meters} m, local {Zone} {Time}",cruise,meters,weather.CurrentDateTime.Zone.Id,weather.CurrentDateTime.ToString());
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken ct){server.Update-=Update;Restore();Publish(4);return Task.CompletedTask;}
    void Restore(){
        foreach(var pair in originals){
            initial(pair.Key,pair.Value);ceiling(pair.Key,pair.Value);
        }
        foreach(var entry in passAfter)cooldown.SetValue(entry.Key,entry.Value);
        passAfter.Clear();originals.Clear();steering.Clear();
    }
    void Begin(SessionState state,byte[] grid){
        NJAttack.Attack.FormationActive=true;Restore();session=state;sessionKey=Guid.NewGuid().ToString("N");checkGo=0;
        order=grid;pole=0;shortReady=false;plan=null;retry=0;originalGrid.Clear();
        Array.Clear(seen);Array.Clear(positions);Array.Clear(prev);
        gridId=unchecked((byte)(gridId+1));
        lastPhase=-1;lastNotice=-5000;done=false;greenAt=0;reference=peakGap=0;
        feedbackAt=0;Array.Clear(parkedSince);
        pacer=NewPacer();pacer.Short=shortMode;pacer.PairedGrid=shortMode&&meters*(1-startFraction)<=Math.Min(1250,meters*.26)&&(!daytona||startFraction>=.729f);lastStage=-1;
        Log.Information("[Formation] new grid, {Count} cars, short mode {Short}",order.Length,shortMode);
    }
    // Only steer the pursuit line. Native contact avoidance, steering limits,
    // brakes and tyre dynamics remain active. Never relocate the car.
    const System.Reflection.BindingFlags Private=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    static readonly System.Reflection.FieldInfo lane=typeof(AiState).GetField("_lateralOffsetMeters",Private)!,
        demand=typeof(AiState).GetField("_targetLateralOffsetMeters",Private)!,
        splineField=typeof(AiState).GetField("_spline",Private)!;
    int pole;
    int Side(int i)=>((i&1)==0?1:-1)*(pole==0?1:pole);
    void LockPole(){
        if(pole!=0)return;
        // Prefer the lateral separation of a whole grid pair. Each authored
        // fast line can run off-centre, so a single offset can be misleading.
        for(int j=0;j+1<order.Length;j+=2){
            var one=manager.EntryCars[order[j]].GetRaceAiStateSnapshot();
            var two=manager.EntryCars[order[j+1]].GetRaceAiStateSnapshot();
            if(one==null||two==null)continue;
            float d=one.Value.LateralOffsetMeters-two.Value.LateralOffsetMeters;
            if(Math.Abs(d)<1.4f)continue;
            pole=Math.Sign(d);return;
        }
    }
    sealed class LaneInput {
        internal float target,rate;
        internal long time;
    }
    readonly Dictionary<AiState,LaneInput> steering=new();
    void Arrange(AiState ai,int side,double align){
        if(align<=0||ai.IsOvertaking||ai.CurrentSpeed<3){steering.Remove(ai);return;}
        var spline=(AssettoServer.Server.Ai.Splines.AiSpline)splineField.GetValue(ai)!;
        ref readonly var point=ref spline.Points[ai.CurrentSplinePointId];
        float l=point.SideLeft,r=point.SideRight,width=l+r;
        if(!float.IsFinite(width)||l<0||r<0||width<6.6f){steering.Remove(ai);return;}
        float spread=bankRoute?Math.Clamp(width*.2f,1.6f,2.1f):Math.Clamp(width*.24f,1.6f,2.55f);
        float aim=Math.Clamp((r-l)*.5f+side*spread,1.55f-l,r-1.55f)*(float)align;
        long now=sessions.ServerTimeMilliseconds;
        if(!steering.TryGetValue(ai,out var input)||now-input.time>250)
            steering[ai]=input=new LaneInput{target=(float)lane.GetValue(ai)!,time=now-50};
        // Move only the steering preview, with a bounded lateral speed and
        // acceleration. Keep room to brake and let the native solver follow it.
        float dt=Math.Clamp((now-input.time)*.001f,.01f,.1f);
        input.time=now;
        float residual=aim-input.target;
        float desired=Math.Clamp(4*residual,-2.4f,2.4f);
        input.rate+=Math.Clamp(desired-input.rate,-dt*4.5f,dt*4.5f);
        float lead=Math.Clamp(ai.CurrentSpeed*.042f,.6f,1.6f);
        float next=Math.Clamp(input.target+input.rate*dt,ai.PhysicalLateralOffsetMeters-lead,ai.PhysicalLateralOffsetMeters+lead);
        input.target=Math.Clamp(next,1.45f-l,r-1.45f);
        demand.SetValue(ai,input.target);
        lane.SetValue(ai,input.target);
    }
    // Short rolling start. Plan the entire grid before moving a single car.
    // Only issue the game's native grid packet during the stationary countdown.
    sealed record Place(int Point,RaceGridPose Pose,Vector3 Forward,AiState? Bot);
    bool shortMode,shortReady,bankRoute;
    int sector;float startFraction;
    Place[]? plan;
    long retry;
    readonly Dictionary<byte,(Vector3 Pos,Vector3 Dir)> originalGrid=new();
    static readonly System.Reflection.FieldInfo raceLayout=typeof(AiState).GetField("_raceLayout",Private)!,
        world=typeof(AiState).GetField("_racePhysicsWorld",Private)!;
    static readonly System.Reflection.MethodInfo ground=typeof(RaceBotPhysicsWorld).GetMethod("TryGetTrackSurface",Private)!;
    Place[] ShortPlan(){
        var bots=new AiState?[order.Length];
        for(int i=0;i<order.Length;i++){
            var car=manager.EntryCars[order[i]];
            if(!car.AiControlled)continue;
            scratch.Clear();car.GetInitializedStates(scratch);
            bots[i]=scratch.FirstOrDefault()??throw new InvalidDataException("Grid is not ready");
        }
        var seed=bots.FirstOrDefault(x=>x!=null)??throw new InvalidDataException("Missing surface reference");
        var track=(AssettoServer.Server.Ai.Splines.AiSpline)splineField.GetValue(seed)!;
        var layout=(RaceSplineLayout)raceLayout.GetValue(seed)!;
        var physics=world.GetValue(seed);
        var point=track.Points;
        float length=layout.LengthMeters;
        int count=order.Length;
        if(layout.IsPointToPoint||Math.Abs(length-meters)>meters*.12f||length<850)throw new InvalidDataException("Invalid short route");
        float head=startFraction*length;
        bool early=length-head>Math.Min(1250,length*.26f)||daytona&&startFraction<.729f;
        float spacing=early?(bankRoute?16:12):7;
        if(head-spacing*(count-1)<length*.16f||length-head<Math.Max(200,pacer.Signal+75))
            throw new InvalidDataException("Grid too close to timing line");
        var grid=new Place[count];
        int j=layout.Route.Count-1;
        for(int i=0;i<count;i++){
            float wanted=head-spacing*i;
            while(j>0&&layout.DistanceFromStart(layout.Route[j],0,point)>wanted)j--;
            if(j<1||j+1>=layout.Route.Count)throw new InvalidDataException("Missing grid spline");
            int id=layout.Route[j];
            var p=point[id];
            var heading=Vector3.Normalize(point[layout.Route[j+1]].Position-point[layout.Route[j-1]].Position);
            var across=Vector3.Normalize(Vector3.Cross(Vector3.UnitY,heading));
            float w=p.SideLeft+p.SideRight;
            if(!float.IsFinite(w)||w<(early?3.6f:6.6f)||p.SideLeft<0||p.SideRight<0)throw new InvalidDataException("Narrow grid");
            float shift=early?Math.Clamp(0,1.45f-p.SideLeft,p.SideRight-1.45f):
                (p.SideRight-p.SideLeft)*.5f+Side(i)*(bankRoute?Math.Clamp(w*.2f,1.6f,2.1f):Math.Clamp(w*.24f,1.6f,2.55f));
            var pos=p.Position+heading*(wanted-layout.DistanceFromStart(id,0,point))+across*shift;
            object[] hit={pos,0f,Vector3.Zero,true};
            if(!(bool)ground.Invoke(physics,hit)!||!float.IsFinite(pos.LengthSquared()))throw new InvalidDataException("No drivable surface");
            pos.Y=(float)hit[1];
            var up=(Vector3)hit[2];
            if(!float.IsFinite(pos.Y)||up.Y<.84f||Math.Abs(pos.Y-p.Position.Y)>1.9f)throw new InvalidDataException("Invalid spawn height");
            var right=Vector3.Normalize(Vector3.Cross(up,heading));
            var fwd=Vector3.Normalize(Vector3.Cross(right,up));
            var q=Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateWorld(Vector3.Zero,-fwd,up));
            if(!float.IsFinite(q.LengthSquared()))throw new InvalidDataException("Undefined start orientation");
            for(int k=0;k<i;k++)if(Vector3.Distance(grid[k].Pose.Position,pos)<5.8f)throw new InvalidDataException("Grid overlap");
            grid[i]=new Place(id,new RaceGridPose(pos,Quaternion.Normalize(q)),fwd,bots[i]);
        }
        return grid;
    }
    void CancelShort(string reason){
        foreach(var pair in originalGrid){
            var car=manager.EntryCars[pair.Key];
            if(car.Client?.HasSentFirstUpdate==true&&car.Status.Velocity.Length()<1.5f)
                car.Client.SendTeleportCarPacket(pair.Value.Pos,pair.Value.Dir);
        }
        originalGrid.Clear();pacer.Release();Restore();done=true;Publish(4);
        NJAttack.Attack.FormationActive=false;
        Log.Warning("[Formation] Short start cancelled, standing grid: {Reason}",reason);
        manager.BroadcastChat("Short start unavailable - standing start, no formation lap.");
    }
    bool PrepareShort(long now,long elapsed){
        if(shortReady)return true;
        if(elapsed< -9500)return false;
        if(elapsed> -1300){CancelShort("unconfirmed grid");return false;}
        if(now<retry)return false;
        retry=now+400;
        try{
            plan??=ShortPlan();
            bool confirmed=true;
            for(int i=0;i<order.Length;i++){
                if(plan[i].Bot!=null)continue;
                var car=manager.EntryCars[order[i]];
                if(car.Client?.HasSentFirstUpdate!=true){confirmed=false;continue;}
                var pos=car.Status.Position;
                if(Vector3.Distance(pos,plan[i].Pose.Position)<4)continue;
                confirmed=false;
                if(car.Status.Velocity.Length()>1.5f||pos.LengthSquared()<.01f)continue;
                var dir=-Vector3.Transform(Vector3.UnitZ,Quaternion.CreateFromYawPitchRoll(-car.Status.Rotation.X,-car.Status.Rotation.Y,-car.Status.Rotation.Z));
                originalGrid.TryAdd(order[i],(pos,dir));
                car.Client.SendTeleportCarPacket(plan[i].Pose.Position,-plan[i].Forward);
            }
            if(!confirmed)return false;
            // Recheck the whole grid before committing the AI side.
            // A late human may have disconnected or changed cars meanwhile.
            for(int i=0;i<order.Length;i++){
                var c=manager.EntryCars[order[i]];
                if(plan[i].Bot==null){
                    if(c.Client?.HasSentFirstUpdate!=true||c.Status.Velocity.Length()>1.5f||
                        !(Vector3.Distance(c.Status.Position,plan[i].Pose.Position)<4))return false;
                }else if(!c.AiControlled||!plan[i].Bot!.Initialized)return false;
            }
            foreach(var spot in plan){
                if(spot.Bot is not {} bot)continue;
                bot.Teleport(spot.Point,spot.Pose);
                // These single-file cars start directly on the racing line, not
                // in straight grid boxes. Follow the bend from the first metre.
                if(!pacer.PairedGrid){
                    typeof(AiState).GetField("_gridPathBlendStarted",Private)?.SetValue(bot,true);
                    typeof(AiState).GetField("_gridPathBlend",Private)?.SetValue(bot,1f);
                }
            }
            Array.Clear(seen);shortReady=true;
            Log.Information("[Formation] verified sector {Sector} start, {Count} cars from point {Point}",sector,plan.Length,plan[0].Point);
            manager.BroadcastChat("Sector formation: follow the HUD. Form two files in the last zone.");
            return true;
        }catch(Exception ex){
            Log.Warning(ex,"[Formation] cannot build short grid");
            CancelShort(ex.Message);return false;
        }
    }
    readonly double[] livePositions=new double[256];
    readonly long[] parkedSince=new long[256];
    double reference,peakGap;
    long feedbackAt;
    void MonitorPack(double lead,long now,long elapsed){
        if(pacer.Phase==0||feedbackAt<0)return;
        // A single wide gap and an accordion of slightly long gaps both
        // matter. Use actual order, not the original row or the slowest speed.
        // Ignore stopped/disconnected slots in the feedback, never in physics.
        int n=0,valid=0;
        foreach(byte slot in order){
            if(!current[slot]||lead-positions[slot]>.55)continue;
            var c=manager.EntryCars[slot];
            double v=c.AiControlled?c.GetRaceAiStateSnapshot()?.CurrentSpeed??0:c.Status.Velocity.Length();
            if(v>1.5)parkedSince[slot]=0;
            else if(parkedSince[slot]==0)parkedSince[slot]=now;
            if(parkedSince[slot]>0&&now-parkedSince[slot]>(c.AiControlled?6500:4000))continue;
            if(!c.AiControlled&&elapsed>4500&&lead-positions[slot]>.08)continue;
            livePositions[n++]=positions[slot];
            if(c.AiControlled)valid++;
        }
        Array.Sort(livePositions,0,n);
        double widest=0;
        for(int j=1;j<n;j++)widest=Math.Max(widest,(livePositions[j]-livePositions[j-1])*meters);
        double span=n>1?(livePositions[n-1]-livePositions[0])*meters:0;
        peakGap=Math.Max(peakGap,widest);
        if(pacer.Released){
            Log.Information("[Formation] at GREEN: moving {Count} ({AI} AI), widest {Gap:F1} m, span {Span:F1} m",n,valid,widest,span);
            feedbackAt=-1;return;
        }
        double interval=pacer.Interval(pacer.Align(0,lead));
        double excess=Math.Max(0,span-(n-1)*(interval+.85)-9);
        double strain=Math.Clamp(Math.Max((widest-interval-8)/33,excess/90),0,1);
        // Let the head back off early. Never change power, grip, steering
        // authority or the flag location. Ease back up before the signal.
        double approach=Math.Clamp((pacer.Remaining-pacer.Signal-80)/270,0,1);
        // On long formation laps a stable single file can be longer than
        // its final two rows. Save strong compression for an actual split
        // or the approach to the grid, not every metre of the cruise.
        if(!pacer.Short){
            double approachZone=Math.Clamp((pacer.Remaining-Math.Min(1450,meters*.29))/600,0,1);
            double cruiseStrain=Math.Clamp(Math.Max((widest-27)/48,(excess-145)/120),0,1);
            strain+=(cruiseStrain-strain)*approachZone;
            if(pacer.Stage!=5)approach=Math.Clamp((pacer.Remaining-pacer.Signal-50)/162,0,1);
        }
        double wanted=pacer.Pace*(1-.56*strain*approach);
        wanted=Math.Max(Math.Min(pacer.Pace,31),wanted);
        double dt=Math.Clamp((now-feedbackAt)*.001,0,.2);
        if(feedbackAt==0)reference=wanted;
        double rise=pacer.Stage==5?9.5:5.8;
        reference+=Math.Clamp(wanted-reference,-dt*7,dt*rise);
        feedbackAt=now;pacer.SetReference(reference);
    }
    double CornerQueue(AiState ai,double limit,double progress){
        var route=GridRelease.Spline(ai).Points;
        int point=ai.CurrentSplinePointId;
        float look=0,tight=0;
        for(int k=0;k<96&&look<100;){
            if((uint)point>=route.Length)break;
            float radius=DriverGuide.Curve(route,point,15);
            if(radius>3&&radius<66){
                float weight=Math.Clamp((66-radius)/28,0,1)*Math.Clamp((100-look)/46,0,1);
                tight=Math.Max(tight,weight);
            }
            float next=look+12;
            do{
                if((uint)point>=route.Length)return limit;
                ref readonly var p=ref route[point];
                if(!(p.Length>0)||p.JunctionStartId>=0)return limit;
                look+=p.Length;point=p.NextId;k++;
            }while(look<next&&k<96);
        }
        if(tight<=0)return limit;
        // Keep both lanes where there is space but leave a real staggered
        // gap even to the adjacent file under braking. Use metres on the
        // route rather than the chord through a hairpin.
        double nearest=50,front=0;
        foreach(byte slot in order){
            if(!current[slot]||slot==ai.EntryCar.SessionId)continue;
            double d=(positions[slot]-progress)*meters;
            if(d<=.5||d>=nearest)continue;
            var other=manager.EntryCars[slot];
            front=other.AiControlled?other.GetRaceAiStateSnapshot()?.CurrentSpeed??0:other.Status.Velocity.Length();
            nearest=d;
        }
        if(nearest<50){
            double space=nearest-7.7-.14*ai.CurrentSpeed;
            double v=Math.Max(3,front+.73*space);
            limit=Math.Min(limit,Math.Max(12,v*3.6+65*(1-tight)));
        }
        return limit;
    }
    double? Distance(EntryCar car){
        if(car.AiControlled)return car.GetRaceAiStateSnapshot()?.LapProgress;
        if(car.Client?.HasSentFirstUpdate!=true)return null;
        return car.Status.NormalizedPosition;
    }
    void Update(ACServer source,EventArgs args){
        var active=sessions.CurrentSession;
        if(active==null||ReferenceEquals(active,failedSession))return;
        try{Tick(active);}
        catch(Exception ex){
            failedSession=active;NJAttack.Attack.FormationActive=false;Restore();Publish(4);Log.Error(ex,"[Formation] control released for current session");
            manager.BroadcastChat("Formation unavailable - GREEN / free to race.");
        }
    }
    void Tick(SessionState state){
        if(state.Configuration.Type!=SessionType.Race){
            if(session!=null){Restore();Publish(4);session=null;done=false;}
            pending=null;candidate=null;NJAttack.Attack.FormationActive=false;return;
        }
        long now=sessions.ServerTimeMilliseconds;
        if(now-lastTick<50)return;
        lastTick=now;
        // A real restart creates a new SessionState. Time changes, new laps, joins and
        // countdown corrections in an existing race must never arm formation again.
        if(!ReferenceEquals(session,state)&&!GridReady(state,now))return;
        if(done||order.Length==0)return;
        long elapsed=state.SessionTimeMilliseconds;
        if(state.IsStoppedByRaceControl)return;
        if(elapsed<1200&&!shortReady)LockPole();
        if(shortMode&&!PrepareShort(now,elapsed))return;
        Array.Clear(current);
        double far=-1;
        for(int i=0;i<order.Length;i++){
            byte id=order[i];var car=manager.EntryCars[id];
            double? sample=Distance(car);
            if(sample is not double u||!double.IsFinite(u)||u<0||u>1)continue;
            if(!seen[id]||elapsed<0){
                positions[id]=u>.5&&!shortReady?u-1:u;seen[id]=true;
            }else{
                double delta=u-prev[id];delta-=Math.Round(delta);
                // A teleport or pit reset must never produce a spurious green flag.
                if(Math.Abs(delta)*meters<=Math.Max(25,meters*.002))positions[id]+=delta;
            }
            prev[id]=u;current[id]=true;
            if(seen[id])far=Math.Max(far,positions[id]);
        }
        pacer.Step(elapsed,far,state.LeaderLapCount);
        if(!pacer.Released&&elapsed>=0&&HostGreen(now)){
            pacer.Release();Log.Information("[Formation] host requested GREEN");
        }
        int phase=pacer.Phase;
        MonitorPack(far,now,elapsed);
        if(phase==4&&lastPhase!=phase){
            float leaderKph=0;double frontProgress=double.NegativeInfinity;
            foreach(var slot in order){
                if(!current[slot]||positions[slot]<=frontProgress)continue;
                var frontCar=manager.EntryCars[slot];
                frontProgress=positions[slot];
                leaderKph=(frontCar.AiControlled?frontCar.GetRaceAiStateSnapshot()?.CurrentSpeed??0:frontCar.Status.Velocity.Length())*3.6f;
            }
            Log.Information("[Formation] maximum pack gap {Gap:F1} m, leader {Lead:F1} km/h at green",peakGap,leaderKph);
        }
        if(pacer.Released&&greenAt==0){greenAt=now;if(pacer.Free)Restore();}
        if(greenAt!=0&&now-greenAt>5500&&
           (pacer.Free||now-greenAt>=32000||order.All(id=>!current[id]||positions[id]>=1))){
            Restore();NJAttack.Attack.FormationActive=false;done=true;return;
        }
        if(lastStage!=pacer.Stage&&phase>0){
            lastStage=pacer.Stage;
            Log.Information("[Formation] stage {Stage} at {Distance:F0} m to line, reference {Speed:F0} km/h",lastStage,pacer.Remaining,pacer.Pace);
        }
        bool notice=lastPhase!=phase||now-lastNotice>=(phase==0?500:phase==4?350:150);
        if(phase!=lastPhase){
            Publish(phase);
            manager.BroadcastChat(phase switch {
                0=>shortReady?"Short formation: no passing until GREEN.":"Rolling start: one formation lap after lights out.",
                1=>"Formation: follow the changing target speed. No overtaking.",
                2=>"Staggered double file: follow your HUD lane and gap.",
                3=>"Stay in your lane. Wait for GREEN.",
                _=>pacer.Free?"GREEN - race now!":"GREEN - accelerate, hold position until crossing the start line."
            });
            Log.Information("[Formation] phase {Phase} after {Seconds}s; leader {Progress:F3}, laps {Laps}",phase,elapsed/1000,pacer.Progress,state.LeaderLapCount);
            lastPhase=phase;
        }
        for(int i=0;i<order.Length;i++){
            byte id=order[i];var car=manager.EntryCars[id];
            double lead=far;
            double align=current[id]?pacer.Align(i,positions[id]):0;
            bool paired=align>.8;
            int step=paired?2:1;
            int prior=i-step;
            while(prior>=0&&!current[order[prior]])prior-=step;
            if(prior<0)prior=-1;
            double front=prior<0?-99:positions[order[prior]];
            ushort gap=ushort.MaxValue;
            if(current[id]&&prior>=0){
                double m=(front-positions[id])*meters;
                if(m< -1)gap=65534;
                else if(m<6553.3)gap=(ushort)Math.Clamp((int)Math.Round(10*m),0,65533);
            }
            double actualFront=front;
            if(!pacer.Released&&current[id]&&car.AiControlled){
                // Solve the speed against the nearest real predecessor, even
                // when the row behind has slipped half a car length ahead.
                actualFront=-99;
                for(int k=0;k<order.Length;k++){
                    var other=order[k];
                    if(other==id||!current[other]||positions[other]<=positions[id])continue;
                    if(paired&&((k^i)&1)!=0)continue;
                    if(actualFront< -2||positions[other]<actualFront)actualFront=positions[other];
                }
            }
            double speed=seen[id]?pacer.GapTarget(i,lead,positions[id],actualFront,paired):pacer.Pace;
            bool released=pacer.Released&&(pacer.Free||!current[id]||positions[id]>=1);
            if(car.AiControlled){
                scratch.Clear();car.GetInitializedStates(scratch);
                foreach(var ai in scratch){
                    if(released){
                        if(originals.Remove(ai,out float saved)){initial(ai,saved);ceiling(ai,saved);}
                        if(passAfter.Remove(ai,out long timer))cooldown.SetValue(ai,timer);
                        continue;
                    }
                    if(ai.InitialMaxSpeed<=0||!double.IsFinite(speed))continue;
                    if(!originals.TryGetValue(ai,out float normal))originals[ai]=normal=ai.InitialMaxSpeed;
                    // Suppress voluntary passes only. Keep the native stopped-obstacle path active.
                    if(!passAfter.ContainsKey(ai))passAfter[ai]=(long)cooldown.GetValue(ai)!;
                    cooldown.SetValue(ai,now+500L);
                    if(align>0){
                        speed=CornerQueue(ai,speed,positions[id]);
                        Arrange(ai,Side(i),align);
                    }
                    float cap=Math.Min(normal,(float)(speed/3.6));
                    initial(ai,cap);ceiling(ai,cap);
                    if(ai.TargetSpeed>cap)target(ai,cap);
                }
            }else if(notice&&car.Client is {} driver){
                double progress=pacer.Released?1:Math.Clamp(pacer.Progress,0,1);
                if(pacer.Released&&now-greenAt>5500)continue;
                try{driver.SendPacket(new Notice{
                    Sector=(byte)(shortMode?sector:0),Lane=align>.05?(byte)(Side(i)>0?1:2):(byte)0,
                    Stage=pacer.Stage,Spacing=(byte)Math.Min(255,Math.Round((paired?pacer.Interval(align)*2:pacer.Spacing)*10)),Crossed=(byte)(released?1:0),
                    Grid=gridId,Remaining=(uint)Math.Ceiling((1-progress)*meters),Progress=(byte)Math.Floor(progress*100),
                    Gap=gap,Ahead=(byte)(prior+1),Phase=(byte)phase,Pace=(byte)Math.Round(pacer.Pace),
                    Slot=(byte)(i+1),Speed=released||!double.IsFinite(speed)?(byte)0:(byte)Math.Clamp(Math.Round(speed),0,250)
                });}catch(Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException){
                    Log.Debug("[Formation] missed notice for disconnected slot {Slot}",id);
                }
            }
        }
        if(notice)lastNotice=now;
    }

    // Server-provided display only. Offline Rolling Start remains disabled online.
    const string Hud="""
-- AC Multiplayer AI | online rolling start. Layout inspired by the local
-- Rolling Start 1.2.0 guide and LED strip. Commands and pace remain server-only.
local floor,min,max=math.floor,math.min,math.max
local function clamp(n,lo,hi) return min(hi,max(lo,n)) end
local function round(n) return floor(n+0.5) end
local function preferences()
  local prefs={guideX=-1,guideY=-1,lampsX=-1,lampsY=-1}
  local ok,store=pcall(function() return ac.storage(prefs,'acmai.hud.1.') end)
  return ok and store or prefs
end
local settings=preferences()
local function widget(name,w,h)
  return {id='ACMAI.'..name,key=name,w=w,h=h,pos=vec2(0,0),size=vec2(w,h),
          nx=settings[name..'X'] or -1,ny=settings[name..'Y'] or -1}
end
local guide,lamps=widget('guide',458,88),widget('lamps',316,76)
local packet,expiry,greenAt,preview,hidden=nil,0,nil,false,true
local function deselect()
  guide.drag=false
  lamps.drag=false
  preview=false
end
ac.OnlineEvent({
  ac.StructItem.key('ACMAI_Formation_671'),
  sector=ac.StructItem.byte(), lane=ac.StructItem.byte(), stage=ac.StructItem.byte(), spacing=ac.StructItem.byte(), crossed=ac.StructItem.byte(),
  remaining=ac.StructItem.uint32(), gap=ac.StructItem.uint16(),
  progress=ac.StructItem.byte(), grid=ac.StructItem.byte(), ahead=ac.StructItem.byte(),
  phase=ac.StructItem.byte(), pace=ac.StructItem.byte(), slot=ac.StructItem.byte(), speed=ac.StructItem.byte()
},function(sender,m)
  if sender~=nil or m.phase>4 or m.slot==0 then return end
  local now=ui.time()
  if not packet or m.grid~=packet.grid then
    greenAt=nil
    deselect()
  elseif greenAt and m.phase~=4 then return end
  if m.phase==4 and not greenAt then greenAt=now end
  packet={sector=m.sector or 0,lane=m.lane or 0,stage=m.stage,spacing=m.spacing,crossed=m.crossed,phase=m.phase,slot=m.slot,ahead=m.ahead,pace=m.pace,speed=m.speed,
          gap=m.gap,remaining=m.remaining,progress=m.progress,grid=m.grid}
  expiry=now+1.8
  hidden=false
end)

local white=rgbm(0.97,0.985,1,1)
local muted=rgbm(0.77,0.82,0.88,1)
local amber=rgbm(1,0.77,0.28,1)
local mint=rgbm(0.36,1,0.69,1)
local red=rgbm(1,0.43,0.34,1)
local edge=rgbm(0.53,0.63,0.72,0.34)
local ink=rgbm(0.031,0.047,0.077,0.86)
local released=rgbm(0.012,0.107,0.08,0.89)
local rail=rgbm(0.015,0.026,0.04,0.60)
local lens=rgbm(0.026,0.052,0.060,0.98)
local glass=rgbm(0.095,0.126,0.15,1)
local halo=rgbm(0.05,1,0.42,0.15)
local bright=rgbm(0.025,0.82,0.35,1)
local shine=rgbm(0.81,1,0.87,1)
local font='Microsoft YaHei UI:@System;Weight=Bold'
local function remember(w,x,y)
  w.nx,w.ny=x,y
  -- If persistent storage is disabled, dragging still works for this connection.
  pcall(function() settings[w.key..'X']=x; settings[w.key..'Y']=y end)
end
local function place(w,screen,scale,defaultX,defaultY,paint)
  local pos,size=w.pos,w.size
  size.x,size.y=round(w.w*scale),round(w.h*scale)
  local dx,dy=max(0,screen.x-size.x),max(0,screen.y-size.y)
  if w.drag then
    local mouse=ui.mousePos()
    if mouse.x>=0 and mouse.y>=0 then
      pos.x,pos.y=clamp(round(mouse.x-w.ox),0,dx),clamp(round(mouse.y-w.oy),0,dy)
    end
    if not ui.mouseDown() then
      w.drag=false
      if pos.x~=w.startX or pos.y~=w.startY then remember(w,pos.x/max(1,dx),pos.y/max(1,dy)) end
    end
  else
    pos.x=clamp(round(w.nx>=0 and w.nx*dx or defaultX),0,dx)
    pos.y=clamp(round(w.ny>=0 and w.ny*dy or defaultY),0,dy)
  end
  ui.transparentWindow(w.id,pos,size,true,true,function()
    ui.invisibleButton('##move',size)
    local hover=ui.itemHovered()
    if hover or w.drag then ui.setMouseCursor(ui.MouseCursor.ResizeAll) end
    if hover and not w.drag then
      if ui.mouseDoubleClicked() then
        remember(w,-1,-1)
      elseif ui.mouseClicked() then
        local m=ui.mousePos()
        w.ox,w.oy=m.x-pos.x,m.y-pos.y
        w.startX,w.startY=pos.x,pos.y
        w.drag=true
      elseif w==guide and packet.phase==1 and ui.mouseClicked(ui.MouseButton.Right) then
        preview=not preview
      end
    end
    paint(scale,hover or w.drag)
    if hover and not w.drag then
      local hint='按住左键拖动  ·  双击恢复默认位置'
      if w==guide and packet.phase==1 then
        hint=hint..(preview and '  ·  右键收起灯组' or '  ·  右键预览灯组')
      end
      ui.setTooltip(hint)
    end
  end)
end

local stages={[0]='等待起步','暖胎圈','收拢车阵','等待绿旗','绿旗放行'}
local function distance(m)
  if m>=10000 then return string.format('%.1f km',m/1000) end
  return tostring(m)..' m'
end
local function describe(s,actual)
  if s.phase==4 then
    if s.crossed==1 then return '竞速','GREEN','已放行 · 允许超车','注意周围车辆',mint end
    return '跟队','GREEN','加速过线 · 保持顺位','过起点线后再超车',mint
  end
  local front=s.slot>1 and s.ahead>0
  local who=s.slot==1 and '领车' or front and ('跟 P'..s.ahead) or '待同步'
  if s.lane>0 and not front then who='列首' end
  local gap=s.gap/10
  local desired=s.spacing/10
  local meta='领车距线 '..distance(s.remaining)
  local mark=s.slot==1 and '控制节奏' or '等待前车'
  local advice=s.phase==3 and '保持顺位 · 等五灯亮绿' or '保持位置 · 禁止超车'
  local tone=white
  if front and s.gap==65534 then
    mark,advice,tone='已超前','减速 · 安全恢复顺位',red
  elseif front and s.gap<65534 then
    mark=gap<1000 and string.format('前距 %.1f m',gap) or '前距 '..distance(round(gap))
    meta=string.format('建议 %.1f m',desired)..'    '..meta
    if gap<desired-3 then advice,tone='车距过近 · 轻收油',red
    elseif gap>desired+8 then advice,tone='平稳跟上前车',amber
    elseif gap>desired+3 then advice='缓慢缩小车距' end
  elseif s.lane>0 then
    mark=s.slot==1 and '控制节奏' or '错后 7 m'
    advice='保持本列 · 等待绿旗'
  elseif s.slot>1 then
    advice='保持顺位 · 等待前车数据'
  end
  if s.stage==5 and tone==white then advice='平稳提速 · 等待绿旗' end
  if s.phase==0 then
    advice,tone=s.sector>0 and ('第 '..s.sector..' 赛段 · 灯灭跟车') or '灯灭后依次跟车',white
    meta='拖动调整位置  ·  双击复位'
  elseif actual>s.speed+6 and tone~=red then
    advice,tone='超过目标速度 · 减速',red
  end
  return who,mark,advice,meta,tone
end

local titles={[0]='驶出起点','加速巡航','准备减速','收拢车阵','等待绿旗','发车区'}
local function drawGuide(k,hover)
  local s=packet
  local green=s.phase==4
  local car=ac.getCar(0)
  local actual=round(max(0,car and car.speedKmh or 0))
  local target=s.phase==0 and 0 or s.speed
  local over=s.phase>0 and not green and actual>target+6
  local who,mark,advice,meta,tone=describe(s,actual)
  local accent=green and mint or tone==red and red or amber
  local function pt(x,y) return vec2(k*x,k*y) end
  local function label(str,size,x,y,x2,y2,col,align)
    ui.dwriteDrawTextClipped(str,size*k,pt(x,y),pt(x2,y2),align or 0,0,false,col)
  end
  local width,height=guide.w,guide.h
  ui.drawRectFilled(pt(1,1),pt(width-1,height-1),green and released or ink,10*k)
  ui.drawRect(pt(1,1),pt(width-1,height-1),hover and white or green and mint or edge,10*k,nil,k)
  ui.drawRectFilled(pt(77,13),pt(78,71),edge)
  if width>345 then ui.drawRectFilled(pt(345,13),pt(346,71),edge) end
  ui.pushDWriteFont(font)
  label('P'..s.slot,24,2,9,76,46,white)
  label(who,16,2,43,76,71,green and mint or muted)
  local lane=s.lane==1 and '左列' or '右列'
  label((s.phase==0 or green) and stages[s.phase] or s.stage==5 and (s.lane>0 and lane..'提速' or '提速待发') or s.lane>0 and (lane..'交错') or titles[s.stage] or stages[s.phase],20,90,3,194,31,accent,-1)
  label(mark,17,193,4,332,31,green and mint or tone==red and red or white,1)
  label(advice,19,90,29,336,56,tone,-1)
  label(meta,14,90,55,338,78,muted,-1)
  if width==345 then
    ui.drawRectFilled(pt(11,79),pt(334,80),edge)
    label('当前 '..actual..' km/h',17,12,80,168,107,over and red or muted)
    label(green and '加速' or '目标 '..target..' km/h',17,168,80,333,107,green and mint or over and red or white)
  elseif green then
    label('加速',25,346,9,456,47,mint)
  else
    label(tostring(target),28,346,1,456,38,over and red or white)
    label('目标 km/h',14,346,33,456,54,muted)
  end
  if width>345 then label('当前 '..actual,16,346,green and 43 or 53,456,green and 71 or 77,over and red or muted) end
  ui.popDWriteFont()
  ui.drawRectFilled(pt(11,height-7),pt(width-11,height-5),edge,k)
  if s.progress>0 then
    ui.drawRectFilled(pt(11,height-7),pt(11+(width-22)*min(s.progress,100)/100,height-5),accent,k)
  end
end

local bulbs={{0,0}}
for r=1,2 do
  for j=1,r*6 do
    local angle=math.pi*j/(3*r)
    bulbs[#bulbs+1]={math.cos(angle)*6.7*r,math.sin(angle)*6.7*r}
  end
end
local function drawLamps(k,hover)
  local elapsed=greenAt and max(0,ui.time()-greenAt) or 0
  -- One small rise on release. All five lenses stay continuously lit.
  local rise=greenAt and elapsed<0.55 and 4*math.sin(elapsed*math.pi/0.55) or 0
  local y=39-rise
  local function pt(x,v) return vec2(k*x,k*v) end
  ui.drawRectFilled(pt(2,y-29),pt(314,y+29),rail,17*k)
  ui.drawRect(pt(2,y-29),pt(314,y+29),hover and white or greenAt and mint or edge,17*k,nil,k)
  for i=0,4 do
    local x=38+60*i
    local p=pt(x,y)
    ui.drawCircleFilled(p,25*k,lens,36)
    ui.drawCircle(p,24*k,greenAt and mint or edge,36,1.5*k)
    if greenAt then
      ui.drawCircleFilled(p,(30+rise*0.65)*k,halo,36)
      ui.drawCircleFilled(p,20*k,bright,36)
      ui.drawCircle(p,20*k,mint,36,2*k)
      for j=1,#bulbs do
        local dot=bulbs[j]
        ui.drawCircleFilled(pt(x+dot[1],y+dot[2]),2.15*k,shine,10)
      end
    else
      ui.drawCircleFilled(p,19*k,glass,36)
      ui.drawCircleFilled(pt(x-6,y-8),3.8*k,edge,12)
    end
  end
end
function script.drawUI()
  if hidden then return end
  local now=ui.time()
  local age=greenAt and now-greenAt or 0
  if (not greenAt and now>expiry) or age>=5 then
    deselect()
    hidden=true
    return
  end
  if ac.getSim().isReplayActive then deselect(); return end
  local screen=ac.getUI().windowSize
  local w,h=screen.x,screen.y
  if w<320 or h<240 then return end
  -- The reference 3440x1440 virtual mirror spans x=1378..2062 and y=85..256.
  -- Leave a gutter and clear the AC message just below the mirror.
  local k=min(1.42,max(0.74,h/1440),w/510)
  local mirrorRight=w/2+max(342,0.238*h)
  local right=mirrorRight+36*k
  guide.w,guide.h=458,88
  if w-right-12<guide.w*0.74 then
    guide.w,guide.h=345,114
    right=mirrorRight+18
  end
  local cardK=min(k,(w-right-10)/guide.w)
  local top=max(166,h*0.118)-guide.h*cardK/2
  if cardK<0.72 then
    cardK=k
    right=w-guide.w*k-10
    top=max(312,h*0.22)+lamps.h*k+8
  end
  if age<4 or guide.drag or greenAt and packet.crossed==0 then
    place(guide,screen,cardK,right,top,drawGuide)
  end
  local phase=packet.phase
  if phase==0 or phase>=2 or preview or lamps.drag then
    place(lamps,screen,k,(w-lamps.w*k)/2,max(306,h*0.222),drawLamps)
  end
end
""";
}


// Per-model decisions from the local car's AI metadata and the current fast lane.
// This never reads replays, rewrites the spline or moves a car to a sampled pose.
internal sealed class DriverGuide {
    internal sealed record Inputs(float Brake,float Trail,float Aero,float Lateral,float Up,float Cut,string Drive);
    internal readonly record struct Zone(string Kind,float From,float To,float Value){
        internal bool At(float d)=>From<To?d>=From&&d<=To:d>=From||d<=To;
    }
    readonly Dictionary<string,Inputs> specs=new(StringComparer.OrdinalIgnoreCase);
    readonly List<Zone> zones=new();
    const System.Reflection.BindingFlags Flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    static readonly System.Reflection.FieldInfo? layoutField=typeof(AiState).GetField("_raceLayout",Flags);
    static readonly System.Reflection.FieldInfo? splineField=typeof(AiState).GetField("_spline",Flags);
    static readonly System.Reflection.FieldInfo? radiusField=typeof(RaceSplineLayout).GetField("_startFinishBrakingRadii",Flags);
    readonly Dictionary<(RaceSplineLayout,Inputs,float),Plan> saved=new();
    internal sealed record Plan(RaceSplineLayout Layout,float[] Demand,bool[] Caution,bool EarlyTurn);
    internal sealed class Driver {
        public AiState State=null!;
        public RaceSplineLayout Original=null!;
        public Plan Route=null!;
        public Inputs Data=null!;
        public int Gear=-1;
        internal float CutFraction;
        public float Shift,Wait,Throttle,Load,NormalBrake,Cushion,Lift;
        public bool Available,StartChecked,Bend;
        public float Lane,PreviousRun;

        internal void Reset(){Gear=-1;Shift=Wait=Load=Throttle=0;Available=false;}
        // Follow the same actual gear transition sent to the driver over the network.
        // Ignore downshifts, standing launches, grid placement and gear skips.
        internal float Pedal(float v,float dt){
            CutFraction=0;
            if(!Available||v<6||NJAttack.Attack.FormationActive){Gear=-1;Shift=Wait=0;Throttle=1;return 1;}
            int g=State.Status.Gear;
            if(Gear>=2&&g==Gear+1&&Wait<=0&&Data.Cut>.001f){
                Shift=Math.Clamp(Data.Cut,.01f,.45f);
                Wait=Shift+.12f;
            }
            Gear=g;Wait=Math.Max(0,Wait-dt);
            float demand=Data.Drive=="FWD"?.52f:Data.Drive.StartsWith("AWD",StringComparison.Ordinal)?.22f:.36f;
            float expert=Math.Clamp((State.EntryCar.RaceDifficulty-.88f)/.12f,0,1);
            float request=1-demand*Math.Clamp((Load-.48f-.16f*expert)/(.52f-.16f*expert),0,1);
            // Read the exit as load comes off instead of holding the
            // apex pedal position until the next straight.
            if(Load>.32f&&Load<.98f&&State.TargetSpeed>v+1&&Math.Abs(State.SteeringAngleRadians)<.10f)
                request+=(Data.Drive=="FWD"?.12f:.48f)*(1-request);
            request=Math.Min(request,1-Lift);
            float cut=CutFraction=Math.Clamp(Shift/dt,0,1);Shift=Math.Max(0,Shift-dt);
            Throttle=Math.Clamp(request,Throttle-dt*24,Throttle+dt*(8+5*expert));
            return Math.Clamp(Throttle*(1-cut),0,1);
        }
    }
    readonly Driver?[] slots=new Driver?[256];
    internal Driver? this[byte id]=>slots[id];
    static float Number(string s,float min,float max){
        var f=float.Parse(s,CultureInfo.InvariantCulture);
        if(!float.IsFinite(f)||f<min||f>max)throw new InvalidDataException("Invalid driving hint");
        return f;
    }
    internal static DriverGuide? Open(){
        var path=Path.Combine(AppContext.BaseDirectory,"formation-662.driver");
        var info=new FileInfo(path);
        if(!info.Exists||info.Length==0||info.Length>131072||layoutField==null||splineField==null||radiusField==null)return null;
        var guide=new DriverGuide();
        foreach(var row in File.ReadLines(path)){
            var a=row.Split('|');
            if(a.Length==9&&a[0]=="D"&&a[1].Length>0){
                guide.specs[a[1]]=new(Number(a[2],.45f,1.35f),Number(a[3],0,1.5f),Number(a[4],.2f,1.5f),
                    Number(a[5],0,3.5f),Number(a[6],0,24000),Number(a[7],0,.6f),a[8]);
            }else if(a.Length==2&&a[0]=="P"&&a[1].Length>0){
                guide.specs[a[1]]=new(.95f,1,1,0,0,0,"");
            }else if(a.Length==5&&a[0]=="H"&&guide.zones.Count<256)
                guide.zones.Add(new(a[1],Number(a[2],0,1),Number(a[3],0,1),Number(a[4],.1f,2)));
        }
        if(guide.specs.Count==0)return null;
        Log.Information("[Driver] {Count} vehicle inputs, {Zones} local track hints",guide.specs.Count,guide.zones.Count);
        return guide;
    }
    static Vector3 Sample(ReadOnlySpan<AssettoServer.Server.Ai.Splines.SplinePoint> pts,int id,int dir,float length){
        for(int n=0;n<80;n++){
            int next=dir<0?pts[id].PreviousId:pts[id].NextId;
            if((uint)next>=pts.Length)break;
            float step=pts[dir<0?next:id].Length;
            if(step<.001f)break;
            if(length<=step)return Vector3.Lerp(pts[id].Position,pts[next].Position,length/step);
            length-=step;id=next;
        }
        return pts[id].Position;
    }
    internal static float Curve(ReadOnlySpan<AssettoServer.Server.Ai.Splines.SplinePoint> pts,int id,float d){
        var c=pts[id].Position;
        var u=c-Sample(pts,id,-1,d);var w=Sample(pts,id,1,d)-c;
        var a=new Vector2(u.X,u.Z);var b=new Vector2(w.X,w.Z);
        if(a.LengthSquared()<1||b.LengthSquared()<1||Vector2.Dot(a,b)<0)return 0;
        return a.Length()*b.Length()*(a+b).Length()/Math.Max(.001f,2*Math.Abs(a.X*b.Y-a.Y*b.X));
    }
    Plan Build(AiState ai,RaceSplineLayout basis,Inputs hints,float grip){
        var spline=(AssettoServer.Server.Ai.Splines.AiSpline)splineField!.GetValue(ai)!;
        var pts=spline.Points;
        var copy=RaceSplineLayout.Create(pts,basis.Route[0]);
        if(copy.Route.Count!=basis.Route.Count||Math.Abs(copy.LengthMeters-basis.LengthMeters)>1)
            throw new InvalidDataException("Active race line differs");
        var radii=(Dictionary<int,float>)radiusField!.GetValue(copy)!;
        foreach(var kv in (Dictionary<int,float>)radiusField.GetValue(basis)!)radii[kv.Key]=kv.Value;
        float[] demand=new float[pts.Length];bool[] caution=new bool[pts.Length];
        int adjusted=0;float curveLength=0;bool early=false;
        foreach(int id in copy.Route){
            ref readonly var p=ref pts[id];
            float r=radii.GetValueOrDefault(id,p.Radius);
            if(!float.IsFinite(r)||r<3)continue;
            float pos=copy.DistanceFromStart(id,0,pts)/copy.LengthMeters;
            float speed=1,brake=1;
            foreach(var z in zones){
                if(!z.At(pos))continue;
                if(z.Kind=="HINT")speed=Math.Clamp(z.Value,.90f,1.02f);
                if(z.Kind=="BRAKEHINT")brake=Math.Clamp(z.Value,.8f,1.1f);
                caution[id]|=z.Kind=="DANGER"||z.Value<.98f;
            }
            float tight=Curve(pts,id,8),broad=Curve(pts,id,16);
            float measured=.70f*tight+.30f*broad;
            float plan=r;
            // A fast first corner less than a few seconds after launch
            // leaves little time to unwind a large starting offset.
            if(pos*copy.LengthMeters<380){
                curveLength=broad>4&&broad<250?curveLength+p.Length:0;
                if(curveLength>14)early=true;
            }
            if(tight>4&&broad>4&&r<600&&Math.Abs(p.Camber)<.25f){
                // Reject isolated radius spikes and preserve real chicanes.
                float candidate=Math.Clamp(measured,r*.84f,r*1.12f);
                plan=r+.48f*(candidate-r);
                if(tight>480&&broad>480&&r>125&&r<320)plan=Math.Min(r*1.2f,Math.Min(tight,broad));
            }
            // High-speed downforce estimates from a static profile must not
            // carry over unchanged to a hairpin. This changes only the plan.
            float tyre=hints.Lateral is >=.7f and <=2.2f?hints.Lateral:grip;
            float slow=Math.Clamp((126-r)/105,0,1);
            float mechanical=Math.Clamp(tyre/grip,.75f,1);
            float reserve=Math.Clamp((1-hints.Aero)*.10f+(1-hints.Trail)*.015f,0,.07f);
            float approach=Math.Clamp((hints.Brake-.95f)*.12f+(brake-1)*.20f,-.04f,.012f);
            float turn=Math.Clamp((260-r)/175,0,1);
            plan*=1-slow*(1-mechanical+reserve);
            plan*=1+turn*(2*approach+speed*speed-1);
            plan=Math.Clamp(plan,r*.74f,r*1.2f);
            // Verify the arc at two spatial scales before discarding a
            // pessimistic sample. Keep authored hazards and banked turns.
            if(hints.Drive!="FWD"&&!caution[id]&&r>8&&r<240&&tight>r&&broad>r&&Math.Abs(p.Camber)<.12f&&
               Math.Min(tight,broad)>.64f*Math.Max(tight,broad)){
                float supported=Math.Min(tight,broad)*.975f;
                if(supported>plan)plan+=Math.Min(.095f*r,(supported-plan)*.62f);
            }
            if(!float.IsFinite(plan))continue;
            demand[id]=1/Math.Max(1,plan*grip*9.81f);
            if(Math.Abs(plan-r)>.002f){radii[id]=plan;adjusted++;}
        }
        Log.Information("[Driver] {Model} planning {Changed}/{Count} points",ai.EntryCar.Model,adjusted,copy.Route.Count);
        Log.Information("[Driver] early bend {Early}",early);return new(copy,demand,caution,early);
    }
    // Two grid rows can remain five metres apart under braking, then
    // converge as the inside line ends. Reserve stopping distance on the
    // trailing row only. The solver's brake/tyre limits stay unchanged.
    static readonly System.Reflection.FieldInfo? merging=typeof(AiState).GetField("_gridLineMergePending",Flags);
    static readonly System.Reflection.FieldInfo? blocked=typeof(AiState).GetField("_gridLineMergeBlocked",Flags);
    static readonly System.Reflection.FieldInfo? command=typeof(AiState).GetField("_lateralOffsetMeters",Flags);
    static readonly System.Reflection.FieldInfo? wanted=typeof(AiState).GetField("_targetLateralOffsetMeters",Flags);
    // A grid can extend back into the final turn. Check the straight launch
    // against the drivable ribbon and aim inside the same lane if it bends.
    // Only steering commands are adjusted. The body still follows the solver.
    static readonly System.Reflection.FieldInfo? origin=typeof(AiState).GetField("_gridLaunchOrigin",Flags);
    static readonly System.Reflection.FieldInfo? forward=typeof(AiState).GetField("_gridLaunchForward",Flags);
    static readonly System.Reflection.FieldInfo? blend=typeof(AiState).GetField("_gridPathBlend",Flags);
    static readonly System.Reflection.FieldInfo? blending=typeof(AiState).GetField("_gridPathBlendStarted",Flags);
    static readonly System.Reflection.FieldInfo? launch=typeof(AiState).GetField("_gridLaunchDistanceMeters",Flags);
    static void FollowGrid(Driver d){
        var ai=d.State;
        if(!d.Available||ai.IsOvertaking||merging?.GetValue(ai) is not true||
           launch?.GetValue(ai) is not float gone||gone>70||gone<0||command==null||blend==null||blending==null)return;
        if(gone<1&&d.StartChecked&&d.PreviousRun>2){d.StartChecked=false;d.Bend=false;}
        d.PreviousRun=gone;
        if(d.StartChecked&&!d.Bend)return;
        if(splineField!.GetValue(ai) is not AssettoServer.Server.Ai.Splines.AiSpline spline)return;
        var pts=spline.Points;
        int id=ai.CurrentSplinePointId;
        if((uint)id>=pts.Length)return;
        ref readonly var p=ref pts[id];
        if(!d.StartChecked){
            if(gone>3||origin?.GetValue(ai) is not Vector3 start||forward?.GetValue(ai) is not Vector3 dir)return;
            d.StartChecked=true;
            float offset=ai.PhysicalLateralOffsetMeters;
            d.Lane=Math.Clamp(offset-(p.SideRight-p.SideLeft)*.5f,-3.15f,3.15f);
            float run=0;
            for(int n=0,j=id;n<60&&run<36;n++){
                ref readonly var point=ref pts[j];var next=point.NextId;if((uint)next>=pts.Length)break;
                var side=Vector3.Cross(Vector3.UnitY,pts[next].Position-point.Position);
                if(side.LengthSquared()<.00001f)break;
                float projection=Vector3.Dot(start+dir*run-point.Position,Vector3.Normalize(side));
                if(run>7&&point.SideRight>1&&point.SideLeft>1&&
                   (projection>point.SideRight-.9f||projection< -point.SideLeft+.9f)){
                    d.Bend=true;
                    Log.Information("[Driver] curved grid row {Slot}, edge in {Metres:F0} m",ai.EntryCar.SessionId,run);
                    break;
                }
                run+=point.Length;j=next;
            }
        }
        if(!d.Bend)return;
        int at=id;float look=Math.Clamp(6+ai.CurrentSpeed*.45f,6,18);
        for(int i=0;i<48&&look>0;i++){
            int next=pts[at].NextId;if((uint)next>=pts.Length)return;
            look-=pts[at].Length;at=next;
        }
        var a=pts[at];if(a.SideLeft<1||a.SideRight<1)return;
        float centre=(a.SideRight-a.SideLeft)*.5f;
        float aimed=Math.Clamp(centre+d.Lane,-a.SideLeft+1,a.SideRight-1);
        if(gone<30){
            blending.SetValue(ai,true);blend.SetValue(ai,1f);
        }
        if(command.GetValue(ai) is not float x)return;
        float mix=Math.Clamp((65-gone)/23,0,1);
        if(float.IsFinite(aimed))command.SetValue(ai,x+(aimed-x)*mix);
    }
    // Ease towards a merge target only after the server clears the corridor.
    static void Aim(Driver d,float dt){
        var ai=d.State;
        if(!d.Available||dt<=0||ai.IsOvertaking||ai.CurrentSpeed<8||merging?.GetValue(ai) is not true||
            blocked?.GetValue(ai) is not false||command?.GetValue(ai) is not float x||
            wanted?.GetValue(ai) is not float goal||Math.Abs(goal)>.25f||
            Math.Abs(x-ai.PhysicalLateralOffsetMeters)>1.35f||Math.Abs(ai.SteeringAngleRadians)>.09f)return;
        float delta=goal-x;
        float rate=Math.Clamp((Math.Abs(delta)-2.0f)*.37f,0,2.0f)*Math.Clamp(ai.CurrentSpeed/27,0,1);
        if(rate>0)command.SetValue(ai,x+Math.Clamp(delta,-rate*dt,rate*dt));
    }
    // When both cars have long braking distances, a large lift can let
    // the next row draw alongside. Scale only the supplemental margin.
    static float ReserveFactor(Driver d,AiState other){
        float otherBrake=other.EntryCar.RaceVehicleProfile?.MaxBrakeDeceleration??d.NormalBrake;
        return Math.Clamp((Math.Max(d.NormalBrake,otherBrake)-12f)/3f,0,1);
    }
    static void Spacing(Driver d,List<AiState> field,float dt){
        FollowGrid(d);if(!d.Bend&&d.Route.EarlyTurn)Aim(d,dt);
        var ai=d.State;float v=ai.CurrentSpeed;
        float reserve=0;
        d.Lift=0;
        if(d.Available&&!ai.IsOvertaking&&v>=12&&ai.TargetSpeed>v&&Math.Abs(ai.PhysicalLateralOffsetMeters)>1.7f&&merging?.GetValue(ai) is true){
            var vel0=ai.Status.Velocity;
            if(vel0.LengthSquared()>90){
                var f=Vector3.Normalize(vel0);
                foreach(var front in field){
                    if(front==ai||front.IsOvertaking||!front.Initialized||front.CurrentSpeed<6)continue;
                    var delta=front.Status.Position-ai.Status.Position;
                    float ahead=Vector3.Dot(f,delta);
                    if(ahead<1||ahead>22||Vector3.Dot(front.Status.Velocity,f)<.92f*front.CurrentSpeed)continue;
                    float lat=(delta-f*ahead).LengthSquared();
                    if(lat<1.5f*1.5f||lat>8*8)continue;
                    float projected=ahead+(front.CurrentSpeed-v)*1.4f;
                    d.Lift=Math.Max(d.Lift,ReserveFactor(d,front)*.42f*Math.Clamp((18-projected)/6f,0,1));
                }
            }
        }
        if(d.Available&&!ai.IsOvertaking&&v>15&&d.Load<.8f&&ai.TargetSpeed<v+3){
            var vel=ai.Status.Velocity;
            if(vel.LengthSquared()>100){
                var heading=Vector3.Normalize(vel);
                foreach(var lead in field){
                    if(lead==ai||lead.IsOvertaking||!lead.Initialized||lead.CurrentSpeed<5)continue;
                    var delta=lead.Status.Position-ai.Status.Position;
                    float ahead=Vector3.Dot(heading,delta);
                    float room=Math.Clamp(11+v*.17f,10,24);
                    if(ahead<1.3f||ahead>room+25||Vector3.Dot(lead.Status.Velocity,heading)<.84f*lead.CurrentSpeed)continue;
                    float lateral=(delta-heading*ahead).LengthSquared();
                    if(lateral<2*2||lateral>7*7||lead.CurrentSpeed>v+2.5f)continue;
                    float closing=Math.Max(0,v-lead.CurrentSpeed);
                    bool outside=Math.Abs(ai.PhysicalLateralOffsetMeters)>1.9f||merging?.GetValue(ai) is true;
                    if(!outside&&(closing<3||Math.Abs(lead.PhysicalLateralOffsetMeters)<1.6f))continue;
                    float projected=ahead-Math.Min(25,closing*1.45f);
                    float braking=v*v/(2*d.NormalBrake);
                    float capacity=.205f*Math.Clamp((braking-88)/54,0,1);
                    if(closing>2.5f)capacity=Math.Max(capacity,.12f*Math.Clamp((closing-2.5f)/6,0,1));
                    reserve=Math.Max(reserve,ReserveFactor(d,lead)*capacity*Math.Clamp((room-projected)*.25f,0,1));
                }
            }
        }
        // A driver who follows another overtaking car into the same
        // corridor must brake for that car, even with the slower target
        // still off to one side. Never accelerate or widen the path.
        if(d.Available&&ai.IsOvertaking&&v>20&&ai.TargetSpeed>v-1&&ai.Status.Velocity.LengthSquared()>100){
            var heading=Vector3.Normalize(ai.Status.Velocity);
            foreach(var lead in field){
                if(lead==ai||!lead.Initialized||lead.EntryCar.SessionId==ai.OvertakeTargetSessionId)continue;
                float speed=Vector3.Dot(lead.Status.Velocity,heading);
                if(speed<8||speed>v-2||lead.TargetSpeed>lead.CurrentSpeed+.5f)continue;
                var diff=lead.Status.Position-ai.Status.Position;
                float gap=Vector3.Dot(diff,heading);
                if(gap<3||gap>54||(diff-gap*heading).LengthSquared()>2.2f*2.2f)continue;
                float needed=(v*v-speed*speed)/(2*d.NormalBrake)+v*.12f+3;
                float risk=Math.Clamp((needed-gap)/10,0,1);
                reserve=Math.Max(reserve,risk*.15f);
                d.Lift=Math.Max(d.Lift,risk);
            }
        }
        // Front-drive cars need room to unwind the wheel when leaving
        // neighbouring grid lanes. Avoid a late, sharp brake application.
        if(d.Data.Drive=="FWD"&&d.Available&&!ai.IsOvertaking&&v>15&&v<62&&ai.TargetSpeed<v-.4f&&
            ai.Status.Velocity.LengthSquared()>100){
            var heading=Vector3.Normalize(ai.Status.Velocity);
            foreach(var lead in field){
                if(lead==ai||!lead.Initialized||lead.CurrentSpeed<5||lead.CurrentSpeed>v+2.5f)continue;
                var diff=lead.Status.Position-ai.Status.Position;
                float gap=Vector3.Dot(heading,diff);
                if(gap<2||gap>24||(diff-heading*gap).LengthSquared() is <1.8f or >20.25f)continue;
                if(Vector3.Dot(heading,lead.Status.Velocity)<.80f*lead.CurrentSpeed)continue;
                float room=Math.Clamp((24-gap)*.075f,0,1);
                reserve=Math.Max(reserve,room*.12f);
            }
        }
        d.Cushion=Math.Max(reserve,d.Cushion-.033f*dt);
        if(!d.Available||v<12)d.Cushion=0;else if(ai.IsOvertaking)d.Cushion=reserve;
        ai.EntryCar.AiDeceleration=d.NormalBrake*(1-d.Cushion);
    }
    long lastStep;
    internal void Apply(List<AiState> active,long now){
        float dt=Math.Clamp((now-lastStep)*.001f,0,.1f);
        lastStep=now;
        foreach(var d in slots)if(d!=null)d.Available=false;
        foreach(var ai in active){
            var car=ai.EntryCar;byte id=car.SessionId;
            if(!car.AiControlled||car.RaceVehicleProfile is not {} vehicle||!specs.TryGetValue(car.Model,out var inputs))continue;
            Driver? driver=slots[id];
            if(driver==null||!ReferenceEquals(ai,driver.State)){
                Release(id);
                if(layoutField!.GetValue(ai) is not RaceSplineLayout layout||layout.IsPointToPoint||layout.Route.Count<50)continue;
                float grip=car.AiCorneringSpeedFactor;
                if(!(grip>.25f&&grip<6&&car.AiDeceleration>0&&float.IsFinite(car.AiDeceleration)))continue;
                var key=(layout,inputs,grip);
                if(!saved.TryGetValue(key,out var plan))saved[key]=plan=Build(ai,layout,inputs,grip);
                driver=new Driver { State=ai,Original=layout,Route=plan,Data=inputs,NormalBrake=car.AiDeceleration };
                slots[id]=driver;
                ai.ConfigureRace(plan.Layout);
            }
            if(NJAttack.Attack.FormationActive||!ai.Initialized){driver.Reset();continue;}
            driver.Available=true;
            int point=ai.CurrentSplinePointId;
            if((uint)point<driver.Route.Demand.Length)
                driver.Load=ai.CurrentSpeed*ai.CurrentSpeed*driver.Route.Demand[point];
        }
        foreach(var ai in active)if(slots[ai.EntryCar.SessionId] is {} current)Spacing(current,active,dt);
        for(int i=0;i<slots.Length;i++)if(slots[i] is {Available:false} d&&!active.Contains(d.State))Release(i);
    }
    void Release(int id){
        var d=slots[id];
        if(d==null)return;
        d.State.EntryCar.AiDeceleration=d.NormalBrake;
        if(ReferenceEquals(layoutField!.GetValue(d.State),d.Route.Layout))d.State.ConfigureRace(d.Original);
        slots[id]=null;
    }
    internal void Close(){for(int i=0;i<slots.Length;i++)Release(i);saved.Clear();}
}

// The banking is a sustained high-speed section. Calibrate only the planner's
// braking preview on the matching layout. Never change power, grip, velocity,
// spline geometry, obstacle checks or the entry to the chicane.
public sealed class Banking(ACServer server,EntryCarManager manager,SessionManager sessions):IHostedService {
    internal static bool MatchesCourse(){
        try{
            var fields=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"formation-662.txt")).Trim().Split('|');
            if(fields.Length!=12||fields[0]!="rt_daytona"||fields[11]!="layout_imsa_2026")return false;
            using var stream=File.OpenRead(Path.Combine(AppContext.BaseDirectory,"content","tracks","rt_daytona","layout_imsa_2026","ai","fast_lane.ai"));
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream))==Fingerprint;
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    const string Fingerprint="6E49C1F1D12F2A4F29475CA5AB3AB537790AE0A62051FC5D6DFE14E8F1337F04";
    const System.Reflection.BindingFlags Flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    readonly Dictionary<AiState,RaceSplineLayout> originals=new();
    readonly Dictionary<float,RaceSplineLayout> plans=new();
    long next;
    public Task StartAsync(CancellationToken ct){
        try{
            if(MatchesCourse())
                server.Update+=Update;
            else Log.Warning("[Banking] Original planner: different course line");
        }catch(Exception){Log.Warning("[Banking] Original planner: calibration not available");}
        return Task.CompletedTask;
    }
    void Reset(){
        foreach(var pair in originals)pair.Key.ConfigureRace(pair.Value);
        originals.Clear();
    }
    public Task StopAsync(CancellationToken ct){server.Update-=Update;Reset();return Task.CompletedTask;}
    // Smooth only the two high-speed oval arcs. No pace samples, speed
    // targets or top-speed overrides. Re-evaluate lateral demand on a bank
    // from the centreline chord and the measured road angle. The native
    // vehicle model handles power, drag and acceleration limits.
    static float Calibrate(float at,float r,float g,int id,ReadOnlySpan<AssettoServer.Server.Ai.Splines.SplinePoint> points){
        if((at<145||at>=4350||at is >2640 and <3495)&&r>=160){
            int count=points.Length;
            var x=points[(id+count-24)%count].Position;
            var y=points[id].Position;
            var z=points[(id+24)%count].Position;
            var a=new Vector2(y.X-x.X,y.Z-x.Z);
            var b=new Vector2(z.X-y.X,z.Z-y.Z);
            float cross=Math.Abs(a.X*b.Y-a.Y*b.X);
            float measured=a.Length()*b.Length()*(a+b).Length()/Math.Max(.01f,2*cross);
            float bank=Math.Clamp(Math.Abs(points[id].Camber),0,.56f);
            float support=1+Math.Min(.118f,MathF.Sin(bank)/Math.Max(1,g)*.5f);
            if(measured>=160)return Math.Max(r,measured*support);
        }
        if(at is >=290 and <=500 or >=760 and <=1110 or >=1570 and <=1850 or >=1970 and <=2210){
            if(r<155)return r*Math.Min(1f,2.20f/g);
        }
        return r;
    }
    static RaceSplineLayout Build(AiState state,RaceSplineLayout basis){
        var spline=(AssettoServer.Server.Ai.Splines.AiSpline)typeof(AiState).GetField("_spline",Flags)!.GetValue(state)!;
        var points=spline.Points;
        if(basis.Route.Count!=3600 || basis.Route[0]!=0 || Math.Abs(basis.LengthMeters-5701)>8)
            throw new InvalidDataException("different layout");
        var layout=RaceSplineLayout.Create(points,0);
        var radii=(Dictionary<int,float>)typeof(RaceSplineLayout).GetField("_startFinishBrakingRadii",Flags)!.GetValue(layout)!;
        int changes=0;
        foreach(int id in layout.Route){
            float at=layout.DistanceFromStart(id,0,points);
            float radius=radii.GetValueOrDefault(id,points[id].Radius);
            float plan=Calibrate(at,radius,state.EntryCar.AiCorneringSpeedFactor,id,points);
            if(float.IsFinite(plan)&&Math.Abs(plan-radius)>.001f){radii[id]=plan;changes++;}
        }
        Log.Information("[Banking] Daytona 2026 high-speed preview, {Count} points",changes);
        return layout;
    }
    readonly List<AiState> states=new();
    void Update(ACServer s,EventArgs e){
        long now=sessions.ServerTimeMilliseconds;
        try{
            if(now<next)return;
            next=now+350;
            states.Clear();
            foreach(var car in manager.EntryCars)if(car.AiControlled &&
                car.Model is "yzd_oreca_07_imsa" or "yzd_oreca_07_2022" or "yzd_oreca_07_2021" or "yzd_oreca_07_2017")
                car.GetInitializedStates(states);
            foreach(var ai in states){
                if(originals.ContainsKey(ai))continue;
                if(typeof(AiState).GetField("_raceLayout",Flags)!.GetValue(ai) is not RaceSplineLayout layout)continue;
                float grip=ai.EntryCar.AiCorneringSpeedFactor;
                if(!plans.TryGetValue(grip,out var tuned))plans[grip]=tuned=Build(ai,layout);
                originals[ai]=layout;
                ai.ConfigureRace(tuned);
            }
            if(originals.Count>states.Count)
                foreach(var ai in originals.Keys.Where(x=>!states.Contains(x)).ToArray()){
                    ai.ConfigureRace(originals[ai]);originals.Remove(ai);
                }
        }catch(Exception ex){server.Update-=Update;Reset();Log.Warning(ex,"[Banking] Restored original planner");}
    }
}

// Server-side presentation only. Obtain packets from the native per-recipient
// builder (sequence, visibility, colour, wheels, gear and status included).
// Never write AI state: the obstacle detector can run between physics ticks.
internal sealed class MotionService(ACServer server,EntryCarManager manager,SessionManager sessions,ACServerConfiguration config,AiUpdater? updater=null):IHostedService {
    sealed class Sample {
        public AiState? owner;
        public Vector3 raw,angles,rate,position,rotation,lastVelocity;
        public long time,key;
        public int spawn;
        public bool valid;
    }
    readonly Sample?[] slots=new Sample?[256];
    readonly List<AiState> cars=new(40);
    readonly List<(EntryCar car,float distance,int interval)> held=new(40);
    readonly PositionUpdateOut[] batch=new PositionUpdateOut[256];
    // The endpoint clock estimate can jump by several ms between packets.
    // Correct only small offset changes on outgoing AI snapshots. Do not buffer
    // another physics frame, delay a human car or change the shared game clock.
    internal struct VisualClock {
        long last,offset,nextCorrection;
        object? connection;
        public uint Stamp(object? client,long time,long measured){
            long delta=measured-offset;
            if(last<=0||time<=last||time-last>150||!ReferenceEquals(client,connection)||delta>12||delta< -12){
                offset=measured;nextCorrection=time+80;connection=client;
            }else if(time>=nextCorrection&&time-last>=3&&(delta>1||delta< -1)){
                offset+=Math.Sign(delta);
                nextCorrection=time+80;
            }
            last=time;
            return unchecked((uint)(time-offset));
        }
    }
    readonly VisualClock[] clocks=new VisualClock[256];
    double period;
    bool active,announced;
    long now;
    float dt;
    // The pinned server has no fractional time accessor. Check every member
    // at startup and leave standard delivery in place on incompatible builds.
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_accumulatorMilliseconds")]
    static extern ref double Phase(AiUpdater instance);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_lastUpdateMilliseconds")]
    static extern ref long StepTime(AiUpdater instance);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="set_NetworkDistanceSquared")]
    static extern void SetDistance(EntryCar car,float radius);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="set_OutsideNetworkBubbleUpdateRateMs")]
    static extern void SetInterval(EntryCar car,int delay);

    public Task StartAsync(CancellationToken token){
        if(updater==null)return Task.CompletedTask;
        try{
            period=1000d/config.Extra.AiParams.Race.UpdateHz;
            if(period<5||period>35||!double.IsFinite(Phase(updater))||StepTime(updater)<0)return Task.CompletedTask;
            var check=manager.EntryCars.FirstOrDefault(c=>c.AiControlled);
            if(check==null)return Task.CompletedTask;
            SetDistance(check,check.NetworkDistanceSquared);
            SetInterval(check,check.OutsideNetworkBubbleUpdateRateMs);
            server.Update+=Publish;
            Log.Information("[Motion] immutable AI packets ready at {Hz} Hz physics, output {Net} Hz, range {Distance} m, distant {Far} Hz",
                config.Extra.AiParams.Race.UpdateHz,config.Server.RefreshRateHz,config.Extra.NetworkBubbleDistance,config.Extra.OutsideNetworkBubbleRefreshRateHz);
        }catch(Exception ex){Log.Warning(ex,"[Motion] standard AI output retained");}
        return Task.CompletedTask;
    }
    readonly object gate=new();
    bool stopped;
    public Task StopAsync(CancellationToken token){
        lock(gate){stopped=true;server.Update-=Publish;Release();}
        return Task.CompletedTask;
    }
    // ACServer normally calls GetPositionUpdateForCar after Update. Defer
    // that second copy only for AI slots already served in the current frame.
    // Restore the original distance gate before building the next batch.
    void Hold(){
        foreach(var car in manager.EntryCars){
            if(!car.AiControlled)continue;
            held.Add((car,car.NetworkDistanceSquared,car.OutsideNetworkBubbleUpdateRateMs));
            SetDistance(car,-1f);SetInterval(car,int.MaxValue);
        }
    }
    void Release(){
        foreach(var item in held){
            SetDistance(item.car,item.distance);SetInterval(item.car,item.interval);
        }
        held.Clear();
    }
    static float Diff(float x)=>MathF.IEEERemainder(x,MathF.Tau);
    bool Prepare(){
        now=StepTime(updater!);
        double phase=Phase(updater!);
        if(now<=0||now>=int.MaxValue-60000L||phase<0||phase>=period||!double.IsFinite(phase))return false;
        long key=(long)Math.Round((now-phase)*1000);
        dt=(float)(phase*.001);
        cars.Clear();
        foreach(var car in manager.EntryCars)if(car.AiControlled)car.GetInitializedStates(cars);
        foreach(var ai in cars){
            var entry=ai.EntryCar;
            if(!entry.AiControlled||!ai.Initialized)continue;
            var st=ai.Status;
            var vel=st.Velocity;
            var ix=entry.SessionId;
            var a=slots[ix]??=new Sample();
            var pos=st.Position;var rot=st.Rotation;
            float v2=vel.LengthSquared();
            if(!(v2>.25f&&v2<22500f)||Math.Abs(now-st.Timestamp)>80||!float.IsFinite(pos.LengthSquared()+rot.LengthSquared())){
                a.valid=false;a.owner=null;continue;
            }
            bool reset=a.owner!=ai||a.spawn!=ai.SpawnCounter||now<a.time||now-a.time>90||
                key<a.key||key-a.key>90000;
            float elapsed=(key-a.key)*.000001f;
            if(!reset&&(pos-a.raw-vel*elapsed).LengthSquared()>.8f*.8f)reset=true;
            float sendDt=(now-a.time)*.001f;
            // Filter the innovation in send time. Never average absolute world
            // positions: that would move a 300 km/h car a frame backwards.
            var projected=pos+vel*dt;
            if(!reset&&(sendDt<=0||sendDt>.065f||(vel-a.lastVelocity).LengthSquared()>5.76f))reset=true;
            if(!reset&&elapsed>.003f){
                Vector3 rate=new(Diff(rot.X-a.angles.X),Diff(rot.Y-a.angles.Y),Diff(rot.Z-a.angles.Z));
                rate/=elapsed;
                if(rate.LengthSquared()>12f)reset=true;
                else a.rate=Vector3.Lerp(a.rate,rate,elapsed/(elapsed+.030f));
            }
            if(reset){
                a.position=projected;a.rotation=rot;a.rate=Vector3.Zero;
            }else{
                var predicted=a.position+(a.lastVelocity+vel)*(.5f*sendDt);
                var error=predicted-projected;
                float blend=.045f/(.045f+sendDt);
                // Limit the visual correction to 55 mm and 0.6 degrees.
                float resolve=blend*Math.Clamp((.095f-error.Length())/.055f,0,1);
                a.position=projected+error*resolve;
                var view=rot+a.rate*dt;
                var dr=a.rotation+a.rate*sendDt-view;
                dr=new Vector3(Diff(dr.X),Diff(dr.Y),Diff(dr.Z));
                a.rotation=view+dr*(blend*Math.Clamp((.021f-dr.Length())/.015f,0,1));
            }
            a.lastVelocity=vel;
            a.owner=ai;a.spawn=ai.SpawnCounter;a.key=key;a.time=now;a.raw=pos;a.angles=rot;
            a.valid=!reset;
        }
        return true;
    }
    int Fill(EntryCar to,PositionUpdateOut[] output){
        int count=0;
        // One receiver, one timestamp for the complete moving AI batch.
        uint stamp=clocks[to.SessionId].Stamp(to.Client,now,to.TimeOffset);
        foreach(var from in manager.EntryCars){
            if(!from.AiControlled||from==to||!from.GetPositionUpdateForCar(to,out var u))continue;
            var a=slots[u.SessionId];
            if(a==null||!a.valid||a.time!=now||u.Position!=a.raw||u.Rotation!=a.angles){
                output[count++]=u;
                continue;
            }
            output[count++]=new PositionUpdateOut(u.SessionId,u.PakSequenceId,stamp,
                u.Ping,a.position,a.rotation,u.Velocity,u.TyreAngularSpeedFL,
                u.TyreAngularSpeedFR,u.TyreAngularSpeedRL,u.TyreAngularSpeedRR,
                u.SteerAngle,u.WheelAngle,u.EngineRpm,u.Gear,u.StatusFlag,u.PerformanceDelta,u.Gas);
        }
        return count;
    }
    void Publish(ACServer s,EventArgs args){
        lock(gate){
            try{
                Release();
                if(stopped)return;
                bool sent=false;active=false;
                foreach(var to in manager.EntryCars){
                    var client=to.Client;
                    if(to.AiControlled||client==null||!client.HasSentFirstUpdate||!client.HasUdpEndpoint)continue;
                    if(!active){if(!Prepare())return;active=true;}
                    int n=Fill(to,batch);
                    for(int i=0;i<n;i+=20){
                        var part=batch.AsSpan(i,Math.Min(20,n-i));
                        if(client.SupportsCSPCustomUpdate){
                            var packet=new CSPPositionUpdate(part);
                            client.SendPacketUdp(in packet);
                        }else{
                            var packet=new BatchedPositionUpdate((uint)(sessions.ServerTimeMilliseconds-to.TimeOffset),to.Ping,part);
                            client.SendPacketUdp(in packet);
                        }
                        sent=true;
                    }
                }
                if(sent){
                    Hold();
                    if(!announced){
                        announced=true;
                        Log.Information("[Motion] AI snapshots aligned, human cars excluded");
                    }
                }
            }catch(Exception ex){
                stopped=true;Release();server.Update-=Publish;
                Log.Warning(ex,"[Motion] standard packets restored");
            }
        }
    }
}
internal sealed class PrivateRoomLocation : AssettoServer.Server.GeoParams.IGeoParamsProvider {
    public Task<AssettoServer.Server.GeoParams.GeoParams?> GetAsync(){
        // Private connections use the already selected local endpoint. No public
        // lobby, no WAN IP lookup. TrackClock remains the sole track time source.
        Log.Information("[Room] private loopback, skipping public lobby location lookup");
        return Task.FromResult<AssettoServer.Server.GeoParams.GeoParams?>(null);
    }
}

// The first rows used to propagate the slowest queued car's target speed back
// through both files. Use measured closing speed and the actual lane instead.
// Steering requests and speed targets go through the stock solver. No
// placement, contact edits, position-based pace scaling or power changes.
internal sealed class GridRelease(ACServer server,EntryCarManager manager,SessionManager sessions,RaceBotPhysicsWorld? physics=null):IHostedService {
    // Read an independent preview. The server's obstacle worker owns its own
    // mutable path and junction cursor. Never call it from a physics callback.
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_spline")]
    internal static extern ref AssettoServer.Server.Ai.Splines.AiSpline Spline(AiState ai);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_raceLayout")]
    internal static extern ref RaceSplineLayout? Layout(AiState ai);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_targetLateralOffsetMeters")]
    static extern ref float Aim(AiState ai);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="GetFullPaceBrakingRadius")]
    static extern float Radius(RaceSplineLayout layout,int at,float fallback);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="CrestSpeedSquared")]
    static extern float Crest(RaceSplineLayout layout,int at);
    readonly bool standing=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"formation-662.txt")).Trim().Split('|')[3]=="0";

    readonly float[] normal=new float[256];
    readonly long[] refresh=new long[256];
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_currentVecProgress")]
    static extern ref float Metres(AiState ai);
    static float Plan(float exit,float grip,float length,float brake,float margin=.95f){
        float bound=grip*margin*margin;
        if(exit>=bound)return bound;
        float use=exit/grip;
        float available=MathF.Sqrt(Math.Max(0,1-use*use));
        float decel=Math.Min(.85f,available)*brake;
        return Math.Min(bound,exit+2*length*decel/1.10f);
    }
    // The radius and crest for a given route point are immutable once the
    // layout is attached. Only keep a short window. Never cache a car's
    // braking distance, grip, lateral clearance, target speed or vehicle state.
    sealed class RoadWindow {
        internal struct Cell {
            public int key;
            public float source,radius,crest;
        }
        readonly Cell[] cells=new Cell[512];
        RaceSplineLayout? route;
        AssettoServer.Server.Ai.Splines.AiSpline? sourcePoints;
        public void Bind(RaceSplineLayout layout,AssettoServer.Server.Ai.Splines.AiSpline points){
            if(ReferenceEquals(route,layout)&&ReferenceEquals(sourcePoints,points))return;
            route=layout;sourcePoints=points;Array.Clear(cells);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref readonly Cell Read(int index,float raw){
            ref var c=ref cells[index & 511];
            if(c.key!=index+1||c.source!=raw){
                float r=Radius(route!,index,raw);
                float crest=Crest(route!,index);
                c=new Cell {key=index+1,source=raw,radius=r,crest=crest};
            }
            return ref c;
        }
    }
    readonly RoadWindow?[] roads=new RoadWindow?[256];
    RoadWindow BindRoad(EntryCar car,RaceSplineLayout layout,AssettoServer.Server.Ai.Splines.AiSpline points){
        var road=roads[car.SessionId]??=new RoadWindow();
        road.Bind(layout,points);
        return road;
    }
    float Preview(AiState ai)=>Preview(ai,false,out _);
    float Preview(AiState ai,bool refine,out float line){
        line=0;
        if(Layout(ai) is not {} layout||layout.IsPointToPoint)return 0;
        var points=Spline(ai).Points;
        var car=ai.EntryCar;
        float off=Math.Max(Math.Abs(ai.PhysicalLateralOffsetMeters),Math.Abs(Aim(ai)));
        float v=ai.CurrentSpeed,brake=car.AiDeceleration;
        if(!(brake>1&&brake<=40))return 0;
        float horizon=v*v/(1.54f*brake)+22;
        int j=ai.CurrentSplinePointId,count=0;
        var road=BindRoad(car,layout,Spline(ai));
        float factor=9.81f*car.AiCorneringSpeedFactor;
        Span<(float grip,float length)> path=stackalloc (float,float)[384];
        while(horizon>=0&&count<path.Length){
            if((uint)j>=points.Length)return 0;
            ref readonly var p=ref points[j];
            if(!(p.Length>0)||p.JunctionStartId>=0)return 0;
            ref readonly var at=ref road.Read(j,p.Radius);
            float r=at.radius;
            if(!(r>0))return 0;
            float grip=Math.Min(at.crest,factor*(r-Math.Min(off,r*.5f)));
            if(!(grip>0))return 0;
            path[count++]=(grip,p.Length);
            horizon-=p.Length;j=p.NextId;
        }
        if(horizon>=0)return 0;
        float a=float.PositiveInfinity,k=RaceBotMath.PaceFactor(car.RaceDifficulty);
        float rolling=a;
        bool frontDrive=NJAttack.Attack.Drivers?[car.SessionId]?.Data.Drive=="FWD";
        // Interpolate by remaining metres, not by the index of the next
        // spline sample. Reserve one physics tick of travel when braking.
        float used=refine?Metres(ai)+.024f*v:0;
        if(!float.IsFinite(used))return 0;
        while(count>0){
            var p=path[--count];
            a=Plan(a,p.grip,p.length,brake);
            if(refine){
                float len=count==0?Math.Clamp(p.length-used,0,p.length):p.length;
                rolling=Plan(rolling,p.grip,len,brake*(frontDrive?1.04f:1.075f),frontDrive?.962f:.978f);
            }
        }
        line=MathF.Sqrt(rolling)*k;
        return MathF.Sqrt(a)*k;
    }

    // Use an identified corner limit on an open approach. A raw traffic
    // limit, stopped obstacle, human or manual command takes priority.
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="get_WaitingToRejoin")] static extern bool Waiting(AiState ai);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="get_ReturningFromFailedPass")] static extern bool Returning(AiState ai);
    struct PedalDemand {
        public AiState? owner;
        public long at;
        public int spawn;
        public float raw,requested,command;
    }
    readonly PedalDemand[] pedals=new PedalDemand[256];
    void CornerInput(AiState ai,long ms){
        var car=ai.EntryCar;
        float v=ai.CurrentSpeed,desired=ai.TargetSpeed;
        if(v<8||desired<5||desired>v+4||desired<v-5||!ai.Initialized||
           car.GetRaceControlMode()!=RaceControlBotControlMode.Automatic||
           ai.IsStoppedForObstacle||Waiting(ai)||Returning(ai)||
           ai.IsOvertaking||run[car.SessionId].lead!=null||opponent[car.SessionId]!=null||
           Math.Abs(ai.PhysicalLateralOffsetMeters)>2.4f||car.RaceVehicleProfile==null)return;
        var driver=NJAttack.Attack.Drivers?[car.SessionId];
        if(driver is {Available:true}&&(driver.Lift>.01f||driver.Cushion>.03f||
            ((uint)ai.CurrentSplinePointId<driver.Route.Caution.Length&&driver.Route.Caution[ai.CurrentSplinePointId])))return;
        foreach(var h in people)
            if(!h.IsSpectator&&h.Client?.HasSentFirstUpdate==true&&Vector3.DistanceSquared(ai.Status.Position,h.Status.Position)<14400)return;
        float gap=ai.ClosestAiObstacleDistance;
        ref var pedal=ref pedals[car.SessionId];
        bool fresh=pedal.owner==ai&&pedal.spawn==ai.SpawnCounter&&ms>pedal.at&&ms-pedal.at<=54;
        // A native target can span multiple updates. Never feed our own
        // previous per-step command back in as a new corner limit.
        if(fresh&&desired==pedal.command)desired=pedal.raw;
        float raw=desired;
        bool clear=gap<0||gap>11+v*.19f;
        float old=Preview(ai,true,out var line);
        if(!(old>0&&line>0&&float.IsFinite(line)))return;
        normal[car.SessionId]=old;refresh[car.SessionId]=ms+20;
        // The server can deliver a new following speed at any tick. Recheck
        // the physical corridor before permitting any later braking.
        float room=8+v*.19f,cap=Math.Min(ai.InitialMaxSpeed,ai.MaxSpeed);
        var forward=ai.Status.Velocity/Math.Max(v,1);
        if(clear)foreach(var other in active){
            if(other==ai||!other.Initialized)continue;
            var r=other.Status.Position-ai.Status.Position;
            if(r.LengthSquared()>140*140)continue;
            float along=Vector3.Dot(forward,r);
            if(along< -2)continue;
            float ahead=Math.Max(0,Vector3.Dot(forward,other.Status.Velocity));
            float stop=room+Math.Max(0,v*v-ahead*ahead)/(1.4f*Math.Max(3,car.AiDeceleration));
            if((r-forward*along).LengthSquared()>36)continue;
            if(along<stop||along<room+6&&(other.TargetSpeed<other.CurrentSpeed-1||other.IsOvertaking)){clear=false;break;}
            cap=Math.Min(cap,ahead+(along-stop)*.52f);
        }
        if(clear&&desired>=old-.42f&&desired<=old+2&&cap>v-.05f){
            // Keep the native crest, lateral offset and difficulty. A small
            // reserve is released only within the stock braking envelope.
            desired=Math.Min(cap,Math.Clamp(line,old-.50f,old+1.7f));
        }
        float e=desired-v;
        // The stock follower tries to correct even a few centimetres/sec
        // in one tick. Ease into maintenance throttle. Do not delay hard
        // braking, closing on traffic or an emergency target.
        bool open=clear&&desired>=old-1.45f;
        bool frontDrive=driver?.Data.Drive=="FWD";
        if(e>0&&e<.6f)e*=.15f+1.416f*e;
        // Keep the servo continuous through the apex. A large falling
        // request bypasses the filter, especially near traffic.
        if(!frontDrive&&open&&e<0&&e> -1.25f)
            e*=.15f+.85f*Math.Clamp((-e-.95f)/.30f,0,1);
        else if(e<0&&e>-.30f&&open)e*=.22f-2.6f*e;
        if(fresh&&e<.45f&&e>-.35f&&pedal.requested<-.018f){
            float last=Math.Max(pedal.requested,-car.AiDeceleration/60);
            e=Math.Min(e,.42f*e+.58f*last);
        }
        pedal=new PedalDemand{owner=ai,spawn=ai.SpawnCounter,at=ms,raw=raw,command=v+e,requested=e};
        Request(ai,pedal.command);
    }

    // The built-in moving pass veto compares the elevations at opposite
    // edges as if the road were flat. Check the actual cross slope and
    // contiguous surface in short strips for a sustained, high-speed run.
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="TryGetTrackSurface")]
    static extern bool Surface(RaceBotPhysicsWorld world,Vector3 p,out float y,out Vector3 n,bool physical);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="HasReliableTrackSurface")]
    static extern bool Clear(RaceBotPhysicsWorld world,Vector3 edge,float tolerance,bool physical,Vector3? line,float reserve);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_lateralOffsetMeters")]
    static extern ref float Command(AiState ai);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_passCooldownUntil")]
    static extern ref long Cooldown(AiState ai);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_gridLineMergePending")]
    static extern ref bool Merging(AiState ai);

    sealed class Run {
        internal AiState? lead;
        internal float lane,origin,bias;
        internal long started,check,retry;
        internal bool returning,fallBack;
    }
    readonly Run[] run=Enumerable.Range(0,256).Select(_=>new Run()).ToArray();
    readonly bool attackEnabled=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"formation-662.txt")).Trim().Split('|')[4]=="1";
    readonly Dictionary<(int,int),bool> pavement=new();
    long lastLane,green;
    readonly AiState?[] opponent=new AiState?[256];
    readonly float[] lanePlan=new float[256];
    readonly List<EntryCar> people=new(20);
    static float SpeedRatio(AiState a,AiState b){
        var p=a.EntryCar.RaceVehicleProfile;var q=b.EntryCar.RaceVehicleProfile;
        return p!=null&&q!=null&&p.MassKg>0&&q.PowerKw>0?p.PowerKw*q.MassKg/(q.PowerKw*p.MassKg):1;
    }
    bool Solid(AiState ai,int j,float end){
        if(physics==null)return false;
        int bin=(int)MathF.CopySign(MathF.Ceiling(Math.Abs(end)*4),end);
        if(pavement.TryGetValue((j,bin),out bool ok))return ok;
        var pts=Spline(ai).Points;ref readonly var pt=ref pts[j];
        if((uint)pt.NextId>=pts.Length)return false;
        var r=Vector3.Cross(Vector3.UnitY,pts[pt.NextId].Position-pt.Position);
        if(r.LengthSquared()<.01f)return false;
        r=Vector3.Normalize(r);
        var start=pt.Position;
        if(!Surface(physics,start,out float y,out var n,true)||n.Y<.73f||Math.Abs(start.Y-y)>1.0f)return false;
        start.Y=y;
        float extent=bin*.25f;
        int strips=Math.Clamp((int)MathF.Ceiling(Math.Abs(extent)*Math.Max(.25f,Math.Abs(Vector3.Dot(r,n))/n.Y/.20f)),1,24);
        float dx=extent/strips;
        for(int i=0;i<strips;i++){
            var next=start+dx*r;
            next.Y-=dx*Vector3.Dot(r,n)/n.Y;
            if(!Surface(physics,next,out float h,out var m,true)||m.Y<.73f||
                Math.Abs(next.Y-h)>.15f||Vector3.Dot(n,m)<.975f||
                !Clear(physics,next,.18f,true,start,.24f))return pavement[(j,bin)]=false;
            next.Y=h;n=m;start=next;
        }
        return pavement[(j,bin)]=true;
    }
    // Distance until either the lane ends or we need to brake. Use native
    // spline widths, car width, grip, crest and surface data for each layout.
    float Room(AiState ai,float lane,float until,out float shift){
        shift=0;
        if(physics==null||Layout(ai) is not {} layout||layout.IsPointToPoint)return 0;
        var pts=Spline(ai).Points;
        float width=physics.GetVehicleHalfWidthMeters(ai.EntryCar.Model);
        float margin=width+.28f;
        float span=Math.Abs(lane);
        float sum=0,weight=0;
        float speed=ai.CurrentSpeed,dist=0,next=0;
        int j=ai.CurrentSplinePointId;
        float g=9.81f*ai.EntryCar.AiCorneringSpeedFactor;
        var road=BindRoad(ai.EntryCar,layout,Spline(ai));
        for(int i=0;i<800&&dist<until&&((uint)j<pts.Length);i++){
            ref readonly var p=ref pts[j];
            if(p.Length<=.02f||p.JunctionStartId>=0||p.SideLeft+p.SideRight<span+2*margin)break;
            ref readonly var at=ref road.Read(j,p.Radius);
            float r=at.radius-Math.Abs(lane);
            float v2=Math.Min(g*r*.955f,at.crest);
            if(r<85||v2<speed*speed){
                float brake=Math.Max(4,ai.EntryCar.AiDeceleration);
                dist-=Math.Max(0,speed*speed-v2)/(1.47f*brake);break;
            }
            if(dist>=next){
                float low=-Math.Max(0,p.SideLeft-margin)-Math.Min(lane,0);
                float high=Math.Max(0,p.SideRight-margin)-Math.Max(lane,0);
                if(low>high)break;
                float shared=Math.Clamp(0,low,high);
                float outer=shared+lane;
                bool a=Math.Abs(outer)<.22f||Solid(ai,j,outer+MathF.CopySign(margin-.13f,outer));
                bool b=Math.Abs(shared)<.22f||Solid(ai,j,shared+MathF.CopySign(margin-.13f,shared));
                if(!a||!b){
                    float safe=Math.Clamp(-lane,low,high);
                    bool found=false;
                    for(int n=1;n<=6;n++){
                        shared+= (safe-shared)/(7-n);
                        outer=shared+lane;
                        if((Math.Abs(outer)<.20f||Solid(ai,j,outer+MathF.CopySign(margin-.13f,outer)))&&
                           (Math.Abs(shared)<.20f||Solid(ai,j,shared+MathF.CopySign(margin-.13f,shared)))){
                            found=true;break;
                        }
                    }
                    if(!found)break;
                }
                float t=dist/Math.Max(16,speed);
                if(t<1.4f){
                    float w=Math.Max(.05f,1-Math.Abs(t-.57f)*1.3f);
                    sum+=w*shared;weight+=w;
                    shift=sum/weight;
                }
                next=dist+12;
            }
            dist+=p.Length;j=p.NextId;
        }
        return dist;
    }
    void PullOut(AiState ai,long ms,long now){
        if(physics==null||!attackEnabled)return;
        var car=ai.EntryCar;byte id=car.SessionId;
        var move=run[id]; if(opponent[id]!=null&&move.lead==null)return;
        float v=ai.CurrentSpeed,x=ai.PhysicalLateralOffsetMeters;
        if(ai.IsOvertaking||v<17||Merging(ai)||car.GetRaceControlMode()!=RaceControlBotControlMode.Automatic||
           ai.Status.Velocity.LengthSquared()<225){move.lead=null;return;}
        if(move.lead==null&&(ms<move.retry||v<30||car.RaceAggression<.45f||TyreResponse.Wake[id]<.20f||
            Math.Abs(ai.SteeringAngleRadians)>.028f||Math.Abs(x)>1.4f||ai.TargetSpeed<v-2||Cooldown(ai)>now+250))return;
        var f=Vector3.Normalize(ai.Status.Velocity);
        bool blocked=false;
        foreach(var human in people)
            if(!human.AiControlled&&!human.IsSpectator&&human.Client?.HasSentFirstUpdate==true&&
               Vector3.DistanceSquared(human.Status.Position,ai.Status.Position)<110*110)blocked=true;
        if(move.lead==null){
            move.retry=ms+140;
            if(blocked||!physics.IsBotRaceObstacleEligible(id))return;
            AiState? pick=null;float gap=40;
            foreach(var other in active){
                if(other==ai||!other.Initialized)continue;
                var delta=other.Status.Position-ai.Status.Position;
                if(delta.LengthSquared()>80*80)continue;
                if(!TyreResponse.Relative(f,delta,other.Status.Velocity,out var d,out var side))return;
                if(d>0&&d<gap){pick=other;gap=d;}
                if(d> -14&&d<48&&(opponent[other.EntryCar.SessionId]!=null||(other.IsOvertaking||run[other.EntryCar.SessionId].lead!=null||side>2.2f)))return;
            }
            if(pick==null||gap>23||gap<6||pick.CurrentSpeed<24||pick.TargetSpeed<pick.CurrentSpeed-1.2f||
               Math.Abs(pick.PhysicalLateralOffsetMeters)>1.05f||!physics.IsBotRaceObstacleEligible(pick.EntryCar.SessionId))return;
            float closing=v-pick.CurrentSpeed;
            float advantage=SpeedRatio(ai,pick)-1;
            if(closing<.7f||closing+Math.Clamp(advantage*8,-.5f,1.0f)<(gap-6)*(Math.Abs(advantage)<.025f?.205f:.32f))return;
            if(closing<(Math.Abs(advantage)<.025f?1.45f:2.05f)&&advantage<.035f||v<35)return;
            float width=physics.GetVehicleHalfWidthMeters(car.Model)+physics.GetVehicleHalfWidthMeters(pick.EntryCar.Model);
            float offset=Math.Clamp(width+1.04f,3.1f,4.1f);
            float time=Math.Clamp((gap+9)/(closing+.32f+Math.Max(0,advantage)*6)+1.05f,5.6f,10.5f);
            float need=(v+4)*time+50+Math.Max(0,(v*v-30*30)/(1.55f*Math.Max(5,car.AiDeceleration)));
            float left=Room(ai,-offset,need+35,out var l),right=Room(ai,offset,need+35,out var r);
            if(Math.Max(left,right)<need)return;
            bool negative=left>right||left==right&&Math.Abs(l)<Math.Abs(r);
            if(left>=need&&right>=need&&Math.Abs(advantage)<.025f){
                // On a sweep prefer the shorter, unobstructed path.
                var pts=Spline(ai).Points;
                ref readonly var pt=ref pts[ai.CurrentSplinePointId];
                var axis=Vector3.Cross(Vector3.UnitY,f);
                if((uint)pt.NextId<pts.Length)negative=Vector3.Dot(axis,pts[pt.NextId].Position-pt.Position)<0;
            }
            move.lane=negative?-offset:offset;
            move.bias=negative?l:r;
            move.fallBack=false;
            move.lead=pick;move.origin=gap;move.started=ms;move.returning=false;move.check=ms+130;
            Log.Debug("[Draft] {Car} pulls out from {Front} at {Gap:F1}m, closing {Delta:F2}m/s, offset {Lane:F2}",id,pick.EntryCar.SessionId,gap,closing,move.lane);
        }
        var lead=move.lead;
        if(!lead.Initialized||!active.Contains(lead)||!lead.EntryCar.AiControlled||lead.EntryCar.GetRaceControlMode()!=RaceControlBotControlMode.Automatic){
            move.lead=null;move.retry=ms+1400;return;
        }
        float along=Vector3.Dot(f,lead.Status.Position-ai.Status.Position);
        if(ms>=move.check&&!move.returning){
            move.check=ms+120;
            float room=Room(ai,move.lane,v*4.8f,out var shift);
            move.bias=shift;
            bool finished=along< -10;
            bool stalled=(ms-move.started>2600&&along>move.origin-1.2f)||(ms-move.started>8500&&along>5);
            if((room<v*3.1f&&along>1.5f)||stalled||blocked)move.fallBack=true;
            bool crowded=false;
            foreach(var other in active){
                if(other==ai||!other.Initialized)continue;
                var delta=other.Status.Position-ai.Status.Position;
                float d=Vector3.Dot(delta,f);
                if(delta.LengthSquared()>45*45)continue;
                float future=d+(other.CurrentSpeed-v)*1.35f;
                if(d> -7&&d<7||future> -6&&future<6&&d> -10&&d<10)crowded=true;
            }
            if((finished||(move.fallBack&&along>8)||room<v*1.85f||v<22)&&(!crowded||Math.Abs(along)>12)){
                move.returning=true;
                Log.Debug("[Draft] {Car} returning from {Front}, gap {Gap:F1}, margin {Room:F1}",id,lead.EntryCar.SessionId,along,room);
            }
        }
        Cooldown(ai)=Math.Max(Cooldown(ai),now+250);
        Cooldown(lead)=Math.Max(Cooldown(lead),now+250);
        if(move.returning&&Math.Abs(x)<.45f){
            Log.Debug("[Draft] {Car} merged relative to {Front} with forward advantage {Gain:F1} m",id,lead.EntryCar.SessionId,-along);
            move.lead=null;move.retry=ms+1700;return;
        }
        byte front=lead.EntryCar.SessionId;
        opponent[id]=lead;opponent[front]=ai;
        lanePlan[id]=move.returning?0:move.lane+move.bias;
        lanePlan[front]=move.returning?0:move.bias;
    }
    void GuideLane(AiState ai,float dt){
        byte id=ai.EntryCar.SessionId;
        if(physics==null||opponent[id]==null||ai.IsOvertaking||ai.EntryCar.GetRaceControlMode()!=RaceControlBotControlMode.Automatic)return;
        var car=ai.EntryCar;float x=ai.PhysicalLateralOffsetMeters,v=ai.CurrentSpeed;
        ref readonly var point=ref Spline(ai).Points[ai.CurrentSplinePointId];
        float goal=lanePlan[id];
        goal=RaceBotMath.ClampLaneOffset(goal,point.SideLeft,point.SideRight,physics.GetVehicleHalfWidthMeters(car.Model),.30f);
        Aim(ai)=goal;
        // Command only a steering target. Physics chooses the actual path.
        Command(ai)=RaceBotMath.AdvanceReachableLaneOffset(Command(ai),goal,x,v,dt,goal==0?2f:2.45f);
    }    // Do not launch a second, short-lived move into a braking queue.
    // Reserve room for lower-grip cars whose stopping zone overlaps a bend.
    void ApproachGuard(AiState ai,long now){
        var car=ai.EntryCar;
        if(ai.IsOvertaking||opponent[car.SessionId]!=null||Merging(ai)||car.GetRaceControlMode()!=RaceControlBotControlMode.Automatic||
           car.RaceVehicleProfile is not {} profile||ai.CurrentSpeed<10||profile.LateralGripG>1.85f||
           ai.Status.Velocity.LengthSquared()<80)return;
        float v=ai.CurrentSpeed,brake=Math.Max(4,car.AiDeceleration);
        var f=Vector3.Normalize(ai.Status.Velocity);
        bool turning=Math.Abs(ai.SteeringAngleRadians)>.035f||ai.TargetSpeed<v-1.2f;
        foreach(var other in active){
            if(other==ai||!other.Initialized||other.CurrentSpeed<7)continue;
            var r=other.Status.Position-ai.Status.Position;
            if(r.LengthSquared()>58*58||!TyreResponse.Relative(f,r,other.Status.Velocity,out float gap,out float side)||
               gap<1||gap>55||side>5.5f)continue;
            float closing=v-other.CurrentSpeed;
            bool slowing=other.TargetSpeed<other.CurrentSpeed-1.1f||other.Acceleration< -2;
            if(attackEnabled&&gap<44&&(v<30||turning||slowing||other.IsOvertaking||closing<1.5f)){
                Cooldown(ai)=Math.Max(Cooldown(ai),now+230);
            }
            if((!turning&&!slowing)||side>3.70f||closing<.4f||gap<4.7f)continue;
            // Use relative energy and the lead car's speed. The stock brakes
            // remain the actuator; an out-braking threat cannot raise speed.
            float buffer=7+v*.12f;
            float safe=MathF.Sqrt(Math.Max(9,other.CurrentSpeed*other.CurrentSpeed+
                1.40f*brake*Math.Max(0,gap-buffer)));
            if(safe<ai.TargetSpeed)Request(ai,safe);
        }
    }

    // Keep the same corner preview for all grid positions. Only relax
    // native queue limits for aligned, moving traffic on an open stretch.
    void DraftFollow(AiState ai,long ms){
        var car=ai.EntryCar;float v=ai.CurrentSpeed;
        if(v<17||car.GetRaceControlMode()!=RaceControlBotControlMode.Automatic||
           car.RaceVehicleProfile is not {} profile||Math.Abs(ai.SteeringAngleRadians)>.072f||
           ai.Status.Velocity.LengthSquared()<270||ai.TargetSpeed<2)return;
        byte id=car.SessionId;
        var driver=NJAttack.Attack.Drivers?[id];
        if(driver is {Available:true}&&driver.Lift>.04f)return;
        if(ms>=refresh[id]){
            normal[id]=Preview(ai);
            refresh[id]=ms+20;
        }
        float corner=normal[id];
        if(!(corner>v+.25f))return;
        if(driver is {Available:true}&&driver.Load>.62f&&
           (Math.Abs(ai.SteeringAngleRadians)>.03f||corner<v+2.5f))return;
        var f=Vector3.Normalize(ai.Status.Velocity);
        float wake=TyreResponse.Wake[id];
        float top=Math.Min(ai.InitialMaxSpeed,profile.TopSpeedMs);
        // Leave headroom for the drag term only. The engine, not this ceiling,
        // determines how much speed can actually be gained.
        float cap=top*(1+.055f*wake);
        if(profile.GearRpmPerKph is {Length:>0} ratios&&ratios[^1]>.5f)
            cap=Math.Min(cap,Math.Max(top,profile.EngineMaxRpm/(3.6f*ratios[^1])));
        float want=Math.Min(cap,corner);
        float brake=Math.Max(4,car.AiDeceleration);
        bool following=false;
        foreach(var h in people){
            if(h.AiControlled||h.IsSpectator||h.Client?.HasSentFirstUpdate!=true)continue;
            var r=h.Status.Position-ai.Status.Position;
            if(r.LengthSquared()>120*120||Vector3.Dot(r,f)<-8)continue;
            // Keep native player avoidance in close quarters, under braking,
            // across lanes or for an uncertain heading. No assisted lane change.
            if(!TyreResponse.Relative(f,r,h.Status.Velocity,out float dist,out float lateral)||
               lateral>2.4f||dist<22||ai.TargetSpeed<v-1.0f||corner<v+4)return;
            float hv=h.Status.Velocity.Length();
            float reserve=15+v*.19f+Math.Max(0,v*v-hv*hv)/(1.5f*brake);
            if(hv<20||dist<=reserve)return;
            want=Math.Min(want,hv+(dist-reserve)*.35f);following=true;
        }
        foreach(var lead in active){
            if(lead==ai||!lead.Initialized)continue;
            var r=lead.Status.Position-ai.Status.Position;
            if(r.LengthSquared()>105*105||Vector3.Dot(r,f)<0)continue;
            if(!TyreResponse.Relative(f,r,lead.Status.Velocity,out float gap,out float side)){
                if((r-f*Vector3.Dot(r,f)).LengthSquared()<20)return;
                continue;
            }
            if(gap<0)continue;
            float lane=Math.Abs(ai.PhysicalLateralOffsetMeters-lead.PhysicalLateralOffsetMeters);
            bool target=run[id].lead==lead||ai.IsOvertaking&&ai.OvertakeTargetSessionId==lead.EntryCar.SessionId;
            if(opponent[id]==lead&&lane>2.4f)continue;
            if(side>2.55f&&lane>2.50f)continue;
            if(gap<5||lead.CurrentSpeed<12)return;
            float speed=lead.CurrentSpeed;
            float closing=Math.Max(0,v-speed);
            bool braking=lead.TargetSpeed<speed-2.5f&&lead.Acceleration<-.5f;
            float stand=target?5.8f:7.2f+v*(.04f+.07f*(1-car.RaceAggression))+Math.Clamp((68-v)*.13f,0,3.6f);
            if(opponent[lead.EntryCar.SessionId]!=null&&!target&&opponent[id]!=lead&&gap<35)stand+=4;
            float room=gap-stand;
            if(braking&&gap<Math.Max(26,v*.8f))return;
            if(gap<stand-.4f||room<closing*closing/(1.6f*brake)+closing*.21f)return;
            float closingLimit=Math.Min(MathF.Sqrt(Math.Max(0,1.1f*brake*room)),room*(target?1.65f:.94f));
            want=Math.Min(want,speed+closingLimit);
            following=true;
        }
        if((following||ai.IsOvertaking||opponent[id]!=null||wake>.015f)&&want>ai.TargetSpeed+.035f)Request(ai,want);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="set_TargetSpeed")]
    static extern void Request(AiState ai,float v);
    readonly List<AiState> active=new(40);
    readonly float[] limits=new float[256];
    readonly long[] due=new long[256];
    SessionState? current;
    public Task StartAsync(CancellationToken t){if(!BeforePhysics.Subscribe(server,Tick))Log.Warning("[Grid] stock launch");return Task.CompletedTask;}
    public Task StopAsync(CancellationToken t){server.Update-=Tick;return Task.CompletedTask;}
    void Tick(ACServer s,EventArgs e){
        try{
            var race=sessions.CurrentSession;
            if(race==null||race.Configuration.Type!=SessionType.Race||race.IsStoppedByRaceControl||
                race.EndTimeMilliseconds!=0||NJAttack.Attack.FormationActive)return;
            long ms=race.SessionTimeMilliseconds;
            if(ms<100)return;
            if(race!=current){
                Array.Clear(due);Array.Clear(refresh);Array.Clear(roads);Array.Clear(pedals);current=race;
                green=ms;foreach(var move in run){move.lead=null;move.retry=0;}
            }
            float laneDt=Math.Clamp((ms-lastLane)*.001f,0,.05f);
            lastLane=ms;
            active.Clear();
            people.Clear();
            foreach(var c in manager.EntryCars){
                if(c.AiControlled)c.GetInitializedStates(active);
                else people.Add(c);
            }
            Array.Clear(opponent);
            if(ms>10700&&ms-green>=13200){
                long now=sessions.ServerTimeMilliseconds;
                foreach(var ai in active)if(run[ai.EntryCar.SessionId].lead!=null)PullOut(ai,ms,now);
                foreach(var ai in active)if(opponent[ai.EntryCar.SessionId]==null)PullOut(ai,ms,now);
            }
            foreach(var ai in active){
                var car=ai.EntryCar;
                if(ms>10700){
                    if(ms-green<13200)continue;
                    if(attackEnabled&&ai.CurrentSpeed>38&&!ai.IsOvertaking&&TyreResponse.Wake[car.SessionId]>.16f&&
                       ai.ClosestAiObstacleDistance>3&&ai.ClosestAiObstacleDistance<32&&ai.TargetSpeed>ai.CurrentSpeed-4)
                        Cooldown(ai)=Math.Max(Cooldown(ai),sessions.ServerTimeMilliseconds+175);
                    GuideLane(ai,laneDt);
                    CornerInput(ai,ms);
                    DraftFollow(ai,ms);
                    ApproachGuard(ai,sessions.ServerTimeMilliseconds);
                    var pass=run[car.SessionId];
                    if(pass.fallBack&&!pass.returning&&pass.lead is {} other&&ai.CurrentSpeed>20)
                        Request(ai,Math.Min(ai.TargetSpeed,Math.Max(10,other.CurrentSpeed-3.5f)));

                    continue;
                }
                if(!standing)continue;
                float v=ai.CurrentSpeed;
                if(!car.AiControlled||car.GetRaceControlMode()!=RaceControlBotControlMode.Automatic||
                   ai.IsOvertaking||v<1||v>53||ai.TargetSpeed>v+1.2f||Math.Abs(ai.SteeringAngleRadians)>.062f||
                   ai.Status.Velocity.LengthSquared()<.6f||car.RaceVehicleProfile is not {} profile)continue;
                if(NJAttack.Attack.Drivers?[car.SessionId] is {Available:true} d&&(d.Bend||d.Load>.38f||d.Route.EarlyTurn&&v>18))continue;
                byte id=car.SessionId;
                if(ms>=due[id]){limits[id]=Preview(ai);due[id]=ms+72;}
                float want=Math.Min(ai.InitialMaxSpeed,Math.Min(profile.TopSpeedMs,limits[id]-1.2f));
                want=Math.Min(want,v+2.1f);
                if(!(want>v+.2f))continue;
                var f=Vector3.Normalize(ai.Status.Velocity);
                bool clear=true;
                foreach(var human in people){
                    if(human.AiControlled||human.IsSpectator||human.Client?.HasSentFirstUpdate!=true)continue;
                    var r=human.Status.Position-ai.Status.Position;
                    float gap=Vector3.Dot(r,f);
                    if(gap< -2||gap>Math.Max(23,v*.55f+v*v/(2*profile.MaxBrakeDeceleration)+10))continue;
                    float lateral=(r-f*gap).Length();
                    if(lateral<3.5f||lateral<5.2f&&gap>3&&Vector3.Dot(human.Status.Velocity,f)<v-1){clear=false;break;}
                }
                if(!clear)continue;
                foreach(var lead in active){
                    if(lead==ai)continue;
                    var diff=lead.Status.Position-ai.Status.Position;
                    float gap=Vector3.Dot(diff,f);
                    if(gap<0||gap>92)continue;
                    var side=diff-f*gap;
                    var w=lead.Status.Velocity;
                    float ahead=Vector3.Dot(w,f);
                    float lat=side.Length(),next=(side+(w-ahead*f)*.48f).Length();
                    if(lat>2.85f&&next>2.7f&&ahead>Math.Min(v*.76f,4))continue;
                    float closing=Math.Max(0,v-ahead);
                    float guard=6f+v*(.155f-.078f*car.RaceAggression)+closing*.6f+
                        Math.Max(0,v*v-ahead*ahead)/(2*Math.Max(4,profile.MaxBrakeDeceleration*.80f));
                    if(ahead<.8f||gap<=guard||lead.TargetSpeed<ahead-2&&gap<guard+v*.24f||
                        lead.IsOvertaking&&gap<guard+6){clear=false;break;}
                    want=Math.Min(want,ahead+(gap-guard)*.43f);
                }
                if(clear&&want>ai.TargetSpeed&&want>v+.12f)Request(ai,want);
            }
        }catch(Exception ex){server.Update-=Tick;Log.Warning(ex,"[Grid] stock launch retained");}
    }
}

// The server may refresh its traffic decisions between two physics ticks.
// Subscribe once at startup before the fixed step; preserve every existing
// subscriber and its order, including any concurrent registration.
internal static class BeforePhysics {
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="Update")]
    static extern ref EventHandler<ACServer,EventArgs>? Updates(ACServer server);
    internal static bool Subscribe(ACServer server,EventHandler<ACServer,EventArgs> f){
        try{
            ref var source=ref Updates(server);
            for(int retry=0;retry<5;retry++){
                var current=Volatile.Read(ref source);
                if(current==null||!current.GetInvocationList().Any(x=>x.Target is AiUpdater))return false;
                if(ReferenceEquals(Interlocked.CompareExchange(ref source,f+current,current),current))return true;
            }
        }catch(Exception ex){Log.Warning(ex,"[Grid] server update hook unavailable");}
        return false;
    }
}


// Post-race service. The result table, including lapped cars, is the authority.
// Only finished AI slots can enter this controller. A missing or mismatched
// pit spline leaves the normal circuit driver active at a reduced speed.
internal sealed class ReturnLap(ACServer server,EntryCarManager cars,SessionManager sessions,
    ACServerConfiguration config,RaceBotPhysicsWorld? world=null):IHostedService {
    sealed class Runner {
        internal required AiState Ai;
        internal float Original,Limit,At,Distance,Stop;
        internal long Start;
        internal int Point,Recovery;
        internal bool InPit,Parked,Detached;
    }
    readonly Runner?[] row=new Runner?[256];
    readonly bool[] told=new bool[256];
    readonly List<AiState> bots=new(40);
    Vector3[] lane=Array.Empty<Vector3>();
    float[] along=Array.Empty<float>();
    float length,cruise,entry,stop,duration,timeLimit=1800;
    readonly RaceGridPose?[] boxes=new RaceGridPose?[256];
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="HasReliableTrackSurface")]
    static extern bool Surface(RaceBotPhysicsWorld w,Vector3 p,float tolerance,bool physical,Vector3? from,float margin);
    bool Usable(Vector3 p)=>world!=null&&Surface(world,p,1.65f,false,null,.25f);
    bool ready,checkedLane,done,disabled;
    long finish,deadline,humanUntil,last;
    SessionState? race;
    int parked,assigned;
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="set_InitialMaxSpeed")]
    static extern void Cap(AiState ai,float speed);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="set_MaxSpeed")]
    static extern void Limit(AiState ai,float speed);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="set_TargetSpeed")]
    static extern void Target(AiState ai,float speed);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="set_CurrentSpeed")]
    static extern void Speed(AiState ai,float speed);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="ApplyStatusTelemetry")]
    static extern void PublishStatus(AiState ai);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_steeringAngleRadians")]
    static extern ref float Wheel(AiState ai);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_racePhysicsWorld")]
    static extern ref RaceBotPhysicsWorld? Solver(AiState ai);
    static readonly Func<Quaternion,Vector3>? Angles=typeof(RaceBotPhysicsWorld).Assembly
        .GetType("AssettoServer.Server.Ai.Physics.RacePhysicsMath")?.GetMethod("ToProtocolRotation")?.CreateDelegate<Func<Quaternion,Vector3>>();
    public Task StartAsync(CancellationToken ct){
        try{
            string root=AppContext.BaseDirectory;
            var f=new FileInfo(Path.Combine(root,"formation-662.pit"));
            if(!f.Exists||f.Length<1||f.Length>618000)return Task.CompletedTask;
            using var r=new BinaryReader(f.OpenRead());
            if(r.ReadByte()!=1)return Task.CompletedTask;
            var fields=File.ReadAllText(Path.Combine(root,"formation-662.txt")).Trim().Split('|');
            length=Math.Clamp(int.Parse(fields[2],CultureInfo.InvariantCulture),250,300000);
            cruise=Math.Clamp(int.Parse(fields[1],CultureInfo.InvariantCulture)*.80f,82,120)/3.6f;
            if(f.Length>=5&&world!=null&&Angles!=null){
                int n=r.ReadInt32();
                if(n is >=0 and <=50000&&f.Length>=5+12*n){
                    var path=new List<Vector3>(n);
                    var dist=new List<float>(n);
                    float sum=0;
                    for(int i=0;i<n;i++){
                        var p=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                        if(!float.IsFinite(p.LengthSquared())){path.Clear();break;}
                        float step=path.Count>0?Vector3.Distance(p,path[^1]):0;
                        if(step>18){path.Clear();break;}
                        if(path.Count>0&&step<.4f)continue;
                        path.Add(p);dist.Add(sum+=step);
                    }
                    if(path.Count>=24&&sum>85&&sum<Math.Min(12000,length*.88f)){
                        lane=path.ToArray();along=dist.ToArray();
                    }
                    r.BaseStream.Position=5+12*n;
                    {
                        if(f.Length>=9+12*n){
                            int total=r.ReadInt32();
                            if(total is >=0 and <=254&&(f.Length==9+12*n+68*total||f.Length==17+12*n+68*total)){
                                for(int i=0;i<total;i++){
                                    int id=r.ReadInt32();
                                    var m=new Matrix4x4(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),
                                        r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),
                                        r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),
                                        r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                                    if(id<0||id>=254||!Matrix4x4.Decompose(m,out _,out var q,out var pos)||
                                        !float.IsFinite(pos.LengthSquared()+q.LengthSquared())||q.LengthSquared()<.6f||
                                        Vector3.Transform(Vector3.UnitY,q).Y<.80f)continue;
                                    boxes[id]=new RaceGridPose(pos,Quaternion.Normalize(q));
                                }
                                if(f.Length-r.BaseStream.Position==8){
                                    float pace=r.ReadSingle(),minutes=r.ReadSingle();
                                    if(pace is >=40 and <=240)cruise=pace/3.6f;
                                    if(minutes is >=0 and <=30)timeLimit=Math.Max(15,minutes*60);
                                }
                            }
                        }
                    }
                }
            }
            if(!BeforePhysics.Subscribe(server,Before))return Task.CompletedTask;
            server.Update+=After;
            Log.Information("[InLap] enabled, cruise {Pace:F0} km/h, pit samples {Samples}",cruise*3.6f,lane.Length);
        }catch(Exception ex){Log.Warning(ex,"[InLap] unavailable, normal finish");}
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken token){
        disabled=true;server.Update-=Before;server.Update-=After;Restore();return Task.CompletedTask;
    }
    void Restore(){
        foreach(var d in row)if(d!=null){
            if(d.Detached){Solver(d.Ai)=world;d.Detached=false;}
            if(!d.Ai.Initialized)continue;
            Cap(d.Ai,d.Original);Limit(d.Ai,d.Original);
            if(d.InPit&&d.Ai.EntryCar.AiControlled&&d.Ai.EntryCar.GetRaceControlMode()==RaceControlBotControlMode.Stopped)
                d.Ai.EntryCar.TrySetRaceControlMode(RaceControlBotControlMode.Automatic);
        }
        if(race!=null&&finish!=0&&!race.HasSentRaceOverPacket)race.EndTimeMilliseconds=finish;
        Array.Clear(row);Array.Clear(told);
        parked=assigned=0;ready=checkedLane=done=false;finish=deadline=humanUntil=last=0;
    }
    void CheckLane(AiState ai){
        checkedLane=true;
        if(lane.Length==0)return;
        var points=GridRelease.Spline(ai).Points;
        var layout=GridRelease.Layout(ai);
        if(layout==null||layout.IsPointToPoint||layout.Route.Count<40)return;
        float best=11*11;
        int near=-1;
        var f=Vector3.Normalize(lane[Math.Min(lane.Length-1,6)]-lane[0]);
        foreach(int j in layout.Route){
            float q=Vector3.DistanceSquared(points[j].Position,lane[0]);
            if(q>=best||(uint)points[j].NextId>=points.Length)continue;
            var v=Vector3.Normalize(points[points[j].NextId].Position-points[j].Position);
            if(!(Vector3.Dot(f,v)>.72f))continue;
            near=j;best=q;
        }
        if(near<0||!ReferenceEquals(Solver(ai),world))return;
        length=layout.LengthMeters;
        entry=layout.DistanceFromStart(near,0,points);
        if(entry<length*.35f)entry+=length;
        // Inspect the physics actually loaded for this layout. Some servers
        // bake a ribbon near the racing line only. Never drive off its edge.
        stop=along[^1]*.64f;
        float previous=-4;
        for(int i=1;i<lane.Length-1&&along[i]<stop+15;i++){
            if(along[i]<previous+1.5f)continue;
            previous=along[i];
            var side=Vector3.Normalize(Vector3.Cross(Vector3.UnitY,lane[i+1]-lane[i-1]));
            if(!Usable(lane[i])||!Usable(lane[i]+1.22f*side)||!Usable(lane[i]-1.22f*side)){
                stop=Math.Max(0,along[i]-38);break;
            }
        }
        int count=0,missing=0;
        foreach(var car in cars.EntryCars){
            int id=car.SessionId;
            if(!car.AiControlled)continue;
            if(boxes[id] is {} box){
                float bestD=float.PositiveInfinity,where=0;
                for(int i=0;i<lane.Length;i++){
                    float e=Vector3.DistanceSquared(box.Position,lane[i]);
                    if(e<bestD){bestD=e;where=along[i];}
                }
                if(bestD>55*55||where<20||where>along[^1]-10||
                    boxes.Take(id).Any(b=>b is {} v&&Vector3.DistanceSquared(v.Position,box.Position)<4*4))boxes[id]=null;
                else{count++;stop=Math.Min(stop,Math.Max(12,where-12));}
            }
            if(boxes[id]==null)missing++;
        }
        if(missing>0&&stop<missing*9+30)return;
        if(stop<10&&missing==0)stop=0;
        Log.Information("[InLap] checked surface to {End:F1} m, {Count} assigned boxes, {Missing} missing",stop,count,missing);
        ready=true;
        Log.Information("[InLap] entry {At:F0}/{Length:F0} m, pit lane {Pit:F0} m",entry,length,along[^1]);
    }
    void Fault(Exception ex){
        disabled=true;
        try{Restore();}catch(Exception other){Log.Warning(other,"[InLap] cleanup");}
        Log.Warning(ex,"[InLap] normal results restored");
    }
    void Before(ACServer sender,EventArgs args){
        if(disabled)return;
        try{
            var session=sessions.CurrentSession;
            if(session!=race){Restore();race=session;}
            if(session==null||session.Configuration.Type!=SessionType.Race||session.Configuration.IsTimedRace||
               session.IsStoppedByRaceControl||session.HasSentRaceOverPacket||session.EndTimeMilliseconds==0||
               session.Results==null||NJAttack.Attack.FormationActive)return;
            var now=sessions.ServerTimeMilliseconds;
            if(finish==0){
                finish=session.EndTimeMilliseconds;
                duration=Math.Min(timeLimit,Math.Clamp(length/Math.Min(cruise*.72f,29)+95,65,1800));
                deadline=finish+(long)(1000*(duration+Math.Clamp(config.Server.RaceOverTime,30,600)));
                Log.Information("[InLap] classified leader, individual finish gates active");
            }
            if(!done)session.EndTimeMilliseconds=now+500;
            float dt=Math.Clamp((now-last)*.001f,.005f,.05f);
            last=now;
            bool complete=true,humansHome=true;
            bots.Clear();
            foreach(var car in cars.EntryCars){
                byte id=car.SessionId;
                if(car.IsSpectator||!session.Results.TryGetValue(id,out var result)||result.IsDnf)continue;
                if(!car.AiControlled&&car.Client?.HasSentFirstUpdate!=true)continue;
                if(!result.HasCompletedLastLap){
                    if(now-finish<config.Server.RaceOverTime*1000L)complete=false;
                    continue;
                }
                if(car.AiControlled){car.GetInitializedStates(bots);continue;}
                if(boxes[id] is not {} bay||Vector3.DistanceSquared(car.Status.Position,bay.Position)>12*12||
                    car.Status.Velocity.LengthSquared()>2.25f)humansHome=false;
                if(!told[id]&&car.Client is {} client){
                    told[id]=true;humanUntil=now+(long)(duration*1000);
                    client.SendChatMessage("[回场圈] 你的比赛成绩已记录，请逐渐减速，保持间距并自行驶回维修区。");
                }
            }
            foreach(var ai in bots){
                var car=ai.EntryCar;
                byte id=car.SessionId;
                if(!ai.Initialized||!car.AiControlled||car.Client!=null)continue;
                var d=row[id];
                if(d==null||d.Ai!=ai){
                    if(car.GetRaceControlMode()!=RaceControlBotControlMode.Automatic||world==null)continue;
                    if(!checkedLane)CheckLane(ai);
                    row[id]=d=new Runner { Ai=ai,Original=ai.InitialMaxSpeed,Limit=Math.Max(cruise,ai.CurrentSpeed),Start=now };
                    Log.Debug("[InLap] car {Id} finished at {Time}, {Speed:F0} km/h",id,now,ai.CurrentSpeed*3.6f);
                }
                if(!d.InPit){
                    if(car.GetRaceControlMode()!=RaceControlBotControlMode.Automatic)continue;
                    Cool(d,dt,now);
                }
                if(d.InPit&&car.GetRaceControlMode()==RaceControlBotControlMode.Stopped)DrivePit(d,dt);
                if(!d.Parked&&now-d.Start<duration*1000)complete=false;
            }
            if(!done&&(now>=deadline||complete&&(humansHome||now>=humanUntil))){
                done=true;
                session.EndTimeMilliseconds=finish;
                Log.Information("[InLap] result screen released, parked {Parked}/{Count}, elapsed {Seconds:F1}s",parked,bots.Count,(now-finish)*.001);
            }
        }catch(Exception ex){Fault(ex);}
    }
    void Cool(Runner d,float dt,long now){
        var ai=d.Ai;
        var car=ai.EntryCar;
        float v=Math.Max(0,ai.CurrentSpeed);
        d.Distance+=v*dt;
        float desired=cruise;
        if(ready&&d.Distance>entry*.52f&&car.GetRaceAiStateSnapshot()?.LapProgress is double progress){
            float delta=entry-(float)progress*length;
            if(delta>length*.5f&&d.Distance>length*.8f)delta-=length;
            if(delta<Math.Max(600,cruise*cruise/4+60)&&delta> -45){
                desired=Math.Min(cruise,MathF.Sqrt(17*17+2*2.5f*Math.Max(0,delta-10)));
                if(delta<=3&&v<23&&Vector3.DistanceSquared(ai.Status.Position,lane[0])<13*13&&
                   world!.TryGetBotState(car.SessionId,out var b)&&
                   Vector3.Dot(Vector3.Transform(Vector3.UnitZ,b.Orientation),Vector3.Normalize(lane[5]-lane[0]))>.78f&&
                   car.TrySetRaceControlMode(RaceControlBotControlMode.Stopped)){
                    d.InPit=true;d.Stop=stop;assigned++;d.Recovery=b.RecoveryCount;
                    Log.Debug("[InLap] car {Id} entering pit lane at {Speed:F1} km/h",car.SessionId,v*3.6f);
                    return;
                }
            }
        }
        // No finish-line brake check. Keep the normal planner in charge
        // of obstacles and bends. End the initial coast after 1.5 seconds.
        float ceiling=Math.Min(d.Original,Math.Max(desired,d.Limit-(now-d.Start<1500?.75f:2.85f)*dt));
        d.Limit=ceiling;
        Cap(ai,ceiling);
        if(ai.MaxSpeed>ceiling)Limit(ai,ceiling);
        if(ai.TargetSpeed>ceiling)Target(ai,ceiling);
        if((!ready&&d.Distance>length*.98f)||(ready&&d.Distance>Math.Max(entry+80,length*1.04f))){
            // Some mod layouts have garage nodes but no usable pit spline.
            // Complete a slow circuit, then use only a verified vacant bay.
            if(boxes[car.SessionId] is {} box&&world!=null&&
                Vector3.DistanceSquared(box.Position,ai.Status.Position)<MathF.Pow(Math.Clamp(length*.33f,250,1800),2)&&
                Vacant(car,box)&&car.TrySetRaceControlMode(RaceControlBotControlMode.Stopped)){
                d.InPit=true;d.Stop=0;assigned++;
                world.TeleportBot(car.SessionId,box);
                world.SetBotControl(car.SessionId,new RaceBotPhysicsControl(false,true,box.Position,box.Position,
                    Vector3.Transform(Vector3.UnitZ,box.Orientation),0,1,1,1));
                d.Parked=true;parked++;
                Log.Information("[InLap] slot {Id} returned to assigned bay without pit path",car.SessionId);
            }else if(d.Distance>length*1.02f)d.Parked=true;
        }
    }
    bool Vacant(EntryCar car,RaceGridPose slot){
        foreach(var other in cars.EntryCars){
            if(other==car||other.IsSpectator)continue;
            if(other.AiControlled){
                if(world!.TryGetBotState(other.SessionId,out var b)&&Vector3.DistanceSquared(b.Position,slot.Position)<25)return false;
            }else if(other.Client?.HasSentFirstUpdate==true&&Vector3.DistanceSquared(other.Status.Position,slot.Position)<36)return false;
        }
        return true;
    }
    Vector3 Point(float metre){
        int j=Array.BinarySearch(along,metre);
        if(j>=0)return lane[j];
        j=~j;
        if(j==0)return lane[0];
        if(j>=along.Length)return lane[^1];
        return Vector3.Lerp(lane[j-1],lane[j],(metre-along[j-1])/(along[j]-along[j-1]));
    }
    // AC's circuit-only controller would treat the pit wall as an off-course
    // error. Give just this finished driver a pit steering target for one
    // fixed step. Keep the same rigid body, actual suspension and collisions.
    void DrivePit(Runner d,float dt){
        var ai=d.Ai;
        var car=ai.EntryCar;
        byte id=car.SessionId;
        if(world==null||!world.TryGetBotState(id,out var b)||car.RaceVehicleProfile is not {} carData)return;
        if(d.Parked){d.Detached=true;Solver(ai)=null;return;}
        float best=float.PositiveInfinity;
        int ix=d.Point;
        for(int i=Math.Max(0,d.Point-2);i<lane.Length&&i<=d.Point+18;i++){
            float e=Vector3.DistanceSquared(b.Position,lane[i]);
            if(e<best){best=e;ix=i;}
        }
        d.Point=Math.Max(ix,d.Point);
        d.At=along[d.Point];
        float left=d.Stop-d.At;
        float v=Math.Max(0,b.ForwardSpeed);
        float wanted=Math.Min(15.4f,MathF.Sqrt(4.2f*Math.Max(0,left-1)));
        var forward=Vector3.Transform(Vector3.UnitZ,b.Orientation);
        foreach(var c in cars.EntryCars){
            if(c==car||c.IsSpectator||!c.AiControlled&&c.Client?.HasSentFirstUpdate!=true)continue;
            Vector3 rel;float speed;
            if(c.AiControlled){
                if(!world.TryGetBotState(c.SessionId,out var other))continue;
                rel=other.Position-b.Position;speed=other.ForwardSpeed;
            }else{rel=c.Status.Position-b.Position;speed=Vector3.Dot(c.Status.Velocity,forward);}
            float gap=Vector3.Dot(rel,forward);
            if(gap<=0||gap>65||(rel-gap*forward).LengthSquared()>10)continue;
            float leader=Math.Max(0,speed);
            wanted=Math.Min(wanted,MathF.Sqrt(Math.Max(0,leader*leader+6*(gap-7.2f))));
        }
        if(left<=1.2f)wanted=0;
        // Park in the actual AC_PIT_n slot after running the usable pit
        // approach. A missing collision surface must never strand the queue.
        bool stopNow=(left<=2.6f&&v<4)||left<=.4f||b.RecoveryCount!=d.Recovery||best>12*12;
        if(!stopNow&&boxes[id]==null&&wanted<.1f&&v<.45f&&left<assigned*9+3)stopNow=true;
        if(stopNow&&boxes[id] is {} slot){
            stopNow=Vacant(car,slot);
            if(stopNow)world.TeleportBot(id,slot);
            else wanted=0;
        }
        if(stopNow){
            d.Parked=true;parked++;
            Log.Information("[InLap] car {Id} stationary, pit m {At:F0}, remaining {Left:F1}, error {Error:F2}, recovery {Recovery}",
                id,d.At,left,MathF.Sqrt(best),b.RecoveryCount-d.Recovery);
        }
        var centre=Point(d.At);
        var target=Point(d.At+Math.Clamp(v*.85f+3.5f,6,18));
        var direction=Vector3.Normalize(target-centre);
        world.SetBotControl(id,new RaceBotPhysicsControl(false,stopNow,centre,target,direction,wanted,
            Math.Min(2.2f,car.AiAcceleration),Math.Min(4f,carData.MaxBrakeDeceleration),carData.LateralGripG,
            RecoveryPosition:centre));
        // Defer only the automatic circuit controller between the two hooks.
        // The body stays registered. A bay reset is allowed only after entry.
        d.Detached=true;Solver(ai)=null;
    }
    void After(ACServer sender,EventArgs args){
        if(disabled||assigned==0)return;
        try{
            foreach(var d in row){
                if(d==null||!d.Detached)continue;
                var ai=d.Ai;
                Solver(ai)=world;d.Detached=false;
                if(!ai.Initialized||!ai.EntryCar.AiControlled||world==null||
                    !world.TryGetBotState(ai.EntryCar.SessionId,out var b))continue;
                Speed(ai,Math.Max(0,b.ForwardSpeed));Wheel(ai)=b.SteeringAngleRadians;
                ai.Acceleration=b.LongitudinalAcceleration;
                var status=ai.Status;
                status.Timestamp=sessions.ServerTimeMilliseconds;
                status.Position=b.ProtocolPosition;
                status.Rotation=Angles!(b.Orientation);
                status.Velocity=b.Velocity;
                PublishStatus(ai);
            }
        }catch(Exception ex){Fault(ex);}
    }
}
