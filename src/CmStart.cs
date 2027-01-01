using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// A second CM process passes its arguments through a file in Path.GetTempPath().
// Use the user's normal temp directory for CM only, including its first launch.
public static class CmStart {
    const string RegKey = @"HKEY_CLASSES_ROOT\acmanager\shell\open\command";
    static bool IsManager(string path) {
        try {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            var info = FileVersionInfo.GetVersionInfo(path);
            return string.Equals(info.OriginalFilename, "Content Manager.exe", StringComparison.OrdinalIgnoreCase)
                || string.Equals(info.ProductName, "Content Manager", StringComparison.OrdinalIgnoreCase);
        } catch (Exception) { return false; }
    }
    internal static string Resolve() {
        var cmd = Registry.GetValue(RegKey, "", null) as string ?? "";
        var match = Regex.Match(cmd, @"^\s*(?:""([^""]+\.exe)""|(.+?\.exe))(?=\s|$)", RegexOptions.IgnoreCase);
        var exe = Environment.ExpandEnvironmentVariables(match.Groups[1].Value + match.Groups[2].Value);
        if (!Path.IsPathRooted(exe)) exe = "";
        // Prefer the actual interactive instance, even after moving CM.
        int session;
        using (var self = Process.GetCurrentProcess()) session = self.SessionId;
        foreach (var name in new[] {"Content Manager", Path.GetFileNameWithoutExtension(exe)}) {
            if (string.IsNullOrWhiteSpace(name)) continue;
            string running = null;
            foreach (var p in Process.GetProcessesByName(name)) using (p) {
                try {
                    if (p.SessionId != session || p.MainWindowHandle == IntPtr.Zero) continue;
                    string path = p.MainModule.FileName;
                    if (IsManager(path)) running = path;
                } catch (InvalidOperationException) { }
                  catch (Win32Exception) { }
            }
            if (running != null) return running;
            if (string.Equals(name, Path.GetFileNameWithoutExtension(exe), StringComparison.OrdinalIgnoreCase)) break;
        }
        if (IsManager(exe)) return exe;
        throw new InvalidOperationException("请先以普通权限打开 Content Manager，并在设置中重新关联 acmanager 链接。");
    }

    static string UserTemp() {
        foreach (var key in new[]{"TMP", "TEMP"}) {
            var value = Environment.GetEnvironmentVariable(key, EnvironmentVariableTarget.User);
            if (string.IsNullOrWhiteSpace(value)) continue;
            value = Environment.ExpandEnvironmentVariables(value);
            if (!Path.IsPathRooted(value) || !Directory.Exists(value))
                throw new DirectoryNotFoundException("用户临时目录不可用，无法向 CM 传递联机地址。");
            return value;
        }
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");
        if (!Directory.Exists(fallback)) throw new DirectoryNotFoundException("找不到 Windows 用户临时目录。");
        return fallback;
    }

    public static string Check() {
        try { Resolve(); UserTemp(); return null; }
        catch (Exception e) { return e.Message; }
    }
    internal static string RaceUrl(string path,string dir,bool host){
        string url="acmanager://race/config?configFile="+Uri.EscapeDataString(Path.GetFullPath(path));
        if(!host)return url;
        string custom=Path.Combine(dir,"房主手动挡.cmpreset");
        if(!File.Exists(custom))throw new IOException("缺少房主手动挡.cmpreset，请还原房主包。");
        return url+"&assistsFile="+Uri.EscapeDataString(Path.GetFullPath(custom));

    }
    public static void LaunchFile(string path,bool host){
        if(!File.Exists(path)||Path.GetExtension(path)!=".ini")throw new IOException("找不到本次入场文件。");
        Start(RaceUrl(path,AppFiles.Root,host),true);
    }
    static ProcessStartInfo Prepare(string exe, string url,bool fromFile=false) {
        if (!fromFile && (string.IsNullOrEmpty(url) || url.Length > 4096 ||
            !Regex.IsMatch(url, @"\Aacmanager://race/online(?:/join)?\?ip=[^&\s""\\#]+(?:&[a-zA-Z]+=[^&\s""\\#]+)+\z")
            || !Regex.IsMatch(url, @"&httpPort=\d{1,5}(?:&|$)") || Regex.IsMatch(url, @"[\x00-\x1f]")))
            throw new ArgumentException("CM 联机地址无效。");
        var psi = new ProcessStartInfo(exe, "\"" + url + "\"") {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)
        };
        string temp = UserTemp();
        psi.EnvironmentVariables["TEMP"] = psi.EnvironmentVariables["TMP"] = temp;
        return psi;
    }
    public static void Launch(string url) { Start(url,false); }
    static void Start(string url,bool file) {
        try {
            using (var child = Process.Start(Prepare(Resolve(), url,file))) {
                if (child == null) throw new InvalidOperationException("系统未启动 CM。");
                if (child.WaitForExit(200) && child.ExitCode != 0)
                    throw new InvalidOperationException("CM 启动异常，退出码 " + child.ExitCode + "。");
            }
        } catch (Win32Exception e) {
            if (e.NativeErrorCode == 740 || e.NativeErrorCode == 5)
                throw new InvalidOperationException("请关闭 CM 的“以管理员身份运行”设置，再以普通权限启动 CM 和联机程序。", e);
            throw;
        }
    }
}
