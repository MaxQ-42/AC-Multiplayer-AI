#nullable enable
using System;
using System.IO;
using System.Linq;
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
        if(fields.Length!=5)throw new InvalidDataException("Invalid formation configuration");
        NJAttack.Attack.FormationActive=fields[3]=="1";
        if(fields[3]=="1")builder.RegisterType<Formation>().As<IHostedService>().SingleInstance();
        if(fields[4]=="1")builder.RegisterType<NJAttack.Attack>().As<IHostedService>().SingleInstance();
    }
}

// The server is the only authority. No incoming network commands, voting or remote toggles.
[OnlineEvent(Key="ACMAI_Formation_662")]
public sealed class Notice:OnlineEvent<Notice>{
    [OnlineEventField(Name="gap")] public ushort Gap;
    [OnlineEventField(Name="ahead")] public byte Ahead;
    [OnlineEventField(Name="phase")] public byte Phase;
    [OnlineEventField(Name="pace")] public byte Pace;
    [OnlineEventField(Name="slot")] public byte Slot;
    [OnlineEventField(Name="speed")] public byte Speed;
}

public sealed class Pacer {
    public int Cruise {get;}
    public double Length {get;}
    public int Phase {get;private set;}
    public double Progress {get;private set;}
    public double Pace {get;private set;}
    public bool Released=>Phase==4;
    public Pacer(int cruise,double length){
        if(cruise<50||cruise>160||length<250||length>300000)throw new ArgumentOutOfRangeException();
        Cruise=cruise;Length=length;Pace=cruise;
    }
    public void Release(){Phase=4;Pace=0;}
    public void Step(long elapsed,double leader,uint laps){
        if(Released)return;
        if(double.IsFinite(leader))Progress=Math.Max(Progress,leader);
        if(elapsed<0){Phase=0;return;}
        double left=Math.Max(0,(1-Progress)*Length),approach=Math.Min(1250,Length*.26);
        double end=Math.Min(300,Length*.08);
        double mix=Math.Clamp((approach-left)/Math.Max(1,approach-end),0,1);
        Pace=Cruise-(Cruise-Math.Min(Cruise,80))*mix;
        Phase=left<=end?3:left<=approach?2:1;
        // A server-recorded lap is decisive even if a client's spline data is unavailable.
        if(laps>=1||Progress>=1.0001)Release();
        // A broken spline or lost telemetry must never leave a full field pace-limited forever.
        if(elapsed>=Math.Max(90000,45000+Length*3600/Math.Min(Cruise,80)*2.25))Release();
    }
    public double GapTarget(int index,double leader,double car,double front=-99){
        if(Released)return double.PositiveInfinity;
        double spacing=Phase>=2?9.5:13.0;
        double delta=(leader-car)*Length-index*spacing;
        double cap=index==0?Pace:Pace+Math.Clamp(delta*1.2,-Pace*.70,12);
        if(index!=0&&front> -2){
            double gap=(front-car)*Length;
            if(gap<spacing)cap=Math.Min(cap,Math.Max(10,Pace+(gap-spacing)*3.2));
        }
        return Math.Clamp(cap,10,Math.Min(165,Cruise+12));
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
    int cruise,meters,lastPhase=-1;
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
    bool failed,done;
    // Public speed properties have non-public setters in this server build.
    // Bind once, and fail at startup on a version mismatch. Never modify human controls.
    static Action<AiState,float> Setter(string name)=>typeof(AiState).GetProperty(name)!
        .GetSetMethod(true)!.CreateDelegate<Action<AiState,float>>();
    static readonly Action<AiState,float> initial=Setter("InitialMaxSpeed"),
        ceiling=Setter("MaxSpeed"),target=Setter("TargetSpeed");
    public Task StartAsync(CancellationToken ct){
        string path=Path.Combine(AppContext.BaseDirectory,"formation-662.txt");
        var fields=File.ReadAllText(path).Trim().Split('|');
        if(fields.Length!=5||fields[0]!=config.Server.Track.Split('/').Last())throw new InvalidDataException("Formation setting does not match selected track");
        cruise=int.Parse(fields[1],CultureInfo.InvariantCulture);
        meters=int.Parse(fields[2],CultureInfo.InvariantCulture);
        pacer=new Pacer(cruise,meters);
        _=initial.Method;
        _=Notice.PacketType;
        scripts.AddScript(Hud,"formation-662.lua");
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
        passAfter.Clear();originals.Clear();
    }
    void Begin(SessionState state){
        NJAttack.Attack.FormationActive=true;Restore();session=state;sessionKey=Guid.NewGuid().ToString("N");checkGo=0;
        order=(state.Grid??throw new InvalidDataException("No formation grid")).Where(c=>!c.IsSpectator).Select(c=>c.SessionId).ToArray();
        Array.Clear(seen);Array.Clear(positions);Array.Clear(prev);
        lastPhase=-1;lastNotice=-5000;done=false;greenAt=0;
        pacer=new Pacer(cruise,meters);
        Log.Information("[Formation] new grid, {Count} cars, one formation lap",order.Length);
    }
    double? Distance(EntryCar car){
        if(car.AiControlled)return car.GetRaceAiStateSnapshot()?.LapProgress;
        if(car.Client?.HasSentFirstUpdate!=true)return null;
        return car.Status.NormalizedPosition;
    }
    void Update(ACServer source,EventArgs args){
        if(failed)return;
        try{Tick();}
        catch(Exception ex){
            failed=true;NJAttack.Attack.FormationActive=false;Restore();Publish(4);Log.Error(ex,"[Formation] control released");
            manager.BroadcastChat("Formation unavailable - GREEN / free to race.");
        }
    }
    void Tick(){
        var state=sessions.CurrentSession;
        if(state==null||state.Configuration.Type!=SessionType.Race){
            if(session!=null){Restore();Publish(4);session=null;done=false;}return;
        }
        long now=sessions.ServerTimeMilliseconds;
        if(now-lastTick<50)return;
        lastTick=now;
        // A real restart creates a new SessionState. Time changes, new laps, joins and
        // countdown corrections in an existing race must never arm formation again.
        if(!ReferenceEquals(session,state))Begin(state);
        if(done||order.Length==0)return;
        long elapsed=state.SessionTimeMilliseconds;
        if(state.IsStoppedByRaceControl)return;
        Array.Clear(current);
        double far=-1;
        for(int i=0;i<order.Length;i++){
            byte id=order[i];var car=manager.EntryCars[id];
            double? sample=Distance(car);
            if(sample is not double u||!double.IsFinite(u)||u<0||u>1)continue;
            if(!seen[id]||elapsed<0){
                positions[id]=u>.5?u-1:u;seen[id]=true;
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
        if(pacer.Released&&greenAt==0){Restore();greenAt=now;NJAttack.Attack.FormationActive=false;}
        if(greenAt!=0&&now-greenAt>5500){done=true;return;}
        bool notice=lastPhase!=phase||now-lastNotice>=(phase==0?500:phase==4?350:150);
        if(phase!=lastPhase){
            Publish(phase);
            manager.BroadcastChat(phase switch {
                0=>"Rolling start: one formation lap after lights out.",
                1=>"Formation: hold position, target "+cruise+" km/h. No overtaking.",
                2=>"Form up, hold position. Approach the start line.",
                3=>"Stay in line. Wait for GREEN.",
                _=>"GREEN - race now!"
            });
            Log.Information("[Formation] phase {Phase} after {Seconds}s; leader {Progress:F3}, laps {Laps}",phase,elapsed/1000,pacer.Progress,state.LeaderLapCount);
            lastPhase=phase;
        }
        for(int i=0;i<order.Length;i++){
            byte id=order[i];var car=manager.EntryCars[id];
            double lead=seen[order[0]]&&far-positions[order[0]]<.12?positions[order[0]]:far;
            int prior=i-1;
            while(prior>=0&&!current[order[prior]])prior--;
            double front=prior<0?-99:positions[order[prior]];
            ushort gap=ushort.MaxValue;
            if(current[id]&&prior>=0){
                double m=(front-positions[id])*meters;
                if(m< -1)gap=65534;
                else if(m<6553.3)gap=(ushort)Math.Clamp((int)Math.Round(10*m),0,65533);
            }
            double speed=seen[id]?pacer.GapTarget(i,lead,positions[id],front):pacer.Pace;
            if(car.AiControlled&&!pacer.Released){
                scratch.Clear();car.GetInitializedStates(scratch);
                foreach(var ai in scratch){
                    if(ai.InitialMaxSpeed<=0)continue;
                    if(!originals.TryGetValue(ai,out float normal))originals[ai]=normal=ai.InitialMaxSpeed;
                    // Suppress voluntary passes only. Keep the native stopped-obstacle path active.
                    if(!passAfter.ContainsKey(ai))passAfter[ai]=(long)cooldown.GetValue(ai)!;
                    cooldown.SetValue(ai,now+500L);
                    float cap=Math.Min(normal,(float)(speed/3.6));
                    initial(ai,cap);ceiling(ai,Math.Min(cap,ai.MaxSpeed));
                    if(ai.TargetSpeed>cap)target(ai,cap);
                }
            }else if(notice&&car.Client is {} driver){
                driver.SendPacket(new Notice{Gap=gap,Ahead=(byte)(prior+1),Phase=(byte)phase,Pace=(byte)Math.Round(pacer.Pace),Slot=(byte)(i+1),Speed=pacer.Released?(byte)0:(byte)Math.Round(speed)});
            }
        }
        if(notice)lastNotice=now;
    }

    // Server-provided display only. Offline Rolling Start remains disabled online.
    const string Hud="""
-- Server event only. No throttle or steering control on clients.
local state,expires=nil,0
ac.OnlineEvent({
  ac.StructItem.key('ACMAI_Formation_662'),
  gap=ac.StructItem.uint16(),
  phase=ac.StructItem.byte(),
  pace=ac.StructItem.byte(),
  slot=ac.StructItem.byte(),
  speed=ac.StructItem.byte(),
  ahead=ac.StructItem.byte()
},function(sender,m)
  if sender~=nil or m.phase>4 then return end
  state={phase=m.phase,slot=m.slot,speed=m.speed,pace=m.pace,gap=m.gap,ahead=m.ahead}
  expires=ui.time()+1.8
end)
function script.drawUI()
  if not state or ui.time()>expires or ac.getSim().isReplayActive then return end
  local s=state
  local green=s.phase==4
  local car=ac.getCar(0)
  local kmh=car and car.speedKmh or 0
  local target=s.phase==0 and s.pace or s.speed
  local width=s.phase>=2 and 9.5 or 13
  local gap=s.gap/10
  local alert=false
  local text=s.phase==0 and '灯灭后跟车' or s.phase==3 and '保持位置 · 等待绿旗' or s.phase==2 and '收拢车阵' or '暖胎圈 · 禁止超车'
  local dist=s.slot==1 and '领跑车' or '等待前车数据'
  if s.slot>1 and s.ahead>0 then
    if s.gap==65534 then
      dist='已超过队列前车'
      text='安全恢复顺位'
      alert=true
    elseif s.gap<65534 then
      dist=string.format('前车 P%02d    %.1f m',s.ahead,gap)
      if s.phase>0 and gap<width-3 then text='过近 · 减速';alert=true
      elseif s.phase>0 and gap>width+8 then text='保持安全 · 跟上车阵' end
    end
  end
  if s.phase>0 and kmh>target+6 and not alert then text='减速 · 保持车距';alert=true end
  local size=ui.windowSize()
  local scale=math.max(0.62,math.min(1.55,size.x/1460,size.y/820))
  local origin=vec2(size.x/2,size.y*0.145)
  local function xy(x,y) return origin+vec2(x*scale,y*scale) end
  local white=rgbm(1,1,1,1)
  local signal=green and rgbm(0.15,1,0.50,1) or alert and rgbm(1,0.33,0.22,1) or rgbm(1,0.71,0.20,1)
  local function label(t,y,pt,color)
    ui.dwriteDrawTextClipped(t,pt*scale,xy(-280,y-15),xy(280,y+15),ui.Alignment.Center,ui.Alignment.Center,false,color)
  end
  ui.drawRectFilled(xy(-280,-50),xy(280,51),rgbm(0.032,0.043,0.058,0.95),9*scale)
  ui.drawRectFilled(xy(-280,-50),xy(-275,51),signal,5*scale)
  for i=-2,2 do
    local p=xy(i*37,-28)
    ui.drawCircleFilled(p,13*scale,green and rgbm(0.04,0.47,0.23,1) or rgbm(0.15,0.18,0.20,1),32)
    ui.drawCircleFilled(p,9*scale,green and signal or rgbm(0.06,0.075,0.09,1),32)
  end
  if green then
    label('绿旗    /    GREEN',4,26,signal)
    label('正赛开始  ·  允许超车',32,16,white)
  else
    label(string.format('P%02d     %s     %d km/h',s.slot,text,target),4,20,alert and signal or white)
    label(string.format('%s     /     当前 %d km/h',dist,math.floor(math.max(0,kmh)+0.5)),32,16,signal)
  end
end
""";
}
