using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

// Use the same REMOTE fields CM writes for a normal online join. The CM process
// handles all game files. The launch URI carries only the temporary filename.
public static class AutoEntry{
    static readonly string[] allowed={"SPECTATING_AWARE","LOWER_CLIENTS_SENDING_RATE","EMOJI","SLOT_INDEX","CLIENT_MESSAGES","CLIENT_UDP_MESSAGES","CUSTOM_UPDATE","WEATHERFX_V1"};
    static string Clean(string s){
        return new string((s??"").Where(c=>!char.IsControl(c)&&";=[]".IndexOf(c)<0).Take(40).ToArray()).Trim();
    }
    static string ReadName(string ini,string section,string key){
        var s=Regex.Match(ini,@"(?ms)^\["+section+@"\]\s*(.*?)(?=^\[|\z)").Groups[1].Value;
        return Clean(Regex.Match(s,"(?mi)^"+key+@"=([^\r\n]*)").Groups[1].Value);
    }
    internal static bool SafeSkin(string skin){
        return !string.IsNullOrEmpty(skin)&&skin.Length<=100&&!skin.Contains("..")&&skin.IndexOfAny(new[]{'/','\\',':','*','?','"','<','>','|','\r','\n'})<0;
    }
    public static string Build(string model,string skin,string track,string[] features,int laps,long account,string name){
        if(!Regex.IsMatch(model??"",@"^[a-zA-Z0-9_.-]+$")||model.Contains("..")||TrackData.Find(track)==null||!SafeSkin(skin))
            throw new InvalidDataException("服务器车型、涂装或赛道无效，请确认本机已安装对应模组并刷新内容。");
        if(account<=0||account>uint.MaxValue)throw new Exception("Steam 尚未登录。请登录后再点进入比赛。");
        string[] set=(features??new string[0]).Where(k=>allowed.Contains(k)).Distinct().ToArray();
        if(!set.Contains("CLIENT_MESSAGES")||!set.Contains("WEATHERFX_V1"))throw new Exception("未读取到服务器 CSP 功能清单。请重新连接。");
        var course=TrackData.Get(track);string[] parts={course.Folder,course.Layout};
        name=Clean(name);
        var b=new StringBuilder();
        b.AppendLine("[HEADER]\nVERSION=2\n__CM_FEATURE_SET=2");
        b.AppendLine("[BENCHMARK]\nACTIVE=0\n[REPLAY]\nACTIVE=0\n[RESTART]\nACTIVE=0\n[__PREVIEW_GENERATION]\nACTIVE=0");
        b.AppendLine("[RACE]\nAI_LEVEL=90\nCARS=1\nDRIFT_MODE=0\nFIXED_SETUP=0\nJUMP_START_PENALTY=0\nMODEL="+model+"\nMODEL_CONFIG=\nPENALTIES=0\nRACE_LAPS="+Math.Min(150,Math.Max(1,laps))+"\nSKIN="+skin+"\nTRACK="+parts[0]+"\nCONFIG_TRACK="+(parts.Length>1?parts[1]:""));
        b.AppendLine("[CAR_0]\nMODEL=-\nMODEL_CONFIG=\nSETUP=\nSKIN="+skin+"\nBALLAST=0\nRESTRICTOR=0\nDRIVER_NAME="+name);
        b.AppendLine("[REMOTE]\nACTIVE=1\nGUID="+(76561197960265728L+account)+"\nNAME="+name+"\nPASSWORD=\nREQUESTED_CAR="+model+"\nSERVER_HTTP_PORT=18621\nSERVER_PORT=19621\nSERVER_IP=127.0.0.1\nSERVER_NAME=神力科莎多人AI联机\nTEAM=\n__CM_EXTENDED=1\n__FEATURES="+string.Join(",",set));
        b.AppendLine("[SESSION_0]\nNAME=Nothing\nTYPE=1\nDURATION_MINUTES=10\n[SESSION_1]\nNAME=Nothing\nTYPE=1\nDURATION_MINUTES=10");
        b.AppendLine("[GHOST_CAR]\nENABLED=0\nLOAD=0\nRECORDING=0\n[LIGHTING]\nSUN_ANGLE=16\nTIME_MULT=1\n[TEMPERATURE]\nAMBIENT=22\nROAD=28\n[WEATHER]\nNAME=3_clear\n[WIND]\nDIRECTION_DEG=0\nSPEED_KMH_MAX=0\nSPEED_KMH_MIN=0\n[DYNAMIC_TRACK]\nSESSION_START=100\nRANDOMNESS=0\nLAP_GAIN=1\nSESSION_TRANSFER=100");
        return b.ToString().Replace("\r\n","\n").Replace("\n","\r\n");
    }
    static string last;
    public static void Clear(){
        var f=Interlocked.Exchange(ref last,null);if(f!=null)try{File.Delete(f);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public static void Launch(string model,string skin,string track,string[] features,int laps,bool host){
        var a=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess","ActiveUser",0);
        long account=a is int?(long)unchecked((uint)(int)a):0;
        var documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string name="";
        try{
            string p=Path.Combine(documents,"Assetto Corsa","cfg","race.ini");
            var s=File.ReadAllText(p);
            name=ReadName(s,"CAR_0","DRIVER_NAME");
            if(name=="")name=ReadName(s,"REMOTE","NAME");
        }catch(IOException){}
        if(name=="")name=host?"AC Driver 1":"AC Driver 2";
        string config=Build(model,skin,track,features,laps,account,name);
        Clear();
        string dir=Directory.Exists(@"D:\Codex工程\临时文件")?@"D:\Codex工程\临时文件\AC联机_4\LocalJoin":Path.Combine(Path.GetTempPath(),"AC-MultiplayerAI-Join");
        Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,Guid.NewGuid().ToString("N")+".ini");
        File.WriteAllText(path,config,new UTF8Encoding(false));last=path;
        try{CmStart.LaunchFile(path,host);}
        catch{Clear();throw;}
        System.Threading.Tasks.Task.Delay(90000).ContinueWith(_=>{
            if(Interlocked.CompareExchange(ref last,null,path)==path)try{File.Delete(path);}catch{}
        },System.Threading.Tasks.TaskScheduler.Default);
    }
}


