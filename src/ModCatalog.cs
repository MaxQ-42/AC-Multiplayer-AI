using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Automatically scans the local Assetto Corsa installation (vanilla + all mods),
// extracts vehicle physics profiles from data.acd / data/, syncs server assets,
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

    public sealed class CarMeta {
        public string Id,Name,Brand,Group,Shift,Class;
        public string[] Tags;
        public int TopSpeed;
        public bool BuiltIn;
    }

    public static void Refresh(){
        lock(sync){
            scannedCars=null;scannedTracks=null;
            skinCache.Clear();skinLabelCache.Clear();profileCache.Clear();hashCache.Clear();
        }
        TrackData.Reload();
        Garage.Reload();
    }

    static string CleanJson(string raw){
        if(string.IsNullOrEmpty(raw))return "{}";
        raw=raw.TrimStart('\uFEFF');
        // AC mod ui_car.json / ui_track.json files often contain raw control chars or trailing commas.
        var sb=new StringBuilder(raw.Length);
        bool inStr=false,esc=false;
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
                sb.Append(c);
            }
        }
        string cleaned=Regex.Replace(sb.ToString(),@",(\s*[\}\]])","$1");
        return cleaned;
    }

    static Dictionary<string,object> ParseJson(string path){
        try{
            if(!File.Exists(path)||new FileInfo(path).Length>4*1024*1024)return null;
            string raw=File.ReadAllText(path,Encoding.UTF8);
            return json.Deserialize<Dictionary<string,object>>(CleanJson(raw));
        }catch{return null;}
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
            var map=new Dictionary<string,CarMeta>(StringComparer.OrdinalIgnoreCase);
            string ac=Visibility.GameDir();
            string carsRoot=string.IsNullOrEmpty(ac)?null:Path.Combine(ac,"content","cars");
            if(!string.IsNullOrEmpty(carsRoot)&&Directory.Exists(carsRoot)){
                foreach(string dir in Directory.GetDirectories(carsRoot)){
                    string id=Path.GetFileName(dir);
                    if(!ValidFolderId(id))continue;
                    bool hasData=File.Exists(Path.Combine(dir,"data.acd"))||File.Exists(Path.Combine(dir,"data","car.ini"));
                    if(!hasData)continue;
                    string skinsDir=Path.Combine(dir,"skins");
                    if(!Directory.Exists(skinsDir))continue;
                    bool hasSkin=false;
                    try{hasSkin=Directory.EnumerateDirectories(skinsDir).Any();}catch{}
                    if(!hasSkin)continue;
                    string uiPath=Path.Combine(dir,"ui","ui_car.json");
                    var ui=ParseJson(uiPath);
                    string name=Str(ui,"name");
                    if(string.IsNullOrEmpty(name))name=id.Replace('_',' ');
                    if(IsHelperCar(id,name))continue;
                    string brand=Str(ui,"brand");
                    string cls=Str(ui,"class");
                    var tags=StrArray(ui,"tags");
                    var specs=ui!=null&&ui.ContainsKey("specs")?ui["specs"] as Dictionary<string,object>:null;
                    int top=(int)Math.Round(FirstNumber(Str(specs,"topspeed"),260));
                    if(top<80||top>520)top=260;
                    map[id]=new CarMeta{
                        Id=id,Name=name,Brand=brand,Class=cls,Tags=tags,
                        Shift=DetectShift(tags,cls),Group=DetectGroup(cls,tags),
                        TopSpeed=top,BuiltIn=false
                    };
                }
            }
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
                        var ui=ParseJson(Path.Combine(sdir,"ui_skin.json"));
                        if(ui!=null){
                            string sname=Str(ui,"skinname"),num=Str(ui,"number");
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
            var result=new List<TrackData>(builtIn);
            var seen=new HashSet<string>(builtIn.Select(t=>t.Key),StringComparer.OrdinalIgnoreCase);
            string ac=Visibility.GameDir();
            string root=string.IsNullOrEmpty(ac)?null:Path.Combine(ac,"content","tracks");
            if(!string.IsNullOrEmpty(root)&&Directory.Exists(root)){
                foreach(string dir in Directory.GetDirectories(root).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
                    string folder=Path.GetFileName(dir);
                    if(!ValidFolderId(folder))continue;
                    string uiRoot=Path.Combine(dir,"ui");
                    if(!Directory.Exists(uiRoot))continue;
                    string singleJson=Path.Combine(uiRoot,"ui_track.json");
                    if(File.Exists(singleJson)){
                        TryAddTrack(result,seen,dir,folder,"",singleJson);
                    }else{
                        foreach(string sub in Directory.GetDirectories(uiRoot).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
                            string layout=Path.GetFileName(sub);
                            if(!ValidFolderId(layout))continue;
                            string lj=Path.Combine(sub,"ui_track.json");
                            if(File.Exists(lj))TryAddTrack(result,seen,dir,folder,layout,lj);
                        }
                    }
                }
            }
            scannedTracks=result;
            return result;
        }
    }

    static void TryAddTrack(List<TrackData> list,HashSet<string> seen,string trackDir,string folder,string layout,string uiJson){
        string key=folder+(layout.Length==0?"":"-"+layout);
        if(seen.Contains(key))return;
        string dataRoot=layout.Length==0?trackDir:Path.Combine(trackDir,layout);
        if(!File.Exists(Path.Combine(dataRoot,"data","surfaces.ini")))return;
        var ui=ParseJson(uiJson);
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
        bool hasAi=File.Exists(aiFile)&&new FileInfo(aiFile).Length>=128;
        seen.Add(key);
        list.Add(new TrackData{
            Folder=folder,Layout=layout,Name=name,Variant=variant,
            Boxes=pits,Meters=(int)Math.Round(dist),Kind=hasAi?"mod":"solo",LocalMod=true
        });
    }

    static string FileStamp(string path){
        if(!File.Exists(path))return "0:0";
        var fi=new FileInfo(path);
        return fi.Length+":"+fi.LastWriteTimeUtc.Ticks;
    }

    public static string CarDataHash(string carId){
        string ac=Visibility.GameDir();
        if(string.IsNullOrEmpty(ac)||!ValidFolderId(carId))return "";
        string acd=Path.Combine(ac,"content","cars",carId,"data.acd");
        string dataDir=Path.Combine(ac,"content","cars",carId,"data");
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
        if(ratios.Count>=3){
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
        double brakeDecel=openWheel?24.0:raceCar?15.8:12.2;
        double brkTorque=IniVal(brkIni,"DATA","MAX_TORQUE",0);
        if(brkTorque>500)brakeDecel=Math.Round(Math.Max(10.0,Math.Min(32.0,(brkTorque*2.1)/(mass*tyreRadius))),3);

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
        string srcAcd=Path.Combine(srcCar,"data.acd");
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
        if(needAi)CopyIfChanged(Path.Combine(srcRoot,"ai","fast_lane.ai"),Path.Combine(dstRoot,"ai","fast_lane.ai"));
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
        foreach(string m in sorted){
            keyBuilder.Append('|').Append(m).Append(':').Append(CarDataHash(m));
        }
        string hash;
        using(var sha=SHA256.Create())
            hash=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(keyBuilder.ToString()))).Replace("-","").Substring(0,20);
        string engineDir=Path.Combine(AppFiles.Root,"engine");
        string cacheDir=Path.Combine(engineDir,"physics-cache");
        Directory.CreateDirectory(cacheDir);
        string cached=Path.Combine(cacheDir,hash+".bin");
        if(!File.Exists(cached)){
            if(progress!=null)progress("首次使用新赛道/新车辆，正在自动准备 AI 物理数据…");
            string tmp=cached+"."+Guid.NewGuid().ToString("N").Substring(0,6)+".tmp";
            var argList=new List<string>{"--prepare-race-physics","--ac-root","\""+ac+"\"","--track",track.Folder};
            if(track.Layout.Length>0){argList.Add("--track-config");argList.Add(track.Layout);}
            argList.Add("--cars");argList.Add("\""+string.Join(";",sorted)+"\"");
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
                    string tail=err.Length>220?err.Substring(err.Length-220):err;
                    try{if(File.Exists(tmp))File.Delete(tmp);}catch{}
                    throw new IOException("无法为此赛道和车辆生成 AI 物理数据。"+(tail.Length>0?"\n"+tail:""));
                }
            }
            if(File.Exists(cached))File.Replace(tmp,cached,null);else File.Move(tmp,cached);
        }
        CopyIfChanged(cached,targetPath);
    }
}
