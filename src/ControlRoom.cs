using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Web.Script.Serialization;
static class ControlRoom{
    static string Root {get{return RaceSettings.Root;}}
    static string Engine {get{return Path.Combine(Root,"engine");}}
    public static volatile Race Current;
    public static string LiveFile{get{return Path.Combine(Root,"current.json");}}
    public static RaceSettings ReadLive(){
        var room=Current;
        if(room==null||!room.host||!room.Serving||!File.Exists(LiveFile))throw new Exception("请先开房并等待服务器就绪。");
        var r=RaceSettings.Read(LiveFile);r.ForRoom(room.selected);return r;
    }
    public static bool Game{get{return Process.GetProcessesByName("acs").Length>0||Process.GetProcessesByName("acs_x86").Length>0;}}
    public static Process Previous(){
        foreach(string name in RaceSettings.exe)foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name))){
            try{
                if(p.MainModule.FileName.EndsWith(@"\3.2\房主端\"+name,StringComparison.OrdinalIgnoreCase))return p;
            }catch{}
            p.Dispose();
        }
        return null;
    }
    public static void ReleaseEmpty(int pid){
        using(var p=Previous()){
            if(p==null)return;
            const string msg="无法确认旧房间无人。请在双方离场后，手动关闭旧版联机窗口。";
            if(Game||p.Id!=pid)throw new Exception(msg);
            try{
                var q=WebRequest.CreateHttp("http://127.0.0.1:18621/JSON|0");q.Proxy=null;q.Timeout=q.ReadWriteTimeout=1200;
                using(var res=q.GetResponse())using(var reader=new StreamReader(res.GetResponseStream())){
                    var list=new JavaScriptSerializer().Deserialize<Slots>(reader.ReadToEnd());
                    if(list.Cars.Length!=17||list.Cars.Any(z=>z.IsConnected!=false))throw new Exception();
                }
            }catch{throw new Exception(msg);}
            using(var e=EventWaitHandle.OpenExisting(@"Local\NJRaceV3Close_"+pid))e.Set();
            if(!p.WaitForExit(9500))throw new Exception(msg);Thread.Sleep(350);
        }
    }
    class Slots{public Driver[] Cars{get;set;}}
    class Driver{public bool? IsConnected{get;set;}}
    public static void ValidateRoom(RaceSettings s,string id){
        s.ForRoom(id);s.Validate();s.Course.EnsureValid(id,s.aiCount,s.humanCount);
        if(s["Rolling"]!=0&&(s.Course.Special||s.Course.AIIssue!=null||s.Course.Meters<250||s.Course.Folder=="trento-bondone"))
            throw new InvalidOperationException("该布局缺少完整的环赛路线或长度，无法滚动发车。请改用静止发车。");
        if(s["Rolling"]>=2&&(s.aiCount<1||s.Course.Meters<850))
            throw new InvalidOperationException("短暖胎需要至少 1 辆 AI 提供赛道路面和排位信息，环赛长度至少 850 米。可改用完整 1 圈或静止发车。");
        if(s.ServerLaps>150)throw new InvalidOperationException("开启滚动发车后另加一圈编队，正赛最多可设 149 圈。");
        if(s["Order"]==0&&s["Reverse"]!=0)throw new Exception("手动发车不支持倒序加赛，请改用常规循环。");
        if(s["Order"]==1&&s["Qualify"]==0&&s["Practice"]==0)throw new Exception("按圈速发车需要先设置练习或排位分钟数。");
        if(id=="silverstone"&&s.humanCount==2&&(s.hostSlot!=1||s.guestSlot!=2))throw new Exception("银石 SF26 是同款车，按进房顺序使用前两个空位。");
    }
    public static string ApplyLive(string id,RaceSettings s){
        return RaceRestart.Exclusive(()=>SendLive(id,s));
    }
    static string SendLive(string id,RaceSettings s){
        var room=Current;
        if(room==null||room.selected!=id)throw new Exception("正在运行其他赛事，请先点「读取当前」。");
        var active=ReadLive();if(active.trackKey!=s.trackKey)throw new Exception("所选赛道和正在运行的房间不同。请先读取当前房间。");
        if(active["DriverGuide"]!=s["DriverGuide"]||active["Attack"]!=s["Attack"]||active["CornerG"]!=s["CornerG"]||active["BrakeMps"]!=s["BrakeMps"])
            throw new InvalidOperationException("AI 驾驶参考、超车、抓地和制动设置在换配置重开后生效。");
        if(active.inLap!=s.inLap)throw new InvalidOperationException("回场圈设置在「换配置重开」后生效。");
        if(active["Rolling"]!=s["Rolling"]||active["Straight"]!=s["Straight"]||RollPlan.Different(active,s)||active["Zone"]!=s["Zone"]||active["Season"]!=s["Season"])
            throw new InvalidOperationException("分段速度、直线策略、暖胎圈、时区和日期请换配置重开。只改天气和时刻可直接应用。");
        var keys=new[]{"Laps","Weather","Hour","Minute","Mult","Air","Road","Wind","Dir"};
        int seconds=s["Hour"]*3600+s["Minute"]*60;
        string nonce=Guid.NewGuid().ToString("N");
        string req=Path.Combine(Engine,"nj-live.req"),resp=Path.Combine(Engine,"nj-live.res");
        string msg=string.Join("|",new object[]{nonce,s.ServerLaps,RaceSettings.weatherId[s["Weather"]],seconds,new[]{0,1,2,5,10,15,30,60}[s["Mult"]],s["Air"],s["Road"],s["Wind"],s["Dir"]});
        string tmp=req+"."+nonce+".tmp";File.WriteAllText(tmp,msg,Encoding.ASCII);
        if(File.Exists(req))File.Replace(tmp,req,null);else File.Move(tmp,req);
        for(int i=0;i<60;i++){
            Thread.Sleep(100);
            string result="";
            try{if(File.Exists(resp))result=File.ReadAllText(resp);}catch(IOException){continue;}
            if(!result.StartsWith(nonce+"|",StringComparison.Ordinal))continue;
            if(!result.StartsWith(nonce+"|OK|",StringComparison.Ordinal))throw new Exception(result.Contains("laps locked")?"倒计时和正赛中圈数已锁定。本次设置均未应用。把圈数改回 "+active["Laps"]+" 即可单独调整天气。":"服务器未接受修改。"+result.Substring(33));
            {if(Current!=room||!room.Serving)throw new Exception("房间已切换，请重新读取。");}
            foreach(string name in keys)active[name]=s[name];
            active.Save(LiveFile);
            return "已应用 "+active["Laps"]+" 圈 · "+active.Label("Weather")+"。车辆和发车位等其他设置需另存并重开。";
        }
        throw new Exception("未收到本场服务器回执，无法确认是否生效。请确认当前房间正常后重试。");
    }
}
