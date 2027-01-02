using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Automatically scans the local Assetto Corsa installation (vanilla + all mods),
// extracts rich CM-compatible metadata (brand, badge, country, year, series, tags, specs),
// builds vehicle physics profiles from data.acd / data/, syncs server assets,
// and prepares cached race-physics.bin on demand via AssettoServer.exe.
public static class ModCatalog {
    static readonly object sync=new object();
    static readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=8*1024*1024};
    static Dictionary<string,CarMeta> scannedCars;
    static List<TrackData> scannedTracks;
    static readonly Dictionary<string,string[]> skinCache=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,Dictionary<string,string>> skinLabelCache=new Dictionary<string,Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,string> profileCache=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,Tuple<string,string>> hashCache=new Dictionary<string,Tuple<string,string>>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,Bitmap> badgeCache=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);

    public sealed class CarMeta {
        public string Id,Name,Brand,Country,CountryCN,Author,Group,Series,Shift,Class;
        public string Power,Weight,PwRatio,Torque,BadgePath;
        public string[] Tags;
        public int TopSpeed,Year;
        public bool BuiltIn;
    }

    public static void ClearVisualCache(){
        lock(sync){
            foreach(var b in badgeCache.Values)if(b!=null)try{b.Dispose();}catch{}
            badgeCache.Clear();
        }
    }

    public static void Refresh(){
        TrackGrid.ClearSectors();
        lock(sync){
            scannedCars=null;scannedTracks=null;
            skinCache.Clear();skinLabelCache.Clear();profileCache.Clear();hashCache.Clear();
            foreach(var b in badgeCache.Values)if(b!=null)try{b.Dispose();}catch{}
            badgeCache.Clear();
            try{
                string cd=CacheDir();
                if(File.Exists(Path.Combine(cd,"cars-v67.bin")))File.Delete(Path.Combine(cd,"cars-v67.bin"));
                if(File.Exists(Path.Combine(cd,"tracks-v67.bin")))File.Delete(Path.Combine(cd,"tracks-v67.bin"));
            }catch{}
        }
        TrackData.Reload();
        Garage.Reload();
    }

    static string CacheDir(){return Path.Combine(AppFiles.Root,"cache");}
    static ulong ComputeDirFingerprint(string root){
        if(string.IsNullOrEmpty(root)||!Directory.Exists(root))return 0;
        ulong h=14695981039346656037UL;
        try{
            var di=new DirectoryInfo(root);
            h^=(ulong)di.LastWriteTimeUtc.Ticks;h*=1099511628211UL;
            var folders=di.GetDirectories();
            var list=new Tuple<string,long>[folders.Length];
            bool vehicles=di.Name.Equals("cars",StringComparison.OrdinalIgnoreCase);
            Parallel.For(0,folders.Length,new ParallelOptions{MaxDegreeOfParallelism=Math.Min(6,Environment.ProcessorCount)},i=>{
                var sub=folders[i];
                long changed=sub.LastWriteTimeUtc.Ticks;
                // A CM install can change only a nested file. Retain metadata caching
                // without relying exclusively on the parent directory timestamp.
                if(vehicles){
                    foreach(string child in new[]{@"ui\ui_car.json","data.acd",@"data\car.ini","skins"}){
                        string p=Path.Combine(sub.FullName,child);
                        changed=unchecked(changed*31+File.GetLastWriteTimeUtc(p).Ticks);
                    }
                }else{
                    string ui=Path.Combine(sub.FullName,"ui");
                    if(Directory.Exists(ui)){
                        foreach(string layout in new[]{ui}.Concat(Directory.GetDirectories(ui).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase))){
                            string loc=layout==ui?sub.FullName:Path.Combine(sub.FullName,Path.GetFileName(layout));
                            foreach(string p in new[]{Path.Combine(layout,"ui_track.json"),Path.Combine(loc,@"ai\fast_lane.ai"),Path.Combine(loc,@"data\surfaces.ini")})
                                changed=unchecked(changed*31+File.GetLastWriteTimeUtc(p).Ticks);
                        }
                    }
                }
                list[i]=Tuple.Create(sub.Name,changed);
            });
            // Deterministic order keeps all previous cache keys valid.
            Array.Sort(list,(a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.Item1,b.Item1));
            h^=(ulong)list.Length;h*=1099511628211UL;
            foreach(var item in list){
                string nm=item.Item1;
                for(int i=0;i<nm.Length;i++){h^=char.ToLowerInvariant(nm[i]);h*=1099511628211UL;}
                h^=(ulong)item.Item2;h*=1099511628211UL;
            }
        }catch{return 0;}
        return h==0?1UL:h;
    }
    static void WriteStrArray(BinaryWriter w,string[] arr){
        int n=arr==null?0:arr.Length;w.Write(n);
        for(int i=0;i<n;i++)w.Write(arr[i]??"");
    }
    static string[] ReadStrArray(BinaryReader r){
        int n=r.ReadInt32();if(n<=0||n>256)return new string[0];
        var arr=new string[n];for(int i=0;i<n;i++)arr[i]=r.ReadString();
        return arr;
    }
    static Dictionary<string,CarMeta> TryReadCarsCache(string ac,ulong fp){
        if(fp==0)return null;
        try{
            string path=Path.Combine(CacheDir(),"cars-v67.bin");
            if(!File.Exists(path))return null;
            using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var r=new BinaryReader(fs,Encoding.UTF8)){
                if(r.ReadString()!="ACMC67C"||r.ReadInt32()!=1)return null;
                if(!string.Equals(r.ReadString(),ac,StringComparison.OrdinalIgnoreCase))return null;
                if(r.ReadUInt64()!=fp)return null;
                int count=r.ReadInt32();
                if(count<0||count>20000)return null;
                var map=new Dictionary<string,CarMeta>(count,StringComparer.OrdinalIgnoreCase);
                for(int i=0;i<count;i++){
                    var cm=new CarMeta{
                        Id=r.ReadString(),Name=r.ReadString(),Brand=r.ReadString(),Country=r.ReadString(),CountryCN=r.ReadString(),
                        Author=r.ReadString(),Group=r.ReadString(),Series=r.ReadString(),Shift=r.ReadString(),Class=r.ReadString(),
                        Power=r.ReadString(),Weight=r.ReadString(),PwRatio=r.ReadString(),Torque=r.ReadString(),BadgePath=r.ReadString(),
                        TopSpeed=r.ReadInt32(),Year=r.ReadInt32(),BuiltIn=r.ReadBoolean(),Tags=ReadStrArray(r)
                    };
                    if(!string.IsNullOrEmpty(cm.Id))map[cm.Id]=cm;
                }
                return map;
            }
        }catch{return null;}
    }
    static void WriteCarsCache(string ac,ulong fp,Dictionary<string,CarMeta> map){
        if(fp==0||string.IsNullOrEmpty(ac)||!Directory.Exists(AppFiles.Root))return;
        try{
            string dir=CacheDir();Directory.CreateDirectory(dir);
            string dst=Path.Combine(dir,"cars-v67.bin");
            string tmp=dst+"."+Guid.NewGuid().ToString("N").Substring(0,8)+".tmp";
            using(var fs=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None))
            using(var w=new BinaryWriter(fs,Encoding.UTF8)){
                w.Write("ACMC67C");w.Write(1);w.Write(ac);w.Write(fp);w.Write(map.Count);
                foreach(var cm in map.Values){
                    w.Write(cm.Id??"");w.Write(cm.Name??"");w.Write(cm.Brand??"");w.Write(cm.Country??"");w.Write(cm.CountryCN??"");
                    w.Write(cm.Author??"");w.Write(cm.Group??"");w.Write(cm.Series??"");w.Write(cm.Shift??"");w.Write(cm.Class??"");
                    w.Write(cm.Power??"");w.Write(cm.Weight??"");w.Write(cm.PwRatio??"");w.Write(cm.Torque??"");w.Write(cm.BadgePath??"");
                    w.Write(cm.TopSpeed);w.Write(cm.Year);w.Write(cm.BuiltIn);WriteStrArray(w,cm.Tags);
                }
            }
            if(File.Exists(dst))File.Replace(tmp,dst,null);else File.Move(tmp,dst);
        }catch{}
    }
    static List<TrackData> TryReadTracksCache(string ac,ulong fp,List<TrackData> builtIn){
        if(fp==0)return null;
        try{
            string path=Path.Combine(CacheDir(),"tracks-v67.bin");
            if(!File.Exists(path))return null;
            using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var r=new BinaryReader(fs,Encoding.UTF8)){
                if(r.ReadString()!="ACMC67T"||r.ReadInt32()!=1)return null;
                if(!string.Equals(r.ReadString(),ac,StringComparison.OrdinalIgnoreCase))return null;
                if(r.ReadUInt64()!=fp)return null;
                int enCount=r.ReadInt32();
                if(enCount<0||enCount>5000)return null;
                var btMap=new Dictionary<string,TrackData>(builtIn.Count,StringComparer.OrdinalIgnoreCase);
                foreach(var bt in builtIn)btMap[bt.Key]=bt;
                for(int i=0;i<enCount;i++){
                    string key=r.ReadString();
                    string country=r.ReadString(),cn=r.ReadString(),city=r.ReadString(),author=r.ReadString(),cat=r.ReadString();
                    int year=r.ReadInt32();var tags=ReadStrArray(r);
                    TrackData bt;
                    if(btMap.TryGetValue(key,out bt)){
                        bt.Country=country;bt.CountryCN=cn;bt.City=city;bt.Author=author;
                        bt.Category=cat;bt.Year=year;bt.Tags=tags;bt.TagsText=string.Join(" ",tags);
                    }
                }
                int modCount=r.ReadInt32();
                if(modCount<0||modCount>20000)return null;
                var result=new List<TrackData>(builtIn.Count+modCount);
                result.AddRange(builtIn);
                var seen=new HashSet<string>(builtIn.Select(t=>t.Key),StringComparer.OrdinalIgnoreCase);
                for(int i=0;i<modCount;i++){
                    var td=new TrackData{
                        Folder=r.ReadString(),Layout=r.ReadString(),Name=r.ReadString(),Variant=r.ReadString(),
                        Boxes=r.ReadInt32(),Meters=r.ReadInt32(),Kind=r.ReadString(),LocalMod=true,
                        Country=r.ReadString(),CountryCN=r.ReadString(),City=r.ReadString(),Author=r.ReadString(),
                        Category=r.ReadString(),Year=r.ReadInt32(),Tags=ReadStrArray(r)
                    };
                    td.TagsText=string.Join(" ",td.Tags);
                    if(seen.Add(td.Key))result.Add(td);
                }
                return result;
            }
        }catch{return null;}
    }
    static void WriteTracksCache(string ac,ulong fp,List<TrackData> builtIn,List<TrackData> mods){
        if(fp==0||string.IsNullOrEmpty(ac)||!Directory.Exists(AppFiles.Root))return;
        try{
            string dir=CacheDir();Directory.CreateDirectory(dir);
            string dst=Path.Combine(dir,"tracks-v67.bin");
            string tmp=dst+"."+Guid.NewGuid().ToString("N").Substring(0,8)+".tmp";
            using(var fs=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None))
            using(var w=new BinaryWriter(fs,Encoding.UTF8)){
                w.Write("ACMC67T");w.Write(1);w.Write(ac);w.Write(fp);
                w.Write(builtIn.Count);
                foreach(var bt in builtIn){
                    w.Write(bt.Key??"");w.Write(bt.Country??"");w.Write(bt.CountryCN??"");w.Write(bt.City??"");
                    w.Write(bt.Author??"");w.Write(bt.Category??"");w.Write(bt.Year);WriteStrArray(w,bt.Tags);
                }
                w.Write(mods.Count);
                foreach(var td in mods){
                    w.Write(td.Folder??"");w.Write(td.Layout??"");w.Write(td.Name??"");w.Write(td.Variant??"");
                    w.Write(td.Boxes);w.Write(td.Meters);w.Write(td.Kind??"mod");
                    w.Write(td.Country??"");w.Write(td.CountryCN??"");w.Write(td.City??"");w.Write(td.Author??"");
                    w.Write(td.Category??"");w.Write(td.Year);WriteStrArray(w,td.Tags);
                }
            }
            if(File.Exists(dst))File.Replace(tmp,dst,null);else File.Move(tmp,dst);
        }catch{}
    }

    static readonly Dictionary<string,string> countryAlias=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"england","Great Britain"},{"uk","Great Britain"},{"united kingdom","Great Britain"},{"gb","Great Britain"},{"britain","Great Britain"},{"scotland","Great Britain"},{"wales","Great Britain"},
        {"u.s.a.","USA"},{"u.s.a","USA"},{"united states","USA"},{"united states of america","USA"},{"america","USA"},{"us","USA"},
        {"u.a.e.","UAE"},{"united arab emirates","UAE"},{"abu dhabi","UAE"},
        {"korea","South Korea"},{"republic of korea","South Korea"},{"kr","South Korea"},
        {"czechia","Czech Republic"},{"deutschland","Germany"},{"de","Germany"},{"italia","Italy"},{"it","Italy"},{"espana","Spain"},{"españa","Spain"},{"es","Spain"},
        {"nederland","Netherlands"},{"holland","Netherlands"},{"nl","Netherlands"},{"belgie","Belgium"},{"belgique","Belgium"},{"be","Belgium"},
        {"suisse","Switzerland"},{"swiss","Switzerland"},{"schweiz","Switzerland"},{"ch","Switzerland"},
        {"osterreich","Austria"},{"österreich","Austria"},{"at","Austria"},{"nippon","Japan"},{"jp","Japan"},{"prc","China"},{"cn","China"},
        {"fr","France"},{"au","Australia"},{"br","Brazil"},{"ca","Canada"},{"se","Sweden"},
        {"all",""},{"worldwide",""},{"international",""},{"unknown",""},{"none",""},{"other",""},{"-",""}
    };
    static readonly Dictionary<string,string> countryCNMap=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"Italy","意大利"},{"Germany","德国"},{"Great Britain","英国"},{"USA","美国"},{"Japan","日本"},{"China","中国"},
        {"France","法国"},{"Austria","奥地利"},{"Spain","西班牙"},{"Netherlands","荷兰"},{"Belgium","比利时"},{"Canada","加拿大"},
        {"Australia","澳大利亚"},{"Brazil","巴西"},{"Bahrain","巴林"},{"Saudi Arabia","沙特"},{"UAE","阿联酋"},{"Qatar","卡塔尔"},
        {"Singapore","新加坡"},{"Monaco","摩纳哥"},{"Mexico","墨西哥"},{"Switzerland","瑞士"},{"Sweden","瑞典"},{"South Korea","韩国"},
        {"Malaysia","马来西亚"},{"Portugal","葡萄牙"},{"Hungary","匈牙利"},{"Azerbaijan","阿塞拜疆"},{"Czech Republic","捷克"},
        {"Poland","波兰"},{"Finland","芬兰"},{"Russia","俄罗斯"},{"Turkey","土耳其"},{"South Africa","南非"},{"Argentina","阿根廷"},
        {"New Zealand","新西兰"},{"Thailand","泰国"},{"India","印度"},{"Indonesia","印度尼西亚"},{"Greece","希腊"},{"Denmark","丹麦"},
        {"Norway","挪威"},{"Ireland","爱尔兰"},{"Taiwan","中国台湾"},{"Hong Kong","中国香港"},{"Macau","中国澳门"},{"Macao","中国澳门"}
    };

    public static string NormalizeCountry(string raw){
        if(string.IsNullOrWhiteSpace(raw))return "";
        string s=raw.Trim();
        string mapped;
        if(countryAlias.TryGetValue(s,out mapped))return mapped;
        return s;
    }
    public static string CountryDisplay(string norm){
        if(string.IsNullOrEmpty(norm))return "其他地区";
        string cn;
        return countryCNMap.TryGetValue(norm,out cn)?cn:norm;
    }

    static string InferCarCountry(string rawCountry,string brand,string[] tags){
        string norm=NormalizeCountry(rawCountry);
        if(!string.IsNullOrEmpty(norm))return norm;
        if(tags!=null)foreach(string t in tags){
            string c=NormalizeCountry(t.TrimStart('#'));
            if(countryCNMap.ContainsKey(c))return c;
        }
        string b=(brand??"").ToLowerInvariant();
        if(b.Contains("ferrari")||b.Contains("lamborghini")||b.Contains("alfa")||b.Contains("maserati")||b.Contains("pagani")||b.Contains("abarth")||b.Contains("dallara")||b.Contains("lancia")||b.Contains("fiat"))return "Italy";
        if(b.Contains("porsche")||b.Contains("bmw")||b.Contains("audi")||b.Contains("mercedes")||b.Contains("volkswagen")||b.Contains("opel")||b.Contains("ruf"))return "Germany";
        if(b.Contains("mclaren")||b.Contains("aston")||b.Contains("lotus")||b.Contains("bentley")||b.Contains("jaguar")||b.Contains("williams")||b.Contains("gordon")||b.Contains("caterham")||b.Contains("radical")||b.Contains("ginetta"))return "Great Britain";
        if(b.Contains("toyota")||b.Contains("nissan")||b.Contains("honda")||b.Contains("mazda")||b.Contains("subaru")||b.Contains("mitsubishi")||b.Contains("lexus")||b.Contains("suzuki")||b.Contains("acura"))return "Japan";
        if(b.Contains("ford")||b.Contains("chevrolet")||b.Contains("corvette")||b.Contains("cadillac")||b.Contains("dodge")||b.Contains("shelby")||b.Contains("tesla")||b.Contains("haas")||b.Contains("buick"))return "USA";
        if(b.Contains("renault")||b.Contains("peugeot")||b.Contains("alpine")||b.Contains("bugatti")||b.Contains("citroen")||b.Contains("oreca")||b.Contains("ligier"))return "France";
        if(b.Contains("red bull")||b.Contains("ktm"))return "Austria";
        if(b.Contains("cupra")||b.Contains("seat"))return "Spain";
        if(b.Contains("hyundai")||b.Contains("kia"))return "South Korea";
        if(b.Contains("koenigsegg")||b.Contains("volvo")||b.Contains("polestar"))return "Sweden";
        if(b.Contains("lynk")||b.Contains("xiaomi")||b.Contains("byd")||b.Contains("nio")||b.Contains("geely")||b.Contains("mg "))return "China";
        return "";
    }

    static int ExtractYear(Dictionary<string,object> ui,string name,string[] tags,string id){
        if(ui!=null&&ui.ContainsKey("year")&&ui["year"]!=null){
            int y;
            if(int.TryParse(Convert.ToString(ui["year"],CultureInfo.InvariantCulture).Trim(),out y)&&y>=1920&&y<=2035)return y;
        }
        var m=Regex.Match((name??"")+" "+string.Join(" ",tags??new string[0])+" "+(id??""),@"(?<!\d)(19[5-9]\d|20[0-3]\d)(?!\d)");
        if(m.Success){
            int y;if(int.TryParse(m.Groups[1].Value,out y))return y;
        }
        return 0;
    }

    public static string NormalizeBrand(string raw,string name){
        string b=(raw??"").Trim();
        if(string.IsNullOrEmpty(b)){
            var parts=(name??"").Trim().Split(' ');
            if(parts.Length>0&&parts[0].Length>=2)b=parts[0];
        }
        if(string.IsNullOrEmpty(b))return "其他品牌";
        // Merge ALL-CAPS duplicates like "FERRARI F1" -> "Ferrari F1" while keeping short acronyms (BMW, VRC, RSS, F1, KTM, BYD, AMG).
        if(b.Length>4&&b==b.ToUpperInvariant()&&b.Any(char.IsLetter)){
            var words=b.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            for(int i=0;i<words.Length;i++){
                string w=words[i];
                if(w.Length<=3||w.Any(char.IsDigit))continue;
                words[i]=char.ToUpperInvariant(w[0])+w.Substring(1).ToLowerInvariant();
            }
            b=string.Join(" ",words);
        }
        return b;
    }

    public static string DetectSeries(string id,string name,string brand,string cls,string[] tags){
        string lo=((id??"")+" "+(name??"")+" "+(brand??"")+" "+(cls??"")+" "+string.Join(" ",tags??new string[0])).ToLowerInvariant();
        if(lo.Contains("indycar")||lo.Contains("indy 500")||lo.Contains("dallara_ir")||lo.Contains("dw12")||Regex.IsMatch(lo,@"\bindy\b"))return "IndyCar";
        if(lo.Contains("formula 1")||lo.Contains("formula1")||lo.Contains("grand prix")||lo.Contains("singleseater")||lo.Contains("open wheeler")||lo.Contains("openwheel")||lo.Contains("formula")||lo.Contains("sf26")||Regex.IsMatch(lo,@"\b(f1|f2|f3|f4|gp2|gp3)\b"))return "F1 / 方程式";
        if(lo.Contains("lmp1")||lo.Contains("lmp2")||lo.Contains("lmp3")||lo.Contains("lmdh")||lo.Contains("lmh")||lo.Contains("wec")||lo.Contains("oreca")||lo.Contains("prototype")||lo.Contains("group c")||lo.Contains("le mans")||lo.Contains("lemans"))return "WEC / 原型耐力";
        if(lo.Contains("tcr")||lo.Contains("wtcr")||lo.Contains("btcc")||lo.Contains("touring")||lo.Contains("nascar")||lo.Contains("v8 supercar"))return "TCR / 房车";
        if(lo.Contains("gt3")||lo.Contains("gt2")||lo.Contains("gte")||lo.Contains("gt4")||lo.Contains("gt500")||lo.Contains("gt1")||lo.Contains("dtm")||lo.Contains("super trofeo")||lo.Contains("challenge")||lo.Contains("cup")||((cls??"").Equals("race",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(lo,@"\bgt\b")))return "GT 赛车";
        if(lo.Contains("rally")||lo.Contains("wrc")||lo.Contains("drift")||Regex.IsMatch(lo,@"\brx\b"))return "拉力 / 漂移";
        if((cls??"").Equals("street",StringComparison.OrdinalIgnoreCase)||lo.Contains("street")||lo.Contains("supercar")||lo.Contains("hypercar")||lo.Contains("road"))return "超跑 / 街车";
        return "其他赛车";
    }

    public static string DetectTrackCategory(string name,string variant,string[] tags,bool special){
        string lo=((name??"")+" "+(variant??"")+" "+string.Join(" ",tags??new string[0])).ToLowerInvariant();
        if(lo.Contains("oval")||lo.Contains("indy")||lo.Contains("speedway")||lo.Contains("nascar"))return "椭圆 / Indy";
        if(lo.Contains("formula 1")||lo.Contains("formula1")||lo.Contains("grand prix")||lo.Contains("pyyer")||Regex.IsMatch(lo,@"\bf1\b"))return "F1 大奖赛";
        if(lo.Contains("drift")||lo.Contains("touge")||lo.Contains("hillclimb")||lo.Contains("akina")||lo.Contains("ebisu")||lo.Contains("mountain"))return "山路 / 漂移";
        if(lo.Contains("highway")||lo.Contains("freeroam")||lo.Contains("shutoko")||lo.Contains("traffic")||lo.Contains("autobahn")||lo.Contains("canyons")||Regex.IsMatch(lo,@"\bc1\b"))return "公路 / 漫游";
        if(special)return "自由练习";
        return "正规赛道";
    }

    public static Bitmap BadgeThumb(string badgePath,int size){
        if(string.IsNullOrEmpty(badgePath)||!File.Exists(badgePath))return null;
        string key=badgePath+"|"+size;
        lock(sync){
            Bitmap cached;
            if(badgeCache.TryGetValue(key,out cached))return cached;
        }
        Bitmap thumb=null;
        try{
            using(var fs=new FileStream(badgePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var img=Image.FromStream(fs,false,false)){
                thumb=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(thumb)){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    double ratio=Math.Min((double)size/Math.Max(1,img.Width),(double)size/Math.Max(1,img.Height));
                    int w=Math.Max(1,(int)Math.Round(img.Width*ratio)),h=Math.Max(1,(int)Math.Round(img.Height*ratio));
                    g.DrawImage(img,(size-w)/2,(size-h)/2,w,h);
                }
            }
        }catch{if(thumb!=null){thumb.Dispose();thumb=null;}}
        lock(sync){
            if(badgeCache.Count>120){
                foreach(var b in badgeCache.Values)if(b!=null)try{b.Dispose();}catch{}
                badgeCache.Clear();
            }
            badgeCache[key]=thumb;
        }
        return thumb;
    }

    static string CleanJson(string raw){
        if(string.IsNullOrEmpty(raw))return "{}";
        raw=raw.TrimStart('\uFEFF');
        // AC mod ui_car.json / ui_track.json files often contain raw control chars or trailing commas.
        var sb=new StringBuilder(raw.Length);
        bool inStr=false,esc=false,maybeTrailingComma=false;
        for(int i=0;i<raw.Length;i++){
            char c=raw[i];
            if(inStr){
                if(esc){sb.Append(c);esc=false;}
                else if(c=='\\'){sb.Append(c);esc=true;}
                else if(c=='"'){sb.Append(c);inStr=false;}
                else if(c=='\r')sb.Append("\\r");
                else if(c=='\n')sb.Append("\\n");
                else if(c=='\t')sb.Append("\\t");
                else if(c<32)sb.Append(' ');
                else sb.Append(c);
            }else{
                if(c=='"')inStr=true;
                else if(c==',')maybeTrailingComma=true;
                sb.Append(c);
            }
        }
        string s=sb.ToString();
        return maybeTrailingComma&&(s.IndexOf(",}",StringComparison.Ordinal)>=0||s.IndexOf(",]",StringComparison.Ordinal)>=0||s.IndexOf(",\r",StringComparison.Ordinal)>=0||s.IndexOf(",\n",StringComparison.Ordinal)>=0||s.IndexOf(", ",StringComparison.Ordinal)>=0)
            ?Regex.Replace(s,@",(\s*[\}\]])","$1"):s;
    }

    static Dictionary<string,object> ParseJson(string path,JavaScriptSerializer ser=null){
        try{
            if(!File.Exists(path)||new FileInfo(path).Length>4*1024*1024)return null;
            string raw=File.ReadAllText(path,Encoding.UTF8);
            return (ser??json).Deserialize<Dictionary<string,object>>(CleanJson(raw));
        }catch{return null;}
    }

    static bool FastExtractJsonStr(string text,string field,out string val){
        val="";
        string needle="\""+field+"\"";
        int idx=text.IndexOf(needle,StringComparison.OrdinalIgnoreCase);
        if(idx<0)return false;
        int col=text.IndexOf(':',idx+needle.Length);
        if(col<0)return false;
        int q1=text.IndexOf('"',col+1);
        if(q1<0)return false;
        int q2=q1+1;
        while(q2<text.Length){
            char c=text[q2];
            if(c=='\\')return false; // fallback to full JSON parser on escaped strings
            if(c=='"'){val=text.Substring(q1+1,q2-q1-1).Trim();return true;}
            q2++;
        }
        return false;
    }

    static string Str(Dictionary<string,object> d,string k){
        object v;
        if(d==null||!d.TryGetValue(k,out v)||v==null)return "";
        return Convert.ToString(v,CultureInfo.InvariantCulture).Trim();
    }

    static double FirstNumber(string s,double fallback){
        if(string.IsNullOrWhiteSpace(s))return fallback;
        var m=Regex.Match(s,@"(\d+(?:\.\d+)?)");
        double v;
        return m.Success&&double.TryParse(m.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out v)?v:fallback;
    }

    static string[] StrArray(Dictionary<string,object> d,string k){
        object v;
        if(d==null||!d.TryGetValue(k,out v)||v==null)return new string[0];
        var list=v as System.Collections.IEnumerable;
        if(list==null||v is string)return new string[0];
        var res=new List<string>();
        foreach(var item in list){
            var s=Convert.ToString(item,CultureInfo.InvariantCulture);
            if(!string.IsNullOrWhiteSpace(s))res.Add(s.Trim());
        }
        return res.ToArray();
    }

    internal static bool ValidFolderId(string name){
        return !string.IsNullOrEmpty(name)&&name.Length<=96&&Regex.IsMatch(name,@"^[a-zA-Z0-9_.-]+$")&&name!="."&&name!=".."&&!name.Contains("..");
    }

    static bool IsHelperCar(string id,string name){
        string lo=(id+" "+name).ToLowerInvariant();
        return lo.Contains("driver_viewer")||lo.Contains("helmet_viewer")||lo.Contains("acsprh")&&lo.Contains("viewer")||lo.Contains("showroom");
    }

    static string DetectShift(string[] tags,string cls){
        var all=string.Join(" ",tags).ToLowerInvariant()+" "+(cls??"").ToLowerInvariant();
        if(all.Contains("sequential")||all.Contains("seq"))return "序列";
        if(all.Contains("paddle")||all.Contains("semiautomatic")||all.Contains("semi-automatic")||all.Contains("dct")||all.Contains("dsg"))return "拨片";
        if(all.Contains("manual")||all.Contains("h-shifter"))return "手动";
        if(all.Contains("automatic")||all.Contains("electric")||all.Contains("ev"))return "自动";
        return "赛车";
    }

    static string DetectGroup(string cls,string[] tags){
        string lo=((cls??"")+" "+string.Join(" ",tags)).ToLowerInvariant();
        if(lo.Contains("lmp")||lo.Contains("prototype"))return "lmp2";
        if(lo.Contains("tcr"))return "tcr";
        if(lo.Contains("f1")||lo.Contains("f2")||lo.Contains("f3")||lo.Contains("formula")||lo.Contains("open wheeler")||lo.Contains("openwheel"))return "formula";
        if(lo.Contains("gt3")||lo.Contains("gt2")||lo.Contains("gte")||lo.Contains("gt4")||lo.Contains("race"))return "gt";
        if(lo.Contains("rally")||lo.Contains("wrc"))return "rally";
        if(lo.Contains("drift"))return "drift";
        if(lo.Contains("supercar")||lo.Contains("hypercar")||lo.Contains("sport"))return "sport";
        return "road";
    }

    public static Dictionary<string,CarMeta> AllCars(){
        lock(sync){
            if(scannedCars!=null)return scannedCars;
            string ac=Visibility.GameDir();
            string carsRoot=string.IsNullOrEmpty(ac)?null:Path.Combine(ac,"content","cars");
            ulong fp=ComputeDirFingerprint(carsRoot);
            var cached=TryReadCarsCache(ac,fp);
            if(cached!=null){scannedCars=cached;return cached;}
            var bag=new ConcurrentBag<CarMeta>();
            if(!string.IsNullOrEmpty(carsRoot)&&Directory.Exists(carsRoot)){
                string[] dirs=Directory.GetDirectories(carsRoot);
                Parallel.ForEach(dirs,
                    ()=>new JavaScriptSerializer{MaxJsonLength=4*1024*1024},
                    (dir,state,ser)=>{
                        string id=Path.GetFileName(dir);
                        if(!ValidFolderId(id))return ser;
                        bool hasData=File.Exists(Path.Combine(dir,"data.acd"))||File.Exists(Path.Combine(dir,"data","car.ini"));
                        if(!hasData)return ser;
                        string skinsDir=Path.Combine(dir,"skins");
                        if(!Directory.Exists(skinsDir))return ser;
                        bool hasSkin=false;
                        try{hasSkin=Directory.EnumerateDirectories(skinsDir).Any();}catch{}
                        if(!hasSkin)return ser;
                        string uiPath=Path.Combine(dir,"ui","ui_car.json");
                        var ui=ParseJson(uiPath,ser);
                        string name=Str(ui,"name");
                        if(string.IsNullOrEmpty(name))name=id.Replace('_',' ');
                        if(IsHelperCar(id,name))return ser;
                        string brand=NormalizeBrand(Str(ui,"brand"),name);
                        string cls=Str(ui,"class");
                        var tags=StrArray(ui,"tags");
                        string country=InferCarCountry(Str(ui,"country"),brand,tags);
                        int year=ExtractYear(ui,name,tags,id);
                        string author=Str(ui,"author");
                        var specs=ui!=null&&ui.ContainsKey("specs")?ui["specs"] as Dictionary<string,object>:null;
                        int top=(int)Math.Round(FirstNumber(Str(specs,"topspeed"),260));
                        if(top<80||top>520)top=260;
                        string badge=Path.Combine(dir,"ui","badge.png");
                        bag.Add(new CarMeta{
                            Id=id,Name=name,Brand=brand,Country=country,CountryCN=CountryDisplay(country),
                            Year=year,Author=author,Class=cls,Tags=tags,
                            Series=DetectSeries(id,name,brand,cls,tags),
                            Shift=DetectShift(tags,cls),Group=DetectGroup(cls,tags),
                            Power=Str(specs,"bhp"),Weight=Str(specs,"weight"),
                            PwRatio=Str(specs,"pwratio"),Torque=Str(specs,"torque"),
                            BadgePath=File.Exists(badge)?badge:"",
                            TopSpeed=top,BuiltIn=false
                        });
                        return ser;
                    },
                    ser=>{}
                );
            }
            var map=new Dictionary<string,CarMeta>(bag.Count,StringComparer.OrdinalIgnoreCase);
            foreach(var cm in bag)map[cm.Id]=cm;
            WriteCarsCache(ac,fp,map);
            scannedCars=map;
            return map;
        }
    }

    public static string[] ScanSkins(string carId){
        lock(sync){
            string[] cached;
            if(skinCache.TryGetValue(carId,out cached))return cached;
            var list=new List<string>();
            var labels=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            string ac=Visibility.GameDir();
            if(!string.IsNullOrEmpty(ac)&&ValidFolderId(carId)){
                string dir=Path.Combine(ac,"content","cars",carId,"skins");
                if(Directory.Exists(dir)){
                    foreach(string sdir in Directory.GetDirectories(dir).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
                        string skin=Path.GetFileName(sdir);
                        if(string.IsNullOrEmpty(skin)||skin.Length>100||skin.Contains("..")||skin.Contains("|")||skin.Contains(",")||skin.IndexOfAny(new[]{'\r','\n'})>=0)continue;
                        list.Add(skin);
                        string label=skin.Replace('_',' ');
                        string uiFile=Path.Combine(sdir,"ui_skin.json");
                        if(File.Exists(uiFile)){
                            string sname="",num="";
                            bool fastOk=false;
                            try{
                                string raw=File.ReadAllText(uiFile,Encoding.UTF8);
                                if(raw.Length<8192&&raw.IndexOf("\\u",StringComparison.Ordinal)<0){
                                    bool a=FastExtractJsonStr(raw,"skinname",out sname);
                                    bool b=FastExtractJsonStr(raw,"number",out num);
                                    fastOk=a||b;
                                }
                            }catch{}
                            if(!fastOk){
                                var ui=ParseJson(uiFile);
                                if(ui!=null){sname=Str(ui,"skinname");num=Str(ui,"number");}
                            }
                            if(!string.IsNullOrEmpty(sname))label=(!string.IsNullOrEmpty(num)&&!sname.Contains(num)?"#"+num+"  ":"")+sname;
                        }
                        labels[skin]=label;
                    }
                }
            }
            var arr=list.ToArray();
            skinCache[carId]=arr;
            skinLabelCache[carId]=labels;
            return arr;
        }
    }

    public static string SkinLabel(string carId,string skin){
        if(string.IsNullOrEmpty(skin))return "默认";
        lock(sync){
            Dictionary<string,string> map;
            if(!skinLabelCache.TryGetValue(carId,out map)){
                ScanSkins(carId);
                skinLabelCache.TryGetValue(carId,out map);
            }
            string val;
            if(map!=null&&map.TryGetValue(skin,out val)&&!string.IsNullOrEmpty(val))return val;
        }
        return skin.Replace('_',' ');
    }

    public static List<TrackData> ScanLocalTracks(List<TrackData> builtIn){
        lock(sync){
            if(scannedTracks!=null)return scannedTracks;
            string ac=Visibility.GameDir();
            string root=string.IsNullOrEmpty(ac)?null:Path.Combine(ac,"content","tracks");
            ulong fp=ComputeDirFingerprint(root);
            var cached=TryReadTracksCache(ac,fp,builtIn);
            if(cached!=null){scannedTracks=cached;return cached;}

            var result=new List<TrackData>(builtIn);
            var builtInKeys=new HashSet<string>(builtIn.Select(t=>t.Key),StringComparer.OrdinalIgnoreCase);
            // Enrich built-in tracks in parallel
            if(!string.IsNullOrEmpty(ac)){
                Parallel.ForEach(builtIn,
                    ()=>new JavaScriptSerializer{MaxJsonLength=4*1024*1024},
                    (bt,state,ser)=>{
                        string uiPath=bt.Layout.Length==0
                            ?Path.Combine(ac,"content","tracks",bt.Folder,"ui","ui_track.json")
                            :Path.Combine(ac,"content","tracks",bt.Folder,"ui",bt.Layout,"ui_track.json");
                        EnrichTrackMeta(bt,ParseJson(uiPath,ser));
                        return ser;
                    },ser=>{}
                );
            }
            var modBag=new ConcurrentBag<TrackData>();
            if(!string.IsNullOrEmpty(root)&&Directory.Exists(root)){
                string[] dirs=Directory.GetDirectories(root);
                Parallel.ForEach(dirs,
                    ()=>new JavaScriptSerializer{MaxJsonLength=4*1024*1024},
                    (dir,state,ser)=>{
                        string folder=Path.GetFileName(dir);
                        if(!ValidFolderId(folder))return ser;
                        string uiRoot=Path.Combine(dir,"ui");
                        if(!Directory.Exists(uiRoot))return ser;
                        string singleJson=Path.Combine(uiRoot,"ui_track.json");
                        if(File.Exists(singleJson)){
                            var td=BuildModTrack(builtInKeys,dir,folder,"",singleJson,ser);
                            if(td!=null)modBag.Add(td);
                        }
                        {
                            foreach(string sub in Directory.GetDirectories(uiRoot)){
                                string layout=Path.GetFileName(sub);
                                if(!ValidFolderId(layout))continue;
                                string lj=Path.Combine(sub,"ui_track.json");
                                if(File.Exists(lj)){
                                    var td=BuildModTrack(builtInKeys,dir,folder,layout,lj,ser);
                                    if(td!=null)modBag.Add(td);
                                }
                            }
                        }
                        return ser;
                    },ser=>{}
                );
            }
            var mods=modBag.OrderBy(t=>t.Folder,StringComparer.OrdinalIgnoreCase).ThenBy(t=>t.Layout,StringComparer.OrdinalIgnoreCase).ToList();
            var seen=new HashSet<string>(builtInKeys,StringComparer.OrdinalIgnoreCase);
            var uniqueMods=new List<TrackData>(mods.Count);
            foreach(var td in mods)if(seen.Add(td.Key)){result.Add(td);uniqueMods.Add(td);}
            WriteTracksCache(ac,fp,builtIn,uniqueMods);
            scannedTracks=result;
            return result;
        }
    }

    static TrackData BuildModTrack(HashSet<string> builtInKeys,string trackDir,string folder,string layout,string uiJson,JavaScriptSerializer ser){
        string key=folder+(layout.Length==0?"":"-"+layout);
        if(builtInKeys.Contains(key))return null;
        string dataRoot=layout.Length==0?trackDir:Path.Combine(trackDir,layout);
        if(!File.Exists(Path.Combine(dataRoot,"data","surfaces.ini")) &&
            !File.Exists(Path.Combine(trackDir,"data","surfaces.ini")) &&
            !File.Exists(Path.Combine(trackDir,TrackGrid.Ini(layout))))return null;
        var ui=ParseJson(uiJson,ser);
        int pits=(int)Math.Round(FirstNumber(Str(ui,"pitboxes"),0));
        if(pits<1)pits=2;
        double dist=FirstNumber(Str(ui,"length"),0);
        if(dist>0&&dist<100)dist*=1000;
        string rawName=Str(ui,"name");
        if(string.IsNullOrEmpty(rawName))rawName=folder.Replace('_',' ');
        string name=rawName,variant=layout.Replace('_',' ');
        int sep=rawName.IndexOf(" - ",StringComparison.Ordinal);
        if(sep>0&&sep<rawName.Length-3){
            name=rawName.Substring(0,sep).Trim();
            variant=rawName.Substring(sep+3).Trim();
        }
        string aiFile=Path.Combine(dataRoot,"ai","fast_lane.ai");
        bool hasAi=File.Exists(aiFile)&&new FileInfo(aiFile).Length>=128&&File.Exists(Path.Combine(dataRoot,"data","surfaces.ini"));
        var td=new TrackData{
            Folder=folder,Layout=layout,Name=name,Variant=variant,
            Boxes=pits,Meters=(int)Math.Round(dist),Kind=hasAi?"mod":"solo",LocalMod=true
        };
        EnrichTrackMeta(td,ui);
        return td;
    }

    static void EnrichTrackMeta(TrackData td,Dictionary<string,object> ui){
        var tags=StrArray(ui,"tags");
        string country=NormalizeCountry(Str(ui,"country"));
        if(string.IsNullOrEmpty(country)&&tags.Length>0){
            foreach(string t in tags){
                string c=NormalizeCountry(t.TrimStart('#'));
                if(countryCNMap.ContainsKey(c)){country=c;break;}
            }
        }
        td.Country=country;
        td.CountryCN=CountryDisplay(country);
        td.City=Str(ui,"city");
        td.Author=Str(ui,"author");
        td.Tags=tags;
        td.TagsText=string.Join(" ",tags);
        td.Year=ExtractYear(ui,td.FullName,tags,td.Key);
        td.Category=DetectTrackCategory(td.Name,td.Variant,tags,td.Special);
    }

    static string FileStamp(string path){
        if(!File.Exists(path))return "0:0";
        var fi=new FileInfo(path);
        return fi.Length+":"+fi.LastWriteTimeUtc.Ticks;
    }

    // Preserve wire order and every per-car stamp/digest check. Only parallelize
    // regular read-only files, never the staging of an unpacked data directory.
    public static string[] HashRoster(string[] models){
        var result=new string[models.Length];
        string ac=Visibility.GameDir();
        if(string.IsNullOrEmpty(ac)||models.Length<4)return models.Select(CarDataHash).ToArray();
        var regular=new List<int>(models.Length);
        for(int i=0;i<models.Length;i++){
            if(ValidFolderId(models[i])&&File.Exists(Path.Combine(ac,"content","cars",models[i],"data.acd")))regular.Add(i);
            else result[i]=CarDataHash(models[i]);
        }
        try{
            Parallel.ForEach(regular,new ParallelOptions{MaxDegreeOfParallelism=Math.Min(3,Environment.ProcessorCount)},
                i=>{result[i]=CarDataHash(models[i]);});
        }catch(AggregateException e){throw e.GetBaseException();}
        return result;
    }
    public static string CarDataHash(string carId){
        string ac=Visibility.GameDir();
        if(string.IsNullOrEmpty(ac)||!ValidFolderId(carId))return "";
        string acd=Path.Combine(ac,"content","cars",carId,"data.acd");
        string dataDir=Path.Combine(ac,"content","cars",carId,"data");
        if(!File.Exists(acd)&&File.Exists(Path.Combine(dataDir,"car.ini")))acd=RacePackage.ForRoom(carId);
        string stamp;
        if(File.Exists(acd)){
            stamp="acd|"+FileStamp(acd);
        }else if(Directory.Exists(dataDir)){
            var inis=Directory.GetFiles(dataDir,"*.ini").OrderBy(x=>Path.GetFileName(x),StringComparer.OrdinalIgnoreCase).ToArray();
            long totalLen=0,maxTicks=0;
            foreach(var f in inis){var fi=new FileInfo(f);totalLen+=fi.Length;if(fi.LastWriteTimeUtc.Ticks>maxTicks)maxTicks=fi.LastWriteTimeUtc.Ticks;}
            stamp="dir|"+inis.Length+"|"+totalLen+"|"+maxTicks;
        }else return "";
        lock(sync){
            Tuple<string,string> cached;
            if(hashCache.TryGetValue(carId,out cached)&&cached.Item1==stamp)return cached.Item2;
        }
        string result="";
        if(File.Exists(acd)){
            using(var sha=SHA256.Create())using(var s=File.OpenRead(acd))
                result=BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");
        }else if(Directory.Exists(dataDir)){
            using(var sha=SHA256.Create())using(var ms=new MemoryStream()){
                foreach(var f in Directory.GetFiles(dataDir,"*.ini").OrderBy(x=>Path.GetFileName(x),StringComparer.OrdinalIgnoreCase)){
                    byte[] n=Encoding.UTF8.GetBytes(Path.GetFileName(f).ToLowerInvariant()+"=");
                    byte[] b=File.ReadAllBytes(f);
                    ms.Write(n,0,n.Length);ms.Write(b,0,b.Length);
                }
                result=BitConverter.ToString(sha.ComputeHash(ms.ToArray())).Replace("-","");
            }
        }
        lock(sync)hashCache[carId]=Tuple.Create(stamp,result);
        return result;
    }

    // Standard AC data.acd reader (XOR key derived from car folder name).
    static byte[] AcdKey(string carId){
        string s=carId.ToLowerInvariant();
        int k1=0;foreach(char c in s)k1+=c;k1&=0xff;
        int k2=0;for(int i=0;i<s.Length-1;i+=2)k2=k2*s[i]-s[i+1];k2&=0xff;
        int k3=0;for(int i=1;i<s.Length-3;i+=3)k3=k3*s[i]/((s[i+1]+0x1b)==0?1:(s[i+1]+0x1b))+-0x1b-s[i-1];k3&=0xff;
        int k4=0x1683;for(int i=1;i<s.Length;i++)k4-=s[i];k4&=0xff;
        int k5=0x42;for(int i=1;i<s.Length-4;i+=4)k5=(s[i]+0xf)*k5*(s[i-1]+0xf)+0x16;k5&=0xff;
        int k6=0x65;for(int i=0;i<s.Length-2;i+=2)k6-=s[i];k6&=0xff;
        int k7=0xab;for(int i=0;i<s.Length-2;i+=2)k7%=Math.Max(1,(int)s[i]);k7&=0xff;
        int k8=0xab;for(int i=0;i<s.Length-1;i++)k8=k8/Math.Max(1,(int)s[i])+s[i+1];k8&=0xff;
        string keyStr=string.Format(CultureInfo.InvariantCulture,"{0}-{1}-{2}-{3}-{4}-{5}-{6}-{7}",k1,k2,k3,k4,k5,k6,k7,k8);
        return Encoding.ASCII.GetBytes(keyStr);
    }

    static Dictionary<string,string> ReadCarDataFiles(string carDir,string carId){
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string dataDir=Path.Combine(carDir,"data");
        if(Directory.Exists(dataDir)&&File.Exists(Path.Combine(dataDir,"car.ini"))){
            foreach(string name in new[]{"car.ini","engine.ini","drivetrain.ini","tyres.ini","brakes.ini"}){
                string p=Path.Combine(dataDir,name);
                if(File.Exists(p))files[name]=File.ReadAllText(p,Encoding.UTF8);
            }
            if(files.Count>0)return files;
        }
        string acd=Path.Combine(carDir,"data.acd");
        if(!File.Exists(acd))return files;
        try{
            byte[] key=AcdKey(carId);
            using(var fs=File.OpenRead(acd))using(var br=new BinaryReader(fs)){
                if(fs.Length<8)return files;
                int first=br.ReadInt32();
                if(first==-1111){
                    br.ReadInt32(); // skip version/padding
                }else fs.Position=0;
                while(fs.Position+4<=fs.Length){
                    int nameLen=br.ReadInt32();
                    if(nameLen<=0||nameLen>256||fs.Position+nameLen+4>fs.Length)break;
                    string fname=Encoding.ASCII.GetString(br.ReadBytes(nameLen));
                    int dataLen=br.ReadInt32();
                    if(dataLen<0||dataLen>2*1024*1024||fs.Position+(long)dataLen*4>fs.Length)break;
                    bool want=fname.Equals("car.ini",StringComparison.OrdinalIgnoreCase)||
                        fname.Equals("engine.ini",StringComparison.OrdinalIgnoreCase)||
                        fname.Equals("drivetrain.ini",StringComparison.OrdinalIgnoreCase)||
                        fname.Equals("tyres.ini",StringComparison.OrdinalIgnoreCase)||
                        fname.Equals("brakes.ini",StringComparison.OrdinalIgnoreCase);
                    if(!want){fs.Position+=(long)dataLen*4;continue;}
                    var buf=new byte[dataLen];
                    for(int i=0;i<dataLen;i++){
                        int raw=br.ReadInt32();
                        buf[i]=(byte)((raw-key[i%key.Length])&0xff);
                    }
                    files[fname]=Encoding.UTF8.GetString(buf);
                }
            }
        }catch{}
        return files;
    }

    static double IniVal(string text,string section,string key,double fallback){
        if(string.IsNullOrEmpty(text))return fallback;
        var sec=Regex.Match(text,@"(?ims)^\["+Regex.Escape(section)+@"\][^\r\n]*\r?\n(.*?)(?=^\[|\z)");
        if(!sec.Success)return fallback;
        var m=Regex.Match(sec.Groups[1].Value,@"(?im)^[ \t]*"+Regex.Escape(key)+@"[ \t]*=[ \t]*(-?\d+(?:\.\d+)?)");
        double v;
        return m.Success&&double.TryParse(m.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out v)?v:fallback;
    }

    public static string BuildVehicleProfile(string carId,out int topSpeed){
        lock(sync){
            string cached;
            if(profileCache.TryGetValue(carId,out cached)){
                var m=Regex.Match(cached,@"TopSpeedKph:\s*([0-9.]+)");
                topSpeed=m.Success?(int)Math.Ceiling(double.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture)):260;
                return cached;
            }
        }
        string ac=Visibility.GameDir();
        string carDir=string.IsNullOrEmpty(ac)?null:Path.Combine(ac,"content","cars",carId);
        var ui=carDir==null?null:ParseJson(Path.Combine(carDir,"ui","ui_car.json"));
        var specs=ui!=null&&ui.ContainsKey("specs")?ui["specs"] as Dictionary<string,object>:null;
        var files=carDir!=null&&Directory.Exists(carDir)?ReadCarDataFiles(carDir,carId):new Dictionary<string,string>();

        string carIni,engIni,drvIni,tyreIni,brkIni;
        files.TryGetValue("car.ini",out carIni);
        files.TryGetValue("engine.ini",out engIni);
        files.TryGetValue("drivetrain.ini",out drvIni);
        files.TryGetValue("tyres.ini",out tyreIni);
        files.TryGetValue("brakes.ini",out brkIni);

        double mass=IniVal(carIni,"BASIC","TOTALMASS",FirstNumber(Str(specs,"weight"),1300));
        if(mass<350||mass>4000)mass=1300;
        double bhp=FirstNumber(Str(specs,"bhp"),350);
        if(bhp<40||bhp>2500)bhp=350;
        double powerKw=Math.Round(bhp*0.7457,3);
        double top=FirstNumber(Str(specs,"topspeed"),0);
        double idleRpm=IniVal(engIni,"ENGINE_DATA","MINIMUM",1200);
        if(idleRpm<500||idleRpm>6000)idleRpm=1200;
        double maxRpm=IniVal(engIni,"ENGINE_DATA","LIMITER",8000);
        if(maxRpm<3000||maxRpm>22000)maxRpm=8000;
        if(idleRpm>=maxRpm-500)idleRpm=Math.Min(1200,maxRpm/3);
        double upRpm=IniVal(drvIni,"AUTO_SHIFTER","UP",maxRpm*0.95);
        if(upRpm<idleRpm+500||upRpm>maxRpm)upRpm=Math.Round(maxRpm*0.95);

        double tyreRadius=IniVal(tyreIni,"REAR","RADIUS",IniVal(tyreIni,"FRONT","RADIUS",0.325));
        if(tyreRadius<0.2||tyreRadius>0.55)tyreRadius=0.325;
        double tyreDiam=Math.Round(tyreRadius*2.0,3);

        int gearCount=(int)Math.Round(IniVal(drvIni,"GEARS","COUNT",6));
        if(gearCount<3||gearCount>9)gearCount=6;
        double finalRatio=IniVal(drvIni,"GEARS","FINAL",3.6);
        if(finalRatio<1.5||finalRatio>8.0)finalRatio=3.6;

        var ratios=new List<double>();
        for(int g=1;g<=gearCount;g++){
            double r=IniVal(drvIni,"GEARS","GEAR_"+g,-1);
            if(r>0.3&&r<6.5)ratios.Add(r);
        }
        double circum=Math.PI*tyreDiam;
        var rpmPerKph=new List<double>();
        if(ratios.Count>=3&&ratios.Zip(ratios.Skip(1),(a,b)=>a-b).All(gap=>gap>0.0001)){
            gearCount=ratios.Count;
            foreach(double r in ratios){
                double val=(r*finalRatio)/(circum*0.06);
                rpmPerKph.Add(Math.Round(val,5));
            }
            double gearTop=maxRpm/rpmPerKph[rpmPerKph.Count-1];
            if(top<80||top>520)top=Math.Min(420,Math.Max(140,gearTop*0.96));
        }else{
            if(top<80||top>520)top=Math.Min(360,Math.Max(160,120+Math.Pow(powerKw/mass*1000.0,0.45)*16));
            double topRatio=maxRpm/(top*1.04);
            for(int g=0;g<gearCount;g++){
                double t=gearCount==1?1.0:(double)g/(gearCount-1);
                double mult=Math.Pow(3.2,1.0-t);
                rpmPerKph.Add(Math.Round(topRatio*mult,5));
            }
        }
        topSpeed=(int)Math.Ceiling(top);

        double accel=FirstNumber(Str(specs,"acceleration"),0);
        if(accel<1.5||accel>20)accel=Math.Round(Math.Max(2.2,Math.Min(12.0,3.0+0.68*(mass/Math.Max(50,powerKw)))),3);
        string cls=(Str(ui,"class")+" "+string.Join(" ",StrArray(ui,"tags"))).ToLowerInvariant();
        bool openWheel=cls.Contains("f1")||cls.Contains("f2")||cls.Contains("f3")||cls.Contains("formula")||cls.Contains("lmp")||cls.Contains("prototype");
        bool raceCar=openWheel||cls.Contains("race")||cls.Contains("gt3")||cls.Contains("gt2")||cls.Contains("gte")||cls.Contains("tcr");
        double lateralG=openWheel?2.6:raceCar?1.65:1.22;
        double brakeDecel=openWheel?20.0:raceCar?15.8:12.2;
        double brkTorque=IniVal(brkIni,"DATA","MAX_TORQUE",0);
        if(brkTorque>500)brakeDecel=Math.Round(Math.Max(10.0,Math.Min(20.0,(brkTorque*2.1)/(mass*tyreRadius))),3);

        string sourceLabel=ratios.Count>=3?"ui_car.json + car physics":"ui_car.json estimate";
        var sb=new StringBuilder();
        sb.AppendLine("      - Model: \""+carId+"\"");
        sb.AppendLine("        Source: "+sourceLabel);
        sb.AppendLine("        MassKg: "+mass.ToString("0.###",CultureInfo.InvariantCulture));
        sb.AppendLine("        PowerKw: "+powerKw.ToString("0.###",CultureInfo.InvariantCulture));
        sb.AppendLine("        TopSpeedKph: "+topSpeed.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("        ZeroToHundredSeconds: "+accel.ToString("0.###",CultureInfo.InvariantCulture));
        sb.AppendLine("        MaxBrakeDeceleration: "+brakeDecel.ToString("0.###",CultureInfo.InvariantCulture));
        sb.AppendLine("        LateralGripG: "+lateralG.ToString("0.##",CultureInfo.InvariantCulture));
        sb.AppendLine("        TyreDiameterMeters: "+tyreDiam.ToString("0.###",CultureInfo.InvariantCulture));
        sb.AppendLine("        EngineIdleRpm: "+((int)Math.Round(idleRpm)).ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("        EngineMaxRpm: "+((int)Math.Round(maxRpm)).ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("        GearCount: "+gearCount.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("        UpshiftRpm: "+((int)Math.Round(upRpm)).ToString(CultureInfo.InvariantCulture));
        sb.Append("        GearRpmPerKph: ["+string.Join(", ",rpmPerKph.Select(v=>v.ToString("0.######",CultureInfo.InvariantCulture)))+"]");
        string res=sb.ToString();
        lock(sync)profileCache[carId]=res;
        return res;
    }

    static void CopyIfChanged(string src,string dst){
        if(!File.Exists(src))return;
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        if(File.Exists(dst)){
            var a=new FileInfo(src);var b=new FileInfo(dst);
            if(a.Length==b.Length&&a.LastWriteTimeUtc==b.LastWriteTimeUtc)return;
        }
        File.Copy(src,dst,true);
    }

    public static void SyncCarToEngine(string carId){
        string dstCar=Path.Combine(AppFiles.Root,"engine","content","cars",carId);
        string ac=Visibility.GameDir();
        if(string.IsNullOrEmpty(ac))return;
        string srcCar=Path.Combine(ac,"content","cars",carId);
        string srcAcd=RacePackage.ForRoom(carId);
        if(srcAcd==null)throw new FileNotFoundException("找不到车辆物理数据 "+carId+"。请在 CM 检查车辆。");
        if(File.Exists(srcAcd)){
            CopyIfChanged(srcAcd,Path.Combine(dstCar,"data.acd"));
            return;
        }
        string srcData=Path.Combine(srcCar,"data");
        if(Directory.Exists(srcData)){
            string dstData=Path.Combine(dstCar,"data");
            Directory.CreateDirectory(dstData);
            foreach(var f in Directory.GetFiles(srcData,"*",SearchOption.AllDirectories)){
                string rel=f.Substring(srcData.Length+1);
                CopyIfChanged(f,Path.Combine(dstData,rel));
            }
        }
    }

    public static void SyncTrackToEngine(TrackData track,bool needAi){
        string ac=Visibility.GameDir();
        if(string.IsNullOrEmpty(ac))return;
        string srcTrack=Path.Combine(ac,"content","tracks",track.Folder);
        string dstTrack=Path.Combine(AppFiles.Root,"engine","content","tracks",track.Folder);
        string srcRoot=track.Layout.Length==0?srcTrack:Path.Combine(srcTrack,track.Layout);
        string dstRoot=track.Layout.Length==0?dstTrack:Path.Combine(dstTrack,track.Layout);
        string modelsName=track.Layout.Length==0?"models.ini":"models_"+track.Layout+".ini";
        CopyIfChanged(Path.Combine(srcTrack,modelsName),Path.Combine(dstTrack,modelsName));
        CopyIfChanged(Path.Combine(srcRoot,"data","surfaces.ini"),Path.Combine(dstRoot,"data","surfaces.ini"));
        if(needAi){
            string src=Path.Combine(srcRoot,"ai","fast_lane.ai"),dst=Path.Combine(dstRoot,"ai","fast_lane.ai");
            if(!RacePhysicsCompatibility.WriteServerLine(track,src,dst))CopyIfChanged(src,dst);
        }
    }

    public static void EnsurePhysicsAsset(TrackData track,string[] uniqueModels,string targetPath,Action<string> progress){
        bool allBuiltInCars=uniqueModels.All(m=>Garage.IsBuiltIn(m));
        if(!track.LocalMod&&allBuiltInCars&&File.Exists(track.Physics)){
            CopyIfChanged(track.Physics,targetPath);
            return;
        }
        string ac=Visibility.GameDir();
        if(string.IsNullOrEmpty(ac))throw new IOException("未找到神力科莎安装目录，无法准备自定义赛道或车辆的 AI 物理数据。");
        var sorted=uniqueModels.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();
        string trFolder=Path.Combine(ac,"content","tracks",track.Folder);
        string trRoot=track.Layout.Length==0?trFolder:Path.Combine(trFolder,track.Layout);
        string trModels=track.Layout.Length==0?"models.ini":"models_"+track.Layout+".ini";
        var keyBuilder=new StringBuilder(track.Key)
            .Append("|tr:")
            .Append(FileStamp(Path.Combine(trFolder,trModels))).Append(',')
            .Append(FileStamp(Path.Combine(trRoot,"data","surfaces.ini"))).Append(',')
            .Append(FileStamp(Path.Combine(trRoot,"ai","fast_lane.ai")));
        keyBuilder.Append(RacePhysicsCompatibility.Revision(track,trFolder));
        var rosterHashes=HashRoster(sorted);
        for(int i=0;i<sorted.Length;i++){
            keyBuilder.Append('|').Append(sorted[i]).Append(':').Append(rosterHashes[i]);
        }
        string hash;
        using(var sha=SHA256.Create())
            hash=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(keyBuilder.ToString()))).Replace("-","").Substring(0,20);
        string engineDir=Path.Combine(AppFiles.Root,"engine");
        string cacheDir=Path.Combine(engineDir,"physics-cache");
        Directory.CreateDirectory(cacheDir);
        string cached=Path.Combine(cacheDir,hash+".bin");
        bool usable=File.Exists(cached);
        if(usable){
            try{usable=RacePhysicsCompatibility.Capacity(cached)>=2;}
            catch(IOException){usable=false;}
            catch(InvalidDataException){usable=false;}
            catch(Exception e){if(!(e is ArgumentException||e is OverflowException))throw;usable=false;}
        }
        if(!usable){
            if(progress!=null)progress("首次使用新赛道/新车辆，正在自动准备 AI 物理数据…");
            string tmp=cached+"."+Guid.NewGuid().ToString("N").Substring(0,6)+".tmp";
            try{
                RacePhysicsCompatibility.Prepare(track,sorted,ac,tmp,progress,
                    (input,cars)=>CompilePhysics(track,input,cars,engineDir,cacheDir,tmp));
                if(RacePhysicsCompatibility.Capacity(tmp)<2)throw new InvalidDataException("未生成足够的正赛发车位。");
                if(File.Exists(cached))File.Replace(tmp,cached,null);
                else try{File.Move(tmp,cached);}catch(IOException){if(!File.Exists(cached)||RacePhysicsCompatibility.Capacity(cached)<2)throw;}
            }finally{
                try{if(File.Exists(tmp))File.Delete(tmp);}catch(IOException){}
            }
        }
        CopyIfChanged(cached,targetPath);
    }
    internal static void CompilePhysics(TrackData track,string ac,string[] sorted,string engineDir,string cacheDir,string tmp){
        // A single separator requests a track-only build. An empty argument is rejected.
        var argList=new List<string>{"--prepare-race-physics","--ac-root","\""+ac+"\"","--track",track.Folder};
        if(track.Layout.Length>0){argList.Add("--track-config");argList.Add(track.Layout);}
        argList.Add("--cars");argList.Add("\""+(sorted.Length==0?";":string.Join(";",sorted))+"\"");
        argList.Add("--physics-output");argList.Add("\""+tmp+"\"");
        var psi=new ProcessStartInfo(Path.Combine(engineDir,"AssettoServer.exe"),string.Join(" ",argList)){
            WorkingDirectory=cacheDir,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        using(var p=Process.Start(psi)){
            var outTask=p.StandardOutput.ReadToEndAsync();
            var errTask=p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(90000)){try{p.Kill();}catch{}throw new IOException("准备 AI 物理数据超时。此 Mod 赛道可能几何过于复杂或缺少有效 AI 路线。");}
            if(p.ExitCode!=0||!File.Exists(tmp)){
                string err=(errTask.Result+"\n"+outTask.Result).Trim();
                throw new IOException(RacePhysicsCompatibility.Reason(err));
            }
            outTask.Wait();errTask.Wait();
        }
    }
}
