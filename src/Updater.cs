using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Threading;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

// Zero-cost multi-source online self-updater for the universal launcher shell.
// Supports GitHub Releases, Cloudflare Pages/R2, CNB/GitCode/Gitee mirrors with automatic fallback,
// mandatory HTTPS + SHA-256 verification (plus optional RSA-SHA256 signature), and atomic in-place restart.
public static class Updater {
    public static readonly string[] DefaultManifestUrls={
        "https://github.com/MaxQ-42/AC-Multiplayer-AI/releases/latest/download/manifest.json"
    };
    static readonly JavaScriptSerializer json=new JavaScriptSerializer();
    static bool tlsReady;
    static void EnsureTls(){
        if(tlsReady)return;
        try{ServicePointManager.SecurityProtocol|=(SecurityProtocolType)3072|(SecurityProtocolType)768;}catch{}
        tlsReady=true;
    }

    public sealed class SourceConfig {
        public bool autoCheck=true;
        public string[] manifestUrls=DefaultManifestUrls.ToArray();
        public string publicKeyXml="";
    }
    public sealed class PackageInfo {
        public string sha256;
        public long size;
        public string[] urls;
    }
    public sealed class Manifest {
        public string version;
        public string publishedAt;
        public string notes;
        public string signature;
        public PackageInfo universal;
        public PackageInfo host;
        public PackageInfo guest;
        [ScriptIgnore] public string SourceUrl;
        public PackageInfo Target(){
            if(universal!=null&&!string.IsNullOrWhiteSpace(universal.sha256))return universal;
            return AppFiles.HostPackage?host:guest;
        }
    }

    static string ConfigPath{get{return Path.Combine(AppFiles.Root,"tools","update-sources.json");}}

