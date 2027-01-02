// AC Multiplayer AI 6.2 | Windows x64 | .NET Framework 4.8
// This launcher uses unmodified executables via command line and public game status APIs.
using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Net.Sockets;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using Microsoft.Win32;

partial class Race : UserControl {
    public readonly bool host;
    public readonly string selected;
    readonly string role,remote;
    readonly int rpc;
    public volatile bool Ready, Picking;

    volatile int currentAI=-1;
    public int CurrentAI{get{return currentAI;}}
    string FieldText{get{return currentAI<0?"等待阵容信息":humans+" 位车手    /    "+currentAI+" 辆 AI";}}
    public event Action<string> Alert;
    bool warned,announced;
    string lastVerified="";
    void WarnOnce(string msg){
        if(test||warned||stopping||Alert==null)return;
        warned=true;Alert(msg);
    }
    string checkedLmp="";
    void VerifyLmp(string stamp){
        if(checkedLmp==stamp)return;
        try{LmpCheck.Require();}
        catch(Exception e){throw new InvalidOperationException("LMP2 校验失败。"+e.Message,e);}
        checkedLmp=stamp;
    }
    string checkedTcr="";
    void VerifyTcr(string stamp){
        if(checkedTcr==stamp)return;
        // Local validation is fatal, unlike a transient network IO failure.
        try{TcrCheck.Require();}
        catch(Exception e){throw new InvalidOperationException("TCR 校验失败。"+e.Message,e);}
        checkedTcr=stamp;
    }
    public int Online {get{return previousHumans;}}
    public bool Serving {get{return server!=null&&!stopping&&!server.HasExited;}}
    public bool Active {get{return !stopping&&Work!=null&&!Work.IsCompleted;}}
    public string Network {get{return network.Text;}}
    public string StateText {get{return serverLine.Text;}}
    public string Hint {get{return note.Text;}}
    public string Phase{get{return detail.Text.Split('\r','\n')[0];}}
    public string PresentModel {get{return car;}}
    public string PresentSkin {get{return skin;}}
    public string TitleText {get{return title.Text;}}
    internal string Fault="";
    public bool Registered;
    public volatile bool PauseEntry;
    public bool Reconnecting{get;private set;}
    public bool Launched{get{return launched;}}
    volatile bool backgroundMode;
    public bool BackgroundMode{
        get{return backgroundMode;}
        set{
            if(backgroundMode==value)return;
            backgroundMode=value;
            if(!value)try{wake.Set();}catch{}
        }
    }
    volatile bool gameRunning;
    public bool GameRunning{get{return gameRunning;}}
    // The race worker alone owns this handle. In a long race, checking the
    // process we already found avoids re-enumerating every Windows process.
    Process gameProcess;
    bool ObserveGame(){
        if(gameProcess!=null){
            try{if(!gameProcess.HasExited)return true;}
            catch(InvalidOperationException){}
            catch(System.ComponentModel.Win32Exception){}
            gameProcess.Dispose();gameProcess=null;
        }
        foreach(string name in new[]{"acs","acs_x86"}){
            var found=Process.GetProcessesByName(name);
            if(found.Length==0)continue;
            gameProcess=found[0];
            for(int i=1;i<found.Length;i++)found[i].Dispose();
            return true;
        }
        return false;
    }
    public bool WaitingOnPick{get{return shownOffer!="";}}
    public event Action Updated;
    public System.Threading.Tasks.Task<int> Work;
    readonly ManualResetEvent cancel=new ManualResetEvent(false);
    readonly AutoResetEvent wake=new AutoResetEvent(false);
    Race ui{get{return this;}}
    DateTime noticeUntil=DateTime.MinValue;
    public string VenueId{get{return eventId;}}
    public string[] RequiredModels;
    string eventId;
    static readonly string root=AppFiles.Root, data=Path.Combine(root,"tools"), engine=Path.Combine(root,"engine");
    readonly string stopFile=Guid.NewGuid().ToString("N")+".signal";
    static readonly string logfile=Path.Combine(root,"连接状态.txt");
    string ip="127.0.0.1";
    bool noEntry;

    bool test, forcedRelay=false;
    readonly object gate=new object();
    IntPtr job;
    Process server,net;

    volatile bool stopping=false, launched=false;

