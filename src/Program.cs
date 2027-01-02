using System;
using System.IO;
using System.IO.Compression;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly:AssemblyTitle("神力科莎多人AI联机")]
[assembly:AssemblyProduct("神力科莎多人AI联机")]
[assembly:AssemblyVersion("6.7.7.1")]
[assembly:AssemblyFileVersion("6.7.7.1")]
internal static class AppFiles {
    internal const string Name="神力科莎多人AI联机";
    internal const string Version="6.7.7.1";
    internal static bool PreviewMode{get;set;}
#if QA && CLIENTPACK
    public static readonly bool HostPackage=false;
#else
    public static readonly bool HostPackage=true;
#endif
    internal static readonly string Root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,HostPackage?"联机数据":"车手数据");
    internal static Stream Resource(string id){
        var asm=typeof(Program).Assembly;
        var stream=asm.GetManifestResourceStream(id);
        return stream??(id=="payload"?asm.GetManifestResourceStream("bundle.zip"):null);
    }
    internal static void Verify(string dir){
        string[] files={"tools/pair.txt","tools/cars.txt","tools/easytier-core.exe","tools/easytier-cli.exe","tools/nodes.txt","tools/tcr-checks.txt","tools/lmp2-checks.txt","tools/tracks.txt"};
        if(HostPackage)files=files.Concat(new[]{"engine/AssettoServer.exe","房主手动挡.cmpreset"}).ToArray();
        foreach(var f in files)if(!File.Exists(Path.Combine(dir,f)))throw new IOException("数据缺失 "+f+"。请重新运行私发的安装包修复。");
    }
    internal static void ExportGuest(IWin32Window win){Setup.Export(win);}
    internal static void Shortcut(IWin32Window win){
        var path=Setup.Shortcut(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Application.ExecutablePath,null);
        MessageBox.Show(win,"桌面快捷方式已就绪。\r\n"+path,Name);
    }
    internal static bool Welcome;

}
static class Program {
    [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int cmd);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [STAThread]static int Main(string[] args){
        if(args.Length==1&&args[0]=="--watch-loose-car")return RacePackage.MonitorGame();
        bool test=args.Contains("--pair-test"),prepare=args.Contains("--prepare"),qa=args.Contains("--preview");
        try{
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.AddMessageFilter(new WheelRouter());
#if QA
            if(args.Contains("--ui-test")){AppFiles.PreviewMode=true;using(var win=new Dashboard(true)){win.UiTest();}return File.Exists(Path.Combine(AppFiles.Root,"ui-pass.txt"))?0:1;}
            if(test){
                AppFiles.PreviewMode=true;
                using(var r=new Race(AppFiles.HostPackage&&!args.Contains("--driver"),(args.FirstOrDefault(s=>s.StartsWith("--venue="))??"--venue=nls").Substring(8),args.Contains("--pick"),true,true)){
                    r.Start();int code=r.Work.Result;r.Finish().GetAwaiter().GetResult();return code;
                }
            }
            if(qa){AppFiles.PreviewMode=true;using(var win=new Dashboard(true)){win.Preview();}return 0;}
#endif
            var prevArg=args.FirstOrDefault(s=>s.StartsWith("--updated-from=",StringComparison.Ordinal));
            if(prevArg!=null){
                int oldPid;
                if(int.TryParse(prevArg.Substring(15),out oldPid)){
                    try{using(var p=System.Diagnostics.Process.GetProcessById(oldPid))p.WaitForExit(5000);}catch{}
                }
            }
            if(!Setup.CheckWindows())return 1;
            if(prepare){Setup.PrepareHere();return 0;}
            if(!Setup.IsInstalled())return Setup.Run();
            AppFiles.Welcome=args.Contains("--welcome");
            bool created;
            using(var mutex=new Mutex(true,@"Local\AC_MultiplayerAI_Universal"+(AppFiles.HostPackage?"_Host":"_Guest"),out created)){
                if(!created){
                    using(var self=System.Diagnostics.Process.GetCurrentProcess()){
                        foreach(var proc in System.Diagnostics.Process.GetProcessesByName(self.ProcessName))using(proc){
                            if(proc.Id==self.Id||proc.MainWindowHandle==IntPtr.Zero)continue;
                            if(proc.MainModule.FileName!=Application.ExecutablePath)continue;
                            if(IsIconic(proc.MainWindowHandle))ShowWindow(proc.MainWindowHandle,9);
                            SetForegroundWindow(proc.MainWindowHandle);return 0;
                        }
                    }
                    if(!prepare)MessageBox.Show("同一端已在运行中，请返回已打开的联机窗口。",AppFiles.Name);
                    return 1;
                }
                // Overlap the existing read-only vehicle catalogue scan with startup checks.
                // AllCars serializes its single cache publication with Refresh.
                if(AppFiles.HostPackage&&!prepare&&!qa&&!test)
                    System.Threading.Tasks.Task.Run(()=>{try{ModCatalog.AllCars();}catch{ /* normal UI path retries */ }});
                try{Setup.VerifyFast();Updater.CleanupOldBinary();ProfileSync.SyncOnStart(Path.Combine(AppFiles.Root,"profiles"));}
                catch(Exception ex){
                    MessageBox.Show("联机组件未通过检查。请重新运行朋友发来的安装包修复，个人设置会保留。\r\n"+ex.Message,AppFiles.Name,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return 2;
                }
                if(!ControlRoom.Game){RacePackage.Recover();RaceView.End();}
                try{Application.Run(new Dashboard(false));}finally{RaceView.End();}return 0;
            }
        }catch(Exception e){
            if(test||prepare||qa||args.Contains("--ui-test"))File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"验证失败.txt"),e.ToString());
            else MessageBox.Show(e.Message,AppFiles.Name,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 2;
        }
    }
}