    public static SourceConfig LoadConfig(){
        try{
            if(File.Exists(ConfigPath)){
                var cfg=json.Deserialize<SourceConfig>(File.ReadAllText(ConfigPath,Encoding.UTF8));
                if(cfg!=null){
                    cfg.manifestUrls=(cfg.manifestUrls??new string[0]).Where(u=>!string.IsNullOrWhiteSpace(u)).Select(u=>u.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if(cfg.manifestUrls.Length==0)cfg.manifestUrls=DefaultManifestUrls.ToArray();
                    cfg.publicKeyXml=cfg.publicKeyXml??"";
                    return cfg;
                }
            }
        }catch{}
        return new SourceConfig{autoCheck=true,manifestUrls=DefaultManifestUrls.ToArray(),publicKeyXml=""};
    }

    public static void SaveConfig(SourceConfig cfg){
        cfg.manifestUrls=(cfg.manifestUrls??new string[0]).Where(u=>!string.IsNullOrWhiteSpace(u)).Select(u=>u.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
        string tmp=ConfigPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,json.Serialize(cfg),new UTF8Encoding(false));
        if(File.Exists(ConfigPath))File.Replace(tmp,ConfigPath,null);else File.Move(tmp,ConfigPath);
    }

    public static bool ValidUrl(string url){
        Uri u;
        if(!Uri.TryCreate(url,UriKind.Absolute,out u))return false;
        if(u.Scheme.Equals("https",StringComparison.OrdinalIgnoreCase))return true;
        if(u.Scheme.Equals("http",StringComparison.OrdinalIgnoreCase)&&(u.Host=="127.0.0.1"||u.Host=="10.126.126.1"))return true;
        return false;
    }

    public static Version ParseVer(string s){
        if(string.IsNullOrWhiteSpace(s))return new Version(0,0,0,0);
        s=s.Trim().TrimStart('v','V');
        int cut=s.IndexOfAny(new[]{'-','+',' '});
        if(cut>0)s=s.Substring(0,cut);
        var parts=s.Split('.');
        int[] nums=new int[4];
        for(int i=0;i<Math.Min(4,parts.Length);i++){int v;if(int.TryParse(parts[i],out v)&&v>=0)nums[i]=v;}
        return new Version(nums[0],nums[1],nums[2],nums[3]);
    }

    public static bool IsNewer(string remoteVersion,string currentVersion){
        return ParseVer(remoteVersion)>ParseVer(currentVersion);
    }

    public static Manifest ParseManifest(string raw,string publicKeyXml){
        var m=json.Deserialize<Manifest>(raw);
        if(m==null||string.IsNullOrWhiteSpace(m.version))throw new InvalidDataException("更新清单缺少版本号。");
        var pkg=m.Target();
        if(pkg==null||string.IsNullOrWhiteSpace(pkg.sha256)||pkg.sha256.Length!=64||pkg.urls==null||pkg.urls.Length==0)
            throw new InvalidDataException("更新清单缺少下载信息或校验哈希。");
        if(pkg.urls.Any(u=>!ValidUrl(u)))throw new InvalidDataException("更新清单包含不安全的下载地址（仅允许 HTTPS 或内网直连）。");
        if(!string.IsNullOrWhiteSpace(publicKeyXml)){
            if(string.IsNullOrWhiteSpace(m.signature))throw new InvalidDataException("更新清单缺少数字签名。");
            string h1=m.universal!=null?m.universal.sha256.ToUpperInvariant():(m.host==null?"":m.host.sha256.ToUpperInvariant());
            string h2=m.universal!=null?"":(m.guest==null?"":m.guest.sha256.ToUpperInvariant());
            string canonical=m.version+"|"+h1+"|"+h2;
            using(var rsa=new RSACryptoServiceProvider()){
                rsa.FromXmlString(publicKeyXml);
                byte[] sig=Convert.FromBase64String(m.signature);
                if(!rsa.VerifyData(Encoding.UTF8.GetBytes(canonical),CryptoConfig.MapNameToOID("SHA256"),sig))
                    throw new InvalidDataException("更新清单签名验证失败，已拒绝应用。");
            }
        }
        return m;
    }

    public static string Sha256File(string path){
        using(var sha=SHA256.Create())using(var s=File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");
    }

    public static Manifest CheckNow(SourceConfig cfg,CancellationToken ct){
        EnsureTls();
        if(cfg==null||cfg.manifestUrls==null||cfg.manifestUrls.Length==0)
            throw new InvalidOperationException("尚未配置更新源地址。请在下方填入你的 GitHub Releases 或镜像站点的 manifest.json 地址。");
        Exception lastErr=null;
        foreach(string url in cfg.manifestUrls){
            ct.ThrowIfCancellationRequested();
            if(!ValidUrl(url)){lastErr=new InvalidDataException("仅支持 HTTPS 更新源："+url);continue;}
            try{
                var req=(HttpWebRequest)WebRequest.Create(url);
                req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.BypassCache);
                if(req.RequestUri.Host=="127.0.0.1"||req.RequestUri.Host=="10.126.126.1")req.Proxy=null;
                req.UserAgent="ACMultiplayerAI/"+AppFiles.Version;
                req.Timeout=6000;req.ReadWriteTimeout=6000;
                req.AllowAutoRedirect=true;
                using(ct.Register(()=>req.Abort()))
                using(var res=(HttpWebResponse)req.GetResponse())
                using(var sr=new StreamReader(res.GetResponseStream(),Encoding.UTF8)){
                    if(res.ResponseUri==null||!ValidUrl(res.ResponseUri.AbsoluteUri))
                        throw new InvalidDataException("更新源重定向到了不安全地址："+(res.ResponseUri==null?"":res.ResponseUri.AbsoluteUri));
                    string raw=sr.ReadToEnd();
                    var m=ParseManifest(raw,cfg.publicKeyXml);
                    m.SourceUrl=url;
                    return m;
                }
            }catch(Exception ex){lastErr=ex;}
        }
        throw new IOException("无法连接更新源（已尝试 "+cfg.manifestUrls.Length+" 个地址）。\n"+(lastErr==null?"":lastErr.Message));
    }

    public static string DownloadVerified(PackageInfo pkg,Action<long,long,string> onProgress,CancellationToken ct,string targetExe=null){
        EnsureTls();
        string dest=string.IsNullOrEmpty(targetExe)?Application.ExecutablePath:targetExe;
        string staged=dest+".new";
        Exception lastErr=null;
        foreach(string url in pkg.urls){
            ct.ThrowIfCancellationRequested();
            if(!ValidUrl(url))continue;
            try{
                if(File.Exists(staged))File.Delete(staged);
                var req=(HttpWebRequest)WebRequest.Create(url);
                req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.BypassCache);
                if(req.RequestUri.Host=="127.0.0.1"||req.RequestUri.Host=="10.126.126.1")req.Proxy=null;
                req.UserAgent="ACMultiplayerAI/"+AppFiles.Version;
                req.Timeout=8000;req.ReadWriteTimeout=15000;req.AllowAutoRedirect=true;
                using(ct.Register(()=>req.Abort()))
                using(var res=(HttpWebResponse)req.GetResponse())
                using(var net=res.GetResponseStream())
                using(var fs=new FileStream(staged,FileMode.Create,FileAccess.Write,FileShare.None)){
                    if(res.ResponseUri==null||!ValidUrl(res.ResponseUri.AbsoluteUri))
                        throw new InvalidDataException("下载源重定向到了不安全地址。");
                    long total=res.ContentLength>0?res.ContentLength:pkg.size;
                    long got=0;
                    var buf=new byte[32768];
                    int read;
                    while((read=net.Read(buf,0,buf.Length))>0){
                        ct.ThrowIfCancellationRequested();
                        fs.Write(buf,0,read);
                        got+=read;
                        if(onProgress!=null)onProgress(got,total,url);
                    }
                    fs.Flush(true);
                }
                if(pkg.size>0&&new FileInfo(staged).Length!=pkg.size)
                    throw new IOException("下载文件大小与清单不符，已放弃此源。");
                using(var check=File.OpenRead(staged)){
                    if(check.Length<4096||check.ReadByte()!='M'||check.ReadByte()!='Z')
                        throw new IOException("下载的文件不是有效的 Windows 程序。");
                    check.Seek(0x3C,SeekOrigin.Begin);
                    var peOffBuf=new byte[4];
                    if(check.Read(peOffBuf,0,4)!=4)throw new IOException("下载的程序头损坏。");
                    int peOff=BitConverter.ToInt32(peOffBuf,0);
                    if(peOff<0x40||peOff+4>check.Length)throw new IOException("下载的 PE 头偏移无效。");
                    check.Seek(peOff,SeekOrigin.Begin);
                    var peSig=new byte[4];
                    if(check.Read(peSig,0,4)!=4||peSig[0]!='P'||peSig[1]!='E'||peSig[2]!=0||peSig[3]!=0)
                        throw new IOException("下载的文件不是有效的 Windows PE 可执行程序。");
                }
                string hash=Sha256File(staged);
                if(!string.Equals(hash,pkg.sha256,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("SHA-256 校验失败，已自动丢弃下载文件。");
                return staged;
            }catch(Exception ex){
                lastErr=ex;
                try{if(File.Exists(staged))File.Delete(staged);}catch{}
            }
        }
        throw new IOException("所有下载源均失败。"+(lastErr==null?"":"\n"+lastErr.Message));
    }

    public static void ReplaceAndRestart(string stagedExe){
        string current=Application.ExecutablePath;
        string backup=current+".old";
        if(!File.Exists(stagedExe))throw new FileNotFoundException("更新临时文件不存在。");
        try{if(File.Exists(backup))File.Delete(backup);}catch{}
        File.Move(current,backup);
        try{
            File.Move(stagedExe,current);
        }catch{
            try{if(!File.Exists(current)&&File.Exists(backup))File.Move(backup,current);}catch{}
            throw;
        }
        int pid=Process.GetCurrentProcess().Id;
        Process.Start(new ProcessStartInfo(current,"--updated-from="+pid){
            WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory,UseShellExecute=false
        });
    }

    public static void CleanupOldBinary(){
        try{
            string old=Application.ExecutablePath+".old";
            if(File.Exists(old))File.Delete(old);
            string staged=Application.ExecutablePath+".new";
            if(File.Exists(staged))File.Delete(staged);
        }catch{}
    }

    internal static void OpenDialog(Form owner,bool roomActive,Action<Manifest> onFound,Action requestQuitForUpdate){
        using(var dlg=new UpdateDialog(roomActive,onFound,requestQuitForUpdate))
            dlg.ShowDialog(owner);
    }
}

internal sealed class ProgressBarDark:Control {
    double ratio;
    public double Ratio{get{return ratio;}set{double v=Math.Max(0,Math.Min(1,value));if(Math.Abs(v-ratio)>0.001){ratio=v;Invalidate();}}}
    public ProgressBarDark(){DoubleBuffered=true;ResizeRedraw=true;TabStop=false;}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(Parent==null?Theme.Card:Parent.BackColor);
        if(Width<8||Height<4)return;
        Theme.Surface(g,new RectangleF(0.5f,0.5f,Width-1.5f,Height-1.5f),Theme.Inset,Theme.CardEdge,Height/2f);
        int fillW=(int)Math.Round((Width-2)*ratio);
        if(fillW>4)Theme.Surface(g,new RectangleF(1,1,fillW,Height-2),Theme.Accent,Color.Transparent,(Height-2)/2f);
    }
}

internal sealed class UpdateDialog:Form {
    Label verLabel,statusLabel,notesLabel,progressLabel,iconBadge;
    ProgressBarDark bar;
    Panel srcCard;
    TextBox urlsBox;
    DarkCheck autoCheck;
    Button checkBtn,applyBtn,saveSrcBtn,closeBtn,advBtn;
    CancellationTokenSource cts;
    Updater.Manifest latest;
    readonly bool roomActive;
    readonly Action<Updater.Manifest> onFound;
    readonly Action requestQuitForUpdate;
    bool expanded;