    string track,car;
    public string CurrentTrack{get{return track;}}
    string trackRequest;
    int laps,skill,agg;
    JavaScriptSerializer json=new JavaScriptSerializer();
    static Color off=Theme.Dim, white=Theme.Text, green=Theme.Online, blue=Theme.Hot;
    static Color bg=Theme.Bg,panel=Theme.Card;
    Label title,network,detail,info,serverLine,note;
    Button start,room;
    // Limit process lifetime to this launcher, without attaching Steam or CM.
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr a,string b);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr j,IntPtr p);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr j,int kind,IntPtr data,int len);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    void BeginJob(){
        job=CreateJobObject(IntPtr.Zero,null);
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, BasicLimitInformation.LimitFlags, x64.
        byte[] info=new byte[144]; info[17]=0x20;
        var p=Marshal.AllocHGlobal(info.Length);
        try{
            Marshal.Copy(info,0,p,info.Length);
            if(job==IntPtr.Zero || !SetInformationJobObject(job,9,p,info.Length))throw new Exception("无法准备联机进程。需要 64 位 Windows。");
        } finally{Marshal.FreeHGlobal(p);}
    }
    void End(){
        lock(gate){
            stopping=true;EndSeats();StopMetaServer();
            try{if(server!=null && !server.HasExited){
                var f=Path.Combine(engine,stopFile);
                File.WriteAllText(f,"stop");
                if(server.WaitForExit(3500))File.Delete(f);
            }}catch{}
            if(job!=IntPtr.Zero){CloseHandle(job);job=IntPtr.Zero;}
            try{if(net!=null)net.WaitForExit(1200);if(server!=null)server.WaitForExit(1200);}catch{}
        }
    }
    Process Spawn(string folder,string exe,string args,string[] pair){
        lock(gate){
            if(stopping)throw new OperationCanceledException();
            var s=new ProcessStartInfo(Path.Combine(folder,exe),args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            if(pair!=null){
                var keys=s.EnvironmentVariables.Keys.Cast<string>().Where(k=>k.StartsWith("ET_",StringComparison.OrdinalIgnoreCase)).ToArray();
                foreach(string key in keys)s.EnvironmentVariables.Remove(key);
                s.EnvironmentVariables["ET_NETWORK_NAME"]=pair[0];s.EnvironmentVariables["ET_NETWORK_SECRET"]=pair[1];
            }
            var child=Process.Start(s);
            if(!AssignProcessToJobObject(job,child.Handle)){try{child.Kill();}catch{}throw new Exception("Windows 未能接管子进程，请从文件夹直接启动。");}
            try{child.PriorityClass=ProcessPriorityClass.Normal;}catch{}
            DrainNull(child.StandardOutput.BaseStream);
            DrainNull(child.StandardError.BaseStream);
            return child;
        }
    }
    static void DrainNull(Stream stream){
        if(stream==null)return;
        System.Threading.Tasks.Task.Run(async()=>{
            try{await stream.CopyToAsync(Stream.Null,4096).ConfigureAwait(false);}catch{}
        });
    }
    void Save(string text){
        try{File.WriteAllText(logfile,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+role+Environment.NewLine+text,Encoding.UTF8);}catch{}
    }
    static Dictionary<string,string[]> labels=File.ReadAllLines(Path.Combine(data,"cars.txt")).Select(x=>x.Split('|')).Where(x=>x.Length==3).ToDictionary(x=>x[0]);
    string GameName(string id){
        if(string.IsNullOrEmpty(id))return "等待房主选择比赛";
        var name=car!=null?CarTitle(car):"正在获取车位";
        var activeTrack=TrackData.Find(track);
        var grp=GroupStore.Find(id);
        string fallback=grp!=null?grp.name:"自定义赛事";
        return (activeTrack==null?fallback:activeTrack.FullName)+"   /   "+name.Replace("Chevrolet ","").Replace("Mercedes-Benz ","");
    }
    void Setup(RaceSettings opt){
        currentAI=opt.aiCount;trackRequest=track=opt.trackKey;
        if(selected=="tcr")VerifyTcr("host");
        if(selected=="lmp2")VerifyLmp("host");
        car=opt.hostModel;skin=opt.hostSkin;slot=opt.hostSlot;
        if(expectPick){Picking=true;try{WaitSelection(opt);opt.ForRoom(selected);opt.Save(RaceSettings.Profile(selected));}finally{Picking=false;}}
        if(stopping)throw new OperationCanceledException();
        long owner=0;
        if(humans==2&&opt.hostModel==opt.guestModel&&selected!="silverstone"){
            if(test)owner=76561197960265729L;
            else{
                object user=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess","ActiveUser",0);
                if(!(user is int)||(int)user==0)throw new Exception("同款车型需要先登录房主 Steam 以预留车位。");
                owner=76561197960265728L+(long)unchecked((uint)(int)user);
            }
        }
        long[] owners=humans>2?WaitMany(opt):null;
        if(stopping)throw new OperationCanceledException();
        var lineup=Garage.Resolve(selected,opt);
        bool dyn=GroupStore.IsDynamic(selected)||opt.Course.LocalMod||lineup.Models.Any(m=>!Garage.IsBuiltIn(m));
        if(!dyn&&(!test||File.Exists(Path.Combine(AppFiles.Root,"tools","local-content.txt")))){
            LocalContent.Require(lineup.Models,lineup.Skins,opt.trackKey,true);
        }
        opt.Apply(selected,owner,owners,msg=>{
            if(!test)Post(delegate{ui.serverLine.Text=msg;ui.detail.Text="首次使用新赛道或新车辆需烘焙 AI 物理，完成后自动缓存，下次秒开。";});
        });
        opt.Save(Path.Combine(root,"current.json"));
        laps=opt.ServerLaps;skill=opt["Skill"];agg=opt["Aggression"];
        if(!test&&humans>1&&seatListener==null)StartMetaServer(opt);
    }
    volatile TcpListener metaListener;
    System.Threading.Tasks.Task metaWorker;
    string metaPayload="";
    void StartMetaServer(RaceSettings opt){
        try{
            var models=Garage.Models(selected,opt).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var hashes=ModCatalog.HashRoster(models);
            var pairs=models.Select((m,i)=>m+":"+hashes[i]).ToArray();
            metaPayload="META7|"+opt.trackKey+"|"+string.Join(",",pairs);
            var listen=metaListener=new TcpListener(IPAddress.Loopback,PickPort);
            listen.ExclusiveAddressUse=true;
            listen.Start(16);
            metaWorker=System.Threading.Tasks.Task.Factory.StartNew(delegate{
                while(!stopping){
                    try{
                        using(var c=listen.AcceptTcpClient())
                        using(var s=c.GetStream()){
                            c.NoDelay=true;
                            string cmd=Receive(s);
                            if(cmd=="META7?")Send(s,metaPayload);
                            else Send(s,"NO");
                        }
                    }catch{}
                }
            },System.Threading.CancellationToken.None,System.Threading.Tasks.TaskCreationOptions.LongRunning,System.Threading.Tasks.TaskScheduler.Default);
        }catch{}
    }
    void StopMetaServer(){
        if(metaListener!=null){try{metaListener.Stop();}catch{}metaListener=null;}
    }
    void CheckPort(int port,bool udp,string addr){
        using(var s=new Socket(AddressFamily.InterNetwork,udp?SocketType.Dgram:SocketType.Stream,udp?ProtocolType.Udp:ProtocolType.Tcp)){
            try{s.ExclusiveAddressUse=true;s.Bind(new IPEndPoint(IPAddress.Parse(addr),port));}
            catch(SocketException){throw new Exception("本机 "+(udp?"UDP ":"TCP ")+port+" 端口已占用。请先退出重复的启动器。");}
        }
    }
    string launchNetwork;
    int retries;
    DateTime lastRecovery;
    void EnsureNetwork(){
        if(net==null||!net.HasExited)return;
        if(stopping||cancel.WaitOne(0))throw new OperationCanceledException();
        var now=DateTime.UtcNow;
        if((now-lastRecovery).TotalMinutes>3)retries=0;
        if(++retries>2)throw new InvalidOperationException("组网进程反复退出。已自动重试两次。请检查端口、网络和安装完整性。");
        lastRecovery=now;
        Post(()=>{ui.note.Text="组网进程中断，正在恢复连接   "+retries+" / 2";});
        if(cancel.WaitOne(retries*900)||stopping)throw new OperationCanceledException();
        if(!test)global::Setup.VerifyFast();
        if(!NetworkRuntime.Ready(root))PrepareNetwork();
        var fresh=Spawn(data,"easytier-core.exe",launchNetwork,PairLines());
        lock(gate){
            var old=net;net=fresh;old.Dispose();
        }
    }
    string[] PairLines(){
        string[] pair=File.ReadAllLines(Path.Combine(data,"pair.txt"));
        if(pair.Length!=2||!Regex.IsMatch(pair[0],"^NJ-[0-9a-f]{32}$")||!Regex.IsMatch(pair[1],"^Race[0-9A-F]{64}$"))throw new Exception("配对信息不完整，请重新运行同一安装包修复。");
        return pair;
    }
    void PrepareNetwork(){
        NetworkRuntime.Ensure(root,msg=>{
            if(stopping||cancel.WaitOne(0))throw new OperationCanceledException();
            if(!test)Post(()=>{ui.network.Text="正在修复联机组件";ui.note.Text=msg;});
        });
        if(stopping||cancel.WaitOne(0))throw new OperationCanceledException();
    }
    void Begin(){
        var pair=PairLines();
        CheckPort(18621,false,ip);CheckPort(19621,false,ip);CheckPort(19621,true,ip);CheckPort(rpc,false,"127.0.0.1");
        RaceSettings plan=null;
        if(host){
            Directory.CreateDirectory(Path.Combine(engine,"plugins"));
            plan=RaceSettings.Load(selected);
            humans=plan.humanCount;expectPick=humans==2&&expectPick;
        }
        bool lobby=expectPick||humans>2;
        if(!host||lobby||(!test&&humans>1))CheckPort(18622,false,ip);
        string[] nodes=File.ReadAllLines(Path.Combine(data,"nodes.txt")).Select(x=>x.Trim()).Where(x=>x.Length>0 && !x.StartsWith("#")).ToArray();
        if(nodes.Length==0 || nodes.Length>6 || nodes.Any(n=>!Regex.IsMatch(n,@"^(tcp|udp|wss|https|quic)://[a-zA-Z0-9][a-zA-Z0-9.-]{1,125}(:[0-9]{1,5})?/?$")))throw new Exception("请检查 tools 下的 nodes.txt，每行填写一个共享节点。");
        string args="--bind-device false --no-tun true --disable-upnp true --private-mode true --secure-mode true --enable-encryption true --latency-first true --stun-servers stun.miwifi.com stun.chat.bilibili.com stun.hitv.com --stun-servers-v6 stun.miwifi.com stun.chat.bilibili.com stun.hitv.com --rpc-portal-whitelist 127.0.0.1/32 -r 127.0.0.1:"+rpc+" -p "+String.Join(" ",nodes);
        if(forcedRelay)args+=" --disable-p2p true --disable-udp-hole-punching true --disable-tcp-hole-punching true";
        else args+=" --default-protocol udp --disable-p2p false --disable-udp-hole-punching false --disable-tcp-hole-punching false --disable-ipv6 false --prefer-peer-relay false --need-p2p true --lazy-p2p false";
        args+=host?" -l udp:24851 --hostname AC_HOST -i 10.126.126.1 --tcp-whitelist 18621 19621 18622 --udp-whitelist 19621":
              " -l udp:24852 --hostname AC_DRIVER --dhcp 10.126.126.0/24 --tcp-whitelist 0 --udp-whitelist 0 --port-forward tcp://"+ip+":18621/10.126.126.1:18621 tcp://"+ip+":18622/10.126.126.1:18622 tcp://"+ip+":19621/10.126.126.1:19621 udp://"+ip+":19621/10.126.126.1:19621";
        launchNetwork=args;
        if(!host||humans!=1){
            PrepareNetwork();
            net=Spawn(data,"easytier-core.exe",args,pair);
        }
        if(host)Setup(plan);
        if(host)server=Spawn(engine,"AssettoServer.exe","--preset "+GroupStore.PresetFolderFor(selected)+" --shutdown-file "+stopFile,null);
    }
    class Peer { public string ipv4{get;set;} public string cost{get;set;} public string lat_ms{get;set;} public string loss_rate{get;set;} public string tunnel_proto{get;set;} }
    class PathData {
        public string ipv4{get;set;}
        public string next_hop_ipv4_lat_first{get;set;}
        public string next_hop_hostname_lat_first{get;set;}
        public int path_len_lat_first{get;set;}
        public int path_latency_lat_first{get;set;}
    }
    T[] QueryCore<T>(string command){
        if(!File.Exists(Path.Combine(data,"Packet.dll")))throw new IOException("联机组件 Packet.dll 已被移除，请在联机检查中修复。");
        var s=new ProcessStartInfo(Path.Combine(data,"easytier-cli.exe"),"-p 127.0.0.1:"+rpc+" -o json "+command){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=data,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
        using(var c=Process.Start(s)){
            var output=c.StandardOutput.ReadToEndAsync();c.StandardError.ReadToEndAsync();
            if(!c.WaitForExit(1400)){try{c.Kill();}catch{}return new T[0];}
            if(c.ExitCode!=0)return new T[0];
            return json.Deserialize<T[]>(output.Result)??new T[0];
        }
    }
    string pathKey="";
    int clients,directCount;
    static double Latency(Peer p){
        double n;
        return double.TryParse(p.lat_ms,NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&n>=0?n:-1;
    }
    Peer PeerInfo(out bool hub){
        hub=false;clients=directCount=0;pathKey="";
        var peers=QueryCore<Peer>("peer");
        hub=peers.Any(p=>string.IsNullOrEmpty(p.ipv4));
        var others=peers.Where(p=>p.ipv4!=null&&p.cost!="Local"&&(host?p.ipv4.StartsWith("10.126.126.")&&p.ipv4!="10.126.126.1":p.ipv4==remote)).ToList();
        if(others.Count==0)return null;
        PathData[] paths;
        try{paths=QueryCore<PathData>("route list");}catch{paths=new PathData[0];}
        clients=others.Count;
        foreach(var item in others){
            var route=paths.FirstOrDefault(p=>p.ipv4!=null&&p.ipv4.Split('/')[0]==item.ipv4&&p.path_len_lat_first>0);
            var direct=route!=null?route.path_len_lat_first==1:item.cost=="p2p";
            if(route!=null&&!direct&&route.path_latency_lat_first>0)item.lat_ms=route.path_latency_lat_first.ToString(CultureInfo.InvariantCulture);
            item.cost=direct?"p2p":"relay";
            if(direct)directCount++;
            if(!host)pathKey=item.cost+"|"+(route==null?"":route.next_hop_ipv4_lat_first+"|"+route.next_hop_hostname_lat_first)+"|"+item.tunnel_proto;
        }
        return others.OrderByDescending(Latency).First();
    }
    sealed class PathSamples {
        readonly Queue<int> rtt=new Queue<int>();
        string path="";
        long first;
        public int Count{get{return rtt.Count;}}
        public int Median{get{return rtt.Count==0?-1:rtt.OrderBy(v=>v).ElementAt(rtt.Count/2);}}
        public int Spread{get{return rtt.Count<=1?0:rtt.Max()-rtt.Min();}}
        public void Observe(string id,bool ok,int ms,long time){
            if(!ok||id!=path){rtt.Clear();first=time;path=id;}
            if(!ok)return;
            if(rtt.Count>=5)rtt.Dequeue();
            rtt.Enqueue(ms);
        }
        public bool Stable(bool direct,long now){
            if(Spread>35)return false;
            return direct?Count>=2:Count>=3&&now-first>=8500;
        }
    }
    class Session {public string name{get;set;} public int timeleft{get;set;} public string track{get;set;} public string[] cars{get;set;} public int maxclients{get;set;} public int port{get;set;} public int tport{get;set;} public int cport{get;set;} public int[] durations{get;set;} public int session{get;set;} }
    class Conditions {public string currentWeatherId{get;set;} public string description{get;set;} public int ambientTemperature{get;set;} public int roadTemperature{get;set;} public int windSpeed{get;set;} }
    volatile AutoEntry.Sky entryWeather;
    string WeatherNow(){
        try{
            var w=Query<Conditions>("api/details");
            var keys=new[]{"Clear","FewClouds","ScatteredClouds","BrokenClouds","OvercastClouds","Mist","Fog","Haze","Windy","Drizzle","LightRain","Rain","HeavyRain","Thunderstorm"};
            int k=Array.IndexOf(keys,w.currentWeatherId);
            var sky=AutoEntry.Sky.FromServer(w.description,k,w.ambientTemperature,w.roadTemperature,w.windSpeed);
            if(sky!=null)entryWeather=sky;
            string time=Regex.Match(w.description??"",@"^NJ3 (\d\d/\d\d \d\d:\d\d x\d{1,2})$").Groups[1].Value;
            return "服务器   "+(k<0?"未知天气":RaceSettings.schema.First(f=>f.key=="Weather").choices[k].Split(' ')[0])+"   "+time+"    气温 "+w.ambientTemperature+"°   路温 "+w.roadTemperature+"°   风 "+w.windSpeed+" km/h";
        }catch{return "天气状态暂不可用";}
    }
    class Entry {public string Skin{get;set;} public string Model{get;set;} public bool IsEntryList{get;set;} public bool IsConnected{get;set;} }
    class Roster {public string[] Features{get;set;} public Entry[] Cars{get;set;} }
    // Only this Race instance may reuse its own loopback proxy connections.
    readonly string statusGroup="nj-status-"+Guid.NewGuid().ToString("N");
    ServicePoint statusPoint;
    void CloseStatus(){
        var point=Interlocked.Exchange(ref statusPoint,null);
        if(point!=null)try{point.CloseConnectionGroup(statusGroup);}catch(InvalidOperationException){}
    }
    // Independent observations. Await every operation even on a timeout so that
    // an old roster or datagram can never be consumed by a later poll.
    Roster ReadStatus(out Session session,out int rtt,bool backgroundHost,bool connected){
        if(host){
            session=Query<Session>("INFO");
            var roster=Query<Roster>("JSON|0");
            rtt=backgroundHost?0:Ping();
            return roster;
        }
        var info=Task.Run(()=>Query<Session>("INFO"));
        var cars=Task.Run(()=>Query<Roster>("JSON|0"));
        // While the host is still in the selection lobby the game port is closed.
        // Avoid spending two UDP timeouts on every pending seat offer.
        var both=Task.WhenAll(info,cars);
        if(!connected)both.GetAwaiter().GetResult();
        try{rtt=Ping();}
        finally{if(connected)both.GetAwaiter().GetResult();}
        session=info.Result;
        return cars.Result;
    }
    T Query<T>(string endpoint){
        var q=(HttpWebRequest)WebRequest.Create("http://"+ip+":18621/"+endpoint);
        q.Proxy=null;q.AllowAutoRedirect=false;q.KeepAlive=true;q.ConnectionGroupName=statusGroup;q.Timeout=3800;q.ReadWriteTimeout=3800;
        Interlocked.CompareExchange(ref statusPoint,q.ServicePoint,null);
        using(var res=q.GetResponse())using(var reader=new StreamReader(res.GetResponseStream()))return new JavaScriptSerializer().Deserialize<T>(reader.ReadToEnd());
    }
    // Probe the actual game UDP endpoint instead of rating a tunnel by the hub RTT.
    // Retry a lost datagram once with a fresh socket so a late reply cannot pollute the next sample.
    int Ping(){
        try{int r=Probe(420);if(r>=0)return r;}
        catch(SocketException e){if(e.SocketErrorCode!=SocketError.TimedOut)throw;}
        if(stopping)return -1;
        return Probe(680);
    }
    int Probe(int timeout){
        using(var u=new UdpClient()){
            u.Client.ReceiveTimeout=timeout;u.Connect(IPAddress.Parse(ip),19621);
            var e=new IPEndPoint(IPAddress.Any,0);
            var sw=Stopwatch.StartNew();
            u.Send(new byte[]{200},1);
            byte[] b=u.Receive(ref e);
            return b.Length==3 && b[0]==200 && BitConverter.ToUInt16(b,1)==18621?(int)sw.ElapsedMilliseconds:-1;
        }
    }
    string generation="",skin;
    string[] features;
    DateTime nextCheck;
    int slot=0;
    volatile int previousHumans;
    bool assignedTaken=false;
    string Gear(){return CarShift(car);}
    string checkedDynamic="";
    bool VerifyDynamicRoom(string nonce,string trackKey,string[] models){
        if(checkedDynamic==nonce||host)return true;
        if(TrackData.Find(trackKey)==null){
            ModCatalog.Refresh();
            if(TrackData.Find(trackKey)==null)throw new InvalidOperationException("本机缺少房主使用的赛道："+trackKey+"。请安装同版赛道后重试。");
        }
        var distinct=models.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var missing=distinct.Where(x=>!Garage.All.ContainsKey(x)).ToArray();
        if(missing.Length>0){
            ModCatalog.Refresh();
            missing=distinct.Where(x=>!Garage.All.ContainsKey(x)).ToArray();
            if(missing.Length>0)throw new InvalidOperationException("本机缺少房主使用的车辆："+string.Join("、",missing.Take(4))+(missing.Length>4?" 等":"")+"。请先安装对应车辆模组。");
        }
        string meta;
        try{meta=Exchange("META7?");}
        catch(SocketException){return false;}
        catch(IOException){return false;}
        catch(AggregateException){return false;}
        if(string.IsNullOrEmpty(meta)||meta=="NO")return false;
        var parts=meta.Split('|');
        if(parts.Length<3||parts[0]!="META7"||!string.Equals(parts[1],trackKey,StringComparison.OrdinalIgnoreCase)||string.IsNullOrEmpty(parts[2]))
            return false;
        var remoteHashes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in parts[2].Split(',')){
            var kv=entry.Split(':');
            if(kv.Length==2&&!string.IsNullOrEmpty(kv[0])&&Regex.IsMatch(kv[1],"^[A-Fa-f0-9]{64}$"))
                remoteHashes[kv[0]]=kv[1];
        }
        if(distinct.Any(m=>!remoteHashes.ContainsKey(m)))return false;
        var hashes=ModCatalog.HashRoster(distinct);
        var mismatch=new List<string>();
        for(int i=0;i<distinct.Length;i++){
            string m=distinct[i];
            string remoteHash;
            if(!remoteHashes.TryGetValue(m,out remoteHash))return false;
            string localHash=hashes[i];
            if(string.IsNullOrEmpty(localHash)||!string.Equals(localHash,remoteHash,StringComparison.OrdinalIgnoreCase))
                mismatch.Add(CarTitle(m));
        }
        if(mismatch.Count>0)throw new InvalidOperationException("以下车辆物理版本与房主不一致："+string.Join("、",mismatch.Take(3))+"，请双方先更新到 6.7.4 或更高版本并重开房，再核对车辆模组版本。");
        checkedDynamic=nonce;
        return true;
    }
    bool Valid(Session r,Entry[] cars){
        if(r==null||r.cars==null||r.cars.Length<1||r.port!=19621||r.tport!=19621||r.cport!=18621||
           cars==null||r.maxclients!=cars.Length||cars.Length<1||cars.Length>RaceSettings.MaxAI+RaceSettings.MaxHumans||cars.Any(v=>v==null))return false;
        int total=cars.Length;
        if(host&&total!=CurrentAI+humans)return false;
        string tr=Regex.Replace(r.track??"",@"^csp/\d+/\.\./","");
        string name=r.name??"";
        var m7=Regex.Match(name,@"^NJ7/([a-z0-9_]{2,36})/(\d{1,2})/(\d{1,2})/(\d{1,2})/([a-f0-9]{6})\b");
        var m=Regex.Match(name,@"^NJ[35]/(nls|nlsgt|spa|silverstone|tcr|lmp2)/(\d{1,2})/(\d{1,2})/([a-f0-9]{6})\b");
        int k=-1,a=0,b=1;
        var many=Regex.Match(name,@"^NJ6/(nls|nlsgt|spa|silverstone|tcr|lmp2)/(\d{1,2})/(\d{1,2})/(\d{1,2})/([a-f0-9]{6})\b");
        int people=2;
        if(m7.Success){
            string roomGroup=m7.Groups[1].Value;
            people=int.Parse(m7.Groups[2].Value);a=int.Parse(m7.Groups[3].Value)-1;b=int.Parse(m7.Groups[4].Value)-1;
            if(people<1||people>20||people>total||total-people>20||a<0||a>=total||
               (!host&&people==1)||(host&&(tr!=trackRequest||people!=humans||roomGroup!=selected)))return false;
            if(people>2)b=host?a:Mine(m7.Groups[5].Value);
            if(b<0||b>=total||(!host&&people>1&&b==a))return false;
            string nonce7=m7.Groups[5].Value;
            if(!host&&checkedDynamic!=nonce7&&!VerifyDynamicRoom(nonce7,tr,cars.Select(v=>v.Model).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))return false;
            if(TrackData.Find(tr)==null||total>TrackData.Get(tr).Boxes)return false;
            var pos7=host?a:b;string c7=cars[pos7].Model;
            if(string.IsNullOrEmpty(c7)||!r.cars.Contains(c7))return false;
            track=tr;eventId=roomGroup;RequiredModels=cars.Select(v=>v.Model).Distinct().ToArray();car=c7;skin=cars[pos7].Skin;slot=pos7+1;
            assignedTaken=cars[pos7].IsConnected&&(people>2||cars[a].Model!=cars[b].Model);
            generation=nonce7;humans=people;currentAI=total-people;
            if(TrackData.Get(tr).Special)laps=1;else if(r.durations!=null && r.durations.Length>0)laps=r.durations.Last();
            return true;
        }
        if(many.Success){
            string id=many.Groups[1].Value;k=Array.IndexOf(RaceSettings.ids,id);
            people=int.Parse(many.Groups[2].Value);a=int.Parse(many.Groups[3].Value)-1;
            if(people<1||people==2||people>20||people>total||total-people>20||a<0||a>=total||
               k<0||!host&&people==1||host&&(tr!=trackRequest||people!=humans)||TrackData.Find(tr)==null||
               total>TrackData.Get(tr).Boxes||cars.Any(z=>!Allowed32(id,z.Model)))return false;
            b=host?a:Mine(many.Groups[5].Value);
            if(b<0||b>=total||!host&&b==a)return false;
        }else if(m.Success){
            string id=m.Groups[1].Value;
            k=Array.IndexOf(RaceSettings.ids,id);
            a=int.Parse(m.Groups[2].Value)-1;b=int.Parse(m.Groups[3].Value)-1;
            if(k<0||TrackData.Find(tr)==null||(host&&tr!=trackRequest)||total>TrackData.Get(tr).Limit+2||a<0||a>=total||b<0||b>=total||a==b)return false;
            if(name.StartsWith("NJ3/",StringComparison.Ordinal)&&(id=="tcr"||id=="lmp2"||total!=17))return false;
            if(cars.Any(row=>!Allowed32(id,row.Model)))return false;
            if(id!="silverstone"&&(!Paint32.Valid(cars[a].Model,cars[a].Skin)||!Paint32.Valid(cars[b].Model,cars[b].Skin)))return false;
        }else{
            // Only older, fixed rosters can use positional identification.
            if(total!=17||name.StartsWith("NJ",StringComparison.Ordinal)||cars.Any(row=>RaceSettings.Touring.Contains(row.Model)||RaceSettings.Prototypes.Contains(row.Model)))return false;
            for(int j=0;j<RaceSettings.ids.Length;j++)
                if(RaceSettings.ids[j]!="tcr"&&RaceSettings.ids[j]!="lmp2"&&tr==RaceSettings.tracks[j]&&cars[0].Model==RaceSettings.hostCars[j]&&cars[1].Model==RaceSettings.guestCars[j]){k=j;break;}
            if(k<0)return false;
            if(!host&&cars[b].IsConnected&&!cars[a].IsConnected&&Process.GetProcessesByName("acs").Length==0)b=a;
        }
        if(host&&RaceSettings.ids[k]!=selected)return false;
        var pos=host?a:b;string c=cars[pos].Model;
        if(c==null||!labels.ContainsKey(c)||!r.cars.Contains(c))return false;
        string nonce=many.Success?many.Groups[5].Value:m.Success?m.Groups[4].Value:"legacy";
        if(!host&&(!test||File.Exists(Path.Combine(AppFiles.Root,"tools","local-content.txt")))&&lastVerified!=nonce){
            try{LocalContent.Require(cars.Select(e=>e.Model).ToArray(),cars.Select(e=>e.Skin).ToArray(),tr,false);}
            catch(Exception e){throw new InvalidOperationException("本机参赛文件检查失败。"+e.Message,e);}
            lastVerified=nonce;
        }
        if(!host&&RaceSettings.ids[k]=="tcr")VerifyTcr(nonce);
        if(RaceSettings.ids[k]=="lmp2"){
            if(cars.Any(z=>!ValidLmpSkin(z.Model,z.Skin)))return false;
            if(!host)VerifyLmp(nonce);
        }
        track=tr;eventId=RaceSettings.ids[k];RequiredModels=cars.Select(v=>v.Model).Distinct().ToArray();car=c;skin=cars[pos].Skin;slot=pos+1;
        assignedTaken=cars[pos].IsConnected&&(many.Success||cars[a].Model!=cars[b].Model);
        generation=nonce;humans=people;currentAI=total-people;
        if(TrackData.Get(tr).Special)laps=1;else if(r.durations!=null && r.durations.Length>0)laps=r.durations.Last();
        return true;
    }
    string CmUrl(bool invite){
        var main="acmanager://race/online";
        return invite?main+"/join?ip="+ip+"&httpPort=18621":main+"?ip="+ip+"&port=19621&httpPort=18621&car="+car+"&track="+track;
    }
    string CheckCM(){
        var problem=CmStart.Check();if(problem!=null)return problem;
        if(Process.GetProcessesByName("steam").Length==0)return "请先打开 Steam 并登录，再点「进入比赛」。";
        if(Process.GetProcessesByName("acs").Length>0 || Process.GetProcessesByName("acs_x86").Length>0)return "检测到游戏已在运行。如需重连，退出赛道后点「进入比赛」。";
        return null;
    }
    DateTime requested=DateTime.MinValue;
    void EnterGame(bool invite){
        if(!Ready||stopping||PauseEntry)return;
        if(!invite&&(DateTime.UtcNow-requested).TotalSeconds<10){note.Text="已经发送入场请求，请稍候。";return;}
        try{
            string msg=CheckCM();
            if(msg!=null){ui.note.Text=msg;WarnOnce(msg);return;}
            if(!invite&&assignedTaken){ui.note.Text="此车型已被另一人占用，请重新分配车辆。";return;}
            if(invite){
                if(RacePackage.Begin(car))RacePackage.Watch();
                CmStart.Launch(CmUrl(true));
            }
            else AutoEntry.Launch(car,skin,track,features,laps,host,entryWeather);
            requested=DateTime.UtcNow;noticeUntil=requested.AddSeconds(3);
            launched=true;
            ui.note.Text=invite?"已请求 CM 打开房间。请在邀请窗口选择加入。":"已请求 CM 启动游戏。若未入场，点击「用 CM 查看房间」手动加入。";
        }catch(Exception e){RacePackage.Recover();launched=true;ui.note.Text="CM 启动失败。"+e.Message;WarnOnce(ui.note.Text);}
    }
    void Post(Action f){if(!test&&!stopping&&!IsDisposed)try{BeginInvoke((Action)delegate{if(!stopping&&!IsDisposed){f();if(Updated!=null)Updated();}});}catch(InvalidOperationException){}}
    int Run(){
        var sw=Stopwatch.StartNew();
        int previous=-1;var samples=new PathSamples();
        int passed=0;bool verified=false;

        long written=0,lastContact=-1;int invalidPolls=0;string prevReport="",previousRoom="";bool observedGame=false;
        // Cache diagnostics only. The network daemon independently selects the
        // best route, and the server roster, session and UDP checks stay live.
        Peer sampledPeer=null;
        bool sampledHub=false,lastReady=false,lastBackground=false;
        string forecast=null;
        int previousSession=-1,lastReportedHumans=-1;
        long sampledAt=-30000,forecastAt=-30000,postedAt=-30000;
        string lastPublished=null;bool lastSlow=false,lastDirect=false,lastLinked=false;
        try{
            BeginJob();
            Begin();sw.Restart();
            var signals=new WaitHandle[]{cancel,wake};
            while(!stopping){
                EnsureNetwork();
                if(host&&server.HasExited)throw new Exception("开服失败。请查看 engine 下的 logs 文件夹，确认端口和文件完整。");
                bool wasRunning=gameRunning;
                bool running=gameRunning=ObserveGame();
                if(!test&&wasRunning&&!running){
                    RaceView.End();RacePackage.Recover();
                    string failed=RacePackage.LastFailure(requested);
                    if(failed!=null)Post(delegate{
                        ui.note.Text=failed;ui.noticeUntil=DateTime.UtcNow.AddSeconds(25);
                        if(ui.Alert!=null)ui.Alert(failed);
                    });
                }
                bool background=BackgroundMode;
                bool racing=!test&&running&&launched&&verified&&lastReady;
                long tick=sw.ElapsedMilliseconds;
                bool starting=!verified&&!running&&tick<10000;
                bool backgroundHost=racing&&host&&background&&lastReportedHumans==1;
                bool refreshPeer=net!=null&&(starting?tick-sampledAt>=750:!racing||(sampledPeer==null&&!backgroundHost)||tick-sampledAt>=(background?30000:5000));
                if(refreshPeer){
                    sampledAt=tick;sampledPeer=null;sampledHub=false;
                    try{sampledPeer=PeerInfo(out sampledHub);}catch{}
                }
                bool hub=sampledHub;
                Peer peer=sampledPeer;
                bool direct=peer!=null&&peer.cost=="p2p";
                bool linked=peer!=null;

                string route=linked?(direct?"P2P 直连":"中转连接"):(hub?"已连接组网节点":"正在连接组网节点");
                string stats=linked?("    "+peer.lat_ms+" ms    丢包 "+peer.loss_rate):"";
                string infoText=linked?(direct?"正在检查房间":"正在确认中转路径"):(host?"等待朋友点击「加入朋友」":"等房主打开比赛");
                string status=host?"正在准备房间":"正在寻找房间";
                bool choosing=false;
                string choiceMsg="";
                bool ready=false; int delay=-1; int human=-1;
                Session s=null;
                if(host||linked){
                    try{
                        {
                            var roster=ReadStatus(out s,out delay,host&&racing&&background,lastReady);
                            if(roster==null)throw new InvalidDataException("车位信息暂不可用。");
                            var cars=roster.Cars;features=roster.Features;
                            if(!Valid(s,cars))throw new InvalidDataException("房间与联机包不匹配，请使用新版朋友包。");
                            invalidPolls=0;if(previousRoom!=generation){
                                previousRoom=generation;verified=false;launched=false;observedGame=false;requested=DateTime.MinValue;
                            }
                            human=cars.Count(x=>x.IsConnected);previousHumans=human;
                            if(!verified && human==0 && s.session!=3 && cars.Count(x=>x.IsEntryList)<1)throw new InvalidDataException("真人可选车位数量不符。");
                            verified=true;
                        }
                        if(delay>=0 && verified){
                            if(human>=0)previous=human;
                            ready=true;
                            status="房间就绪    ·    "+(CurrentAI+humans)+" 辆车    ·    "+(TrackData.Get(track).Special?"自由练习":laps+" 圈")+(previous>=0?"    ·    真人已连接 "+previous+" / "+humans:"");
                            if(linked)infoText=host?"房间已响应，等待车手进场":"游戏 UDP 往返 "+delay+" ms";
                        }
                    }catch(WebException){}catch(SocketException){}catch(AggregateException){}catch(InvalidDataException){if(++invalidPolls>=3)throw;}catch(IOException){}catch(ArgumentException){if(++invalidPolls>=3)throw;}
                }
                if(host&&!verified&&sw.Elapsed.TotalSeconds>60)throw new Exception("开服超过 60 秒仍无响应，请检查 engine 下的 logs 日志。");
                if(!ready && linked&&!host){
                    choosing=GetOffer(out choiceMsg);
                    if(choosing){
                        status=choiceMsg;infoText=humans>2?"每位车手选择一个预设席位，全部确认后开赛。":"由双方分别选车，确认后自动开房。";
                        launched=false;observedGame=false;
                    }else infoText="正在等待游戏服务响应…";
                }
                if(humans!=1&&!linked && sw.Elapsed.TotalSeconds>35 &&!hub)infoText="未连上共享节点。请检查网络或代理分流设置。";
                if(!linked && hub && sw.Elapsed.TotalSeconds>60)infoText="请确认两端用了同一套配对包，且都保持运行。";
                if(!host&&(ready||choosing)){lastContact=sw.ElapsedMilliseconds;announced=false;}
                if(!test&&!announced&&!running&&humans!=1&&
                  ((!linked&&!hub&&tick>48000)||(!host&&!ready&&!choosing&&(lastContact<0?tick>68000:tick-lastContact>62000)))){
                    announced=true;
                    string why=!linked&&!hub?"一直无法连接组网节点。检查网络和代理分流，程序会继续重试。":
                        !linked?"还没有找到房主。请确认朋友已开房，并使用同一份安装包。程序会继续重试。":
                        "已找到房主，但房间还未就绪。请确认房主开房成功，程序会继续重试。";
                    Post(()=>{if(!stopping&&!Ready&&!WaitingOnPick&&Alert!=null)Alert(why);});
                }
                bool lost=!host&&!ready&&!choosing&&lastContact>=0&&sw.ElapsedMilliseconds-lastContact>6500;
                if(lost){
                    status="房间暂不可用，正在自动重连";
                    infoText="房主可能已关房，或网络暂时中断。\r\n等待重开可保留此窗口。";
                }
                double ms=0;
                bool measured=linked&&double.TryParse(peer.lat_ms,NumberStyles.Float,CultureInfo.InvariantCulture,out ms);
                double rate=0;
                bool loss=linked&&double.TryParse((peer.loss_rate??"").TrimEnd('%'),NumberStyles.Float,CultureInfo.InvariantCulture,out rate)&&rate>3.0;
                bool slow=(measured&&ms>80)||delay>80||loss;
                if(!host){
                    samples.Observe(pathKey+"|"+generation,linked&&ready&&!slow&&delay>=0,delay,sw.ElapsedMilliseconds);
                    if(samples.Spread>35)slow=true;
                    if(ready&&linked){
                        stats="    UDP "+(delay<1?"<1":delay.ToString())+" ms    丢包 "+(peer.loss_rate??"—");
                        if(samples.Count>=2)stats+="    中位 "+samples.Median+" ms   波动 "+samples.Spread+" ms";
                    }
                }else if(humans==1){route="单人房间";stats="    本机直入";}
                else if(clients>1){
                    route="直连 "+directCount+"   中转 "+(clients-directCount);
                    stats=Latency(peer)<0?"":"    最慢 "+peer.lat_ms+" ms";
                }
        
                if(running)observedGame=true;
                bool auto=ready&&!PauseEntry&&!test&&!noEntry&&!running&&!assignedTaken&&!launched&&
                    (host||linked&&samples.Stable(direct,sw.ElapsedMilliseconds));
                if(ready&&s!=null){
                    if(s.session==3&&s.timeleft>600)infoText="发车区等待   ·   校验通过并到齐后自动倒计时";
                    else if(s.session==3&&s.timeleft>0)infoText="正赛倒计时   ·   "+s.timeleft+" 秒";
                    else if(s.session==3)infoText=(linked&&!host?"UDP "+delay+" ms   ·   ":"")+"正赛   ·   "+(previous==humans?"车手已到齐":"等待车手就绪 / 已开始");
                    else if(s.session==2)infoText="排位赛进行中";
                    else if(s.session==1)infoText="练习进行中";
                    else if(s.durations!=null&&s.durations.Length>0&&s.durations[0]>=86400)infoText="等待车手加载和校验，通过后自动进正赛";
                }
                if(ready&&!host&&!slow&&!launched&&!direct&&!samples.Stable(false,sw.ElapsedMilliseconds))infoText=forcedRelay?"中转模式，线路稳定后自动进入":"正在尝试直连，线路稳定后自动进入";
                bool stable=racing&&ready&&launched&&human==lastReportedHumans&&previousSession==s.session;
                // Debounce cli launches while the server starts. Confirm route again
                // for the second direct sample and immediately after a lost contact.
                if(!starting&&!stable||ready!=lastReady||ready&&previousSession!=s.session)sampledAt=-30000;
                if(lastReady&&!ready){CloseStatus();checkedDynamic="";}
                if(ready){
                    if(!lastReady||previousSession!=s.session||forecast==null||tick-forecastAt>=(stable&&background?30000:4000)){
                        forecast=WeatherNow();forecastAt=tick;
                    }
                    infoText+=(slow&&!host&&!launched?" · 线路波动，可手动进入":"")+"\r\n"+forecast;
                }
                if(auto&&DateTime.UtcNow<nextCheck)auto=false;
                if(auto){nextCheck=DateTime.UtcNow.AddSeconds(8);}
                string summary=GameName(eventId)+(skin==null?"":"  /  "+skin)+"\r\n"+status+"\r\n"+route+stats+"\r\n"+infoText;
                if(test&&ready){
                    string cfg=AutoEntry.Build(car,skin,track,features,laps,1,"Test driver");
                    if(!cfg.Contains("__FEATURES=")||!cfg.Contains("REQUESTED_CAR="+car))throw new Exception("测试入场参数无效");
                    summary+="\r\n已生成含 CSP 的 CM 比赛配置    "+car+"    "+track+"   车位 "+slot;
                }
                bool transition=ready!=lastReady||human!=lastReportedHumans||ready&&previousSession!=s.session;
                bool quiet=stable&&background;
                if(summary!=prevReport&&(test||transition||sw.ElapsedMilliseconds-written>(quiet?30000:5000)||prevReport=="")){Save(summary);prevReport=summary;written=sw.ElapsedMilliseconds;}
                // Never defer entry, recovery, session changes or membership transitions.
                // Keep polling the server during a race. Avoid invoking the WinForms
                // tree and touching preview caches when an obscured dashboard is unchanged.
                bool change=slow!=lastSlow||direct!=lastDirect||linked!=lastLinked;
                bool publish=!quiet||!lastBackground||running!=wasRunning||transition||change||auto||lost||
                    (summary!=lastPublished&&(refreshPeer||tick-postedAt>=10000))||tick-postedAt>=30000;
                lastReady=ready;lastReportedHumans=human;lastBackground=background;
                previousSession=ready?s.session:-1;
                if(publish){
                    postedAt=tick;lastPublished=summary;
                    lastSlow=slow;lastDirect=direct;lastLinked=linked;
                }
                if(publish)Post(delegate{
                    if(ui.Reconnecting&&!lost)ui.note.Text="已恢复联系，正在核对入场信息。";
                    ui.Reconnecting=lost;
                    if(lost&&ui.WaitingOnPick)ui.HideSelection();
                    ui.title.Text=lost?"等待房间恢复":choosing?(humans>2?"赛前选座    /    "+TrackData.Get(track).FullName:"赛前准备   /   选择你的车辆与发车位"):GameName(eventId); ui.network.Text=route+stats;
                    ui.network.ForeColor=slow?Color.FromArgb(255,180,98):linked?green:off;
                    ui.detail.Text=infoText;ui.serverLine.Text=status;
                    ui.info.Text=choosing?FieldText+"    /    "+laps+" 圈":FieldText+(slot>0?"    /    "+Gear()+"    P"+slot:"")+(host&&CurrentAI>0?"    /    强度 "+skill+"   进攻 "+agg:"");
                    if(!host&&ready){ui.HideSelection();submit="";}
                    if(lost)ui.note.Text="不再参加时，请点「停止重连」或关闭窗口。";
                    else if(DateTime.UtcNow<ui.noticeUntil){}
                    else if(launched&&observedGame&&!running)ui.note.Text="已退出游戏。需要重连时点「进入比赛」。";
                    else if(launched&&running)ui.note.Text=host?(ui.Registered?"赛中按 Ctrl + Shift + F9 原地重赛。所有车手留在游戏内。":"可点「一键重赛」。快捷键已被占用。"):"请保留联机窗口。";
                    else if(launched&&(DateTime.UtcNow-requested).TotalSeconds>32)ui.note.Text="未检测到游戏。确认 CM 无弹窗后点「进入比赛」重试。";
                    ui.start.Enabled=ui.room.Enabled=Ready=ready;if(ready)UpdateCar();
                    if(auto&&!launched&&!stopping&&!PauseEntry)EnterGame(false);
                });
                if(test&&ready&&linked&&verified&&(!forcedRelay?direct:!direct)){
                    if(!host && passed==0){using(var tcp=new TcpClient()){if(!tcp.ConnectAsync(ip,19621).Wait(3500))throw new Exception("TCP 超时");Thread.Sleep(2000);}}
                    if(++passed>=3){
                        // Keep the server up long enough for the other half of the smoke test.
                        if(host)Thread.Sleep(forcedRelay?25000:12000);
                        return 0;
                    }
                }
                if(test && sw.Elapsed.TotalSeconds>85)return 3;
                int waitMs=quiet?5000:(launched?2600:1300);
                // Only poll faster during startup. A partial response must still
                // pass the original roster, version and UDP checks before entry.
                if(!ready&&!running&&!choosing&&invalidPolls==0&&tick<10000)
                    waitMs=host?175:(linked?340:770);
                if(!host&&!running&&!launched&&!slow&&linked&&direct&&ready&&samples.Count==1&&!test)
                    waitMs=340;
                if(!host&&!ready&&!running&&!choosing&&lastReady&&linked)waitMs=340;
                if(WaitHandle.WaitAny(signals,waitMs)==0)break;
            }
            return 0;
        }catch(Exception e){
            if(stopping)return 0;
            Fault=e.Message;Save("启动失败  "+e.Message);
            Post(delegate{ui.network.Text="未能启动";ui.network.ForeColor=Color.Salmon;ui.detail.Text=e.Message;ui.serverLine.Text="请检查后重新连接。";ui.start.Enabled=ui.room.Enabled=false;});
            return 2;
        }finally{
            gameRunning=false;
            if(gameProcess!=null){gameProcess.Dispose();gameProcess=null;}
            Ready=false;CloseStatus();End();
        }
    }

    Panel choice,overview;
    internal CarImage carImage;
    Label colorName;
    public Race(bool asHost,string id,bool choose,bool roomOnly,bool testing=false){
        AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;
        host=asHost; selected=id; expectPick=host&&choose; role=host?"房主":"车手";
        rpc=host?24861:24862;remote=host?"10.126.126.2":"10.126.126.1";eventId=host?id:null;
        noEntry=roomOnly;test=testing;if(!test)forcedRelay=UserChoices.Relay; if(test&&!host)ip="127.0.0.2";
        if(test)return;
        Size=new Size(844,414);BackColor=Theme.Bg;
        var left=Theme.PanelAt(this,0,0,459,414);
        Theme.LabelAt(left,host?"房主    /    房间状态":"车手    /    房间状态",20,16,409,25,10,true,Theme.Hot);
        title=Theme.LabelAt(left,GameName(eventId),20,45,419,47,13,true,white);
        info=Theme.LabelAt(left,FieldText,20,96,426,25,10,false,off);
        Theme.Line(left,20,134,419);
        network=Theme.LabelAt(left,"正在连接…",20,144,420,33,12,true,off);
        serverLine=Theme.LabelAt(left,"等待房间就绪",20,183,420,26,10,true,white);
        detail=Theme.LabelAt(left,"检查组网及房间状态",20,213,424,63,9.6f,false,off);
        note=Theme.LabelAt(left,roomOnly&&asHost?"当前仅开房。准备好后点「进入比赛」。":"连接和校验通过后自动进场。",20,280,424,56,9.6f,false,white);
        start=Theme.Btn(left,"进入比赛",20,352,210,42,()=>EnterGame(false),true);
        room=Theme.Btn(left,"用 CM 查看房间",242,352,197,42,()=>EnterGame(true),false);
        start.Enabled=room.Enabled=false;
        var right=overview=Theme.PanelAt(this,475,0,369,414);
        Theme.LabelAt(right,"我的车辆",18,16,245,26,11,true,white);
        carImage=Theme.Add(right,new CarImage(),18,58,333,192);
        colorName=Theme.LabelAt(right,"等待分配车位",18,255,333,44,10,true,white);
        Theme.Line(right,18,305,333);
        Theme.LabelAt(right,host?"正赛发车后可按 Ctrl + Shift + F9 重赛。保留房间、赛车和顺位，清空本场成绩。":"多人选座时选择一个可用席位并确认。比赛期间请保持此窗口运行。",18,313,330,80,10,false,off);
        if(!host)MakeSelection();
    }
    string lastSkin="";
    void UpdateCar(){
        string token=car+"|"+skin+"|"+slot;if(token==lastSkin||car==null||skin==null)return;
        lastSkin=token;
        carImage.ShowCar(car,skin);string s=Paint32.Name(car,skin);
        colorName.Text="P"+slot+"    /    "+(s=="默认"?skin:s);
    }
    public void Start(){
        if(Work!=null)throw new InvalidOperationException();
        if(!test){var handle=Handle;}
        Work=System.Threading.Tasks.Task.Factory.StartNew<int>(Loop,System.Threading.CancellationToken.None,System.Threading.Tasks.TaskCreationOptions.LongRunning,System.Threading.Tasks.TaskScheduler.Default);
    }
    int Loop(){
        try{
            using(var mutex=new Mutex(false,@"Local\NJACRace_1_"+(test&&!host?"testplayer":"main"))){
                bool own=false;
                try{
                    try{own=mutex.WaitOne(0);}catch(AbandonedMutexException){own=true;}
                    if(!own){Fault="另一个联机窗口在运行。请先退出旧版联机。";return 4;}
                    if(stopping)return 0;
                    return Run();
                }finally{if(own)mutex.ReleaseMutex();}
            }
        }catch(Exception e){Fault=e.Message;return 1;}
    }
    public void JoinNow(){EnterGame(false);}
    public void ErrorState(){
        if(!string.IsNullOrEmpty(Fault)){network.Text="连接中断";network.ForeColor=Theme.Hot;
            note.Text=Fault;detail.Text="请检查提示，再重试连接。";serverLine.Text="房间未就绪";
            start.Enabled=room.Enabled=false;}
    }
    public async System.Threading.Tasks.Task<bool> CanSwitch(){
        if(Picking)return true;
        if(!Serving)return !Active;
        return await System.Threading.Tasks.Task.Run(()=>{
            try{var list=Query<Roster>("JSON|0");return CurrentAI>=0&&list.Cars.Length==CurrentAI+humans&&list.Cars.All(x=>!x.IsConnected);}
            catch{return false;}
        });
    }
    public async System.Threading.Tasks.Task Finish(){
        stopping=true;cancel.Set();
        if(Work!=null)await Work;
        if(server!=null)server.Dispose();if(net!=null)net.Dispose();
        AutoEntry.Clear();
        cancel.Dispose();wake.Dispose();
    }
}
