using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Forms;
using System.Drawing;
using System.Globalization;

// Verified file backup for weather style.
internal static class VisibilityBackup {
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static bool GameRunning(){
        foreach(var name in new[]{"acs","acs_x86","acs_pro"}) {
            var running=Process.GetProcessesByName(name);
            foreach(var p in running)p.Dispose();
            if(running.Length>0)return true;
        }
        return false;
    }
    static string Hash(byte[] bytes){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }
    static void Guard(string path,byte[] expected){
        if(GameRunning())throw new IOException("游戏仍在运行。请退回 CM 并关闭游戏后再保存或恢复。");
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("配置文件是链接，请在 CM 中修改。");
        if(!File.ReadAllBytes(path).SequenceEqual(expected))
            throw new IOException("配置文件已被其他程序修改。请点「重新读取」后再操作。");
    }
    internal sealed class Copy {
        public string file,hash,label;
        public override string ToString(){return label;}
        public byte[] Verified(){
            var bytes=File.ReadAllBytes(file);
            if(Hash(bytes)!=hash)throw new IOException("备份校验不符，已停止恢复。");
            return bytes;
        }
    }
    internal static List<Copy> History(string path,string folder){
        var list=new List<Copy>();
        if(!Directory.Exists(folder))return list;
        foreach(var f in Directory.GetFiles(folder,"acweather-*.ini").OrderByDescending(x=>x,StringComparer.Ordinal)){
            try{
                if(!Regex.IsMatch(Path.GetFileName(f),@"^acweather-\d{21}-[a-f0-9]{12}\.ini$"))continue;
                if((File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0)continue;
                var m=File.ReadAllLines(f+".txt",Encoding.UTF8);
                if(m.Length<6||m[0]!="NJRACE-WEATHER-1"||!String.Equals(m[1],path,StringComparison.OrdinalIgnoreCase)||
                    m[2]!=Path.GetFileName(f)||!Regex.IsMatch(m[3],"^[A-F0-9]{64}$"))continue;
                var at=DateTimeOffset.ParseExact(m[4],"o",Inv);
                if(!Path.GetFileName(f).StartsWith("acweather-"+at.UtcDateTime.ToString("yyyyMMddHHmmssfffffff",Inv)+"-"))continue;
                var b=new Copy{file=f,hash=m[3],label=at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff",Inv)+"   ·   "+m[3].Substring(0,8)};
                b.Verified(); list.Add(b);
            }catch{ /* Never restore or prune uncertain copies. */ }
        }
        return list;
    }
    static void WriteNew(string f,byte[] bytes){
        using(var s=new FileStream(f,FileMode.CreateNew,FileAccess.Write,FileShare.None)){s.Write(bytes,0,bytes.Length);s.Flush(true);}
    }
    internal static void Commit(string path,string folder,byte[] expected,byte[] next){
        if(expected.SequenceEqual(next))return;
        Guard(path,expected);
        Directory.CreateDirectory(folder);
        var at=DateTimeOffset.Now;
        var tag=at.UtcDateTime.ToString("yyyyMMddHHmmssfffffff",Inv)+"-"+Guid.NewGuid().ToString("N").Substring(0,12);
        var b=Path.Combine(folder,"acweather-"+tag+".ini");
        string note=String.Join("\r\n",new[]{"NJRACE-WEATHER-1",path,Path.GetFileName(b),Hash(expected),at.ToString("o",Inv),
            "以上依次记录原路径、备份文件、SHA-256、备份时间。原文件修改时间为 "+File.GetLastWriteTimeUtc(path).ToString("o",Inv),
            "恢复前退出游戏，点「雾效排查」中的「恢复原天气风格」。手工恢复前请先核对 SHA-256 并保留现有文件，再复制备份至上述原路径。备份文件已轮换或校验不符时停止。"});
        WriteNew(b,expected);
        WriteNew(b+".txt",Encoding.UTF8.GetBytes(note));
        if(!History(path,folder).Any(x=>x.file==b))throw new IOException("天气备份校验失败，原文件未改变。");
        var tmp=Path.Combine(Path.GetDirectoryName(path),".acweather-"+tag+".tmp");
        WriteNew(tmp,next);
        try{
            Guard(path,expected);
            File.Replace(tmp,path,null);
            if(!File.ReadAllBytes(path).SequenceEqual(next))throw new IOException("写入后校验失败，请检查 CM 或恢复备份。");
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
        // Only complete, verified, independent backups for this original path are counted.
        try{
            string root=Path.GetFullPath(folder);
            var all=History(path,root);
            if(!all.Any(x=>x.file==b)||(File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)return;
            foreach(var old in all.Skip(4)){
                if(Path.GetDirectoryName(old.file)!=root)continue;
                foreach(var recent in all.Take(4))recent.Verified();
                old.Verified();File.Delete(old.file); // retain the manifest
            }
        }catch{ /* keep extra copies if retention cannot be verified */ }
    }
}



