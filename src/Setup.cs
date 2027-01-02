using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Reflection;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Text.RegularExpressions;

internal static class Setup {
    internal static string VersionText {get{return AppFiles.Version;}}
    internal static string FileName {get{return AppFiles.Name+".exe";}}
    internal static string Distribution {get{return AppFiles.Name+"-双端一键安装-"+VersionText+".exe";}}
    internal const string NetPage="https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48";
    static string ResourceText(string token){
        using(var src=AppFiles.Resource(token)){
            if(src==null)throw new InvalidDataException("安装包缺少组件。请让朋友从「设置与分享」重新导出。");
            using(var r=new StreamReader(src,Encoding.UTF8))return r.ReadToEnd().Trim();
        }
    }
    internal static string Hash(Stream input){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(input)).Replace("-","");}
    internal static string HashFile(string file){using(var f=File.OpenRead(file))return Hash(f);}
    static string Channel {get{return ResourceText("package").Split('|')[0];}}
    static string BasePath {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ACRace",Channel);}}
    internal static bool FrameworkOK(){
        try{return Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full","Release",0))>=528040;}catch{return false;}
    }
    internal static bool CheckWindows(){
        if(!Environment.Is64BitOperatingSystem){MessageBox.Show("需要 64 位 Windows 才能开房。",AppFiles.Name);return false;}
        if(FrameworkOK())return true;
        if(MessageBox.Show("需要 Microsoft .NET Framework 4.8 运行时。请安装并按系统提示重启，然后再双击本文件。\r\n\r\n现在打开微软官方下载页吗？",AppFiles.Name,MessageBoxButtons.YesNo,MessageBoxIcon.Information)==DialogResult.Yes)
            Process.Start(new ProcessStartInfo(NetPage){UseShellExecute=true});
        return false;
    }
    internal static void SafeFolder(string path){
        if(Directory.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("安装位置存在目录链接，未改写该目录。请检查安装路径。");
    }
    internal static string Inside(string parent,string relative){
        var path=Path.GetFullPath(Path.Combine(parent,relative.Replace('/',Path.DirectorySeparatorChar)));
        if(relative.Contains(":")||relative.Contains("..")||Path.IsPathRooted(relative)||!path.StartsWith(Path.GetFullPath(parent).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("文件清单路径无效。请重新获取安装包。");
        return path;
    }
    internal static void AtomicText(string file,string value){
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".new";
        File.WriteAllText(tmp,value,new UTF8Encoding(false));
        if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
    }
    static void CheckManifest(string data,bool all){
        foreach(string line in ResourceText("manifest").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
            string[] x=line.Split('|');
            if(!all&&!(x[0].StartsWith("tools/")||x[0]=="engine/AssettoServer.exe"))continue;
            string f=Inside(data,x[0]);
            if(!File.Exists(f)||HashFile(f)!=x[1])throw new IOException("组件缺失或已改变  "+Path.GetFileName(f)+"。请重新运行原安装包修复。");
        }
    }
    static void Extract(string data,Action<int,string> report){
        SafeFolder(data);
        using(var src=AppFiles.Resource("payload")){
            if(src==null||Hash(src)!=ResourceText("package").Split('|')[1])throw new InvalidDataException("安装文件校验失败，请重新接收完整的安装包。");
            src.Position=0;
            using(var zip=new ZipArchive(src,ZipArchiveMode.Read)){
                int i=0;
                foreach(var e in zip.Entries){
                    var dest=Inside(data,e.FullName);
                    if(e.Name=="")continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using(var r=e.Open())using(var w=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None))r.CopyTo(w);
                    if(++i%20==0)report(19+40*i/zip.Entries.Count,"安装房间服务、联机工具和赛事预设");
                }
            }
        }
        report(60,"校验组件和配对配置");
        CheckManifest(data,true);AppFiles.Verify(data);
        File.WriteAllText(Path.Combine(data,"v5.ready"),VersionText);
    }
    static bool Same(string a,string b){return string.Equals(Path.GetFullPath(a).TrimEnd('\\'),Path.GetFullPath(b).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);}
    static string Active(string root){
        string pointer=Path.Combine(root,"current.txt");
        if(!File.Exists(pointer))return null;
        var d=File.ReadAllText(pointer).Trim();
        if(!Regex.IsMatch(d,@"^v[0-9.]+-[0-9a-f]{10}$"))throw new IOException("安装记录不可读，请检查 "+pointer+"。原安装未变更。");
        var dir=Inside(root,d);SafeFolder(dir);
        if(!Directory.Exists(dir))return null;
        var marker=Path.Combine(dir,"installed.id");
        if(File.Exists(marker)&&File.ReadAllText(marker).Trim()!=Channel)throw new IOException("安装渠道不同，请重新接收同一套配对包。");
        return dir;
    }
    static bool SameRelease(string old){
        if(old==null)return false;
        SafeFolder(Path.Combine(old,"联机数据"));
        var exe=Path.Combine(old,FileName);
        if(!File.Exists(exe))return false;
        var info=FileVersionInfo.GetVersionInfo(exe);
        Version prev;
        if(Version.TryParse(info.FileVersion,out prev)&&prev>typeof(Program).Assembly.GetName().Version)
            throw new IOException("电脑中已有更新的版本。请使用桌面快捷方式，或让朋友导出最新版。");
        return File.Exists(Path.Combine(old,"installed.id"))&&HashFile(exe)==HashFile(typeof(Program).Assembly.Location);
    }
    internal static void Migrate(string from,string data){
        if(string.IsNullOrEmpty(from)||!Directory.Exists(from))return;
        SafeFolder(from);SafeFolder(Path.Combine(from,"profiles"));
        // Only personal preferences move. Never import peer credentials, executable tools, logs or Steam identities.
        var files=new List<string>{"window-53.txt","比赛设置.ini","房主手动挡.cmpreset","profiles/last-group.txt","profiles/last-page.txt","profiles/custom-groups.json","profiles/free.json","profiles/f3_2026.json","profiles/f1_2027.json","tools/update-sources.json","preferences.txt"};
        files.AddRange(KunosStreetPacks.Packs.Select(p=>"profiles/"+p.Id+".json"));
        files.Add("profiles/"+DihaoPack.Id+".json");
        files.AddRange(RaceSettings.ids.Select(id=>"profiles/"+id+".json"));
        string oldProfiles=Path.Combine(from,"profiles");
        if(Directory.Exists(oldProfiles)){
            foreach(string p in Directory.GetFiles(oldProfiles,"custom_*.json")){
                string name=Path.GetFileName(p);
                if(Regex.IsMatch(name,@"^custom_[a-z0-9_]{2,32}\.json$"))files.Add("profiles/"+name);
            }
        }
        foreach(var f in files.Distinct(StringComparer.OrdinalIgnoreCase)){
            var src=Inside(from,f);var dst=Inside(data,f);
            long cap=string.Equals(f,"profiles/custom-groups.json",StringComparison.OrdinalIgnoreCase)?524288L:65536L;
            if(!File.Exists(src)||new FileInfo(src).Length>cap||(File.GetAttributes(src)&FileAttributes.ReparsePoint)!=0)continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            File.Copy(src,dst,true);
            if(HashFile(src)!=HashFile(dst))throw new IOException("设置迁移失败，上一个版本仍可使用。");
        }
    }
    static string OldShortcut(string desktop,string root){
        string file=Path.Combine(desktop,AppFiles.Name+".lnk");
        if(!File.Exists(file))return null;
        try{
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            string target=shell.CreateShortcut(file).TargetPath;
            if(Path.GetFileName(target)!=FileName)return null;
            var folder=Path.GetDirectoryName(target);var data=Path.Combine(folder,"联机数据");
            string pair=Path.Combine(data,"tools","pair.txt");
            if(File.Exists(pair)&&File.Exists(Path.Combine(data,"v5.ready"))&&HashFile(pair).StartsWith(Channel,StringComparison.Ordinal))
                return folder;
        }catch{}
        return null;
    }
    internal static string Shortcut(string desktop,string exe,string previous){
        if(string.IsNullOrWhiteSpace(desktop)||!Directory.Exists(desktop))throw new IOException("未找到可写的桌面文件夹。");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        for(int n=0;n<15;n++){
            string name=AppFiles.Name+(n==0?"":n==1?" · 联机版":" · 联机版 "+n);
            string file=Path.Combine(desktop,name+".lnk");
            if(File.Exists(file)){
                if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)continue;
                string target=shell.CreateShortcut(file).TargetPath;
                if(string.IsNullOrEmpty(target)||(!Same(target,exe)&&(previous==null||!Same(target,Path.Combine(previous,FileName)))))continue;
            }
            string temp=Path.Combine(desktop,".ACRace-"+Guid.NewGuid().ToString("N")+".lnk");
            dynamic l=shell.CreateShortcut(temp);
            l.TargetPath=exe;l.Arguments="";l.WorkingDirectory=Path.GetDirectoryName(exe);
            l.Description=AppFiles.Name+" "+VersionText+"   ·   开房和加入朋友";l.IconLocation=exe+",0";l.Save();
            if(!Same(shell.CreateShortcut(temp).TargetPath,exe))throw new IOException("桌面快捷方式创建失败。");
            if(File.Exists(file)){
                var bak=Path.Combine(Path.GetDirectoryName(exe),"previous.lnk");
                if(!File.Exists(bak))File.Copy(file,bak);
                File.Replace(temp,file,null);
            }else File.Move(temp,file);
            return file;
        }
        throw new IOException("桌面上存在多个同名入口。请在联机程序的「设置与分享」中重新创建。");
    }
    static bool Healthy(string path){
        try{SafeFolder(path);AppFiles.Verify(path);CheckManifest(path,true);return File.Exists(Path.Combine(path,"v5.ready"));}
        catch(IOException){return false;}
    }
    internal static string Stage(string root,string desktop,Action<int,string> report){
        SafeFolder(Path.GetDirectoryName(root));SafeFolder(root);
        Directory.CreateDirectory(root);
        report(4,"检查当前版本和可用磁盘空间");
        string old=Active(root);
        string previous=old??OldShortcut(desktop,root);
        string target=null;
        if(old!=null&&SameRelease(old)&&Healthy(Path.Combine(old,"联机数据"))){
            target=old;
            report(65,"已是当前版本，正在检查联机数据");
        }
        if(target==null){
            var drive=new DriveInfo(Path.GetPathRoot(root));
            if(drive.AvailableFreeSpace<950L*1024*1024)throw new IOException("安装位置剩余空间不足，请至少留出 950 MB 后重试。");
            string key="v"+typeof(Program).Assembly.GetName().Version+"-"+Guid.NewGuid().ToString("N").Substring(0,10);
            target=Inside(root,key);
            var staging=target+".stage";if(Directory.Exists(staging)||Directory.Exists(target))throw new IOException("安装路径冲突，请重试。");
            Directory.CreateDirectory(staging);
            string binary=Path.Combine(staging,FileName),data=Path.Combine(staging,"联机数据");
            report(9,"复制双端程序");
            File.Copy(typeof(Program).Assembly.Location,binary);
            if(HashFile(binary)!=HashFile(typeof(Program).Assembly.Location))throw new IOException("程序复制校验失败。请检查磁盘空间并重试。");
            report(17,"验证安装包");
            Extract(data,report);
            if(previous!=null)Migrate(Path.Combine(previous,"联机数据"),data);
            File.WriteAllText(Path.Combine(staging,"installed.id"),Channel);
            Directory.Move(staging,target);
        }
        var installed=Path.Combine(target,"联机数据");
        // Keep the garage usable when offline. The health dialog offers retry,
        // and Race.Begin performs a mandatory preflight before launching either tool.
        try{
            NetworkRuntime.Ensure(installed,msg=>report(67,msg),null,
                previous==null?null:Path.Combine(previous,"联机数据"));
        }catch(IOException){report(68,"联机组件待修复，请查看安装后的联机检查");}
         catch(UnauthorizedAccessException){report(68,"请检查联机目录的写入权限");}
        report(70,"匹配本机 AC 的车辆和赛道");
        try{LocalContent.Sync(installed,Visibility.GameDir(),null,null,true,(i)=>report(70+i/5,"核对本机车辆和赛道   "+i+"%"));}
        catch(Exception e){File.WriteAllText(Path.Combine(installed,"同步提示.txt"),e.Message);}
        report(93,"保存安装记录");
        string result=Path.Combine(target,FileName);
        AtomicText(Path.Combine(root,"current.txt"),Path.GetFileName(target));
        return result;
    }
    internal static bool HasPayload{get{using(var s=AppFiles.Resource("payload"))return s!=null;}}
    internal static bool IsInstalled(){
        var folder=AppDomain.CurrentDomain.BaseDirectory;
        var marker=Path.Combine(folder,"installed.id");
        if(!HasPayload){
            return File.Exists(Path.Combine(AppFiles.Root,"v5.ready"));
        }
        return Path.GetFileName(typeof(Program).Assembly.Location)==FileName&&File.Exists(marker)&&File.ReadAllText(marker).Trim()==Channel;
    }
    internal static void PrepareHere(){
        var root=AppFiles.Root;
        if(Directory.Exists(root)){
            if(!IsInstalled())throw new IOException("该文件夹已有联机数据，请在新的空文件夹中准备。");AppFiles.Verify(root);NetworkRuntime.Ensure(root,msg=>{});return;
        }
        var stage=root+"."+Guid.NewGuid().ToString("N")+".stage";
        Extract(stage,(i,msg)=>{});
        NetworkRuntime.Ensure(stage,msg=>{});
        LocalContent.Sync(stage,Visibility.GameDir(),null,null,true,null);
        Directory.Move(stage,root);
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"installed.id"),Channel);
    }
    internal static int Run(){
        if(!HasPayload){
            MessageBox.Show("当前程序为轻量在线更新壳（~0.6 MB），仅用于覆盖已安装的双端程序目录，不包含首次安装所需的联机组件与私人配对文件。\r\n\r\n首次安装请双击朋友私发的完整双端安装包；已安装用户请将本文件放入原安装目录或直接通过原程序的「设置与分享 → 在线更新」完成升级。",AppFiles.Name,MessageBoxButtons.OK,MessageBoxIcon.Information);
            return 1;
        }
        bool own;
        using(var guard=new Mutex(true,@"Local\ACRace_Install_"+Channel,out own)){
            if(!own){MessageBox.Show("已经在安装中，请等待当前窗口完成。",AppFiles.Name);return 1;}
            var desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var root=BasePath;
            string old=Active(root),warning=null,exe=null;
            if(old!=null&&IsRunning(old)){
                MessageBox.Show("联机程序正在运行。请在当前比赛结束后退出联机程序，再打开安装包。比赛不会被中断。",AppFiles.Name);return 1;
            }
            Exception problem=null;
            using(var w=new InstallPanel()){
                w.Shown+=async(o,e)=>{
                    var progress=new Progress<Tuple<int,string>>(s=>{if(!w.IsDisposed)w.UpdateStatus(s.Item1,s.Item2);});
                    try{
                        // Keep shell automation on the STA thread. File validation and extraction run off the UI thread.
                        var result=await Task.Run(()=>Stage(root,desktop,(i,msg)=>((IProgress<Tuple<int,string>>)progress).Report(Tuple.Create(i,msg))));
                        exe=result;w.UpdateStatus(96,"创建桌面快捷方式");
                        try{Shortcut(desktop,exe,old);}
                        catch(Exception err){warning="程序已安装，但桌面快捷方式未建好。\r\n"+err.Message+"\r\n打开「设置与分享 → 创建快捷方式」重试。\r\n"+exe;}
                        w.UpdateStatus(100,"正在检查本机运行环境");
                        await Task.Delay(280);
                    }catch(Exception ex){problem=ex;}
                    finally{w.Done=true;w.Close();}
                };
                w.ShowDialog();
            }
            if(problem!=null)throw new IOException("安装未完成。"+problem.Message+"\r\n检查磁盘空间和当前用户写入权限，确认文件完整后再运行安装包。",problem);
            if(warning!=null)MessageBox.Show(warning,AppFiles.Name,MessageBoxButtons.OK,MessageBoxIcon.Information);
            Launch(exe,"--welcome");
            return 0;
        }
    }
    static bool IsRunning(string folder){
        foreach(var item in Process.GetProcessesByName(AppFiles.Name))using(item){
            try{if(item.Id!=Process.GetCurrentProcess().Id&&Same(item.MainModule.FileName,Path.Combine(folder,FileName)))return true;}catch{}
        }
        return false;
    }
    internal static void Launch(string exe,string arguments){
        using(var p=Process.Start(new ProcessStartInfo(exe,arguments){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)})){
            if(p==null)throw new IOException("请从桌面快捷方式启动联机程序。");
        }
    }
    internal static async void Export(IWin32Window owner){
        try{
            if(!HasPayload)throw new IOException("当前运行的是轻量在线更新版（~0.6 MB），未内嵌完整安装包。首次发给新朋友请使用完整安装包，老朋友在软件内点「检查在线更新」即可自动升级到 "+AppFiles.Version+"。");
            using(var d=new SaveFileDialog{Title="双端安装包包含私人联机配对信息，仅限参赛者",FileName=Distribution,Filter="双端安装包 (*.exe)|*.exe",OverwritePrompt=true}){
                if(d.ShowDialog(owner)!=DialogResult.OK)return;
                string file=Path.GetFullPath(d.FileName),source=typeof(Program).Assembly.Location;
                if(Same(file,source))throw new IOException("请选择新文件，不能覆盖运行中的程序。");
                await Task.Run(()=>CopyRelease(source,file));
                MessageBox.Show(owner,"安装包已导出。只私发这个 EXE。双方都能开房和加入，不会导出你的个人预设、账号或日志。",AppFiles.Name);
            }
        }catch(Exception ex){MessageBox.Show(owner,ex.Message,AppFiles.Name);}
    }
    internal static void CopyRelease(string source,string file){
        if(File.Exists(file)&&HashFile(file)==HashFile(source))return;
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.Copy(source,tmp);
        if(HashFile(tmp)!=HashFile(source))throw new IOException("复制校验失败，请检查剩余空间。");
        if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
    }
    internal static void VerifyFast(){
        var data=AppFiles.Root;
        SafeFolder(data);AppFiles.Verify(data);
        if(!File.Exists(Path.Combine(data,"tools","local-content.txt")))throw new IOException("同步清单缺失。");
        if(!HasPayload)return;
        CheckManifest(data,false);
    }
}

