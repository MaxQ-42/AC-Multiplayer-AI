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
    static readonly string[] Files={"general.ini","particles_fx.ini"};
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
    static string Patch(string source,int index){
        string name=index==0?"PHYSICS_EXPERIMENTS":"SMOKE";
        string[] values=index==0?new[]{"EXTRAPOLATE_STATE=4"}:new[]{"NEW_HEATING=1","LONG_LASTING_SMOKE=0","HEATING_EXTRA=0","HEATING_EXTRA2=0"};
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
                        if(old!=original&&old!=Patch(original,i))continue;
                        if(old!=original)Replace(live,original,old);
                        if(Raw.GetString(File.ReadAllBytes(live))==original)File.Delete(record);
                        continue;
                    }
                    if(File.Exists(record))continue;
                    string stock=File.ReadAllText(Path.Combine(defaults,file));
                    if(i==0?!stock.Contains("EXTRAPOLATE_STATE"):!stock.Contains("NEW_HEATING")||!stock.Contains("LONG_LASTING_SMOKE"))continue;
                    string changed=Patch(old,i);if(changed==old)continue;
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
