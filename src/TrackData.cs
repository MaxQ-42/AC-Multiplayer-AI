using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Drawing;
using System.Windows.Forms;

public sealed class TrackData{
    public string Folder,Layout,Name,Variant,Kind;
    public string Country="",CountryCN="",City="",Author="",Category="正规赛道",TagsText="";
    public string[] Tags=new string[0];
    public int Boxes,Meters,Year;
    public bool LocalMod;
    public string Key{get{return Folder+(Layout.Length==0?"":"-"+Layout);}}
    public bool Special{get{return Kind=="solo";}}
    public int HumanLimit{get{return Math.Min(Boxes,RaceSettings.MaxHumans);}}
    string problem;bool inspected;
    public string AIIssue{get{
        if(!LocalMod)return Special?"此布局仅支持自由练习":null;
        if(!inspected){
            string root=DirectoryOn(Visibility.GameDir());
            if(!File.Exists(Path.Combine(root,@"data\surfaces.ini")))problem="缺少路面数据，仅可预览";
            else problem=TrackGrid.RouteIssue(root);
            if(problem==null&&Folder=="miami_f1"&&Layout==""&&!File.Exists(Path.Combine(root,@"layout_f1_2023\extension\collision2023.kn5")))
                problem="原布局缺少碰撞模型，请改用已安装的 2025 或 2026 布局";
            inspected=true;
        }
        return problem;
    }}
    public int AILimit(int humans){return Special||AIIssue!=null?0:Math.Max(0,Math.Min(Boxes-humans,RaceSettings.MaxAI));}
    public int Limit{get{return AILimit(2);}}
    public string FullName{get{return Name+(Variant==""?"":" · "+Variant);}}
    public string Distance{get{return Meters>0?(Meters/1000.0).ToString("0.###")+" km":"";}}
    public string DirectoryOn(string ac){return Path.Combine(ac??"","content","tracks",Folder,Layout);}
    public string UI{get{return Path.Combine(Visibility.GameDir()??"","content","tracks",Folder,"ui",Layout);}}
    public string Physics{get{return Path.Combine(AppFiles.Root,"physics",Key+".bin");}}
    public string Summary{get{return Special?"自由练习":(Boxes+" 个车位");}}
    public bool MatchesQuery(string query){
        if(string.IsNullOrWhiteSpace(query))return true;
        string hay=FullName+" "+Key.Replace('_',' ')+" "+Key+" "+Country+" "+CountryCN+" "+City+" "+Author+" "+Category+" "+(Year>0?Year.ToString():"")+" "+TagsText+" "+(LocalMod?"mod 模组 ":"内置 官方 ")+(Special?"双人 练习":"");
        foreach(string tok in query.Split(new[]{' ','\t','　'},StringSplitOptions.RemoveEmptyEntries))
            if(hay.IndexOf(tok,StringComparison.OrdinalIgnoreCase)<0)return false;
        return true;
    }
    public static string Default(string id){
        if(id==F1Calendar.GroupId)return F1Calendar.DefaultTrack();
        if(KunosStreetPacks.IsPack(id))return KunosStreetPacks.DefaultTrackKey(id);
        if(id==F3Pack.GroupId)return F3Pack.DefaultTrackKey();
        int idx=Array.IndexOf(RaceSettings.ids,id);
        if(idx>=0&&idx<RaceSettings.tracks.Length)return RaceSettings.tracks[idx];
        var g=GroupStore.Find(id);
        return g!=null&&!string.IsNullOrEmpty(g.defaultTrack)?g.defaultTrack:"spa";
    }
    static List<TrackData> allTracks;
    public static List<TrackData> All{
        get{
            if(allTracks==null)allTracks=Load();
            return allTracks;
        }
    }
    public static void Reload(){allTracks=null;}
    static List<TrackData> Load(){
        var tracks=new List<TrackData>();
        string file=Path.Combine(AppFiles.Root,"tools","tracks.txt");
        if(File.Exists(file)){
            foreach(string raw in File.ReadAllLines(file,Encoding.UTF8)){
                if(string.IsNullOrWhiteSpace(raw)||raw.StartsWith("#"))continue;
                var row=raw.Trim().Split('|');int n,len;
                if(row.Length!=7||!Regex.IsMatch(row[0],"^[a-zA-Z0-9_.-]+$")||!Regex.IsMatch(row[1],"^[a-zA-Z0-9_.-]*$")||
                    row[0].Contains("..")||row[1].Contains("..")||row[0]=="."||row[1]=="."||
                    !int.TryParse(row[4],out n)||!int.TryParse(row[5],out len)||n<1||
                    !new[]{"race","solo","mod"}.Contains(row[6]))throw new InvalidDataException("赛道清单格式不正确。");
                var t=new TrackData{Folder=row[0],Layout=row[1],Name=row[2],Variant=row[3],Boxes=n,Meters=len,Kind=row[6],LocalMod=false};
                if(tracks.Any(x=>x.Key==t.Key))throw new InvalidDataException("重复赛道 "+t.Key);
                tracks.Add(t);
            }
        }
        return ModCatalog.ScanLocalTracks(tracks);
    }
    public static TrackData Find(string id){
        if(string.IsNullOrEmpty(id))return null;
        return All.FirstOrDefault(t=>string.Equals(t.Key,id,StringComparison.OrdinalIgnoreCase));
    }
    public static TrackData Get(string id){
        var d=Find(id);if(d==null)throw new InvalidDataException("未找到此赛道布局，请检查赛道清单或刷新本机内容。");
        return d;
    }
    public void EnsureValid(string id,int ai,int humans=2){
        if(humans<1||humans>HumanLimit)throw new InvalidDataException(FullName+" 支持 1 到 "+HumanLimit+" 名真人。");
        if(LocalMod&&AIIssue!=null&&AIIssue.StartsWith("缺少路面数据"))throw new InvalidDataException(FullName+" · "+AIIssue+"。请在 CM 中补全该布局。");
        if(ai>0&&AIIssue!=null)throw new InvalidDataException(FullName+" · "+AIIssue);
        if(ai<0||ai>AILimit(humans))throw new InvalidDataException(FullName+" 当前最多可选 "+AILimit(humans)+" 辆 AI。");
        if(!LocalMod&&Kind=="mod"&&Key=="ks_silverstone-silverstone_f1_2026"&&id!="silverstone"&&!GroupStore.IsDynamic(id))
            throw new InvalidDataException("银石 2026 模组仅适配 SF26、F1、F3 与自定义组别，其他经典组请选原厂银石布局。");
    }
    public void Prepare(string id,string dir,int ai,ref string ini,ref string yaml,int humans=2,string[] uniqueModels=null,Action<string> progress=null){
        EnsureValid(id,ai,humans);
        ModCatalog.SyncTrackToEngine(this,ai>0);
        ini=RaceSettings.Set(ini,"TRACK",Folder);
        ini=RaceSettings.Set(ini,"CONFIG_TRACK",Layout);
        if(ai>0){
            var target=Path.Combine(dir,"race-physics.bin");
            if(uniqueModels!=null&&uniqueModels.Length>0){
                ModCatalog.EnsurePhysicsAsset(this,uniqueModels,target,progress);
                if(LocalMod||uniqueModels.Any(m=>!Garage.IsBuiltIn(m))){
                    int actual=RacePhysicsCompatibility.Capacity(target);
                    if(humans+ai>actual)throw new InvalidDataException(FullName+" 的正赛只有 "+actual+" 个经过验证的发车位。保留 "+humans+" 名真人时，AI 上限为 "+Math.Max(0,actual-humans)+"。");
                }
            }else if(File.Exists(Physics)){
                if(!File.Exists(target)||new FileInfo(target).Length!=new FileInfo(Physics).Length||File.GetLastWriteTimeUtc(target)!=File.GetLastWriteTimeUtc(Physics))
                    File.Copy(Physics,target,true);
            }else throw new InvalidDataException("缺少 "+FullName+" 的 AI 碰撞数据。");
            if(RacePhysicsCompatibility.AlignGrid(this,target)&&progress!=null)progress("已按实际发车格校正 "+FullName+" 的 AI 左右边界。");
        }
        if(Special){
            int start=ini.IndexOf("[RACE]"),end=ini.IndexOf("[DYNAMIC_TRACK]");
            if(start<0||end<=start)throw new InvalidDataException("赛道模板不完整。");
            ini=ini.Substring(0,start)+"[PRACTICE]\r\nNAME=Free session\r\nTIME=120\r\nIS_OPEN=1\r\nINFINITE=1\r\n\r\n"+ini.Substring(end);
            yaml=RaceSettings.Set(yaml,"EnablePlugins","[NJLiveControl]",true);
        }
    }
}
