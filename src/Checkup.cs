using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Linq;
using System.Diagnostics;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Collections.Generic;
internal static class TcrCheck{
    public static void Require(){ModCheck.Require(false);}
}
internal static class LmpCheck{
    public static void Require(){ModCheck.Require(true);}
}
internal static class ModCheck{
    public static void Require(bool lmp){
        string key=lmp?"lmp2":"tcr";
        string[] models=lmp?RaceSettings.Prototypes:RaceSettings.Touring;
        string ac=Visibility.GameDir();
        if(string.IsNullOrWhiteSpace(ac))throw new IOException("未找到神力科莎，请检查 Steam 游戏库。");
        string[] lines=File.ReadAllLines(Path.Combine(AppFiles.Root,"tools",key+"-checks.txt"));
        var mismatched=new List<string>();
        var missing=new List<string>();
        foreach(string k in models){
            var hash=lines.SingleOrDefault(s=>s.StartsWith(k+"|",StringComparison.Ordinal));
            if(hash==null)throw new IOException(key.ToUpperInvariant()+" 校验清单缺失，请还原本版联机程序。");
            string dir=Path.Combine(ac,"content","cars",k),f=Path.Combine(dir,"data.acd");
            string label=lmp?k.Substring("yzd_oreca_07_".Length).ToUpperInvariant():k.Substring(4).Split('_')[0].ToUpperInvariant();
            if(!File.Exists(f)||!Directory.Exists(Path.Combine(dir,"skins"))||!Directory.EnumerateFiles(dir,"*.kn5").Any(z=>new FileInfo(z).Length>(lmp?100000000:1000000))){
                missing.Add(label);continue;
            }
            using(var sha=SHA256.Create())using(var stream=File.OpenRead(f)){
                if(!String.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",""),hash.Split('|')[1],StringComparison.OrdinalIgnoreCase))
                    mismatched.Add(label);
            }
        }
        if(missing.Count+mismatched.Count>0)throw new IOException((lmp?"请安装 Yezhrod ORECA 07 四车包 v0.9.9。":"请安装与房主相同的 WSC TCR 八车包。")+
            (missing.Count==0?"":"缺车 "+string.Join("、",missing))+(mismatched.Count==0?"":"  数据版本不符 "+string.Join("、",mismatched)));
    }
}
internal static class Checkup{
    internal static void Show(Form owner,string[] models,string venue,string trackKey){
        bool lmp=venue=="lmp2",mod=lmp||venue=="tcr";
        using(var w=new Form()){
            LocalAppearance.Window(w,"联机检查",new Size(640,mod?523:465));
            Theme.LabelAt(w,"联机前检查",23,14,550,41,16,true,Theme.Text);
            Theme.LabelAt(w,"只读取本机环境。房间建立后可在联机状态查看延迟和丢包。",25,56,590,29,10,false,Theme.Dim);
            int y=99;
            Action<string,bool,string,string> row=(name,ok,pass,fail)=>{
                var p=Theme.PanelAt(w,24,y,591,46);
                Theme.LabelAt(p,name,14,4,152,38,10,true,Theme.Text);
                Theme.LabelAt(p,ok?pass:fail,171,1,406,44,9.5f,false,ok?Theme.Online:Theme.Hot);
                y+=50;
            };
            var cm=CmStart.Check();var ac=Visibility.GameDir()??"";
            object st=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess","ActiveUser",0);
            bool sg=st is int&&(int)st!=0&&Process.GetProcessesByName("steam").Length>0;
            row("Steam",sg,"检测到登录状态","请打开 Steam 并登录自己的账号");
            row("Assetto Corsa",ac!="","已定位游戏目录","请先在 Steam 中运行一次神力科莎");
            row("Content Manager",cm==null,"启动路径可用",cm);
            row("CSP 文件",ac!=""&&File.Exists(Path.Combine(ac,"dwrite.dll"))&&Directory.Exists(Path.Combine(ac,"extension")),"检测到加载器和扩展目录","请在 CM 中检查 CSP 是否安装并启用");
            if(mod)models=lmp?RaceSettings.Prototypes:RaceSettings.Touring;
            var missing=models.Distinct().Where(k=>ac==""||!Directory.Exists(Path.Combine(ac,"content","cars",k))).ToArray();
            row("所需车辆目录",missing.Length==0,models.Distinct().Count()+" 款车已找到",string.Join("、",missing.Take(2))+" 等目录缺失");
            var track=TrackData.Get(trackKey??TrackData.Default(venue));
            row("赛道目录",ac!=""&&Directory.Exists(track.DirectoryOn(ac)),track.FullName,"未找到 "+track.FullName);
            if(mod){
                var box=Theme.PanelAt(w,24,y,591,46);
                Theme.LabelAt(box,lmp?"LMP2 车辆物理":"TCR 车辆物理",14,4,152,38,10,true,Theme.Text);
                var result=Theme.LabelAt(box,"正在检查 "+models.Length+" 款车的物理文件…",171,1,406,44,9.5f,false,Theme.Dim);
                w.Shown+=async(o,e)=>{
                    string error=null;try{await System.Threading.Tasks.Task.Run(()=>ModCheck.Require(lmp));}catch(Exception ex){error=ex.Message;}
                    if(w.IsDisposed||result.IsDisposed)return;
                    result.Text=error??(models.Length+" 款车的 data.acd 均与配对清单一致");
                    result.ForeColor=error==null?Theme.Online:Theme.Hot;
                };
            }
            Theme.Btn(w,"关闭",485,mod?470:410,129,37,()=>w.Close(),false);
            w.ShowDialog(owner);
        }
    }
}




