using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;

internal sealed class ContentMonitor:IDisposable {
    readonly List<FileSystemWatcher> watchers=new List<FileSystemWatcher>();
    long changed; int serial;
    public int Revision{get{return Volatile.Read(ref serial);}}
    public bool Quiet{get{return DateTime.UtcNow.Ticks-Interlocked.Read(ref changed)>TimeSpan.TicksPerSecond*3;}}
    public void Touch(){
        Interlocked.Exchange(ref changed,DateTime.UtcNow.Ticks);
        Interlocked.Increment(ref serial);
    }
    public ContentMonitor(string ac){
        foreach(string kind in new[]{"cars","tracks"}){
            string dir=Path.Combine(ac,"content",kind);
            if(!Directory.Exists(dir))continue;
            var fs=new FileSystemWatcher(dir){IncludeSubdirectories=true,InternalBufferSize=32768,
                NotifyFilter=NotifyFilters.DirectoryName|NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size};
            fs.Created+=OnChange;fs.Deleted+=OnChange;fs.Changed+=OnChange;fs.Renamed+=OnChange;
            fs.Error+=(s,e)=>Touch();
            watchers.Add(fs);fs.EnableRaisingEvents=true;
        }
    }
    void OnChange(object sender,FileSystemEventArgs e){
        string ext=Path.GetExtension(e.Name??"").ToLowerInvariant();
        if(e.ChangeType!=WatcherChangeTypes.Changed||ext==".json"||ext==".ini"||ext==".ai"||ext==".acd"||ext==".kn5"||ext==".jpg"||ext==".png"||ext==".dds")Touch();
    }
    public void Dispose(){foreach(var w in watchers)w.Dispose();}
}

partial class Dashboard {
    Label zoneCaption;
    string lastZone;
    ContentMonitor observer;
    int lastScan;
    bool rebuilding;
    void UpdateClockCaption(){
        if(zoneCaption==null||settings==null)return;
        string id=settings.trackKey+"|"+settings["Zone"];
        if(lastZone==id)return;
        lastZone=id;
        try{
            var location=TrackClock.Resolve(Visibility.GameDir(),settings.Course,settings["Zone"]);
            zoneCaption.Text="赛道时区  ·  "+location.Zone+"  /  "+location.Source;
            zoneCaption.ForeColor=Theme.Text;
        }catch{
            zoneCaption.Text="赛道时区  ·  缺少地理信息，请手动选择";
            zoneCaption.ForeColor=Theme.Hot;
        }
    }
    void WatchLibrary(object sender,EventArgs e){
        if(preview||!full)return;
        try{
            string ac=Visibility.GameDir();
            if(string.IsNullOrWhiteSpace(ac))return;
            observer=new ContentMonitor(ac);
            var t=new System.Windows.Forms.Timer{Interval=1200};
            t.Tick+=(o,args)=>{
                if(observer.Revision==lastScan||!observer.Quiet||active||pending||closing||rebuilding||busy||
                   !Enabled||WindowState==FormWindowState.Minimized||OwnedForms.Length>0||Form.ActiveForm!=this)return;
                RefreshLibrary(false);
            };
            Disposed+=(o,args)=>{t.Dispose();observer.Dispose();};t.Start();
        }catch{Notify("未能启动模组监测。安装后可在设置与分享中点「刷新模组」。");}
    }
    async void RefreshLibrary(bool manual){
        if(rebuilding||closing)return;
        if(active||pending){if(observer!=null)observer.Touch();Notify("当前比赛保留原车阵，断开后刷新模组。");return;}
        int revision=observer==null?0:observer.Revision;
        rebuilding=true;
        try{
            string key=settings.trackKey;
            if(manual)Notify("正在检查车辆、涂装和赛道…");
            ModCatalog.Refresh();
            await Task.Run(()=>{int count=TrackData.All.Count+Garage.All.Count;});
            if(IsDisposed||closing||pending||active)return;
            if(!manual&&observer!=null&&observer.Revision!=revision)return;
            lastScan=revision;loadedTrack=null;lastZone=null;
            if(TrackData.Find(key)==null){Notify("原赛道已移除或安装未完成，请重新选择赛道。");return;}
            RefreshForm();
            Notify("模组已刷新  ·  "+Garage.All.Count+" 辆车  /  "+TrackData.All.Count+" 个布局  /  涂装已同步");
        }catch(Exception){
            lastScan=revision;
            if(!IsDisposed&&!closing)Notify("模组可能还在安装中，请完成后点「刷新模组」重试。");
        }finally{rebuilding=false;}
    }
}
