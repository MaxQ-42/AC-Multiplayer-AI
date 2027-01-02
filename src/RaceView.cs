using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Change only the supported local CSP visual keys. Byte-preserving edits keep
// existing encoding, line endings, comments and all other sections intact.
internal static class RaceView {
    static readonly object gate=new object();
    static readonly Encoding Raw=Encoding.GetEncoding(28591);
    static readonly string[] Files={"general.ini","particles_fx.ini","graphics_adjustments.ini"};
    static string Personal {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),@"Assetto Corsa\cfg\extension");}}
    static string Journal {get{return Path.Combine(AppFiles.Root,"view-recovery");}}
    internal static void Start(){
        if(AppFiles.PreviewMode||!UserChoices.View||ControlRoom.Game)return;
        string ac=Visibility.GameDir();
        if(string.IsNullOrEmpty(ac))return;
        Update(Personal,Path.Combine(ac,"extension","config"),Journal,true);
    }
    internal static void End(){
        if(!AppFiles.PreviewMode)Update(Personal,null,Journal,false);
    }
    // CSP moved these settings between versions. Only enable keys present
    // in the installed defaults, in the section where that build declares them.
    static string SectionFor(string stock,string key){
        string section="";
        foreach(string row in stock.Split('\n')){
            string line=row.Trim();
            if(line.StartsWith("[")){
                int end=line.IndexOf(']');
                section=end>0?line.Substring(1,end-1).Trim().ToUpperInvariant():"";
            }else if((section=="OTHER_EXPERIMENTS"||section=="PHYSICS_EXPERIMENTS")&&
                     Regex.IsMatch(line,"^"+key+@"\s*=",RegexOptions.IgnoreCase))return section;
        }
        return "";
    }
    static string Display(string source,string extrapolate,string adaptive){
        if(extrapolate.Length>0)source=Patch(source,extrapolate,new[]{"EXTRAPOLATE_STATE=4"});
        if(adaptive.Length>0)source=Patch(source,adaptive,new[]{"ADAPTIVE_REMOTE_FACTOR=1"});
        return source;
    }
    static string Smoke(string source){
        return Patch(source,"SMOKE",new[]{"NEW_HEATING=1","LONG_LASTING_SMOKE=0","HEATING_EXTRA=0","HEATING_EXTRA2=0"});
    }
    static bool HasKey(string text,string section,string key){
        string current="";
        foreach(string row in text.Split('\n')){
            string s=row.TrimStart('\u00ef','\u00bb','\u00bf',' ','\t');
            if(s.StartsWith("[")){
                int end=s.IndexOf(']');
                current=end>0?s.Substring(1,end-1).Trim():"";
            }else if(current.Equals(section,StringComparison.OrdinalIgnoreCase)){
                int at=s.IndexOf('=');
                if(at>0&&s.Substring(0,at).Trim().Equals(key,StringComparison.OrdinalIgnoreCase))return true;
            }
        }
        return false;
    }
    static string AddDefault(string text,string section,string key){
        return HasKey(text,section,key)?text:Patch(text,section,new[]{key+"=1"});
    }
    static string Interior(string text,bool cockpit,bool driver){
        // Never skip the first exterior LOD or change the player's cockpit, draw
        // distance, reflections, resolution, texture limits or visible car count.
        if(cockpit)text=AddDefault(text,"LODS","COCKPIT_LR_FIX");
        if(driver)text=AddDefault(text,"LODS","DRIVER_LR_FIX");
        return text;
    }
    static string ReplayMemory(string text){
        return AddDefault(text,"OPTIMIZATIONS_MEMORY","GRADUAL_REPLAYS_COMMIT");
    }
    static bool WrittenHere(string old,string original,int index){
        if(old==original)return true;
        if(index==1)return old==Smoke(original);
        if(index==2)return old==Interior(original,true,true)||old==Interior(original,true,false)||old==Interior(original,false,true);
        // Also recognize an interrupted session from 6.7.5, even after a CSP update.
        string[] names={"","PHYSICS_EXPERIMENTS","OTHER_EXPERIMENTS"};
        foreach(string a in names)foreach(string b in names){
            var shown=Display(original,a,b);
            if(old==shown||old==ReplayMemory(shown))return true;
        }
        return false;
    }
    static string Patch(string source,string name,string[] values){
        string nl=source.Contains("\r\n")?"\r\n":"\n";
        string bom=source.StartsWith("\u00ef\u00bb\u00bf",StringComparison.Ordinal)?source.Substring(0,3):"";
        string src=source.Substring(bom.Length);
        var sec=new Regex(@"(?ims)^[ \t]*\["+name+@"\][^\n]*(?:\n|\z).*?(?=^[ \t]*\[|\z)");
        if(!sec.IsMatch(src))src+=nl+"["+name+"]"+nl;
        return bom+sec.Replace(src,m=>{
            string block=m.Value;
            foreach(string value in values){
                var key=value.Split('=')[0];
                var rx=new Regex(@"(?im)^[ \t]*"+key+@"[ \t]*=[^\r\n]*");
                if(rx.IsMatch(block))block=rx.Replace(block,value);
                else block+=(block.EndsWith("\n")?"":nl)+value+nl;
            }
            return block;
        },1);
    }
    static void Replace(string path,string content,string expected){
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllBytes(temp,Raw.GetBytes(content));
            if(File.Exists(path)&&Raw.GetString(File.ReadAllBytes(path))==expected)File.Replace(temp,path,null);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static void Update(string cfg,string defaults,string backup,bool apply){
        if(!apply&&!Directory.Exists(backup))return;
        lock(gate){
            for(int i=0;i<Files.Length;i++){
                string file=Files[i];
                try{
                    string live=Path.Combine(cfg,file),record=Path.Combine(backup,file+".restore");
                    if(!File.Exists(live)||new FileInfo(live).Length>1048576||
                        (File.GetAttributes(live)&FileAttributes.ReparsePoint)!=0)continue;
                    string old=Raw.GetString(File.ReadAllBytes(live));
                    if(old.Contains("\0"))continue;
                    if(!apply){
                        if(!File.Exists(record)||new FileInfo(record).Length>1048576)continue;
                        string original=Raw.GetString(File.ReadAllBytes(record));
                        // Only restore the exact file written by this launcher. Keep an external edit and its rollback copy.
                        if(!WrittenHere(old,original,i))continue;
                        if(old!=original)Replace(live,original,old);
                        if(Raw.GetString(File.ReadAllBytes(live))==original)File.Delete(record);
                        continue;
                    }
                    if(File.Exists(record))continue;
                    string stock=File.ReadAllText(Path.Combine(defaults,file));
                    if(i==1&&(!stock.Contains("NEW_HEATING")||!stock.Contains("LONG_LASTING_SMOKE")))continue;
                    string changed;
                    if(i==0){
                        changed=Display(old,SectionFor(stock,"EXTRAPOLATE_STATE"),SectionFor(stock,"ADAPTIVE_REMOTE_FACTOR"));
                        if(HasKey(stock,"OPTIMIZATIONS_MEMORY","GRADUAL_REPLAYS_COMMIT"))changed=ReplayMemory(changed);
                    }else if(i==1)changed=Smoke(old);
                    else changed=Interior(old,HasKey(stock,"LODS","COCKPIT_LR_FIX"),HasKey(stock,"LODS","DRIVER_LR_FIX"));
                    if(changed==old)continue;
                    Directory.CreateDirectory(backup);
                    if((File.GetAttributes(backup)&FileAttributes.ReparsePoint)!=0)continue;
                    using(var stream=new FileStream(record,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        var bytes=Raw.GetBytes(old);stream.Write(bytes,0,bytes.Length);stream.Flush(true);
                    }
                    if(Raw.GetString(File.ReadAllBytes(record))==old)Replace(live,changed,old);
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
