using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

// EasyTier 2.7.2 for Windows x64. Both core and CLI statically import Packet.dll,
// including in our --no-tun mode. Never install drivers or write to system paths.
internal static class NetworkRuntime {
    internal const string ZipName="easytier-windows-x86_64-v2.7.2.zip";
    internal const string Release="https://github.com/EasyTier/EasyTier/releases/tag/v2.7.2";
    const string Core="E0B4C1FDB1041E179235451AD6433D691E4B2978E87E8C762DB48CB7BAA747A9";
    const string Cli="2FE5D84768FA6E9942715310306F6759FC108A8F7715A446AC9E75EB6D3AC611";
    const string Zip="DB80FA6721DF18CD2A11DF9A9EE5061FC39D6CE2FFCA005F213EB2B5D9C8BC95";
    const string Pkt="C7C03A87EAC7243CCBE331554624B18803010B740E311FC8CFDDB573096EACAC";
    const int Length=220032;
    const string Asset="/easytier/third_party/x86_64/Packet.dll";
    static readonly string[] Sources={
        "https://raw.githubusercontent.com/EasyTier/EasyTier/v2.7.2"+Asset,
        "https://cdn.jsdelivr.net/gh/EasyTier/EasyTier@v2.7.2"+Asset,
        "https://fastly.jsdelivr.net/gh/EasyTier/EasyTier@v2.7.2"+Asset,
        "https://testingcf.jsdelivr.net/gh/EasyTier/EasyTier@v2.7.2"+Asset
    };
    static readonly object sync=new object();
    static string Hash(Stream input){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
    }
    static bool Same(string path,string hash){
        if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
        using(var r=File.OpenRead(path))return Hash(r)==hash;
    }
    static void SafeDirectory(string path){
        if(!Directory.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("找不到有效的联机工具目录。请使用完整双端安装包。");
    }
    static string Validate(string data){
        data=Path.GetFullPath(data);
        string tools=Path.Combine(data,"tools");
        SafeDirectory(data);SafeDirectory(tools);
        if(!Same(Path.Combine(tools,"easytier-core.exe"),Core)||!Same(Path.Combine(tools,"easytier-cli.exe"),Cli))
            throw new IOException("EasyTier 主程序缺失、损坏或版本不匹配。请退出联机程序，重新运行完整双端安装包。");
        return tools;
    }
    internal static bool Ready(string data){
        try{return Same(Path.Combine(data,"tools","Packet.dll"),Pkt);}catch{return false;}
    }
    internal static string Problem(string data){
        try{
            Validate(data);
            if(!Ready(data))return "EasyTier 缺少匹配的 Packet.dll。点击「修复联机组件」，完成后重新加入。无需更改 Windows 系统目录。";
            return null;
        }catch(Exception e){return e.Message;}
    }
    static byte[] ReadVerified(Stream s){
        byte[] buf=new byte[Length];int off=0,n;
        while(off<Length&&(n=s.Read(buf,off,Length-off))>0)off+=n;
        if(off!=Length||s.ReadByte()!=-1)throw new InvalidDataException("组件长度校验失败");
        using(var ms=new MemoryStream(buf,false)){
            if(Hash(ms)!=Pkt)throw new InvalidDataException("组件 SHA-256 校验失败");
        }
        return buf;
    }
    static byte[] FromArchive(string f){
        if(!File.Exists(f))return null;
        using(var file=File.OpenRead(f)){
            if(file.Length!=42236689||Hash(file)!=Zip)throw new InvalidDataException("EasyTier 离线包校验失败。请从官方发布页重新获取 "+ZipName);
            file.Position=0;
            using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                var e=zip.GetEntry("easytier-windows-x86_64/Packet.dll");
                if(e==null||e.Length!=Length)throw new InvalidDataException("EasyTier 离线包缺少匹配的文件。");
                using(var input=e.Open())return ReadVerified(input);
            }
        }
    }
    static byte[] Fetch(Action<string> progress){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        for(int i=0;i<Sources.Length;i++){
            progress("正在获取 EasyTier 2.7.2 的配套组件   "+(i+1)+" / "+Sources.Length);
            try{
                var req=(HttpWebRequest)WebRequest.Create(Sources[i]);
                req.UserAgent="ACMultiplayerAI-NetworkRepair/1.0";
                req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.BypassCache);
                req.AllowAutoRedirect=false;req.Timeout=5800;req.ReadWriteTimeout=5800;
                using(var res=(HttpWebResponse)req.GetResponse()){
                    if(res.StatusCode!=HttpStatusCode.OK||res.ResponseUri.Scheme!="https"||
                        (res.ContentLength>=0&&res.ContentLength!=Length))continue;
                    using(var s=res.GetResponseStream())return ReadVerified(s);
                }
            }catch(WebException e){if(e.Response!=null)e.Response.Close();}
            catch(InvalidDataException){}catch(IOException){}
        }
        throw new IOException("暂时无法获取通过校验的 Packet.dll。请重试，或从 EasyTier 官方发布页下载 "+ZipName+" 并放在本程序旁再试。");
    }
    static void Place(string dest,byte[] bytes){
        string temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                output.Write(bytes,0,bytes.Length);output.Flush(true);
            }
            if(!Same(temp,Pkt))throw new IOException("写入组件后校验未通过。");
            // Do not replace another vendor's file or a file being used by a session.
            try{File.Move(temp,dest);}catch(IOException){if(!Same(dest,Pkt))throw;}
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static void Ensure(string data,Action<string> progress,string offlineZip=null,string previousData=null){
        lock(sync){
            string tools=Validate(data);string file=Path.Combine(tools,"Packet.dll");
            if(Same(file,Pkt))return;
            if(File.Exists(file)||Directory.Exists(file))
                throw new IOException("联机目录已有不同的 Packet.dll，已保留。请退出旧版，使用新版完整安装包安装到新目录。");
            byte[] bytes=null;
            progress("正在检查本机联机组件…");
            if(!string.IsNullOrEmpty(previousData)&&Ready(previousData)){
                using(var s=File.OpenRead(Path.Combine(previousData,"tools","Packet.dll")))bytes=ReadVerified(s);
            }
            if(bytes==null)bytes=FromArchive(offlineZip??Path.Combine(AppDomain.CurrentDomain.BaseDirectory,ZipName));
            if(bytes==null)bytes=Fetch(progress);
            progress("正在校验并安装到本程序目录…");
            Place(file,bytes);
            if(!Same(file,Pkt))throw new IOException("联机组件未能保留，请检查文件权限和系统防护历史记录。");
        }
    }
    internal static void AfterUpdate(string data){
        Ensure(data,delegate{});
        Probe(data);
    }
    internal static void Probe(string data){
        string tools=Validate(data);
        if(!Ready(data))throw new IOException("请先修复 Packet.dll。");
        foreach(string name in new[]{"easytier-core.exe","easytier-cli.exe"}){
            var info=new ProcessStartInfo(Path.Combine(tools,name),"--version"){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=tools,RedirectStandardOutput=true,RedirectStandardError=true
            };
            using(var p=Process.Start(info)){
                if(!p.WaitForExit(5500)){try{p.Kill();}catch{}throw new IOException(name+" 启动测试超时，请退出联机程序后重试。");}
                if(p.ExitCode!=0||!p.StandardOutput.ReadToEnd().Contains("2.7.2"))throw new IOException(name+" 未通过启动测试。请重新运行完整安装包。");
            }
        }
    }
}
