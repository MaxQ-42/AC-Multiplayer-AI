using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Security.Cryptography;

internal static class FormationInstall {
    static string DataFile(string suffix){return Path.Combine(AppFiles.Root,"engine","formation-662."+suffix);}
    internal static string CurrentGrid(){
        try{
            string path=DataFile("state");if(!File.Exists(path))return null;
            string[] a=File.ReadAllText(path).Split('|');Guid key;
            if(a.Length==2&&Guid.TryParseExact(a[0],"N",out key)&&
               (a[1]=="1"||a[1]=="2"||a[1]=="3"))return a[0];
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    internal static bool Green(string session){
        if(string.IsNullOrEmpty(session)||CurrentGrid()!=session)return false;
        Write(DataFile("go"),Encoding.ASCII.GetBytes(session));return true;
    }
    internal static void Configure(RaceSettings r,string[] models,ref string yml){
        Write(DataFile("driver"),DrivingGuide.Build(r,models));
        // Only the local host can signal an active grid. Old requests never match a new session.
        if(File.Exists(DataFile("state")))Write(DataFile("state"),new byte[0]);
        Write(DataFile("drive"),Encoding.ASCII.GetBytes(r.aiCount>0&&r["Fidelity"]==3?"1":"0"));
        bool attack=r["Attack"]!=0&&r.aiCount>0&&!r.Course.Special;
        bool banking=RollPlan.Banking(r);
        bool localOnly=r["Rolling"]==0&&(r.aiCount==0||r.Course.Special);
        var track=r.Course;
        if(r["Rolling"]!=0&&(track.Special||track.Folder=="trento-bondone"||track.Meters<250||track.Meters>300000))
            throw new InvalidDataException("滚动发车需要有有效长度的封闭环赛布局，请切换为静止发车。");
        if(!yml.Contains("EnablePlugins: ["))throw new InvalidDataException("房间缺少服务插件配置。");
        var root=Path.Combine(AppFiles.Root,"engine");
        var location=Path.Combine(root,"plugins","NJFormation");
        Directory.CreateDirectory(location);
        if((File.GetAttributes(location)&FileAttributes.ReparsePoint)!=0)throw new IOException("联机插件目录不是普通目录，请修复完整包。");
        using(var src=AppFiles.Resource("formation"))
        using(var ms=new MemoryStream()){
            if(src==null)throw new IOException("房主程序缺少滚动发车组件，请重新更新程序。");
            src.CopyTo(ms);byte[] bytes=ms.ToArray();
            if(bytes.Length<1024||bytes[0]!='M'||bytes[1]!='Z')throw new InvalidDataException("滚动发车组件格式异常。");
            Write(Path.Combine(location,"NJFormation.dll"),bytes);
        }
        var plan=RollPlan.Get(r);
        string start=localOnly?"local":r["Rolling"].ToString();
        if(r["Rolling"]>=2){
            var split=TrackGrid.StartSector(track,r["Rolling"]);
            double frac=split.Millionths*.000001;
            double remaining=(1-frac)*track.Meters;
            bool early=remaining>Math.Min(1250,track.Meters*.26)||RollPlan.Daytona(r)&&frac<.729;
            double spacing=early?(RollPlan.Daytona(r)?16:12):7;
            if((frac-.16)*track.Meters<spacing*(r.aiCount+r.humanCount-1)||remaining<Math.Max(200,Math.Min(plan.Signal,track.Meters*.055)+75))
                throw new InvalidDataException(split.Description+"。发车位离起点线太近，请换一个赛段或完整暖胎圈。");
            start=split.ToString();
        }
        string cfg=string.Join("|",new object[]{track.Folder,plan.Cruise,track.Meters,start,attack?1:0,
            plan.Mode,plan.Entry,plan.Pack,plan.Line,plan.Signal,banking?1:0,RollPlan.Daytona(r)?"layout_imsa_2026":"other"});
        Write(Path.Combine(root,"formation-662.txt"),Encoding.UTF8.GetBytes(cfg));
        yml=yml.Replace("EnablePlugins: [","EnablePlugins: [NJFormation, ");
    }
    static void Write(string file,byte[] bytes){
        if(File.Exists(file)&&new FileInfo(file).Length==bytes.Length&&File.ReadAllBytes(file).SequenceEqual(bytes))return;
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllBytes(temp,bytes);
            if(!File.ReadAllBytes(temp).SequenceEqual(bytes))throw new IOException("滚动发车组件校验失败。");
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
