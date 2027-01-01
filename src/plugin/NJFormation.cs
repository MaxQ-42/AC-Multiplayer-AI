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
        if(fields.Length!=12)throw new InvalidDataException("Invalid formation configuration");
        NJAttack.Attack.FormationActive=fields[3]=="1";
        if(fields[3]=="1")builder.RegisterType<Formation>().As<IHostedService>().SingleInstance();
        if(fields[10]=="1" && fields[0]=="rt_daytona" && fields[11]=="layout_imsa_2026")
            builder.RegisterType<Banking>().As<IHostedService>().SingleInstance();
        if(fields[4]=="1")builder.RegisterType<NJAttack.Attack>().As<IHostedService>().SingleInstance();
    }
}

// The server is the only authority. No incoming network commands, voting or remote toggles.
[OnlineEvent(Key="ACMAI_Formation_664")]
public sealed class Notice:OnlineEvent<Notice>{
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
    readonly double gather,ready,launch;
    readonly bool daytona;
    public Pacer(int cruise,double length,int mode=3,int roll=110,int close=80,int sprint=165,int signal=0,bool bank=false){
        if(cruise<50||cruise>210||length<250||length>300000||mode<1||mode>3||
            roll<50||roll>180||close<50||close>160||sprint<close||sprint>240||signal<0||signal>400)
            throw new ArgumentOutOfRangeException();
        style=mode;Cruise=cruise;Length=length;entry=roll;pack=close;line=sprint;daytona=bank;
        gather=Math.Min(1250,Length*.26);
        ready=Math.Min(420,Length*.095);
        Signal=Legacy?0:Math.Min(signal,Length*.055);
        launch=style==1&&Signal>0?Signal+Math.Min(35,Signal*.2):Signal;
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
                Pace=Mix(pack,Math.Min(line,pack+12),(launch-left)/(launch-Signal));Stage=5;
            }
        }
        if(laps>=1||Progress>=1.0001||Signal>0&&left<=Signal)Release(false);
        if(elapsed>=Math.Max(90000,45000+Length*3600/Math.Min(Math.Min(Cruise,80),Math.Min(entry,pack))*2.25))Release();
    }
    public double GapTarget(int index,double leader,double car,double front=-99){
        if(Released){
            if(Free||car>=1)return double.PositiveInfinity;
            // Light is green. Ramp the ceiling over each car's run to the
            // line, never change its actual acceleration, power or position.
            double run=Math.Clamp(1-(1-car)*Length/Math.Max(1,Signal),0,1);
            double from=style==1&&Signal>0?Math.Min(line,pack+12):pack;
            return Math.Sqrt(from*from+(line*line-from*from)*run);
        }
        double delta=(leader-car)*Length-index*Spacing;
        double headroom=Legacy?12:Phase==3?5:24;
        double cap=index==0?Pace:Pace+Math.Clamp(delta*(Legacy?1.2:.68),-Pace*(Legacy?.70:.32),headroom);
        if(index!=0&&front> -2){
            double gap=(front-car)*Length;
            if(gap<Spacing)cap=Math.Min(cap,Math.Max(10,Pace+(gap-Spacing)*3.2));
            else if(!Legacy)cap=Math.Min(cap,Pace+4+1.35*(gap-Spacing));
        }
        if(daytona&&!Legacy){
            double bend=Blend((car-.115)/.035)*Blend((.215-car)/.028);
            cap=Math.Min(cap,Mix(232,105,bend));
            double stop=Blend((car-.588)/.057)*Blend((.732-car)/.028);
            cap=Math.Min(cap,Mix(232,125,stop));
        }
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
        cruise=int.Parse(fields[1],CultureInfo.InvariantCulture);
        meters=int.Parse(fields[2],CultureInfo.InvariantCulture);
        mode=int.Parse(fields[5],CultureInfo.InvariantCulture);roll=int.Parse(fields[6],CultureInfo.InvariantCulture);
        pack=int.Parse(fields[7],CultureInfo.InvariantCulture);line=int.Parse(fields[8],CultureInfo.InvariantCulture);
        zone=int.Parse(fields[9],CultureInfo.InvariantCulture);
        daytona=fields[0]=="rt_daytona"&&fields[11]=="layout_imsa_2026";
        pacer=NewPacer();lastStage=-1;
        _=initial.Method;
        _=Notice.PacketType;
        scripts.AddScript(Hud,"formation-664.lua");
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
    void Begin(SessionState state,byte[] grid){
        NJAttack.Attack.FormationActive=true;Restore();session=state;sessionKey=Guid.NewGuid().ToString("N");checkGo=0;
        order=grid;
        Array.Clear(seen);Array.Clear(positions);Array.Clear(prev);
        gridId=unchecked((byte)(gridId+1));
        lastPhase=-1;lastNotice=-5000;done=false;greenAt=0;
        pacer=NewPacer();lastStage=-1;
        Log.Information("[Formation] new grid, {Count} cars, one formation lap",order.Length);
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
                0=>"Rolling start: one formation lap after lights out.",
                1=>"Formation: follow the changing target speed. No overtaking.",
                2=>"Form up, hold position. Approach the start line.",
                3=>"Stay in line. Wait for GREEN.",
                _=>pacer.Free?"GREEN - race now!":"GREEN - accelerate, hold position until crossing the start line."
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
                    float cap=Math.Min(normal,(float)(speed/3.6));
                    initial(ai,cap);ceiling(ai,Math.Min(cap,ai.MaxSpeed));
                    if(ai.TargetSpeed>cap)target(ai,cap);
                }
            }else if(notice&&car.Client is {} driver){
                double progress=pacer.Released?1:Math.Clamp(pacer.Progress,0,1);
                if(pacer.Released&&now-greenAt>5500)continue;
                try{driver.SendPacket(new Notice{
                    Stage=pacer.Stage,Spacing=(byte)Math.Round(pacer.Spacing*10),Crossed=(byte)(released?1:0),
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
  ac.StructItem.key('ACMAI_Formation_664'),
  stage=ac.StructItem.byte(), spacing=ac.StructItem.byte(), crossed=ac.StructItem.byte(),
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
  packet={stage=m.stage,spacing=m.spacing,crossed=m.crossed,phase=m.phase,slot=m.slot,ahead=m.ahead,pace=m.pace,speed=m.speed,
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
  elseif s.slot>1 then
    advice='保持顺位 · 等待前车数据'
  end
  if s.stage==5 and tone==white then advice='平稳提速 · 等待绿旗' end
  if s.phase==0 then
    advice,tone='灯灭后依次跟车',white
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
  label((s.phase==0 or green) and stages[s.phase] or titles[s.stage] or stages[s.phase],20,90,3,194,31,accent,-1)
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

// The banking is a sustained high-speed section. Calibrate only the planner's
// braking preview on the matching layout. Never change power, grip, velocity,
// spline geometry, obstacle checks or the entry to the chicane.
public sealed class Banking(ACServer server,EntryCarManager manager,SessionManager sessions):IHostedService {
    const string Fingerprint="5D6D38F80AC08A85D55FFAF38C920DC2CCB03039BDFED2CC293BDED615FEA898";
    const System.Reflection.BindingFlags Flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    readonly Dictionary<AiState,RaceSplineLayout> originals=new();
    static readonly Action<AiState,float> limit=typeof(AiState).GetProperty("TargetSpeed")!
        .GetSetMethod(true)!.CreateDelegate<Action<AiState,float>>();
    RaceSplineLayout? tuned;
    long next;
    public Task StartAsync(CancellationToken ct){
        try{
            var file=Path.Combine(AppContext.BaseDirectory,"content","tracks","rt_daytona","layout_imsa_2026","ai","fast_lane.ai");
            using var stream=File.OpenRead(file);
            if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream))==Fingerprint)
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
    // Distance fractions and the sustained (not peak) reference in km/h.
    static double Reference(double p){
        if(p>=.466 && p<=.613)return Math.Min(307,255+(p-.466)*390);
        if(p>=.775 && p<=.934)return Math.Min(309,264+(p-.775)*362);
        if(p>.934 || p<.024)return 309;
        return 0;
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
            double p=layout.DistanceFromStart(id,0,points)/layout.LengthMeters;
            double v=Reference(p);
            if(v<=0)continue;
            float radius=radii.GetValueOrDefault(id,points[id].Radius);
            float plan=(float)(Math.Pow(v/3.6/.95,2)/(9.81*2.44));
            if(radius>=160 && radius<plan){radii[id]=plan;changes++;}
        }
        Log.Information("[Banking] Daytona 2026 high-speed preview, {Count} points",changes);
        return layout;
    }
    readonly List<AiState> states=new();
    void Update(ACServer s,EventArgs e){
        long now=sessions.ServerTimeMilliseconds;
        try{
            // The local Oreca reaches the top gear limit at about 312 km/h.
            // Cap only the planner request, never add acceleration or set velocity.
            foreach(var ai in states)
                if(ai.TargetSpeed>312f/3.6f)limit(ai,312f/3.6f);
            if(now<next)return;
            next=now+350;
            states.Clear();
            foreach(var car in manager.EntryCars)if(car.AiControlled &&
                car.Model is "yzd_oreca_07_imsa" or "yzd_oreca_07_2022" or "yzd_oreca_07_2021" or "yzd_oreca_07_2017")
                car.GetInitializedStates(states);
            foreach(var ai in states){
                if(originals.ContainsKey(ai))continue;
                if(typeof(AiState).GetField("_raceLayout",Flags)!.GetValue(ai) is not RaceSplineLayout layout)continue;
                tuned??=Build(ai,layout);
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