internal sealed class InstallPanel:Form {
    public bool Done;
    readonly Label description,ratio;
    readonly Panel fill;
    public InstallPanel(){
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        BackColor=Theme.Bg;StartPosition=FormStartPosition.CenterScreen;
        ClientSize=new Size(568,260);
        Text="安装 "+AppFiles.Name;Icon=Icon.ExtractAssociatedIcon(typeof(Program).Assembly.Location);
        Theme.Add(this,new Panel{BackColor=Theme.Red},0,0,568,4);
        Theme.Logo(this,26,29,51);
        Theme.LabelAt(this,AppFiles.Name,94,22,360,38,16,true,Theme.Text);
        Theme.LabelAt(this,"房主与车手通用    /    "+Setup.VersionText,95,57,404,26,9.6f,false,Theme.Dim);
        ratio=Theme.LabelAt(this,"0%",444,109,96,34,15,true,Theme.Text);
        ratio.TextAlign=ContentAlignment.MiddleRight;ratio.Font=Theme.Display(16);
        description=Theme.LabelAt(this,"准备安装",28,107,414,38,11,true,Theme.Text);
        var bar=Theme.Add(this,new Panel{BackColor=Theme.Edge},30,156,508,6);
        fill=Theme.Add(bar,new Panel{BackColor=Theme.Accent},0,0,3,6);
        Theme.LabelAt(this,"安装到当前用户目录，完成后自动创建桌面快捷方式。\r\n保留原有游戏文件、个人设置和旧版本。",28,182,510,58,10,false,Theme.Dim);
        FormClosing+=(o,e)=>{if(!Done&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
    }
    internal void UpdateStatus(int percent,string text){
        description.Text=text;ratio.Text=percent+"%";fill.Width=508*percent/100;
    }
}


