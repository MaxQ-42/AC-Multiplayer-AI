using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// Walk KN5 headers, skipping texture and mesh payloads. Only AC_START base
// transforms with a valid matrix can be recovered, never mesh name strings.
internal static class TrackGrid {
    internal sealed class Slot {
        internal int Index;
        internal long Flag;
        internal string Model;
        internal bool Visible,Valid;
    }
    internal sealed class Plan {
        internal int Original,Count,Pits;
        internal readonly Dictionary<string,List<long>> Fix=new Dictionary<string,List<long>>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Models=new List<string>();
        internal string Trouble;
        internal int Hidden,Skipped;
    }
    static int Count(BinaryReader r,int limit=40000000){
        int n=r.ReadInt32();if(n<0||n>limit)throw new InvalidDataException("模型记录长度超限");return n;
    }
    static void Skip(BinaryReader r,long n){
        if(n<0||n>r.BaseStream.Length-r.BaseStream.Position)throw new EndOfStreamException("模型文件不完整");
        r.BaseStream.Position+=n;
    }
    static string Str(BinaryReader r){return Encoding.UTF8.GetString(r.ReadBytes(Count(r,1024*256)));}
    static void Node(BinaryReader r,int depth,List<Slot> slots,string name){
        if(depth>256)throw new InvalidDataException("模型层级过深");
        int type=r.ReadInt32();
        string label=Str(r);
        int children=Count(r,2000000);
        long flag=r.BaseStream.Position;
        bool active=r.ReadBoolean();
        if(type==1){
            int index;
            if((label.StartsWith("AC_START_",StringComparison.OrdinalIgnoreCase)||label.StartsWith("AC_PIT_",StringComparison.OrdinalIgnoreCase))
                &&int.TryParse(label.Substring(label.LastIndexOf('_')+1),out index)&&index>=0&&index<254){
                bool valid=true;double fwd=0;
                for(int i=0;i<16;i++){
                    float v=r.ReadSingle();if(float.IsNaN(v)||float.IsInfinity(v))valid=false;
                    if(i==8||i==10)fwd+=v*v;
                }
                slots.Add(new Slot{Index=label.StartsWith("AC_PIT_",StringComparison.OrdinalIgnoreCase)?-index-1:index,
                    Visible=active,Flag=flag,Model=name,Valid=valid&&fwd>0.01});
            }else Skip(r,64);
        }else if(type==2||type==3){
            Skip(r,3);
            if(type==3)for(int i=Count(r,65536);i>0;i--){Str(r);Skip(r,64);}
            Skip(r,(long)Count(r)*(type==3?76:44));
            Skip(r,(long)Count(r)*2+(type==3?16:33));
        }else throw new InvalidDataException("未知 KN5 节点");
        for(int i=0;i<children;i++)Node(r,depth+1,slots,name);
    }
    static List<Slot> Read(string file,string name,bool compact){
        using(var r=new BinaryReader(File.OpenRead(file))){
            if(Encoding.ASCII.GetString(r.ReadBytes(6))!="sc6969")throw new InvalidDataException("模型头无效");
            if(r.ReadInt32()>5)Skip(r,4);
            int n=Count(r,1000000);
            for(int i=0;i<n;i++){int state=r.ReadInt32();if(i==0&&state==0&&compact)continue;Str(r);Skip(r,r.ReadUInt32());}
            for(int i=Count(r,1000000);i>0;i--){
                Str(r);Str(r);Skip(r,6);
                for(int j=Count(r);j>0;j--){Str(r);Skip(r,40);}
                for(int j=Count(r);j>0;j--){Str(r);Skip(r,4);Str(r);}
            }
            var result=new List<Slot>();Node(r,0,result,name);return result;
        }
    }
    internal static string Ini(string layout){return layout==""?"models.ini":"models_"+layout+".ini";}
    internal static IEnumerable<string> Files(string dir,string layout){
        string ini=Path.Combine(dir,Ini(layout));
        if(!File.Exists(ini)){yield return Path.GetFileName(dir)+".kn5";yield break;}
        bool model=true;
        foreach(string raw in File.ReadLines(ini)){
            string line=raw.Trim();
            if(line.StartsWith("[")&&line.EndsWith("]")){
                string section=line.Substring(1,line.Length-2).Trim().ToUpperInvariant();
                model=section=="MODEL"||section.StartsWith("MODEL_");continue;
            }
            if(!model||!line.StartsWith("FILE=",StringComparison.OrdinalIgnoreCase))continue;
            string f=line.Substring(5).Split(';')[0].Trim().Replace('/','\\');
            if(f==""||f.EndsWith("_______ignore",StringComparison.OrdinalIgnoreCase))continue;
            if(Path.IsPathRooted(f)||f.Contains(":")||f.Split('\\').Contains("..")||!f.EndsWith(".kn5",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("赛道模型路径无效");
            yield return f;
        }
    }
    internal static string RouteIssue(string dir){
        string file=Path.Combine(dir,@"ai\fast_lane.ai");
        if(!File.Exists(file))return "没有 AI 路线";
        try{
            using(var r=new BinaryReader(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))){
                int version=r.ReadInt32(),n=r.ReadInt32();
                if(version!=7&&version!= -1)return "AI 路线版本不兼容";
                if(n<20||n>2000000)return "AI 路线点数无效";
                int first=version==7?16:8;
                r.BaseStream.Position=first;
                double x=r.ReadSingle(),y=r.ReadSingle(),z=r.ReadSingle();
                r.BaseStream.Position=first+(n-1)*20;
                x-=r.ReadSingle();y-=r.ReadSingle();z-=r.ReadSingle();
                if(!(x*x+y*y+z*z<2500))return "点到点路线不支持 AI 环赛";
                if(version==7){
                    r.BaseStream.Position=first+n*20;
                    if(r.ReadInt32()!=n)return "AI 路线附加数据不匹配";
                }
            }
        }catch(IOException){return "AI 路线正在安装或数据不完整";}
        return null;
    }
    internal static Plan Inspect(string dir,string layout,Dictionary<string,List<Slot>> memo=null){
        var p=new Plan();
        if(File.Exists(Path.Combine(dir,Ini(layout)))&&File.ReadLines(Path.Combine(dir,Ini(layout))).Any(x=>x.Trim().EndsWith(".kn5_______ignore",StringComparison.OrdinalIgnoreCase)))p.Skipped++;
        var all=new List<Slot>();
        try{
            foreach(string f in Files(dir,layout).Distinct(StringComparer.OrdinalIgnoreCase)){
                string path=Path.Combine(dir,f);
                if(!File.Exists(path)){
                    // Some extensions leave disabled visual layers in their model list.
                    // Never omit a file which could define the driveable surface, timing or barriers.
                    string id=Path.GetFileName(dir);
                    bool decorative=(id=="jeddah_2021_chq"&&Regex.IsMatch(f,@"^(arboles_normales|fence_light_a|flood_light_b|luces_techos_int|marquee|palmeras)\.kn5$"))||
                        (id=="bahrain_fn"&&layout=="gp"&&Regex.IsMatch(f,@"^(buildings|crew|main)\.kn5$")&&File.Exists(Path.Combine(dir,"physics.kn5"))&&File.Exists(Path.Combine(dir,"fn_bahrain.kn5")))||
                        (id=="madrid_street_circuit_2026"&&f=="node.kn5"&&File.Exists(Path.Combine(dir,"nodes.kn5")))||
                        (id=="sebring"&&f=="pitwall.kn5"&&File.Exists(Path.Combine(dir,"collision.kn5"))&&File.Exists(Path.Combine(dir,"road.kn5")));
                    if(decorative||Regex.IsMatch(Path.GetFileName(f),@"(?i)^(?:[a-z0-9_]*(?:flags?|ads|billboards?|streetlight|heli|groove|markers|balloon|spectator|banner|crowd|logo|cameraman|digitalflags)[a-z0-9_]*|x+)\.kn5$")){
                        p.Skipped++;continue;
                    }
                    throw new FileNotFoundException("缺少模型 "+f);
                }
                p.Models.Add(f);
                List<Slot> slots;
                if(memo==null||!memo.TryGetValue(path,out slots)){
                    try{slots=Read(path,f,false);}catch(InvalidDataException){slots=Read(path,f,true);}catch(EndOfStreamException){slots=Read(path,f,true);}
                    if(memo!=null)memo[path]=slots;
                }
                all.AddRange(slots);
            }
        }catch(Exception e){p.Trouble=e.Message;return p;}
        p.Pits=all.Where(x=>x.Index<0&&x.Visible).Select(x=>x.Index).Distinct().Count();
        var byIndex=all.Where(x=>x.Index>=0).ToLookup(x=>x.Index);
        while(byIndex[p.Original].Any(x=>x.Visible))p.Original++;
        for(int index=0;index<254;index++){
            if(!byIndex[index].Any(x=>x.Visible)){
                var hidden=byIndex[index].Where(x=>x.Valid).ToArray();
                if(hidden.Length!=1)break;
                Slot slot=hidden[0];List<long> flags;
                if(!p.Fix.TryGetValue(slot.Model,out flags))p.Fix[slot.Model]=flags=new List<long>();
                flags.Add(slot.Flag);p.Hidden++;
            }
            p.Count++;
        }
        return p;
    }
}