    internal UpdateDialog(bool active,Action<Updater.Manifest> foundCallback,Action quitCallback){
        roomActive=active;onFound=foundCallback;requestQuitForUpdate=quitCallback;
        var cfg=Updater.LoadConfig();
        SuspendLayout();
        LocalAppearance.Window(this,"检查更新",new Size(560,342));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},24,20,4,24);
        Theme.LabelAt(this,"在线更新",36,12,180,38,16,true,Theme.Text);
        verLabel=Theme.LabelAt(this,"v"+AppFiles.Version+"  ·  双端通用版",224,18,312,26,9.5f,false,Theme.Dim);
        verLabel.TextAlign=ContentAlignment.MiddleRight;

        var infoCard=Theme.PanelAt(this,24,62,512,196);
        iconBadge=Theme.LabelAt(infoCard,"\uE895",16,16,38,38,18,false,Theme.Hot);
        iconBadge.Font=Theme.Icons(18);iconBadge.TextAlign=ContentAlignment.MiddleCenter;
        statusLabel=Theme.LabelAt(infoCard,"正在检查 GitHub 最新版本…",62,14,434,36,11.5f,true,Theme.Text);
        notesLabel=Theme.LabelAt(infoCard,"仅下载约 0.6 MB 主程序，自动保留所有赛道、组别预设与私人配对。",62,54,434,76,9.2f,false,Theme.Dim);
        notesLabel.TextAlign=ContentAlignment.TopLeft;
        bar=Theme.Add(infoCard,new ProgressBarDark(),18,142,476,10);
        progressLabel=Theme.LabelAt(infoCard,"更新源：GitHub Releases（MaxQ-42/AC-Multiplayer-AI）",18,158,476,26,8.6f,false,Theme.Muted);

