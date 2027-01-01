using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

// Compatibility for the v8 race-physics compiler supplied with the dual-role installer.
// All work stays under the launcher's cache. Never edit the player's track or cars.
internal static class RacePhysicsCompatibility {
    const string Reference="F5105442D1860930AB08FAF01209D1906630EBFD77AD5E47B378D2667E517016";
    static string Digest(Stream stream){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    // The verified IMSA line reports the inside width in the slot opposite
    // the server's positive lateral axis. Swap widths on the server copy only.
    const string DaytonaHash="5D6D38F80AC08A85D55FFAF38C920DC2CCB03039BDFED2CC293BDED615FEA898";
    const string CorrectedHash="6E49C1F1D12F2A4F29475CA5AB3AB537790AE0A62051FC5D6DFE14E8F1337F04";
    internal static bool Banked(TrackData t,string file){
        if(t.Folder!="rt_daytona"||t.Layout!="layout_imsa_2026"||!File.Exists(file))return false;
        using(var stream=File.OpenRead(file))return Digest(stream)==DaytonaHash;
    }
    // Keep the outer edge fixed while moving the local racing line away
    // from kerbs and the apron seam. Measured in metres along this AI file.
    // Both slope and curvature match at the ends of each transition.
    static double Shoulder(double at,double centre,double span,double height){
        double k=(at-centre)/span,p=Math.Max(0,1-k*k);
        return height*p*p*p;
    }
    static void Store(byte[] buf,int p,double n){
        Array.Copy(BitConverter.GetBytes((float)n),0,buf,p,4);
    }
    static void Route(byte[] line,int count){
        byte[] raw=(byte[])line.Clone();
        for(int i=0;i<count;i++){
            int j=16+20*i,ew=20+count*20+i*72;
            double at=BitConverter.ToSingle(raw,j+12);
            double bias=Shoulder(at,693,48,-.52)+Shoulder(at,1090,62,-1.08)
                +Shoulder(at,1751,67,1.40)+Shoulder(at,2977,160,-.96)
                +Shoulder(at,3863,46,.67)+Shoulder(at,3907,44,-.55);
            if(bias!=0){
                double dx=(double)BitConverter.ToSingle(raw,j+20)-BitConverter.ToSingle(raw,j-20);
                double dz=(double)BitConverter.ToSingle(raw,j+28)-BitConverter.ToSingle(raw,j-12);
                double d=Math.Sqrt(dx*dx+dz*dz);
                double nx=BitConverter.ToSingle(raw,ew+36),ny=BitConverter.ToSingle(raw,ew+40),nz=BitConverter.ToSingle(raw,ew+44);
                double rise=-(dz*nx-dx*nz)*bias/d/Math.Max(ny,.5);
                Store(line,j,BitConverter.ToSingle(raw,j)+dz/d*bias);
                Store(line,j+4,BitConverter.ToSingle(raw,j+4)+rise);
                Store(line,j+8,BitConverter.ToSingle(raw,j+8)-dx/d*bias);
            }
            Store(line,ew+20,BitConverter.ToSingle(raw,ew+24)+bias);
            Store(line,ew+24,BitConverter.ToSingle(raw,ew+20)-bias);
        }
    }
    // AC stores its two lateral distances in track coordinates. The AI planner
    // uses dot(p - line, UnitY x forward). Confirm the sign against actual
    // AC_START poses before publishing the server's private lane copy.
    static readonly Dictionary<string,bool> orientation=new Dictionary<string,bool>();
    static bool NeedsFlip(byte[] line,int n,string physics){
        using(var codec=new Codec())using(var data=codec.Read(physics,false))
        using(var r=new BinaryReader(data)){
            if(Encoding.ASCII.GetString(r.ReadBytes(8))!="ASRPHY01")return false;
            int version=r.ReadInt32(),slots=r.ReadInt32();
            if((version!=8&&version!=9)||slots<4||slots>254)return false;
            int oldOut=0,newOut=0,samples=0;double oldError=0,newError=0;
            var x=new float[n];var y=new float[n];var z=new float[n];
            for(int i=0,p=16;i<n;i++,p+=20){
                x[i]=BitConverter.ToSingle(line,p);y[i]=BitConverter.ToSingle(line,p+4);z[i]=BitConverter.ToSingle(line,p+8);
            }
            for(int k=0;k<slots;k++){
                double px=r.ReadSingle(),py=r.ReadSingle(),pz=r.ReadSingle();data.Position+=16;
                int index=-1;double best=25*25;
                for(int j=0;j<n;j++){
                    double u=x[j]-px,v=y[j]-py,w=z[j]-pz,d=u*u+v*v+w*w;
                    if(d<best){index=j;best=d;}
                }
                if(index<0||Math.Abs(py-y[index])>3)continue;
                int after=(index+1)%n,before=(index+n-1)%n,ext=20+20*n+index*72;
                double dx=x[after]-x[before],dz=z[after]-z[before],d2=dx*dx+dz*dz;
                if(!(d2>.001&&d2<400))continue;
                double lateral=((px-x[index])*dz-(pz-z[index])*dx)/Math.Sqrt(d2);
                double a=BitConverter.ToSingle(line,ext+20),b=BitConverter.ToSingle(line,ext+24);
                if(!(a>.1&&b>.1&&a<80&&b<80&&Math.Abs(lateral)<23))continue;
                double current=Math.Max(0,Math.Max(lateral+.9-b,-lateral+.9-a));
                double flipped=Math.Max(0,Math.Max(lateral+.9-a,-lateral+.9-b));
                samples++;oldError+=current;newError+=flipped;
                if(current>.45)oldOut++;if(flipped>.45)newOut++;
            }
            // Require multiple independently placed cars, a clear improvement,
            // and no regression in coverage. Ambiguous grids keep their source.
            return samples>=4&&samples*4>=slots*3&&oldOut>=2&&newOut*2<oldOut&&oldError>1.5&&newError<oldError*.45;
        }
    }
    // Lane planning and the surface compiler must use the same ribbon.
    // An old clipped mesh otherwise has holes directly under valid grid lanes.
    static void AlignSurface(TrackData t,string ac,string physics,byte[] lane,string laneId){
        string engine=Path.Combine(AppFiles.Root,"engine"),cache=Path.Combine(engine,"physics-cache");
        string track=Path.Combine(ac,"content","tracks",t.Folder);
        Directory.CreateDirectory(cache);
        string source;
        using(var input=File.OpenRead(physics))source=Digest(input);
        string key=t.Key+"|"+laneId+"|"+source+"|"+Revision(t,track);
        string cached;
        using(var hash=new MemoryStream(Encoding.UTF8.GetBytes(key)))
            cached=Path.Combine(cache,"grid674-"+Digest(hash).Substring(0,32)+".bin");
        bool ok=File.Exists(cached);
        if(ok)try{ok=Capacity(cached)>=2;}catch(IOException){ok=false;}catch(InvalidDataException){ok=false;}
        if(!ok){
            string temp=cached+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                var plan=TrackGrid.Inspect(track,t.Layout);
                if(plan.Trouble!=null||plan.Models.Count==0)throw new InvalidDataException("无法重建发车区路面，请检查赛道模型。");
                using(var mirror=new Mirror(cache)){
                    mirror.Prepare(ac,t,plan,new string[0],lane);
                    ModCatalog.CompilePhysics(t,mirror.Root,new string[0],engine,cache,temp);
                }
                using(var codec=new Codec())using(var old=codec.Read(physics,false))
                using(var fresh=codec.Read(temp,false))using(var merged=new MemoryStream()){
                    var a=new Table(old);var b=new Table(fresh);
                    if(BitConverter.ToInt32(old.GetBuffer(),8)!=BitConverter.ToInt32(fresh.GetBuffer(),8)
                       ||BitConverter.ToInt32(fresh.GetBuffer(),12)<BitConverter.ToInt32(old.GetBuffer(),12))
                        throw new InvalidDataException("重建路面的发车位少于原布局，请检查赛道版本。");
                    merged.Write(fresh.GetBuffer(),0,b.Prefix);
                    merged.Write(old.GetBuffer(),a.Prefix,(int)old.Length-a.Prefix);
                    codec.Write(temp,merged);
                    using(var verify=codec.Read(temp,false)){
                        var records=new Table(verify);
                        if(records.Cars.Count!=a.Cars.Count||!a.Cars.All(x=>records.Cars.ContainsKey(x.Key)&&records.Cars[x.Key].SequenceEqual(x.Value)))
                            throw new InvalidDataException("赛道校正后车辆数据不一致。");
                    }
                }
                if(File.Exists(cached))File.Replace(temp,cached,null);else File.Move(temp,cached);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        File.Copy(cached,physics,true);
    }
    internal static bool AlignGrid(TrackData t,string physics){
        string ac=Visibility.GameDir();if(string.IsNullOrEmpty(ac))return false;
        string src=Path.Combine(t.DirectoryOn(ac),"ai","fast_lane.ai");
        if(!File.Exists(src)||Banked(t,src))return false;
        string dst=Path.Combine(AppFiles.Root,"engine","content","tracks",t.Folder,t.Layout,"ai","fast_lane.ai");
        if(!File.Exists(dst)||new FileInfo(src).Length>96L*1024*1024)return false;
        byte[] line=File.ReadAllBytes(src);
        if(line.Length<16||BitConverter.ToInt32(line,0)!=7)return false;
        int n=BitConverter.ToInt32(line,4);
        if(n<20||20L+n*92L>line.Length||BitConverter.ToInt32(line,16+n*20)!=n)return false;
        string key;
        var asset=new FileInfo(physics);
        using(var bytes=new MemoryStream(line))key=Digest(bytes)+"|"+asset.Length+"|"+asset.LastWriteTimeUtc.Ticks;
        bool flip;
        lock(orientation){
            if(!orientation.TryGetValue(key,out flip))orientation[key]=flip=NeedsFlip(line,n,physics);
        }
        if(flip)for(int i=0,offset=20+n*20+20;i<n;i++,offset+=72){
            for(int j=0;j<4;j++){
                byte temp=line[offset+j];line[offset+j]=line[offset+4+j];line[offset+4+j]=temp;
            }
        }
        if(flip)AlignSurface(t,ac,physics,line,key);
        using(var a=File.OpenRead(dst))using(var b=new MemoryStream(line))if(Digest(a)==Digest(b))return flip;
        string tmp=dst+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllBytes(tmp,line);File.Replace(tmp,dst,null);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
        return flip;
    }
    internal static bool WriteServerLine(TrackData t,string src,string dst){
        if(!Banked(t,src))return false;
        if(File.Exists(dst))using(var stream=File.OpenRead(dst))if(Digest(stream)==CorrectedHash)return true;
        byte[] line=File.ReadAllBytes(src);
        int count=BitConverter.ToInt32(line,4);
        if(count!=3600||BitConverter.ToInt32(line,16+count*20)!=count)throw new InvalidDataException("赛道 AI 边界无效。");
        Route(line,count);
        using(var stream=new MemoryStream(line))if(Digest(stream)!=CorrectedHash)throw new InvalidDataException("服务器赛道路径校验失败。");
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        string temp=dst+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllBytes(temp,line);
            if(File.Exists(dst))File.Replace(temp,dst,null);else File.Move(temp,dst);
        }finally{if(File.Exists(temp))File.Delete(temp);}
        return true;
    }

    // The stock builder can select a flat cross-section between opposite
    // edges, discarding wall meshes. Rebuild only the validated Daytona
    // cache from the installed physical ROAD / KERB / WALL meshes.
    sealed class Road {
        readonly TrackGrid.Point[] line,normal;
        readonly Dictionary<long,List<int>> cells=new Dictionary<long,List<int>>();
        static long Key(int x,int z){return ((long)x<<32)|(long)(uint)z;}
        static int Cell(float n){return (int)Math.Floor(n/5);}
        static TrackGrid.Point Read(BinaryReader r){return new TrackGrid.Point(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());}
        static void Write(BinaryWriter w,TrackGrid.Point p){w.Write(p.X);w.Write(p.Y);w.Write(p.Z);}
        readonly float[] left,right;
        readonly List<TrackGrid.Face> surface=new List<TrackGrid.Face>(),barrier=new List<TrackGrid.Face>();
        public Road(BinaryReader r){
            int count=r.ReadInt32();
            if(count!=3600)throw new InvalidDataException("戴通纳 AI 路线已更改。");
            line=new TrackGrid.Point[count];normal=new TrackGrid.Point[count];left=new float[count];right=new float[count];
            for(int i=0;i<count;i++){
                line[i]=Read(r);right[i]=r.ReadSingle();left[i]=r.ReadSingle();normal[i]=Read(r);
                int x=Cell(line[i].X),z=Cell(line[i].Z);
                for(int j=x-4;j<=x+4;j++)for(int k=z-4;k<=z+4;k++){
                    long key=Key(j,k);List<int> ids;
                    if(!cells.TryGetValue(key,out ids))cells[key]=ids=new List<int>();
                    ids.Add(i);
                }
            }
        }
        public void Build(string folder,string layout){
            var error=Enumerable.Repeat(double.MaxValue,line.Length).ToArray();
            var height=new double[line.Length];
            foreach(var tri in TrackGrid.Collision(folder,layout)){
                var a=tri.A;var b=tri.B;var c=tri.C;
                float x=(a.X+b.X+c.X)/3,y=(a.Y+b.Y+c.Y)/3,z=(a.Z+b.Z+c.Z)/3;
                if(!(Math.Abs(x)<100000&&Math.Abs(y)<100000&&Math.Abs(z)<100000))continue;
                List<int> ids;if(!cells.TryGetValue(Key(Cell(x),Cell(z)),out ids))continue;
                double ux=b.X-a.X,uy=b.Y-a.Y,uz=b.Z-a.Z,vx=c.X-a.X,vy=c.Y-a.Y,vz=c.Z-a.Z;
                double nx=uy*vz-uz*vy,ny=uz*vx-ux*vz,nz=ux*vy-uy*vx,len=Math.Sqrt(nx*nx+ny*ny+nz*nz);
                if(!(len>.0001))continue;
                if(tri.Wall?Math.Abs(ny)>.24*len:Math.Abs(ny)<.72*len)continue;
                double best=19*19;int nearest=-1;
                foreach(int i in ids){
                    double dx=line[i].X-x,dz=line[i].Z-z,d=dx*dx+dz*dz;
                    if(d<best){best=d;nearest=i;}
                    if(tri.Wall)continue;
                    dx=line[i].X-a.X;dz=line[i].Z-a.Z;
                    double s=(dz*vx-dx*vz)/ny,t=(dx*uz-dz*ux)/ny;
                    if(s<-.00001||t<-.00001||s+t>1.00001)continue;
                    double h=a.Y+s*uy+t*vy,e=Math.Abs(line[i].Y-h);
                    if(e<error[i]){height[i]=h;error[i]=e;}
                }
                if(nearest<0)continue;
                var pos=line[nearest];var up=normal[nearest];
                double refY=pos.Y-((x-pos.X)*up.X+(z-pos.Z)*up.Z)/Math.Max(.2f,up.Y);
                if(tri.Wall){
                    if(y-refY>=-.5&&y-refY<=3)barrier.Add(tri);
                }else if(Math.Abs(y-refY)<.55){
                    surface.Add(ny>0?tri:new TrackGrid.Face(a,c,b,false));
                }
            }
            if(surface.Count<5000||barrier.Count<20||error.Any(v=>v>.55))
                throw new InvalidDataException("戴通纳赛道路面、护墙与当前 AI 线路不符，请检查赛道模型完整性。");
            for(int i=0;i<line.Length;i++)line[i].Y=(float)height[i];
        }
        public void Save(BinaryWriter w){
            w.Write(line.Length);
            for(int i=0;i<line.Length;i++){Write(w,line[i]);w.Write(left[i]);w.Write(right[i]);Write(w,normal[i]);}
            foreach(var faces in new[]{surface,barrier}){
                w.Write(faces.Count);
                foreach(var f in faces){Write(w,f.A);Write(w,f.B);Write(w,f.C);}
            }
        }
    }
    static void CorrectRoad(string file,string folder,string layout){
        using(var codec=new Codec())using(var src=codec.Read(file,false)){
            var table=new Table(src);
            src.Position=12;
            using(var r=new BinaryReader(src,Encoding.UTF8,true))using(var output=new MemoryStream())
            using(var w=new BinaryWriter(output,Encoding.UTF8,true)){
                int n=r.ReadInt32();int route=16+n*28;src.Position=route;
                var road=new Road(r);road.Build(folder,layout);
                w.Write(src.GetBuffer(),0,route);road.Save(w);
                w.Write(src.GetBuffer(),table.Prefix,(int)src.Length-table.Prefix);
                w.Flush();codec.Write(file,output);
                using(var check=codec.Read(file,false)){
                    var done=new Table(check);
                    if(!table.Cars.All(entry=>done.Cars.ContainsKey(entry.Key)&&done.Cars[entry.Key].SequenceEqual(entry.Value)))
                        throw new InvalidDataException("车辆记录一致性检查失败。");
                }
            }
        }
    }
    internal static string Revision(TrackData track,string folder){
        var stamp=new StringBuilder("|grid-v3");
        if(Banked(track,Path.Combine(folder,track.Layout,@"ai\fast_lane.ai")))stamp.Append("|imsa-road-v1");
        try{
            foreach(string name in TrackGrid.Files(folder,track.Layout)){
                var f=new FileInfo(Path.Combine(folder,name));
                stamp.Append('|').Append(name).Append(':').Append(f.Exists?f.Length:-1).Append(':').Append(f.Exists?f.LastWriteTimeUtc.Ticks:0);
            }
        }catch(IOException){stamp.Append("|incomplete");}
        return stamp.ToString();
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateHardLink(string name,string source,IntPtr reserved);
    sealed class Mirror:IDisposable {
        public readonly string Root;
        readonly List<string> files=new List<string>();
        readonly List<string> dirs=new List<string>();
        public Mirror(string cache){
            Root=Path.Combine(cache,"prep-"+Guid.NewGuid().ToString("N").Substring(0,16));
            if(Directory.Exists(Root))throw new IOException("临时目录已存在，请重试。");
            Directory.CreateDirectory(Root);dirs.Add(Root);
        }
        void Link(string source,string relative,byte[] replacement=null,List<long> flags=null){
            if(Path.IsPathRooted(relative)||relative.Contains(":")||relative.Split('/','\\').Any(p=>p==".."||p==""||p.TrimEnd(' ','.')!=p))
                throw new InvalidDataException("赛道或车辆模型文件名无效。");
            string dest=Path.GetFullPath(Path.Combine(Root,relative));
            if(!dest.StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("赛道模型路径无效。");
            string parent=Path.GetDirectoryName(dest);
            if(File.Exists(dest))return;
            var missing=new Stack<string>();
            while(!Directory.Exists(parent)){missing.Push(parent);parent=Path.GetDirectoryName(parent);}
            while(missing.Count>0){string d=missing.Pop();Directory.CreateDirectory(d);dirs.Add(d);}
            // Hard links are inputs only. Cross-volume installs use temporary copies.
            if(replacement!=null){
                using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write)){
                    files.Add(dest);output.Write(replacement,0,replacement.Length);
                }
                return;
            }
            if(!File.Exists(source))throw new FileNotFoundException("赛道缺少文件 "+Path.GetFileName(source));
            if(flags!=null){
                // Never write through a hard link. Copy to a newly created, private file.
                using(var input=File.OpenRead(source))
                using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.ReadWrite)){
                    files.Add(dest);input.CopyTo(output);
                    foreach(long pos in flags){
                        output.Position=pos;
                        if(output.ReadByte()!=0)throw new InvalidDataException("发车位在准备期间已改变，请刷新赛道。");
                        output.Position=pos;output.WriteByte(1);
                    }
                }
                return;
            }
            if((File.GetAttributes(source)&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0 ||
                !CreateHardLink(dest,source,IntPtr.Zero)){
                using(var input=File.OpenRead(source))
                using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write)){
                    files.Add(dest);input.CopyTo(output);
                }
            }else files.Add(dest);
        }
        public void Prepare(string ac,TrackData t,TrackGrid.Plan plan,string[] cars,byte[] corrected=null){
            string track=Path.Combine("content","tracks",t.Folder);
            string src=Path.Combine(ac,track),ini=TrackGrid.Ini(t.Layout);
            var list=new StringBuilder();int index=0;
            foreach(string name in plan.Models){
                List<long> flags;plan.Fix.TryGetValue(name,out flags);
                Link(Path.Combine(src,name),Path.Combine(track,name),null,flags);
                list.Append("[MODEL_").Append(index++).Append("]\r\nFILE=").Append(name).Append("\r\n");
            }
            Link(null,Path.Combine(track,ini),Encoding.UTF8.GetBytes(list.ToString()));
            foreach(string f in new[]{@"data\surfaces.ini",@"ai\fast_lane.ai",@"ai\pit_lane.ai"}){
                if(f.EndsWith("pit_lane.ai")&&!File.Exists(Path.Combine(src,t.Layout,f)))continue;
                string name=Path.Combine(track,t.Layout,f);
                Link(Path.Combine(ac,name),name,f.EndsWith("fast_lane.ai",StringComparison.OrdinalIgnoreCase)?corrected:null);
            }
            foreach(string car in cars){
                if(!ModCatalog.ValidFolderId(car))throw new InvalidDataException("车辆目录无效。");
                string folder=Path.Combine("content","cars",car),source=Path.Combine(ac,folder);
                foreach(string f in Directory.GetFiles(source)){
                    string file=Path.GetFileName(f);
                    if(Regex.IsMatch(file,@"(\.kn5$|^data\.acd$|^lods\.ini$)",RegexOptions.IgnoreCase))
                        Link(f,Path.Combine(folder,file));
                }
                string data=Path.Combine(source,"data");
                if(Directory.Exists(data))foreach(string f in Directory.GetFiles(data,"*.ini"))
                    Link(f,Path.Combine(folder,"data",Path.GetFileName(f)));
            }
        }
        public void Dispose(){
            foreach(string file in files)try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
            for(int i=dirs.Count-1;i>=0;i--)try{Directory.Delete(dirs[i],false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    internal static void Prepare(TrackData t,string[] models,string ac,string temp,Action<string> report,Action<string,string[]> compile){
        var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // YZD car.ini uses inline /// comments rejected by the old compiler. Only
        // reuse an installed wheel/hull record for the exact verified data version.
        if(models.Any(m=>RaceSettings.Prototypes.Contains(m))){
            string checks=Path.Combine(AppFiles.Root,"tools","lmp2-checks.txt");
            if(File.Exists(checks))foreach(string line in File.ReadLines(checks)){
                var parts=line.Trim().Split('|');
                if(parts.Length==2&&parts[1].Length==64&&models.Contains(parts[0])&&
                    RaceSettings.Prototypes.Contains(parts[0])&&ModCatalog.CarDataHash(parts[0])==parts[1])
                    known.Add(parts[0]);
            }
        }
        string[] remaining=models.Where(m=>!known.Contains(m)).ToArray();
        var plan=TrackGrid.Inspect(Path.Combine(ac,"content","tracks",t.Folder),t.Layout);
        if(plan.Trouble==null&&plan.Count<2&&t.LocalMod)
            throw new InvalidDataException(t.FullName+" 只有 "+plan.Count+" 个连续发车位，不能安排 AI 正赛。请选择带完整发车格的竞赛布局。");
        if(plan.Trouble!=null||(plan.Hidden==0&&plan.Skipped==0))compile(ac,remaining);
        else using(var mirror=new Mirror(Path.GetDirectoryName(temp))){
            if(report!=null)report("正在检查 "+t.FullName+" 的发车位和路面，保留原始赛道…");
            mirror.Prepare(ac,t,plan,remaining);
            compile(mirror.Root,remaining);
        }
        if(known.Count!=0){
            if(report!=null)report("正在匹配已校验的 LMP2 车辆碰撞和车轮数据…");
            AddCars(temp,models,known);
        }
        if(Banked(t,Path.Combine(t.DirectoryOn(ac),"ai","fast_lane.ai"))){
            if(report!=null)report("正在核对戴通纳倾斜路面和护墙…");
            CorrectRoad(temp,Path.Combine(ac,"content","tracks",t.Folder),t.Layout);
        }
    }

    internal static string Reason(string error){
        var lines=error.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim())
            .Where(x=>!x.StartsWith("at ")&&!x.StartsWith("---")).ToArray();
        string line=lines.FirstOrDefault(x=>x.IndexOf("preparation failed:",StringComparison.OrdinalIgnoreCase)>=0)??lines.FirstOrDefault()??"";
        line=Regex.Replace(line,@"^(Race physics preparation failed:\s*)?([.\w]+Exception:\s*)?","",RegexOptions.IgnoreCase);
        Match m=Regex.Match(line,@"Missing (AC_START_\d+)",RegexOptions.IgnoreCase);
        if(m.Success)return "赛道没有可用的连续发车位（缺少或停用了 "+m.Groups[1].Value+"）。";
        if(line.Contains("GRAPHICS_OFFSET"))return "车辆参数 car.ini 中的 GRAPHICS_OFFSET 无法解析，请检查车包版本。";
        if(line.Length>180)line=line.Substring(0,180)+"…";
        return "无法为此赛道和车辆生成 AI 物理数据。"+(line.Length>0?"\n"+line:"");
    }

    static readonly Dictionary<string,int> capacities=new Dictionary<string,int>();
    internal static int Capacity(string path){
        // Match actual compressed content, including copies in different preset paths.
        // Never persist or trust a filename, timestamp or file length as proof.
        if(new FileInfo(path).Length>128*1024*1024)throw new InvalidDataException("AI 物理文件过大。");
        var bytes=File.ReadAllBytes(path);
        string key;using(var input=new MemoryStream(bytes,false))key=Digest(input);
        lock(capacities){int saved;if(capacities.TryGetValue(key,out saved))return saved;}
        using(var codec=new Codec())using(var data=codec.Decode(bytes,false))using(var reader=new BinaryReader(data)){
            if(Encoding.ASCII.GetString(reader.ReadBytes(8))!="ASRPHY01")throw new InvalidDataException("AI 物理数据格式无效。");
            int version=reader.ReadInt32(),count=reader.ReadInt32();
            if((version!=8&&version!=9)||count<2||count>254)throw new InvalidDataException("AI 发车位不足。");
            lock(capacities){if(capacities.Count>=128)capacities.Clear();capacities[key]=count;}
            return count;
        }
    }

    // Same x64 Brotli codec as the bundled server. The launcher targets .NET
    // Framework 4.8, which does not include BrotliStream.
    sealed class Codec:IDisposable {
        const string Native="9050B57FF0A21165E2B5EFA67565A50DD4E13346284206056D3E04686699B21D";
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
        [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
        static extern IntPtr GetProcAddress(IntPtr module,string proc);
        [DllImport("kernel32.dll")]static extern bool FreeLibrary(IntPtr module);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Decoder(UIntPtr bytes,[In] byte[] src,ref UIntPtr size,[Out] byte[] dst);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Encoder(int quality,int window,int mode,UIntPtr bytes,[In] byte[] src,ref UIntPtr size,[Out] byte[] dst);
        readonly IntPtr module;
        readonly Decoder decode;
        readonly Encoder encode;
        public Codec(){
            string file=Path.Combine(AppFiles.Root,"engine","System.IO.Compression.Native.dll");
            using(var s=File.OpenRead(file)){
                if(!Environment.Is64BitProcess||Digest(s)!=Native)throw new InvalidDataException("AI 物理组件版本不匹配，请修复完整安装。");
                module=LoadLibraryEx(file,IntPtr.Zero,0x900);
            }
            if(module==IntPtr.Zero)throw new IOException("无法加载 AI 物理数据压缩组件。");
            try{
                decode=(Decoder)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,"BrotliDecoderDecompress"),typeof(Decoder));
                encode=(Encoder)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,"BrotliEncoderCompress"),typeof(Encoder));
            }catch{Dispose();throw;}
        }
        public void Dispose(){FreeLibrary(module);}
        public MemoryStream Read(string path,bool reference){
            if(new FileInfo(path).Length>128*1024*1024)throw new InvalidDataException("AI 物理文件过大。");
            return Decode(File.ReadAllBytes(path),reference);
        }
        public MemoryStream Decode(byte[] src,bool reference){
            if(reference)using(var s=new MemoryStream(src,false)){
                if(Digest(s)!=Reference)throw new InvalidDataException("LMP2 车辆物理参考数据校验失败，请修复完整安装。");
            }
            for(int n=reference?20:4;n<=256;n*=2){
                byte[] dst=new byte[n*1024*1024];
                UIntPtr len=(UIntPtr)dst.Length;
                if(decode((UIntPtr)src.Length,src,ref len,dst)==1)
                    return new MemoryStream(dst,0,checked((int)len.ToUInt64()),false,true);
                if(reference)break;
            }
            throw new InvalidDataException("AI 物理数据损坏或超出解压限制。");
        }
        public void Write(string temp,MemoryStream input){
            int size=checked((int)input.Length);
            var dst=new byte[size+size/8+65536];
            UIntPtr len=(UIntPtr)dst.Length;
            if(encode(5,22,0,(UIntPtr)size,input.GetBuffer(),ref len,dst)!=1)throw new IOException("AI 物理数据压缩失败。");
            using(var f=new FileStream(temp,FileMode.Truncate,FileAccess.Write))f.Write(dst,0,checked((int)len.ToUInt64()));
        }
    }

    sealed class Table {
        public readonly Dictionary<string,byte[]> Cars=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        public readonly int Prefix,Suffix;
        // ASRPHY01 v8/v9. Preserve the track, route and optional hillclimb data
        // byte for byte. The only variable section rebuilt here is the car table.
        static int Count(BinaryReader reader,int limit){
            int n=reader.ReadInt32();
            if(n<0||n>limit)throw new InvalidDataException("AI 物理数据计数无效。");
            return n;
        }
        static void Skip(BinaryReader reader,int stride,int limit){
            long size=(long)Count(reader,limit)*stride;
            var s=reader.BaseStream;
            if(size>s.Length-s.Position)throw new EndOfStreamException("AI 物理文件不完整。");
            s.Position+=size;
        }
        public Table(MemoryStream data){
            using(var r=new BinaryReader(data,Encoding.UTF8,true)){
                string header=Encoding.ASCII.GetString(r.ReadBytes(8));
                int version=r.ReadInt32();
                if(header!="ASRPHY01"||(version!=8&&version!=9))throw new InvalidDataException("不支持的 AI 物理数据版本。");
                Skip(r,28,4096);Skip(r,32,2000000);Skip(r,36,20000000);Skip(r,36,20000000);
                Prefix=(int)data.Position;
                int n=Count(r,254);
                for(int i=0;i<n;i++){
                    int start=(int)data.Position;
                    string name=r.ReadString();
                    Skip(r,12,1000000);Skip(r,16,16);r.ReadSingle();
                    int len=(int)data.Position-start;
                    data.Position=start;Cars.Add(name,r.ReadBytes(len));
                }
                Suffix=(int)data.Position;
                if(data.Length-Suffix!=(version==9?48:0))throw new InvalidDataException("AI 物理数据结构异常。");
            }
        }
    }
    static void AddCars(string temp,string[] models,HashSet<string> known){
        using(var codec=new Codec())
        using(var reference=codec.Read(Path.Combine(AppFiles.Root,"physics","spa.bin"),true))
        using(var track=codec.Read(temp,false)){
            var src=new Table(reference);
            var dst=new Table(track);
            using(var data=new MemoryStream(checked((int)track.Length+65536)))
            using(var writer=new BinaryWriter(data)){
                writer.Write(track.GetBuffer(),0,dst.Prefix);
                writer.Write(models.Length);
                foreach(string model in models){
                    byte[] record;
                    if(!(known.Contains(model)?src:dst).Cars.TryGetValue(model,out record))
                        throw new InvalidDataException("缺少车辆 "+model+" 的 AI 物理数据。");
                    writer.Write(record);
                }
                writer.Write(track.GetBuffer(),dst.Suffix,(int)track.Length-dst.Suffix);
                writer.Flush();codec.Write(temp,data);
            }
        }
    }
}
