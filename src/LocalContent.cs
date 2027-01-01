using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using Microsoft.Win32;
using System.Windows.Forms;

// Only referenced simulation files are mirrored into the local server. Nothing writes into AC.
internal static class LocalContent {
    internal sealed class Audit {
        internal int Files,Copied;
        internal List<string> Absent=new List<string>(),Different=new List<string>();
        internal HashSet<string> Cars=new HashSet<string>(),Tracks=new HashSet<string>();
        internal bool OK{get{return Absent.Count+Different.Count==0;}}
        internal string Explain(){
            return (Absent.Count>0?"缺少 "+string.Join("、",Absent.Take(6))+"。":"")+
                   (Different.Count>0?"版本不匹配 "+string.Join("、",Different.Take(6))+"。":"");
        }
    }
    static bool InTrack(string[] parts,TrackData track){
        if(track==null)return true;
        if(parts[2]!=track.Folder)return false;
        if(track.Layout=="")return true;
        return parts[3]==track.Layout||parts[3]=="models_"+track.Layout+".ini";
    }
    static readonly object gate=new object();
    internal static Audit Sync(string root,string game,string[] ids,TrackData track,bool copy,Action<int> progress){
        var results=new Audit();
        if(string.IsNullOrWhiteSpace(game)||!File.Exists(Path.Combine(game,"acs.exe"))){results.Absent.Add("Assetto Corsa");return results;}
        var manifest=Path.Combine(root,"tools","local-content.txt");
#if QA
        if(!File.Exists(manifest))return results;
#endif
        lock(gate){
            var files=File.ReadAllLines(manifest);
            int index=0;
            foreach(string raw in files){
                if(progress!=null&&++index%8==0)progress(index*100/files.Length);
                var f=raw.Split('|');var p=f[0].Split('/');
                if(f.Length!=3||p.Length<4||p[0]!="content"||(p[1]!="cars"&&p[1]!="tracks"))throw new InvalidDataException("本地资源清单错误，请重新运行安装包。");
                bool car=p[1]=="cars";
                if(car&&ids!=null&&!ids.Contains(p[2])||!car&&!InTrack(p,track))continue;
                string source=Setup.Inside(game,f[0]),dest=Setup.Inside(Path.Combine(root,"engine"),f[0]);
                var file=new FileInfo(source);
                var friendly=car?p[2]:track==null?p[2]+"/"+p[3]:track.FullName;
                if(!file.Exists||file.Length!=long.Parse(f[1])||Setup.HashFile(source)!=f[2]){
                    var problem=!file.Exists?results.Absent:results.Different;
                    if(!problem.Contains(friendly))problem.Add(friendly);
                    (car?results.Cars:results.Tracks).Add(p[2]);
                    continue;
                }
                results.Files++;
                if(!copy)continue;
                if(File.Exists(dest)&&Setup.HashFile(dest)==f[2])continue;
                var path=Path.GetDirectoryName(dest);
                for(var cur=new DirectoryInfo(path);cur!=null&&cur.FullName.Length>=root.Length;cur=cur.Parent)Setup.SafeFolder(cur.FullName);
                Directory.CreateDirectory(path);
                var tmp=dest+"."+Guid.NewGuid().ToString("N").Substring(0,6)+".new";
                File.Copy(source,tmp);
                if(Setup.HashFile(tmp)!=f[2])throw new IOException("复制期间文件发生变化。请等待 CM 安装完成后重试。");
                if(File.Exists(dest)){
                    if((File.GetAttributes(dest)&FileAttributes.ReparsePoint)!=0)throw new IOException("本地联机文件路径异常，请用安装包修复。");
                    File.Replace(tmp,dest,null);
                }else File.Move(tmp,dest);
                results.Copied++;
            }
        }
        return results;
    }
    internal static bool HasModel(string game,string id){
        if(string.IsNullOrWhiteSpace(game)||!ModCatalog.ValidFolderId(id))return false;
        var folder=Path.Combine(game,"content","cars",id);
        if(!Directory.Exists(folder)||!Directory.Exists(Path.Combine(folder,"skins")))return false;
        if(!File.Exists(Path.Combine(folder,"data.acd"))&&!Directory.Exists(Path.Combine(folder,"data")))return false;
        long minSize=Garage.IsBuiltIn(id)?1000000L:50000L;
        return Directory.EnumerateFiles(folder,"*.kn5").Any(x=>new FileInfo(x).Length>minSize);
    }
    internal static int MissingSkins(string game,string[] cars){
        if(string.IsNullOrWhiteSpace(game))return 0;
        return cars.Sum(id=>Garage.SkinsFor(id).Count(v=>!Directory.Exists(Path.Combine(game,"content","cars",id,"skins",v))));
    }
    internal static void Require(string[] models,string[] skins,string key,bool server){
        var game=Visibility.GameDir();
        if(string.IsNullOrWhiteSpace(game))throw new InvalidOperationException("未找到 Assetto Corsa。请在 Steam 中安装原版游戏并运行一次。");
        var track=TrackData.Get(key);var distinct=models.Distinct().ToArray();
        var missing=distinct.Where(id=>!HasModel(game,id)).ToArray();
        if(missing.Length!=0)throw new InvalidOperationException("车辆模型缺失 "+string.Join("、",missing.Take(4))+"。请安装对应 DLC 或相同版本的车包。");
        if(!Directory.Exists(track.DirectoryOn(game)))throw new InvalidOperationException("缺少赛道 "+track.FullName+"。请核对 DLC 和赛道布局。");
        var report=Sync(AppFiles.Root,game,distinct,track,server,null);
        if(!report.OK)throw new InvalidOperationException("房间车辆或赛道文件有问题。"+report.Explain()+"请检查 DLC、赛道布局和模组版本。");
        if(skins!=null)for(int j=0;j<models.Length;j++){
            // A server string must first resolve to an installed catalog entry.
            string paint=skins[j];
            if(string.IsNullOrEmpty(paint))continue;
            if(!AutoEntry.SafeSkin(paint)||!Garage.SkinsFor(models[j]).Contains(paint))
                throw new InvalidOperationException("缺少涂装 "+Garage.DisplayName(models[j])+"。请安装房主使用的同版涂装，再点「刷新模组」。");
            if(!Directory.Exists(Path.Combine(game,"content","cars",models[j],"skins",paint)))
                throw new InvalidOperationException("缺少涂装 "+Garage.DisplayName(models[j])+" / "+paint+"。请安装同版完整车包，或让房主换一套涂装。");
        }
    }
}