        // Collapsible advanced source panel (hidden by default for clean UX)
        srcCard=Theme.PanelAt(this,24,270,512,172);
        srcCard.Visible=false;
        Theme.LabelAt(srcCard,"高级：更新源地址（每行一个 manifest.json HTTPS 链接）",14,10,484,22,9f,true,Theme.Dim);
        urlsBox=Theme.Add(srcCard,new TextBox{
            Multiline=true,ScrollBars=ScrollBars.Vertical,BackColor=Theme.Inset,ForeColor=Theme.Text,
            BorderStyle=BorderStyle.FixedSingle,Font=Theme.Face(9f),
            Text=string.Join("\r\n",cfg.manifestUrls)
        },14,36,484,78);
        DarkScroll.Attach(urlsBox);
        autoCheck=Theme.Add(srcCard,new DarkCheck{Text="启动时后台自动检查",Font=Theme.Face(9.2f),ForeColor=Theme.Text,Checked=cfg.autoCheck,Cursor=Cursors.Hand},14,124,200,34);
        var openRepo=Theme.Btn(srcCard,"打开 GitHub",290,124,108,34,()=>{
            try{Process.Start(new ProcessStartInfo("https://github.com/MaxQ-42/AC-Multiplayer-AI/releases"){UseShellExecute=true});}catch{}
        },false);((DarkButton)openRepo).Subtle=true;openRepo.Font=Theme.Face(8.8f);
        saveSrcBtn=Theme.Btn(srcCard,"保存源",406,124,92,34,SaveSources,false);((DarkButton)saveSrcBtn).Subtle=true;saveSrcBtn.Font=Theme.Face(8.8f);

