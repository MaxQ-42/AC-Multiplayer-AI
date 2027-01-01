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
    const string Timing="rt_daytona_timing.kn5";
    const string KnownTiming="FF4689FC8ABDCB7583A2538E258E2038768A148A672648D89F934BBB7ED36221";
    const string Reference="F5105442D1860930AB08FAF01209D1906630EBFD77AD5E47B378D2667E517016";
    static string Digest(Stream stream){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    static bool Daytona(TrackData t){
        return t.Folder=="rt_daytona" && t.Layout.StartsWith("layout_imsa_",StringComparison.OrdinalIgnoreCase)
            && ModCatalog.ValidFolderId(t.Layout);
    }
    internal static string Revision(TrackData track,string folder){
        if(!Daytona(track))return "";
        var f=new FileInfo(Path.Combine(folder,Timing));
        return f.Exists?"|grid-v1:"+f.Length+":"+f.LastWriteTimeUtc.Ticks:"";
    }
    static byte[] TimingCopy(TrackData track,string folder){
        if(!Daytona(track))return null;
        string path=Path.Combine(folder,Timing);
        if(!File.Exists(path)||new FileInfo(path).Length!=133129)return null;
        byte[] data=File.ReadAllBytes(path);
        using(var s=new MemoryStream(data,false))if(Digest(s)!=KnownTiming)return null;
        // Only the parent transforms for 0..35 are hidden. Do not change any matrix,
        // mesh, pit position, or record at an unknown offset.
        var seen=new HashSet<int>();
        foreach(Match m in Regex.Matches(Encoding.ASCII.GetString(data),@"AC_START_(\d+)")){
            int i=m.Index,j=i+m.Length,n;
            if(i<8||j+73>data.Length||BitConverter.ToInt32(data,i-8)!=1||
                BitConverter.ToInt32(data,i-4)!=m.Length||data[j+4]!=0||
                BitConverter.ToInt32(data,j+69)!=2)continue;
            if(!int.TryParse(m.Groups[1].Value,out n)||n<0||n>=36||!seen.Add(n))return null;
            data[j+4]=1;
        }
        return seen.Count==36?data:null;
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
        void Link(string source,string relative,byte[] replacement=null){
            if(Path.IsPathRooted(relative)||relative.Split('/','\\').Any(p=>!ModCatalog.ValidFolderId(p)))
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
            if((File.GetAttributes(source)&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0 ||
                !CreateHardLink(dest,source,IntPtr.Zero)){
                using(var input=File.OpenRead(source))
                using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write)){
                    files.Add(dest);input.CopyTo(output);
                }
            }else files.Add(dest);
        }
        public void Prepare(string ac,TrackData t,byte[] timing,string[] cars){
            string track=Path.Combine("content","tracks",t.Folder);
            string src=Path.Combine(ac,track),ini="models_"+t.Layout+".ini";
            Link(Path.Combine(src,ini),Path.Combine(track,ini));
            bool model=true;
            foreach(string raw in File.ReadLines(Path.Combine(src,ini))){
                string line=raw.Trim();
                if(line.StartsWith("[")&&line.EndsWith("]")){
                    string section=line.Substring(1,line.Length-2).Trim().ToUpperInvariant();
                    model=section=="MODEL"||section.StartsWith("MODEL_");
                }
                if(!model||!line.StartsWith("FILE=",StringComparison.OrdinalIgnoreCase))continue;
                string name=line.Substring(5).Split(';')[0].Trim();
                if(name.Length==0)continue;
                if(!name.EndsWith(".kn5",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("赛道模型格式不支持。");
                Link(Path.Combine(src,name),Path.Combine(track,name),string.Equals(name,Timing,StringComparison.OrdinalIgnoreCase)?timing:null);
            }
            foreach(string f in new[]{@"data\surfaces.ini",@"ai\fast_lane.ai"}){
                string name=Path.Combine(track,t.Layout,f);Link(Path.Combine(ac,name),name);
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
        var timing=TimingCopy(t,Path.Combine(ac,"content","tracks",t.Folder));
        if(timing==null)compile(ac,remaining);
        else using(var mirror=new Mirror(Path.GetDirectoryName(temp))){
            if(report!=null)report("正在临时副本中读取 Daytona 发车位，首次准备可能需要一点时间…");
            mirror.Prepare(ac,t,timing,remaining);
            compile(mirror.Root,remaining);
        }
        if(known.Count!=0){
            if(report!=null)report("正在匹配已校验的 LMP2 车辆碰撞和车轮数据…");
            AddCars(temp,models,known);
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
            byte[] src=File.ReadAllBytes(path);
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