internal static class UserChoices {
    static string file{get{return Path.Combine(AppFiles.Root,"preferences.txt");}}
    static string[] Options(){try{return File.Exists(file)?File.ReadAllLines(file):new string[0];}catch{return new string[0];}}
    internal static bool Relay{get{return Options().Contains("relay");}}
    internal static bool Join{get{return Options().Contains("join");}}
    internal static bool View{get{return !Options().Contains("original-display");}}
    internal static void Set(bool join,bool relay,bool view){Setup.AtomicText(file,(join?"join":"home")+"\r\n"+(relay?"relay":"auto")+"\r\n"+(view?"smooth-display":"original-display"));}
}

internal static class Health {
    internal const string Cm="https://acstuff.club/app/",Patch="https://acstuff.club/patch/";
    internal sealed class Item {
        public string Name,Summary,Detail,Button,Action;
        public int State;
        public Item(string name,int state,string summary,string detail,string button="",string action=""){
            Name=name;State=state;Summary=summary;Detail=detail;Button=button;Action=action;
        }
    }
    internal static bool Steam(){
        object st=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess","ActiveUser",0);
        return st is int&&(int)st!=0&&Process.GetProcessesByName("steam").Length>0;
    }
    internal static string GameProblem(){
        if(!Steam())return "请先运行 Steam 并登录自己的账号，保持在线。";
        string game=Visibility.GameDir();
        if(string.IsNullOrEmpty(game))return "没有找到 Assetto Corsa，请从 Steam 安装并运行一次。";
        var cm=CmStart.Check();if(cm!=null)return "Content Manager 无法启动。"+cm;
        if(!File.Exists(Path.Combine(game,"dwrite.dll"))||!Directory.Exists(Path.Combine(game,"extension")))
            return "找不到 CSP，请在 CM 设置中安装并启用 Custom Shaders Patch。";
        return null;
    }
    internal static string Ports(){
        var ip=IPGlobalProperties.GetIPGlobalProperties();
        var tcp=ip.GetActiveTcpListeners();var udp=ip.GetActiveUdpListeners();
        var list=new List<string>();
        foreach(int port in new[]{18621,18622,19621,24861,24862})
            if(tcp.Any(p=>p.Port==port&&(p.Address.Equals(IPAddress.Any)||p.Address.Equals(IPAddress.Loopback))))list.Add("TCP "+port);
        foreach(int port in new[]{19621,24851,24852})if(udp.Any(p=>p.Port==port))list.Add("UDP "+port);
        return string.Join("、",list);
    }
    internal static List<Item> Inspect(string id,string key,string[] selected,bool active){
        var result=new List<Item>();
        string game=Visibility.GameDir();bool ac=!string.IsNullOrEmpty(game)&&File.Exists(Path.Combine(game,"acs.exe"));
        bool steam=Steam(),csp=ac&&File.Exists(Path.Combine(game,"dwrite.dll"))&&Directory.Exists(Path.Combine(game,"extension"));
        string cm=CmStart.Check();
        bool fw=Setup.FrameworkOK()&&Environment.Is64BitProcess&&File.Exists(Path.Combine(AppFiles.Root,"engine","coreclr.dll"));
        result.Add(new Item("运行环境",fw?0:2,fw?"64 位系统与运行库可用":"请检查运行库","开房服务自带 .NET 运行库。联机界面需要 64 位 Windows 和 .NET Framework 4.8。若服务文件损坏，重新双击原安装包修复。","微软下载页",Setup.NetPage));
        result.Add(new Item("Steam",steam?0:2,steam?"已登录":"请登录后重新检测","先启动 Steam 并登录自己的账号。多人选座时使用该账号预留车位，入场前不要切换账号。","打开 Steam","steam://open/main"));
        result.Add(new Item("神力科莎",ac?0:2,ac?"已定位游戏":"未找到 acs.exe",ac?"已找到游戏目录\r\n"+game:"在 Steam 安装原版 Assetto Corsa，启动一次，再重新检测。若刚移动过游戏，请重启本程序。","Steam 游戏库","steam://nav/games/details/244210"));
        result.Add(new Item("Content Manager",cm==null?0:2,cm==null?"启动路径可用":"未找到可用的启动方式",(cm==null?"CM 启动方式已配置。":cm)+"\r\n使用普通权限运行 CM，选择 AC 目录并关联 acmanager 链接。CM 在后台也可识别。","CM 官网",Cm));
        bool styleWarning;string styleDetail=Visibility.WeatherDetail(out styleWarning);
        result.Add(new Item("天气与画质",styleWarning?1:0,styleWarning?"检查 Weather FX":styleDetail.Split('\r')[0],styleDetail));
        result.Add(new Item("CSP",csp?0:2,csp?"已检测到加载器":"需要安装或启用","在 CM 的「设置 → Custom Shaders Patch」安装并启用 CSP。此处只能检查 dwrite.dll 和扩展目录，是否能实际加载需进入游戏确认。","CSP 官网",Patch));
        string conflict=active?"":Ports();
        bool online=NetworkInterface.GetIsNetworkAvailable();
        bool paired=File.Exists(Path.Combine(AppFiles.Root,"tools","pair.txt"))&&File.Exists(Path.Combine(AppFiles.Root,"tools","easytier-core.exe"));
        string issue=NetworkRuntime.Problem(AppFiles.Root);
        if(issue!=null){
            bool canFix=issue.Contains("Packet.dll")&&!active;
            result.Add(new Item("联机网络",2,"联机组件需要修复",issue+"\r\n仅在联机程序内验证 EasyTier 配套文件，不改系统或游戏。",canFix?"修复联机组件":"",canFix?"repair-net":""));
        }else result.Add(new Item("联机网络",!paired?2:!online||conflict!=""?1:0,!paired?"组件缺失":!online?"未检测到联网网卡":conflict!=""?"检测到端口占用":active?"会话运行中":"配对已就绪，端口可用",
            (!paired?"请重新双击同一份安装包修复。":!online?"请连接网络。":conflict!=""?"占用 "+conflict+"。请先关闭旧版房间和重复运行的联机程序。":"默认优先直连，必要时允许中转。实际连通性以进入房间后的延迟和丢包为准。")+"\r\n双方使用同一个私发包，一人开房，其他人点「加入朋友」。无需填写 IP。"));
        if(!ac)return result;
        var report=LocalContent.Sync(AppFiles.Root,game,null,null,!active,null);
        if(id!=null&&key!=null&&selected!=null){
            var track=TrackData.Get(key);
            var models=selected.Distinct().ToArray();
            bool dyn=GroupStore.IsDynamic(id)||track.LocalMod||models.Any(m=>!Garage.IsBuiltIn(m));
            var audit=dyn?new LocalContent.Audit():LocalContent.Sync(AppFiles.Root,game,models,track,false,null);
            var absent=models.Where(m=>!LocalContent.HasModel(game,m)).ToArray();
            bool ready=audit.OK&&absent.Length==0&&Directory.Exists(track.DirectoryOn(game));
            result.Add(new Item("当前赛事",ready?0:2,ready?models.Length+" 款车可用":"所选赛事缺少内容",track.FullName+(dyn?"（自定义/Mod）":"")+"\r\n"+(ready?"对应车型与赛道目录均已就绪。":audit.Explain()+" "+string.Join("、",absent.Take(3))+"。请核对本机模组或更换赛事。"),"打开游戏目录","game"));
        }
        var kunos=Garage.All.Values.Where(g=>g.builtIn).Select(g=>g.id).Except(RaceSettings.Prototypes).Except(RaceSettings.Touring).ToArray();
        var absentCars=kunos.Where(m=>report.Cars.Contains(m)||!LocalContent.HasModel(game,m)).ToArray();
        result.Add(new Item("原厂车辆",absentCars.Length>0?1:0,(kunos.Length-absentCars.Length)+" / "+kunos.Length+" 款匹配",absentCars.Length==0?"配套原厂车型文件匹配。":"请在 Steam 检查 DLC 和游戏文件。异常车辆\r\n"+string.Join("、",absentCars.Select(Garage.DisplayName)),"车辆目录","cars"));
        var missing=TrackData.All.Where(x=>!x.LocalMod&&x.Kind!="mod"&&(!Directory.Exists(x.DirectoryOn(game))||report.Tracks.Contains(x.Folder)&&!LocalContent.Sync(AppFiles.Root,game,new string[0],x,false,null).OK)).Select(x=>x.FullName).ToArray();
        int total=TrackData.All.Count(v=>!v.LocalMod&&v.Kind!="mod");
        result.Add(new Item("原厂赛道",missing.Length>0?1:0,(total-missing.Length)+" / "+total+" 个布局匹配",missing.Length>0?"只影响对应布局。请检查 DLC 或本机赛道文件。\r\n"+string.Join("、",missing):"已检查配套布局的赛道目录和服务端文件。","赛道目录","tracks"));
        foreach(var lmp in new[]{true,false}){
            string title=lmp?"LMP2":"TCR";
            var group=lmp?RaceSettings.Prototypes:RaceSettings.Touring;
            string problem=null;
            try{ModCheck.Require(lmp);}catch(Exception ex){problem=ex.Message;}
            int skins=LocalContent.MissingSkins(game,group);
            bool ok=problem==null&&skins==0;
            result.Add(new Item(title+" 车包",ok?0:1,ok?group.Length+" 款车和涂装已找到":problem==null?"缺 "+skins+" 套涂装":"可选车包需补齐",
                (problem??"车辆物理文件匹配。")+(skins>0?" 缺少 "+skins+" 套涂装目录。":"")+"\r\n仅影响本组别。将已获得的同版"+(lmp?" ORECA 07 v0.9.9 四车包":" WSC TCR Virtual 八车包")+"拖进 CM 安装，先保留自己的改装。\r\n"+string.Join("、",group),"车辆目录","cars"));
        }
        var sf=TrackData.Get(TrackData.Default("silverstone"));
        bool formula=!report.Cars.Contains("ferrari_sf26")&&LocalContent.HasModel(game,"ferrari_sf26")&&Directory.Exists(sf.DirectoryOn(game))&&LocalContent.Sync(AppFiles.Root,game,new[]{"ferrari_sf26"},sf,false,null).OK&&LocalContent.MissingSkins(game,new[]{"ferrari_sf26"})==0;
        result.Add(new Item("SF26 / 银石",formula?0:1,formula?"车辆和布局匹配":"可选模组需补齐","仅 SF26 赛事需要对应模组。检查 ferrari_sf26、16 和 44 号涂装，以及 ks_silverstone 下的 silverstone_f1_2026 布局。","游戏目录","game"));
        return result;
    }
}