        checkBtn=Theme.Btn(this,"重新检查",24,276,108,42,StartCheck,false);((DarkButton)checkBtn).Subtle=true;
        advBtn=Theme.Btn(this,"⚙ 更新源",140,276,94,42,ToggleAdvanced,false);((DarkButton)advBtn).Subtle=true;advBtn.Font=Theme.Face(9f);
        closeBtn=Theme.Btn(this,"关闭",266,276,88,42,()=>Close(),false);((DarkButton)closeBtn).Subtle=true;
        applyBtn=Theme.Btn(this,"一键更新并重启",364,276,172,42,StartApply,true);
        applyBtn.Enabled=false;
        CancelButton=closeBtn;
        Shown+=(o,e)=>StartCheck();
        FormClosing+=(o,e)=>{if(cts!=null){cts.Cancel();cts.Dispose();cts=null;}};
        ResumeLayout(true);
    }

    void ToggleAdvanced(){
        expanded=!expanded;
        srcCard.Visible=expanded;
        int y=expanded?454:276;
        checkBtn.Top=advBtn.Top=closeBtn.Top=applyBtn.Top=y;
        ClientSize=new Size(560,expanded?518:342);
    }

    Updater.SourceConfig CurrentFormConfig(){
        var cfg=Updater.LoadConfig();
        cfg.autoCheck=autoCheck.Checked;
        cfg.manifestUrls=urlsBox.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
            .Select(s=>s.Trim()).Where(s=>s.Length>0).ToArray();
        return cfg;
    }

    void SaveSources(){
        var cfg=CurrentFormConfig();
        foreach(string u in cfg.manifestUrls)if(!Updater.ValidUrl(u)){
            MessageBox.Show(this,"地址格式无效（仅允许 HTTPS 链接）：\n"+u,"更新源配置",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return;
        }
        Updater.SaveConfig(cfg);
        progressLabel.Text="已保存 "+cfg.manifestUrls.Length+" 个更新源。";
    }

    async void StartCheck(){
        if(AppFiles.PreviewMode){
            iconBadge.Text="\uE73E";iconBadge.ForeColor=Theme.Online;
            statusLabel.Text="当前已是最新版本（v"+AppFiles.Version+"）";
            notesLabel.Text="已接入 GitHub Releases 自动更新源，后续升级仅需约 0.6 MB。";
            return;
        }
        if(expanded)SaveSources();
        var cfg=CurrentFormConfig();
        if(cts!=null)cts.Cancel();
        cts=new CancellationTokenSource();
        var token=cts.Token;
        checkBtn.Enabled=applyBtn.Enabled=false;
        bar.Ratio=0;
        iconBadge.Text="\uE895";iconBadge.ForeColor=Theme.Dim;
        statusLabel.Text="正在检查最新版本…";
        notesLabel.Text="";
        try{
            var m=await Task.Run(()=>Updater.CheckNow(cfg,token),token);
            if(IsDisposed)return;
            latest=m;
            var pkg=m.Target();
            string sizeStr=pkg.size>0?(pkg.size/1048576.0).ToString("0.00")+" MB":"未知大小";
            if(Updater.IsNewer(m.version,AppFiles.Version)){
                iconBadge.Text="\uE896";iconBadge.ForeColor=Theme.Hot;
                statusLabel.Text="发现新版本 v"+m.version+"（"+sizeStr+"）";
                notesLabel.Text=(string.IsNullOrWhiteSpace(m.publishedAt)?"":m.publishedAt+"  ·  ")+(string.IsNullOrWhiteSpace(m.notes)?"包含界面与功能改进。":m.notes);
                progressLabel.Text="来源：GitHub Releases · 安全校验已就绪";
                applyBtn.Enabled=true;
                if(onFound!=null)onFound(m);
            }else{
                iconBadge.Text="\uE73E";iconBadge.ForeColor=Theme.Online;
                statusLabel.Text="当前已是最新版本（v"+AppFiles.Version+"）";
                notesLabel.Text=string.IsNullOrWhiteSpace(m.notes)?"远程最新版本：v"+m.version:m.notes;
                progressLabel.Text="校验完成 · 来源：GitHub Releases";
            }
        }catch(OperationCanceledException){}
        catch(Exception ex){
            if(!IsDisposed){
                iconBadge.Text="\uE7BA";iconBadge.ForeColor=Color.FromArgb(245,193,123);
                statusLabel.Text="暂时无法连接更新源";
                notesLabel.Text=ex.Message;
            }
        }finally{if(!IsDisposed)checkBtn.Enabled=true;}
    }

    async void StartApply(){
        if(latest==null)return;
        if(roomActive){
            MessageBox.Show(this,"当前正在联机或开房中，请先关闭房间/断开连接后再应用更新。","在线更新",MessageBoxButtons.OK,MessageBoxIcon.Information);
            return;
        }
        var pkg=latest.Target();
        if(cts!=null)cts.Cancel();
        cts=new CancellationTokenSource();
        var token=cts.Token;
        checkBtn.Enabled=applyBtn.Enabled=saveSrcBtn.Enabled=false;
        statusLabel.Text="正在下载 "+latest.version+" 并进行 SHA-256 安全校验…";
        bar.Ratio=0.05;
        try{
            string staged=await Task.Run(()=>Updater.DownloadVerified(pkg,(got,total,src)=>{
                if(IsDisposed)return;
                BeginInvoke((Action)(()=>{
                    if(IsDisposed)return;
                    bar.Ratio=total>0?(double)got/total:0.5;
                    progressLabel.Text="已下载 "+(got/1024.0).ToString("0")+" KB"+(total>0?" / "+(total/1024.0).ToString("0")+" KB":"")+"  ·  "+src;
                }));
            },token),token);
            if(IsDisposed)return;
            bar.Ratio=1.0;
            statusLabel.Text="校验通过，正在替换程序并重启…";
            Updater.ReplaceAndRestart(staged);
            DialogResult=DialogResult.OK;
            Close();
            if(requestQuitForUpdate!=null)requestQuitForUpdate();
        }catch(OperationCanceledException){}
        catch(Exception ex){
            if(!IsDisposed){
                statusLabel.Text="下载或校验失败";
                notesLabel.Text=ex.Message;
                checkBtn.Enabled=applyBtn.Enabled=saveSrcBtn.Enabled=true;
            }
        }
    }
}
