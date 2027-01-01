using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Threading;
using System.Globalization;

// Use the local CM install's public AcTools packer. No car files or CM
// assemblies are distributed with the launcher. Never replace an existing ACD.
internal static class RacePackage {
    static readonly object gate=new object();
    static readonly string cache=Path.Combine(AppFiles.Root,"race-packages");
    static readonly string lease=Path.Combine(cache,"active.txt");
    static Type acd;
    static string Hash(string path){
        using(var read=File.OpenRead(path))using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(read)).Replace("-","");
    }
    static Assembly Load(Assembly cm,string name){
        using(var res=cm.GetManifestResourceStream("costura."+name+".dll.compressed")){
            if(res==null)throw new IOException("当前 CM 不含车辆封装组件，请更新 Content Manager。");
            using(var inflate=new DeflateStream(res,CompressionMode.Decompress))
            using(var memory=new MemoryStream()){inflate.CopyTo(memory);return Assembly.Load(memory.ToArray());}
        }
    }
    static void Init(){
        if(acd!=null)return;
        var cm=Assembly.ReflectionOnlyLoadFrom(CmStart.Resolve());
        var lib=Load(cm,"actools");
        ResolveEventHandler resolve=(s,e)=>new AssemblyName(e.Name).Name=="AcTools"?lib:null;
        AppDomain.CurrentDomain.AssemblyResolve+=resolve;
        try{
            var factory=Load(cm,"actools.acdencryption").GetType("AcTools.AcdEncryption.AcdFactory",true);
            var type=lib.GetType("AcTools.AcdFile.Acd",true);
            type.GetProperty("Factory").SetValue(null,Activator.CreateInstance(factory),null);
            acd=type;
        }finally{AppDomain.CurrentDomain.AssemblyResolve-=resolve;}
    }
    // Only read known driver hints through the installed CM API. Do not
    // create an archive, write to the car or export any vehicle data files.
    internal static string[] DriverInputs(string model){
        lock(gate){
            string car=Folder(model),file=Path.Combine(car,"data.acd");
            object src=null;
            if(File.Exists(file)){
                Init();
                src=acd.GetMethod("FromFile").Invoke(null,new object[]{file});
            }
            try{
                return new[]{"ai.ini","drivetrain.ini","tyres.ini"}.Select(name=>{
                    if(src==null){
                        var f=new FileInfo(Path.Combine(car,"data",name));
                        return f.Exists&&f.Length<524288?File.ReadAllText(f.FullName):"";
                    }
                    object item=acd.GetMethod("GetEntry").Invoke(src,new object[]{name});
                    var data=item==null?null:item.GetType().GetField("Data").GetValue(item) as byte[];
                    return data==null||data.Length>524288?"":Encoding.UTF8.GetString(data);
                }).ToArray();
            }finally{var d=src as IDisposable;if(d!=null)d.Dispose();}
        }
    }
    static string Folder(string model){
        if(!ModCatalog.ValidFolderId(model))throw new IOException("车型标识无效。");
        string ac=Visibility.GameDir();if(string.IsNullOrEmpty(ac))throw new IOException("找不到游戏目录。");
        return Path.Combine(ac,"content","cars",model);
    }
    static bool Plain(string p){return (File.GetAttributes(p)&FileAttributes.ReparsePoint)==0;}
    static string Fingerprint(string data){
        using(var sha=SHA256.Create())using(var bytes=new MemoryStream())
        using(var w=new BinaryWriter(bytes,Encoding.UTF8,true)){
            foreach(var f in Directory.GetFiles(data).OrderBy(x=>x,StringComparer.Ordinal)){
                if(!Plain(f))throw new IOException("车辆数据含链接文件，请在 CM 检查车辆。");
                w.Write(Path.GetFileName(f));w.Write(Hash(f));
            }
            w.Flush();return BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-","");
        }
    }
    static void Pack(string data,string dest){
        Init();
        var input=acd.GetMethod("FromDirectory").Invoke(null,new object[]{data});
        acd.GetMethod("Save",new[]{typeof(string)}).Invoke(input,new object[]{dest});
        var check=acd.GetMethod("FromFile").Invoke(null,new object[]{dest});
        foreach(var f in Directory.GetFiles(data)){
            var e=acd.GetMethod("GetEntry").Invoke(check,new object[]{Path.GetFileName(f)});
            if(e==null||!((byte[])e.GetType().GetField("Data").GetValue(e)).SequenceEqual(File.ReadAllBytes(f)))
                throw new InvalidDataException("车辆数据回读不一致，已停止入场。");
        }
    }
    internal static string ForRoom(string model){
        lock(gate){
            string car=Folder(model),data=Path.Combine(car,"data"),existing=Path.Combine(car,"data.acd");
            if(File.Exists(existing))return existing;
            if(!File.Exists(Path.Combine(data,"car.ini")))return null;
            if(!Plain(car)||!Plain(data)||Directory.GetDirectories(data).Length>0)
                throw new IOException(model+" 的 data 含链接或子目录。请先用 CM 还原原始车辆包。");
            string folder=Path.Combine(cache,model),file=Path.Combine(folder,"data.acd"),stamp=Path.Combine(folder,"source.txt");
            Directory.CreateDirectory(folder);
            string sig=Fingerprint(data);
            if(File.Exists(file)&&File.Exists(stamp)&&File.ReadAllText(stamp)==sig+"|"+Hash(file))return file;
            string tmp=Path.Combine(cache,"make-"+Guid.NewGuid().ToString("N")),work=Path.Combine(tmp,model),dst=Path.Combine(work,"data.acd");
            Directory.CreateDirectory(work);
            try{
                Pack(data,dst);
                if(Fingerprint(data)!=sig)throw new IOException("车辆物理文件在封装期间发生变化，请稍后重试。");
                if(File.Exists(file))File.Replace(dst,file,null);else File.Move(dst,file);
                File.WriteAllText(stamp,sig+"|"+Hash(file));
                return file;
            }catch(Exception ex){throw new InvalidOperationException("无法封装 "+model+" 的联机物理数据，请检查 CM 与车型。"+ex.GetBaseException().Message,ex);}
            finally{try{if(File.Exists(dst))File.Delete(dst);Directory.Delete(work);Directory.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
    }
    static string Stamp(string model,string path){var f=new FileInfo(path);
        return model+"|"+Hash(path)+"|"+f.CreationTimeUtc.Ticks+"|"+f.LastWriteTimeUtc.Ticks;
    }
    static void RecoverLocked(){
        if(!File.Exists(lease)||ControlRoom.Game)return;
        string info=File.ReadAllText(lease);string[] p=info.Split('|');
        if(p.Length!=4||!ModCatalog.ValidFolderId(p[0]))throw new IOException("临时封装记录无效。已保留现有车辆数据，请在 CM 核对。");
        string car=Folder(p[0]),target=Path.Combine(car,"data.acd");
        if(File.Exists(target)){
            string source=Path.Combine(cache,p[0],"data.acd");
            if(!Plain(car)||!Plain(target)||!File.Exists(source)||Hash(source)!=p[1]||Stamp(p[0],target)!=info||
                !File.Exists(Path.Combine(car,"data","car.ini")))
                throw new IOException("车辆数据已被其他程序修改。已保留 "+target+"，请用 CM 核对后重试。");
            if(ControlRoom.Game)return;
            File.Delete(target);
        }
        File.Delete(lease);
    }
    internal static void Recover(){
        lock(gate)try{RecoverLocked();}catch(Exception ex){Trace.WriteLine(ex.Message);}
    }
    internal static bool Begin(string model){
        if(AppFiles.PreviewMode)return false;
        lock(gate){
            if(ControlRoom.Game)throw new IOException("请先退出正在运行的游戏。");
            RecoverLocked();
            string car=Folder(model),target=Path.Combine(car,"data.acd");
            if(File.Exists(target))return false;
            string path=ForRoom(model);
            if(string.IsNullOrEmpty(path))throw new IOException("缺少 "+model+" 的物理数据，请在 CM 检查车辆。");
            if(!Plain(car)||File.Exists(target)||ControlRoom.Game)throw new IOException("车辆目录已变化，请重新检查。");
            string tmp=Path.Combine(car,".acmai-"+Guid.NewGuid().ToString("N")+".tmp");
            try{
                File.Copy(path,tmp,false);
                string receipt=Stamp(model,tmp);
                if(Hash(path)!=receipt.Split('|')[1])throw new IOException("临时车辆包校验失败。");
                using(var w=new StreamWriter(new FileStream(lease,FileMode.CreateNew,FileAccess.Write)))w.Write(receipt);
                File.Move(tmp,target);
                if(Stamp(model,target)!=receipt)File.WriteAllText(lease,Stamp(model,target));
                return true;
            }catch{if(File.Exists(tmp))File.Delete(tmp);Recover();throw;}
        }
    }
    internal static string LastFailure(DateTime request){
        if(request==DateTime.MinValue)return null;
        try{
            string log=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Assetto Corsa","logs","log.txt");
            if(!File.Exists(log)||File.GetLastWriteTimeUtc(log)<request)return null;
            using(var f=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(f.Length>2097152)f.Position=f.Length-2097152;
                using(var r=new StreamReader(f)){
                    var text=r.ReadToEnd();
                    if(text.Contains("Steam init failed"))return "Steam 初始化失败。请确认 Steam 已登录并保持运行，再点「进入比赛」。房间已保留。";
                    if(text.Contains("Failed to join: one of the files")||text.Contains("CHECKSUM FAILED"))
                        return "入场文件校验失败。请双方更新联机程序、确认赛道布局和车型版本一致，再由房主关闭并重开房间。无需更换网络线路。";
                    if(!text.Contains("CLEAN EXIT")&&text.Contains("CRASH in:"))
                        return "检测到游戏异常退出。房间仍可用时可以重新进入。请保留游戏日志，检查最近启用的车辆、赛道及 CSP 插件。";
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    internal static void Watch(){
        if(!File.Exists(lease))return;
        var args="--watch-loose-car";
        using(var process=Process.Start(new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath,args){
            UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})){
            if(process==null)throw new IOException("无法监控临时文件，请重新进房。");
        }
    }
    internal static int MonitorGame(){
        // Wait on the process handle during the race. No polling in-game.
        try{
            if(!File.Exists(lease))return 0;
            string receipt=File.ReadAllText(lease);
            var sw=Stopwatch.StartNew();
            while(sw.Elapsed.TotalMinutes<3 && File.Exists(lease)&&File.ReadAllText(lease)==receipt){
                var game=Process.GetProcessesByName("acs").Concat(Process.GetProcessesByName("acs_x86")).FirstOrDefault();
                if(game!=null){using(game)game.WaitForExit();break;}
                Thread.Sleep(800);
            }
            for(int i=0;i<6&&File.Exists(lease)&&File.ReadAllText(lease)==receipt;i++){
                Recover();if(File.Exists(lease))Thread.Sleep(800);
            }
        }catch(Exception ex){Trace.WriteLine(ex.Message);}
        return 0;
    }
}
