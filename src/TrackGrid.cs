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
    // Reuse the KN5 hierarchy walker for physical meshes on the verified
    // banked layout. The rest of the catalog still skips vertex payloads.
    internal struct Point {
        public float X,Y,Z;
        public Point(double x,double y,double z){X=(float)x;Y=(float)y;Z=(float)z;}
    }
    internal struct Face {
        public Point A,B,C;
        public bool Wall;
        public Face(Point a,Point b,Point c,bool wall){A=a;B=b;C=c;Wall=wall;}
    }
    static readonly Regex Physical=new Regex(@"^\d+(?:ROAD|KERB|WALL|BARR)|^WALL",RegexOptions.IgnoreCase);
    static void Mesh(BinaryReader r,int stride,double[] matrix,bool wall,List<Face> faces){
        int n=Count(r,65536);var pts=new Point[n];
        for(int j=0;j<n;j++){
            double x=r.ReadSingle(),y=r.ReadSingle(),z=r.ReadSingle();Skip(r,stride-12);
            if(matrix!=null)pts[j]=new Point(x*matrix[0]+y*matrix[4]+z*matrix[8]+matrix[12],
                x*matrix[1]+y*matrix[5]+z*matrix[9]+matrix[13],
                x*matrix[2]+y*matrix[6]+z*matrix[10]+matrix[14]);
            else pts[j]=new Point(x,y,z);
        }
        int count=Count(r,6000000);
        if(count%3!=0||faces.Count+count/3>2400000)throw new InvalidDataException("赛道路面三角形数量无效。");
        for(int j=0;j<count;j+=3){
            int a=r.ReadUInt16(),b=r.ReadUInt16(),c=r.ReadUInt16();
            if(a>=n||b>=n||c>=n)throw new InvalidDataException("赛道路面顶点索引无效。");
            faces.Add(new Face(pts[a],pts[b],pts[c],wall));
        }
    }
    internal static List<Face> Collision(string folder,string layout){
        var result=new List<Face>();
        foreach(string f in Files(folder,layout)){
            string path=Path.Combine(folder,f);
            if(!File.Exists(path))continue;
            var data=new List<Face>();
            try{Read(path,f,false,null,data);}
            catch(Exception e){
                if(!(e is EndOfStreamException||e is InvalidDataException))throw;
                data.Clear();Read(path,f,true,null,data);
            }
            if(result.Count+data.Count>2400000)throw new InvalidDataException("赛道路面数据过多。");
            result.AddRange(data);
        }
        return result;
    }
    static void Node(BinaryReader r,int depth,List<Slot> slots,string name,Dictionary<string,double[]> gates,double[] parent,List<Face> faces){
        double[] transform=parent;
        if(depth>256)throw new InvalidDataException("模型层级过深");
        int type=r.ReadInt32();
        string label=Str(r);
        int children=Count(r,2000000);
        long flag=r.BaseStream.Position;
        bool active=r.ReadBoolean();
        if(type==1){
            int index;
            if(gates!=null||faces!=null){
                var matrix=new double[16];for(int k=0;k<16;k++)matrix[k]=r.ReadSingle();
                transform=Transform(matrix,parent);
                if(gates!=null&&Regex.IsMatch(label,@"^(?:AC_TIME_\d+_[LR]|AC_PIT_\d+)$",RegexOptions.IgnoreCase)&&
                    transform.All(v=>!double.IsInfinity(v)&&!double.IsNaN(v)))gates[label]=transform;
            }else if((label.StartsWith("AC_START_",StringComparison.OrdinalIgnoreCase)||label.StartsWith("AC_PIT_",StringComparison.OrdinalIgnoreCase))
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
            int stride=type==3?76:44;
            if(faces!=null&&Physical.IsMatch(label)){
                bool wall=label.IndexOf("wall",StringComparison.OrdinalIgnoreCase)>=0||label.IndexOf("barr",StringComparison.OrdinalIgnoreCase)>=0;
                Mesh(r,stride,transform,wall,faces);
            }else{Skip(r,(long)Count(r)*stride);Skip(r,(long)Count(r)*2);}
            Skip(r,type==3?16:33);
        }else throw new InvalidDataException("未知 KN5 节点");
        for(int i=0;i<children;i++)Node(r,depth+1,slots,name,gates,transform,faces);
    }
    static List<Slot> Read(string file,string name,bool compact,Dictionary<string,double[]> gates=null,List<Face> faces=null){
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
            var result=new List<Slot>();Node(r,0,result,name,gates,null,faces);return result;
        }
    }
    // KN5 AC_TIME_n_L/R are the timing planes for the selected layout.
    // Intersect them with the actual fast lane instead of dividing a lap
    // into equal distances. Never use name matches in compressed textures.
    static double[] Transform(double[] a,double[] b){
        if(b==null)return a;
        double[] c=new double[16];
        for(int i=0;i<4;i++)for(int j=0;j<4;j++)for(int k=0;k<4;k++)c[4*i+j]+=a[4*i+k]*b[4*k+j];
        return c;
    }
    internal sealed class Split {
        public int Number,Count,Millionths;
        public double Meters;
        public string Description {get{return "第 "+Number+" / "+Count+" 赛段 · 距起点约 "+Math.Round(Meters)+" 米";}}
        public override string ToString(){return "2:"+Number+":"+Millionths;}
    }
    static double Cross(double x,double z,double u,double v){return x*v-z*u;}
    static double Intersect(double[] left,double[] right,double[] x,double[] y,double[] z,double[] d){
        double u=right[12]-left[12],v=right[14]-left[14],best=double.MaxValue,found=-1;
        for(int k=1;k<x.Length;k++){
            double ax=x[k]-x[k-1],az=z[k]-z[k-1],det=Cross(ax,az,u,v);
            if(Math.Abs(det)<.000001)continue;
            double px=left[12]-x[k-1],pz=left[14]-z[k-1];
            double t=Cross(px,pz,u,v)/det,w=Cross(px,pz,ax,az)/det;
            if(t<0||t>1||w<0||w>1)continue;
            double err=Math.Abs(y[k-1]+(y[k]-y[k-1])*t-left[13]-(right[13]-left[13])*w);
            if(err>15||err>=best)continue;
            best=err;found=d[k-1]+t*(d[k]-d[k-1]);
        }
        return found;
    }
    static string boxKey;
    static Dictionary<int,double[]> boxes;
    internal static Dictionary<int,double[]> PitBoxes(TrackData t){
        string root=Path.Combine(Visibility.GameDir(),"content","tracks",t.Folder);
        string key=SectorKey(root,t,-1);
        lock(sectorMemo){if(boxKey==key)return boxes;}
        var slots=new Dictionary<int,double[]>();
        foreach(string f in Files(root,t.Layout)){
            string path=Path.Combine(root,f);
            if(!File.Exists(path))continue;
            var nodes=new Dictionary<string,double[]>(StringComparer.OrdinalIgnoreCase);
            try{Read(path,f,false,nodes);}
            catch(Exception ex){
                if(!(ex is IOException||ex is InvalidDataException||ex is ArgumentException))throw;
                nodes.Clear();
                try{Read(path,f,true,nodes);}catch(IOException){continue;}catch(InvalidDataException){continue;}catch(ArgumentException){continue;}
            }
            foreach(var item in nodes){
                int id;
                if(item.Key.StartsWith("AC_PIT_",StringComparison.OrdinalIgnoreCase)&&int.TryParse(item.Key.Substring(7),out id)&&id>=0&&id<254)
                    slots[id]=item.Value;
            }
        }
        lock(sectorMemo){boxKey=key;boxes=slots;}
        return slots;
    }
    static readonly Dictionary<string,Split> sectorMemo=new Dictionary<string,Split>();
    internal static void ClearSectors(){lock(sectorMemo){sectorMemo.Clear();boxKey=null;boxes=null;}}
    static string SectorKey(string root,TrackData t,int option){
        var b=new StringBuilder(root).Append("|").Append(t.Layout).Append("|").Append(option);
        foreach(string f in Files(root,t.Layout).Concat(new[]{Ini(t.Layout),Path.Combine(t.Layout,@"ai\fast_lane.ai")})){
            var file=new FileInfo(Path.Combine(root,f));
            b.Append("|").Append(f).Append(":").Append(file.Exists?file.Length:-1).Append(":").Append(file.Exists?file.LastWriteTimeUtc.Ticks:0);
        }
        return b.ToString();
    }
    internal static Split StartSector(TrackData track,int option){
        string root=Path.Combine(Visibility.GameDir(),"content","tracks",track.Folder);
        string key=SectorKey(root,track,option);
        lock(sectorMemo){Split hit;if(sectorMemo.TryGetValue(key,out hit))return hit;}
        var result=ReadSector(root,track,option);
        if(key==SectorKey(root,track,option)){
            lock(sectorMemo){if(sectorMemo.Count>=64)sectorMemo.Clear();sectorMemo[key]=result;}
        }
        return result;
    }
    static Split ReadSector(string root,TrackData track,int option){
        var gates=new Dictionary<string,double[]>(StringComparer.OrdinalIgnoreCase);
        foreach(string f in Files(root,track.Layout)){
            string path=Path.Combine(root,f);
            if(!File.Exists(path))continue;
            var model=new Dictionary<string,double[]>(StringComparer.OrdinalIgnoreCase);
            try{Read(path,f,false,model);}
            catch(EndOfStreamException){
                model.Clear();try{Read(path,f,true,model);}catch(IOException){continue;}catch(InvalidDataException){continue;}
            }
            catch(IOException){continue;}
            catch(InvalidDataException){
                model.Clear();try{Read(path,f,true,model);}catch(IOException){continue;}catch(InvalidDataException){continue;}
            }
            foreach(var g in model)if(g.Key.StartsWith("AC_TIME_",StringComparison.OrdinalIgnoreCase))gates[g.Key]=g.Value;
        }
        var splits=new List<double>();
        using(var r=new BinaryReader(File.OpenRead(Path.Combine(root,track.Layout,@"ai\fast_lane.ai")))){
            int version=r.ReadInt32(),n=Count(r,2000000);
            if(n<20||(version!=7&&version!= -1))throw new InvalidDataException("赛道缺少有效 AI 路线，无法从计时门起步。");
            if(version==7)Skip(r,8);
            double[] x=new double[n+1],y=new double[n+1],z=new double[n+1],d=new double[n+1];
            for(int k=0;k<=n;k++){
                if(k<n){x[k]=r.ReadSingle();y[k]=r.ReadSingle();z[k]=r.ReadSingle();Skip(r,8);}
                else{x[k]=x[0];y[k]=y[0];z[k]=z[0];}
                if(k>0){
                    double a=x[k]-x[k-1],b=y[k]-y[k-1],c=z[k]-z[k-1];
                    d[k]=d[k-1]+Math.Sqrt(a*a+b*b+c*c);
                }
            }
            for(int k=1;k<=64;k++){
                string prefix="AC_TIME_"+k+"_";double[] left,right;
                if(!gates.TryGetValue(prefix+"L",out left)&&!gates.ContainsKey(prefix+"R"))break;
                if(left==null||!gates.TryGetValue(prefix+"R",out right))throw new InvalidDataException("赛段计时门不完整，请选择完整暖胎圈。");
                double pos=Intersect(left,right,x,y,z,d);
                if(!(pos>0&&pos<d[n]))throw new InvalidDataException("计时门与当前布局不相交，请选择完整暖胎圈。");
                splits.Add(pos);
            }
            splits.Sort();
            int number=option==2?splits.Count+1:option-1;
            if(number<2||number>splits.Count+1)throw new InvalidDataException(track.FullName+" 识别到 "+(splits.Count+1)+" 个赛段，请选择已有赛段或完整暖胎圈。");
            double at=splits[number-2];
            return new Split{Number=number,Count=splits.Count+1,Meters=at,Millionths=(int)Math.Round(at*1000000/d[n])};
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
