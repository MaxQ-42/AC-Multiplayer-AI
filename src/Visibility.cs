using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;
using Microsoft.Win32;
using System.Collections.Generic;
using System.Text.RegularExpressions;
internal sealed class Visibility:Form {
    static string Value(string key, string name)
    {
        try { return Environment.ExpandEnvironmentVariables((Registry.GetValue(key, name, "") as string ?? "").Trim().Trim('"')); }
        catch { return ""; }
    }
    static List<string> SteamLocations()
    {
        var result = new List<string>();
        foreach (string p in new[] {Value(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath"),
            Value(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath"),
            Value(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam","InstallPath"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam"),
            @"D:\Steam"}) {
            if (!String.IsNullOrWhiteSpace(p) && File.Exists(Path.Combine(p,"steam.exe")))
                result.Add(Path.GetFullPath(p));
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
    static IEnumerable<string> ParseVdf(string vdf)
    {
        foreach (Match m in Regex.Matches(vdf, "(?im)^\\s*\"(?:path|[0-9]+)\"\\s+\"([^\"]+)\""))
        {
            string dir = m.Groups[1].Value.Replace(@"\\",@"\").Replace('/','\\');
            if (Regex.IsMatch(dir, @"^[A-Za-z]:\\")) yield return dir;
        }
    }
    static readonly object lookup=new object();
    static string cachedGame;
    internal static string GameDir(){
        lock(lookup){
            if(string.IsNullOrEmpty(cachedGame)||!File.Exists(Path.Combine(cachedGame,"acs.exe")))
                cachedGame=AutoAc(SteamLocations());
            return cachedGame;
        }
    }
    static string AutoAc(List<string> steam)
    {
        var candidates = new List<string>();
        candidates.Add(Value(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 244210","InstallLocation"));
        candidates.Add(Value(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 244210","InstallLocation"));
        var libraries = new List<string>(steam);
        foreach (string s in steam) foreach(string sub in new[] {"steamapps", "config"}) {
            try {
                string vf = Path.Combine(s,sub,"libraryfolders.vdf");
                if (File.Exists(vf)) libraries.AddRange(ParseVdf(File.ReadAllText(vf)));
            } catch { }
        }
        libraries.Add(@"D:\Steam");
        foreach(string lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
            candidates.Add(Path.Combine(lib,@"steamapps\common\assettocorsa"));
        foreach(string p in candidates) {
            try { if (!String.IsNullOrWhiteSpace(p) && File.Exists(Path.Combine(p,"acs.exe"))) return Path.GetFullPath(p); }
            catch { }
        }
        return "";
    }

    static readonly Encoding raw=Encoding.GetEncoding(28591);
    static readonly string documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    static readonly string folder=LocalAppearance.Backups("天气风格");
    static readonly string path=Path.Combine(documents,@"Assetto Corsa\cfg\extension\weather_fx.ini");
    static string styleKey(byte[] b,string replacement,out byte[] result){
        result=null;
        var s=raw.GetString(b);
        if(s.IndexOf('\0')>=0)throw new IOException("天气文件编码不支持，请在 CM 内切换风格。");
        var sections=Regex.Matches(s,@"(?ims)^(?:\xEF\xBB\xBF)?[ \t]*\[BASIC\][^\r\n]*\r?\n(?<body>.*?)(?=^[ \t]*\[|\z)");
        if(sections.Count!=1)throw new IOException("未找到唯一的 BASIC，请在 CM 内确认当前风格。");
        var body=sections[0].Groups["body"];
        var m=Regex.Matches(body.Value,@"(?im)^[ \t]*IMPLEMENTATION[ \t]*=[ \t]*(?<id>[^;#\r\n]+)");
        if(m.Count!=1)throw new IOException("未设置独立天气风格，请直接在 CM 中查看 Weather FX。");
        var g=m[0].Groups["id"];string style=g.Value.TrimEnd();
        if(!Regex.IsMatch(style,@"\A[a-zA-Z0-9_ .()-]{1,64}\z")||style=="."||style=="..")throw new IOException("天气风格名称不常见，请使用 CM 调整。");
        if(replacement!=null)result=raw.GetBytes(s.Remove(body.Index+g.Index,style.Length).Insert(body.Index+g.Index,replacement));
        return style;
    }
    static string Find(string file,string backups){
        byte[] ignore;
        foreach(var b in VisibilityBackup.History(file,backups)){
            var k=styleKey(b.Verified(),null,out ignore);
            if(!k.Equals("base",StringComparison.OrdinalIgnoreCase))return k;
        }
        return null;
    }
    static string LastWeather(){
        try{
            var log=Path.Combine(documents,@"Assetto Corsa\logs\custom_shaders_patch.log");
            using(var f=File.Open(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                f.Position=Math.Max(0,f.Length-3000000);
                using(var r=new StreamReader(f)){
                    var entries=Regex.Matches(r.ReadToEnd(),@"(?i)Weather ID:\s*([A-Za-z0-9_ ]{1,50}),\s*detected type:\s*(-?\d+)");
                    if(entries.Count>0){
                        var m=entries[entries.Count-1];
                        return "最近一次 CSP 日志  "+File.GetLastWriteTime(log).ToString("MM-dd HH:mm")+"    "+m.Groups[1].Value+"   编号 "+m.Groups[2].Value;
                    }
                }
            }
        }catch{}
        return "未读到近期 CSP 天气记录";
    }
    internal static string WeatherDetail(out bool warning){
        warning=false;
        try{
            if(!File.Exists(path)){warning=true;return "尚无 Weather FX 个人配置。请在 CM 启用 Weather FX，并选择已安装的天气风格。";}
            byte[] ignored;
            string selected=styleKey(File.ReadAllBytes(path),null,out ignored);
            string rawText=File.ReadAllText(path);
            bool enabled=!Regex.IsMatch(rawText,@"(?im)^\s*(?:ENABLED|ACTIVE)\s*=\s*0\s*(?:;.*)?$");
            string ac=GameDir()??"";
            bool installed=File.Exists(Path.Combine(ac,@"extension\weather",selected,"weather.lua"));
            warning=!enabled||!installed;
            return "天气风格  "+selected+"  ·  "+(enabled?(installed?"文件已安装":"找不到 weather.lua"):"已停用")+
                "\r\n"+VideoSettings.Summary()+"\r\n联机同步赛道时间与天气。各自保留本机天气渲染、后期滤镜和画质配置。"+
                (warning?"\r\n请在 CM 的 Weather FX 中选择可用的风格。":"");
        }catch{warning=true;return "无法确认本机天气风格，请在 CM → CSP → Weather FX 检查当前选择。";}
    }
    Label now,logStatus;
    Button go;
    string ac,next;
    byte[] initial;
    int readGeneration;
    async void ReadWeather(){
        int generation=++readGeneration;
        logStatus.Text="正在读取最近一次 CSP 天气记录…";
        string line=await System.Threading.Tasks.Task.Run(()=>LastWeather());
        if(generation==readGeneration&&!IsDisposed&&!Disposing)logStatus.Text=line;
    }
    void RefreshStyle(){
        go.Enabled=false;go.Text="切换天气风格";next=null;
        ReadWeather();
        try{
            if(string.IsNullOrEmpty(documents)||!File.Exists(path))throw new IOException("未找到个人天气配置，请在 CM 查看 Weather FX。");
            if(new FileInfo(path).Length>2000000)throw new IOException("配置文件过大。");
            ac=GameDir();
            initial=File.ReadAllBytes(path);byte[] ignore;
            var current=styleKey(initial,null,out ignore);
            next=current.Equals("base",StringComparison.OrdinalIgnoreCase)?Find(path,folder):"base";
            now.Text="当前风格    "+current+"\n"+(next==null?"已使用 base，没有可恢复的旧风格。":"切换目标    "+next);
            if(next==null)return;
            if(string.IsNullOrWhiteSpace(ac)||!File.Exists(Path.Combine(ac,@"extension\weather",next,"weather.lua")))throw new IOException("无法确认目标风格已安装，请到 CM 手动检查。");
            go.Text=next=="base"?"切换到 base 对照":"恢复原天气风格";
            go.Enabled=true;
        }catch(Exception e){now.Text=e.Message;}
    }
    void ApplyStyle(){
        try{
            if(!go.Enabled||next==null)return;
            bool baseStyle=next=="base";
            string prompt="将本机 Weather FX 风格切换到 "+next+"？\r\n仅修改本机天气风格，单人模式也会生效。写入前自动备份并校验。";
            if(baseStyle)prompt+="\r\n完成对照后，回到这里点击「恢复原天气风格」。";
            if(MessageBox.Show(this,prompt,"切换天气风格",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
            byte[] b;styleKey(initial,next,out b);
            VisibilityBackup.Commit(path,folder,initial,b);
            MessageBox.Show(this,baseStyle?"已设为 base，下次进入赛道生效。对照后请在这里恢复原天气风格。":"已恢复为 "+next+"，下次进入赛道生效。","天气风格");
        }catch(Exception e){MessageBox.Show(this,e.Message);}
        RefreshStyle();
    }
    Label L(string message,int x,int y,int w,int h,float size,Color fg,bool bold=false){
        var l=new Label{Text=message,Font=Theme.Face(size,bold),
            ForeColor=fg,Location=new Point(x,y),Size=new Size(w,h),UseMnemonic=false,
            TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        Controls.Add(l);return l;
    }
    Button B(string label,int x,int width,Action a,bool primary=false){
        var b=LocalAppearance.Button(label,primary);b.SetBounds(x,334,width,38);
        b.Click+=(o,e)=>a();Controls.Add(b);return b;
    }
    Visibility(){
        DoubleBuffered=true;SuspendLayout();
        LocalAppearance.Window(this,"雾效排查",new Size(662,395));
        var white=LocalAppearance.Light;var muted=LocalAppearance.Muted;
        Controls.Add(new Panel{BackColor=LocalAppearance.Red,Location=new Point(23,24),Size=new Size(4,25)});
        L("雾效排查",38,15,200,39,16,white,true);
        var header=L("本机天气风格   /   Weather FX",247,18,392,31,10,muted);header.TextAlign=ContentAlignment.MiddleRight;
        logStatus=L("",23,63,616,29,10,white,true);
        L("先核对房主窗口的天气。CSP 编号 15 为晴天，20 为雾，21 为薄雾。",23,93,616,26,9.5f,muted);
        now=L("",23,132,616,74,10.5f,white,true);
        now.BackColor=LocalAppearance.Panel;now.Padding=new Padding(13,0,13,0);
        L("只有你看到雾？退出赛道，切换到 base，再进场对比。\n测试后回到这里，点击「恢复原天气风格」。",23,214,616,66,10,muted);
        L("此操作也影响单人模式。切换前会自动备份，保留最近 4 份。",23,282,616,27,9.5f,white);
        Controls.Add(new Panel{BackColor=LocalAppearance.Edge,Location=new Point(23,317),Size=new Size(616,1)});
        B("重新读取",23,130,RefreshStyle);
        var close=B("返回",315,105,Close);CancelButton=close;
        go=B("切换到 base 对照",431,208,ApplyStyle,true);
        Load+=(o,e)=>RefreshStyle();ResumeLayout(true);
    }
    internal static void Open(IWin32Window parent){
        try{using(var w=new Visibility())w.ShowDialog(parent);}
        catch(Exception e){MessageBox.Show(parent,e.Message,"雾效排查",MessageBoxButtons.OK,MessageBoxIcon.Information);}
    }
    internal static int RunSelfTest(){
            try{
                var root=Path.Combine(Path.GetTempPath(),"AC-MultiplayerAI-SelfTest",Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);var p=Path.Combine(root,"test.ini");var bak=Path.Combine(root,"copies");
                var data=Encoding.UTF8.GetBytes("\uFEFF[BASIC]\r\nCONTROLLER=example\r\nIMPLEMENTATION=Pure LCS ; 测试\r\n[Other]\r\nIMPLEMENTATION=original\r\n");
                File.WriteAllBytes(p,data);byte[] b,c;
                if(styleKey(data,"base",out b)!="Pure LCS")return 2;
                VisibilityBackup.Commit(p,bak,data,b);
                if(styleKey(b,Find(p,bak),out c)!="base"||!c.SequenceEqual(data))return 3;
                VisibilityBackup.Commit(p,bak,b,c);return File.ReadAllBytes(p).SequenceEqual(data)?0:4;
            }catch{return 1;}

    }
}


