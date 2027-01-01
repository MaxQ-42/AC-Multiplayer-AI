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

// Shared look and per-user backup paths for both local settings dialogs.
internal static class LocalAppearance {
    internal const string Name="神力科莎多人AI联机";
    internal static readonly Color Bg=Theme.Bg,Panel=Theme.Card,Edge=Theme.Edge,
        Light=Theme.Text,Muted=Theme.Dim,Red=Theme.Red;
    internal static string Backups(string group){
        const string workspace=@"D:\Codex工程\工程文件";
        var parent=Directory.Exists(workspace)?workspace:Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(parent,Name,"回滚",group);
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    internal static void Window(Form window,string section,Size size){
        window.Text=Name+"   /   "+section;
        window.StartPosition=FormStartPosition.CenterParent;
        window.FormBorderStyle=FormBorderStyle.FixedDialog;
        window.MaximizeBox=window.MinimizeBox=window.ShowInTaskbar=false;
        window.BackColor=Bg;window.ForeColor=Light;
        window.AutoScaleDimensions=new SizeF(96,96);window.AutoScaleMode=AutoScaleMode.Dpi;
        window.ClientSize=size;window.AutoScroll=true;DarkScroll.Panel(window);
        window.HandleCreated+=(o,e)=>{
            try{
                int on=1;
                if(DwmSetWindowAttribute(window.Handle,20,ref on,4)!=0)DwmSetWindowAttribute(window.Handle,19,ref on,4);
            }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
        };
        window.Load+=(o,e)=>{
            var safe=Screen.FromControl(window.Owner??window).WorkingArea;
            window.Size=new Size(Math.Min(window.Width,safe.Width),Math.Min(window.Height,safe.Height));
        };
    }
    internal static Button Button(string label,bool primary){
        var b=new DarkButton{Text=label,Primary=primary,BackColor=primary?Red:Panel,ForeColor=Light,
            FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,Font=Theme.Face(10,true),
            Cursor=Cursors.Hand,UseMnemonic=false,AutoEllipsis=true};
        b.FlatAppearance.BorderSize=0;
        return b;
    }
}

// AC base graphics only. No CM profiles, filters or CSP configuration are written.
internal sealed class VideoSettings : Form {
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static string ActiveFile(){
        var docs=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if(String.IsNullOrWhiteSpace(docs))throw new IOException("无法定位当前用户的文档目录。");
        string p=Path.Combine(docs,@"Assetto Corsa\cfg\video.ini");
        if(!File.Exists(p))throw new FileNotFoundException("请先运行一次神力科莎，未找到 "+p);
        return p;
    }
    static string BackupRoot(){return LocalAppearance.Backups("画质");}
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
            throw new IOException("video.ini 是文件链接，请在 CM 中修改。");
        if(!File.ReadAllBytes(path).SequenceEqual(expected))
            throw new IOException("画质文件已被其他程序修改。请点「重新读取」后再操作。");
    }
    // Byte-preserving ANSI/UTF-8 editing. UTF-16 with BOM is handled separately.
    internal sealed class Ini {
        readonly byte[] bom;
        readonly Encoding enc;
        readonly string raw;
        readonly Dictionary<string,Group> fields=new Dictionary<string,Group>(StringComparer.OrdinalIgnoreCase);
        public Ini(byte[] bytes){
            int skip=0;
            enc=Encoding.GetEncoding(28591);
            if(bytes.Length>=2 && bytes[0]==255 && bytes[1]==254){skip=2;enc=new UnicodeEncoding(false,false,true);}
            else if(bytes.Length>=2 && bytes[0]==254 && bytes[1]==255){skip=2;enc=new UnicodeEncoding(true,false,true);}
            else if(bytes.Length>=3 && bytes[0]==239 && bytes[1]==187 && bytes[2]==191)skip=3;
            bom=bytes.Take(skip).ToArray();
            raw=enc.GetString(bytes,skip,bytes.Length-skip);
            string section="";
            foreach(Match m in Regex.Matches(raw,@"(?m)^[ \t]*(?:\[([A-Za-z0-9_]+)\]|([A-Za-z0-9_]+)[ \t]*=[ \t]*([^ \t;#\r\n]+))")){
                if(m.Groups[1].Success){section=m.Groups[1].Value;continue;}
                string k=section+"."+m.Groups[2].Value;
                fields[k]=fields.ContainsKey(k)?null:m.Groups[3];
            }
        }
        public string Read(string key){
            Group g;return fields.TryGetValue(key,out g)&&g!=null?g.Value:null;
        }
        public byte[] Changed(Dictionary<string,string> edits){
            var result=new StringBuilder(raw);
            foreach(string key in edits.Keys.OrderByDescending(k=>fields[k].Index)){
                var g=fields[key];
                result.Remove(g.Index,g.Length).Insert(g.Index,edits[key]);
            }
            return bom.Concat(enc.GetBytes(result.ToString())).ToArray();
        }
        public string Cap(){
            double ms;
            if(!Double.TryParse(Read("VIDEO.FPS_CAP_MS"),NumberStyles.Float,Inv,out ms)||Double.IsNaN(ms)||Double.IsInfinity(ms)||ms<0)return null;
            return ms==0?"0":Math.Round(1000.0/ms,2).ToString("0.##",Inv);
        }
        public string Display(){
            string w=Read("VIDEO.WIDTH"),h=Read("VIDEO.HEIGHT"),hz=Read("VIDEO.REFRESH")??Read("REFRESH.VALUE"),cap=Cap();
            return (w!=null&&h!=null?w+" × "+h:"游戏分辨率")+(hz!=null?"  ·  "+hz+" Hz":"")
                   +(cap==null?"":cap=="0"?"  ·  不限帧":"  ·  上限 "+cap+" FPS");
        }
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
        foreach(var f in Directory.GetFiles(folder,"acvideo-*.ini").OrderByDescending(x=>x,StringComparer.Ordinal)){
            try{
                if(!Regex.IsMatch(Path.GetFileName(f),@"^acvideo-\d{21}-[a-f0-9]{12}\.ini$"))continue;
                if((File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0)continue;
                var m=File.ReadAllLines(f+".txt",Encoding.UTF8);
                if(m.Length<6||m[0]!="NJRACE-VIDEO-1"||!String.Equals(m[1],path,StringComparison.OrdinalIgnoreCase)||
                    m[2]!=Path.GetFileName(f)||!Regex.IsMatch(m[3],"^[A-F0-9]{64}$"))continue;
                var at=DateTimeOffset.ParseExact(m[4],"o",Inv);
                if(!Path.GetFileName(f).StartsWith("acvideo-"+at.UtcDateTime.ToString("yyyyMMddHHmmssfffffff",Inv)+"-"))continue;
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
        var b=Path.Combine(folder,"acvideo-"+tag+".ini");
        string note=String.Join("\r\n",new[]{"NJRACE-VIDEO-1",path,Path.GetFileName(b),Hash(expected),at.ToString("o",Inv),
            "以上依次记录原路径、备份文件、SHA-256、备份时间。原文件修改时间为 "+File.GetLastWriteTimeUtc(path).ToString("o",Inv),
            "恢复前退出游戏。在本机画质窗口选择对应时间和哈希，点「恢复所选」。手工恢复前请先核对 SHA-256 并保留现有文件，再复制备份至上述原路径。备份文件已轮换或校验不符时停止。"});
        WriteNew(b,expected);
        WriteNew(b+".txt",Encoding.UTF8.GetBytes(note));
        if(!History(path,folder).Any(x=>x.file==b))throw new IOException("画质备份校验失败，原文件未改变。");
        var tmp=Path.Combine(Path.GetDirectoryName(path),".acvideo-"+tag+".tmp");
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
    public static string Summary(){
        try{return new Ini(File.ReadAllBytes(ActiveFile())).Display();}catch{return "未读取到本机画质";}
    }
    public static void Open(IWin32Window parent){
        try{using(var w=new VideoSettings())w.ShowDialog(parent);}
        catch(Exception e){MessageBox.Show(parent,e.Message,"本机画质",MessageBoxButtons.OK,MessageBoxIcon.Information);}
    }
    static readonly Color side=LocalAppearance.Edge,card=LocalAppearance.Panel,
        white=LocalAppearance.Light,sub=LocalAppearance.Muted,accent=LocalAppearance.Red;
    readonly string path=ActiveFile(),folder=BackupRoot();
    byte[] loaded; Ini ini;
    sealed class Field {public string key;public string[] values,labels;public ComboBox box;}
    readonly List<Field> fields=new List<Field>();
    Label heading,status;
    ComboBox history;
    Button restore;
    const string fps="VIDEO.FPS_CAP_MS";
    T Put<T>(T c,int x,int y,int w,int h) where T:Control{
        c.SetBounds(x,y,w,h);Controls.Add(c);return c;
    }
    Label L(string s,int x,int y,int w,int h,float sz,Color color,bool bold=false){
        return Put(new Label{Text=s,UseMnemonic=false,Font=Theme.Face(sz,bold),
            TextAlign=ContentAlignment.MiddleLeft,ForeColor=color,AutoEllipsis=true},x,y,w,h);
    }
    Button Btn(string s,int x,int y,int w,Action act,bool primary=false){
        var b=Put(LocalAppearance.Button(s,primary),x,y,w,36);
        b.Click+=(o,e)=>{try{act();}catch(Exception ex){MessageBox.Show(this,ex.Message,"本机画质",MessageBoxButtons.OK,MessageBoxIcon.Warning);}};
        return b;
    }
    ComboBox Drop(int x,int y,int w,bool edit){
        if(!edit)return Theme.Drop(this,new string[0],x,y,w);
        var box=new DarkDrop{DropDownStyle=ComboBoxStyle.DropDown,BackColor=Theme.Inset,ForeColor=white,
            Font=Theme.Face(10),FlatStyle=FlatStyle.Flat,DropDownHeight=320,IntegralHeight=false};
        Theme.DropItems(box,22,320);
        return Put(box,x,y+3,w,28);
    }
    void Add(string title,string key,string vals,string labels){
        int n=fields.Count,x=23+(n%2)*349,y=115+n/2*37;
        L(title,x,y,152,28,9.5f,sub,true);
        fields.Add(new Field{key=key,values=vals.Split('|'),labels=(labels??vals).Split('|'),box=Drop(x+153,y,177,key==fps)});
    }
    string[] baseline;
    string[] Values(){
        return fields.Select(f=>f.key==fps?(f.box.Text.Trim()=="不限帧"?"0":f.box.Text.Trim()):f.box.SelectedIndex.ToString(Inv)).ToArray();
    }
    bool AllowDiscard(){
        return baseline==null||baseline.SequenceEqual(Values())||
            MessageBox.Show(this,"本机画质还有未保存的修改。确定放弃这些修改吗？","本机画质",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    }
    void ReadCurrent(){
        var bytes=File.ReadAllBytes(path);ini=new Ini(bytes);loaded=bytes;
        baseline=null;
        heading.Text=ini.Display();
        foreach(var f in fields){
            var c=f.box;c.Items.Clear();c.Items.AddRange(f.labels);
            var value=f.key==fps?ini.Cap():ini.Read(f.key);
            c.Enabled=value!=null;
            if(f.key=="VIDEO.SHADOW_MAP_SIZE" && ini.Read("VIDEO.__CM_ORIGINAL_SHADOW_MAP_SIZE")!=null)c.Enabled=false;
            int index=Array.IndexOf(f.values,value);
            if(index<0||!c.Enabled){
                if(f.key==fps&&c.Enabled)c.Text=value;
                else c.SelectedIndex=c.Items.Add(c.Enabled?"保留原值 "+value:"请在 CM 设置");
            }else c.SelectedIndex=index;
        }
        baseline=Values();
        history.Items.Clear();
        foreach(var item in History(path,folder).Take(4))history.Items.Add(item);
        restore.Enabled=history.Items.Count>0;
        if(!restore.Enabled)history.Items.Add("尚无备份，首次保存时自动创建");
        history.SelectedIndex=0;
        history.Enabled=restore.Enabled;
        status.Text=GameRunning()?"游戏仍在运行，请退出后保存。":"保存与恢复都会先备份当前文件，保留最近 4 份。";
    }
    static string CapValue(string input){
        if(input=="不限帧"||input=="0")return "0";
        double n;
        if(!Double.TryParse(input.Trim(),NumberStyles.AllowDecimalPoint,Inv,out n)||n<10||n>1000)
            throw new IOException("帧率上限请填 10 至 1000 之间的数字，填 0 表示不限帧。");
        return (1000.0/n).ToString("G15",Inv);
    }
    void SaveVideo(){
        var edits=new Dictionary<string,string>();
        foreach(var f in fields){
            var c=f.box;if(!c.Enabled)continue;
            if(f.key==fps){
                string v=c.Text.Trim();
                if(v=="不限帧")v="0";
                if(v!=ini.Cap())edits.Add(f.key,CapValue(v));
            }else if(c.SelectedIndex>=0 && c.SelectedIndex<f.values.Length && f.values[c.SelectedIndex]!=ini.Read(f.key)){
                edits.Add(f.key,f.values[c.SelectedIndex]);
            }
        }
        if(edits.Count==0){status.Text="没有需要保存的更改。";return;}
        Commit(path,folder,loaded,ini.Changed(edits));ReadCurrent();
        status.Text="已保存并校验。请在下次启动游戏时检查效果。";
    }
    void Rollback(){
        var item=history.SelectedItem as Copy;if(item==null)return;
        if(MessageBox.Show(this,"恢复 "+item.label+" 的完整 video.ini？\r\n当前文件会先备份，窗口中未保存的调整会丢弃。",
            "恢复本机画质",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        Commit(path,folder,loaded,item.Verified());ReadCurrent();status.Text="已恢复所选画质文件，下次启动游戏生效。";
    }
    VideoSettings(){
        DoubleBuffered=true;SuspendLayout();LocalAppearance.Window(this,"本机画质",new Size(724,574));
        Put(new Panel{BackColor=accent},23,19,4,25);
        L("本机画质",38,10,144,39,16,white,true);
        heading=L("",188,14,514,33,10.5f,white,true);
        heading.TextAlign=ContentAlignment.MiddleRight;
        L("退出赛道后点「保存本机画质」，下次进入游戏时生效。仅影响本机。",23,52,678,25,9.5f,sub);
        L("帧率可直接输入，0 表示不限帧。灰色项请在 CM 调整。CM 预设可能覆盖改动。",23,76,678,25,9.5f,sub);
        Put(new Panel{BackColor=side},23,109,677,2);
        const string levels="0|1|2|3|4|5",q="最低|低|中|高|很高|最高",toggle="关闭|开启";
        Add("帧率上限  FPS",fps,"0|30|45|60|75|90|100|120|144|165|180|240|360","不限帧|30|45|60|75|90|100|120|144|165|180|240|360");
        Add("垂直同步","VIDEO.VSYNC","0|1",toggle);
        Add("多重采样 MSAA","VIDEO.AASAMPLES","1|2|4|8","关闭|2×|4×|8×（实验）");
        Add("各向异性过滤","VIDEO.ANISOTROPIC","0|2|4|8|16","关闭|2×|4×|8×|16×");
        Add("阴影贴图","VIDEO.SHADOW_MAP_SIZE","-1|256|512|1024|2048|3072|4096","关闭|256|512|1024|2048|3072|4096");
        Add("环境细节","ASSETTOCORSA.WORLD_DETAIL",levels,q);
        Add("后处理","POST_PROCESS.ENABLED","0|1",toggle);
        Add("后处理质量","POST_PROCESS.QUALITY",levels,q);
        Add("后处理 FXAA","POST_PROCESS.FXAA","0|1",toggle);
        Add("眩光","POST_PROCESS.GLARE",levels,"关闭|低|中|高|很高|最高");
        Add("烟雾质量","EFFECTS.SMOKE",levels,"关闭|最低|低|中|高|最高");
        Add("高清后视镜","MIRROR.HQ","0|1",toggle);
        Add("比赛画面","VIDEO.FULLSCREEN","0|1","可拉伸窗口（CSP）|全屏");
        L("窗口模式下，拖动游戏边框调整大小。",372,337,333,28,9.2f,sub);
        Put(new Panel{BackColor=side},23,379,677,2);
        L("历史备份",23,393,100,29,10,white,true);
        history=Drop(131,393,419,false);restore=Btn("恢复所选",560,388,141,Rollback);
        L("配置文件    "+path,23,427,678,24,8.7f,sub);
        L("备份位置    "+folder,23,452,678,24,8.7f,sub);
        status=L("",23,480,678,25,9.5f,white);
        Btn("重新读取",23,520,122,()=>{if(AllowDiscard())ReadCurrent();});
        Btn("雾效排查",156,520,122,()=>Visibility.Open(this));
        var close=Btn("返回",432,520,108,Close);CancelButton=close;
        FormClosing+=(o,e)=>{if(e.CloseReason==CloseReason.UserClosing&&!AllowDiscard())e.Cancel=true;};
        Btn("保存本机画质",551,520,150,SaveVideo,true);
        ReadCurrent();
        foreach(var f in fields){
            f.box.TextChanged+=(o,e)=>{
                if(baseline!=null&&!baseline.SequenceEqual(Values()))status.Text="有未保存的修改。退出赛道后点击「保存本机画质」。";
                else if(baseline!=null)status.Text="已恢复到读取时的设置。";
            };
        }
        ResumeLayout(true);
    }
}






