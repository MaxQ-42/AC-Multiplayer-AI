using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;

internal static class TrackClock {
    static readonly CultureInfo C=CultureInfo.InvariantCulture;
    internal sealed class Site {
        public double Lat,Lon;
        public string Zone,Source;
        public bool Valid {get{return Lat>=-90&&Lat<=90&&Lon>=-180&&Lon<=180&&(Lat!=0||Lon!=0);}}
    }
    static readonly string Grid;
    static readonly string[] Names;
    internal static readonly string[] Choices;
    static readonly Dictionary<string,Site> Centers=new Dictionary<string,Site>(StringComparer.OrdinalIgnoreCase);
    static TrackClock(){
        using(var input=new MemoryStream(Convert.FromBase64String(TrackZoneTable.Payload)))
        using(var gzip=new GZipStream(input,CompressionMode.Decompress))
        using(var reader=new StreamReader(gzip)){
            var parts=reader.ReadToEnd().Split('\n');
            Grid=parts[0];Names=parts[1].Split(',');
            foreach(string row in parts[3].Split(';')){
                string[] p=row.Split('|');
                Centers[p[0]]=new Site{Zone=p[0],Lat=double.Parse(p[1],C),Lon=double.Parse(p[2],C),Source="手动时区 · 代表城市"};
            }
            Choices=new[]{"自动 · 赛道当地时间"}.Concat(Centers.Keys.OrderBy(k=>k,StringComparer.Ordinal)).ToArray();
        }
    }
    // Decode the CC0 tz-lookup grid with half-open longitude/latitude cells.
    internal static string ZoneAt(double lat,double lon){
        if(lat>=90||lat< -90||lon< -180||lon>180)return null;
        double x=48*(180+lon)/360.00000000000006,y=24*(90-lat)/180.00000000000003;
        int cell=48*(int)y+(int)x,offset=-1;
        for(int depth=0;depth<32;depth++){
            int v=56*Grid[cell*2]+Grid[cell*2+1]-1995;
            int index=v+Names.Length-3136;
            if(index>=0)return Names[index];
            offset+=v+1;x=(x-(int)x)*2;y=(y-(int)y)*2;
            cell=1152+4*offset+2*(int)y+(int)x;
        }
        return null;
    }
    static double Coord(string s){
        var m=Regex.Matches(s,@"[-+]?\d+(?:\.\d+)?");
        if(m.Count==0||m.Count>3)return double.NaN;
        double v=double.Parse(m[0].Value,C),a=Math.Abs(v);
        if(m.Count>1)a+=double.Parse(m[1].Value,C)/60;
        if(m.Count>2)a+=double.Parse(m[2].Value,C)/3600;
        return v<0||Regex.IsMatch(s,@"[WS]\s*$",RegexOptions.IgnoreCase)?-a:a;
    }
    static Site Known(string id){
        // Several layouts ship with coordinates copied verbatim from another venue.
        string k=id.ToLowerInvariant();
        if(Regex.IsMatch(k,@"^(rt_daytona|daytonaoval|daytona_2017|daytona_roadcourse)$"))return Map(29.18556,-81.06806,"America/New_York");
        if(Regex.IsMatch(k,"^(chq_)?abu_dhabi|^acu_yasmarina"))return Map(24.467,54.603,"Asia/Dubai");
        if(k=="estoril_2021")return Map(38.754,-9.394,"Europe/Lisbon");
        if(k=="spa")return Map(50.4552,5.95238,"Europe/Brussels");
        if(k=="monza"||k=="ks_monza66")return Map(45.616,9.282,"Europe/Rome");
        if(k=="ks_barcelona")return Map(41.57,2.261,"Europe/Madrid");
        if(k=="ks_zandvoort")return Map(52.388,4.54,"Europe/Amsterdam");
        if(k=="ks_red_bull_ring"||k=="fn_redbullring")return Map(47.22,14.765,"Europe/Vienna");
        if(k=="madrid_2026")return Map(40.465,-3.618,"Europe/Madrid");
        if(k=="jr_road_atlanta_2022")return Map(34.152,-83.817,"America/New_York");
        if(k=="dr_pikes")return Map(38.84,-105.04,"America/Denver");
        if(k=="montreal")return Map(45.502,-73.522,"America/Toronto");
        if(k=="ozarks_raceway")return Map(38.37,-92.83,"America/Chicago");
        if(k=="pc_ningbo_cec")return Map(29.76,121.9,"Asia/Shanghai");
        if(k=="rally_kenya_circle")return Map(-1.292,36.822,"Africa/Nairobi");
        if(k=="st_zhejiang")return Map(30.06,120.42,"Asia/Shanghai");
        if(k=="rt_macau"||k=="macau")return Map(22.2,113.55,"Asia/Macau");
        if(k=="jeddah21"||k=="jeddah_2021_chq")return Map(21.63,39.104,"Asia/Riyadh");
        if(k.StartsWith("shanghai_v2")||k=="tr_shanghai")return Map(31.339,121.22,"Asia/Shanghai");
        if(k=="acf_shanghainfs")return Map(31.23,121.47,"Asia/Shanghai");
        if(k=="aa_ims")return Map(39.795,-86.234,"America/Indiana/Indianapolis");
        if(k=="sanya_eprix_s5")return Map(18.35,109.74,"Asia/Shanghai");
        if(k=="cape_town_eprix")return Map(-33.905,18.409,"Africa/Johannesburg");
        if(k=="monaco_2020")return Map(43.74,7.43,"Europe/Monaco");
        if(k=="tokyo_eprix_rf2")return Map(35.63,139.8,"Asia/Tokyo");
        return null;
    }
    static Site Map(double lat,double lon,string zone){return new Site{Lat=lat,Lon=lon,Zone=zone,Source="赛道资料"};}
    static string Setting(string ini,string name){
        return Regex.Match(ini,@"(?im)^\s*"+name+@"\s*=\s*([^;\r\n]+)").Groups[1].Value.Trim();
    }
    static Site FromCsp(string ac,TrackData track){
        foreach(string path in new[]{Path.Combine(ac,@"content\tracks",track.Folder,track.Layout,@"extension\ext_config.ini"),
              Path.Combine(ac,@"content\tracks",track.Folder,@"extension\ext_config.ini"),Path.Combine(ac,@"extension\config\data_track_params.ini")}){
            if(!File.Exists(path))continue;
            string ini=File.ReadAllText(path);
            string section=Path.GetFileName(path)=="ext_config.ini"?"WEATHER_FX":track.Folder;
            var m=Regex.Match(ini,@"(?ims)^\s*\["+Regex.Escape(section)+@"\][^\n]*\n(.*?)(?=^\s*\[|\z)");
            if(!m.Success)continue;
            string body=m.Groups[1].Value;
            double x,y;
            if(!double.TryParse(Setting(body,"LATITUDE"),NumberStyles.Float,C,out x)||!double.TryParse(Setting(body,"LONGITUDE"),NumberStyles.Float,C,out y))continue;
            var z=Setting(body,"TIMEZONE(?:_ID)?");
            var p=new Site{Lat=x,Lon=y,Zone=z,Source="CSP"};
            if(!p.Valid)continue;
            if(Regex.IsMatch(track.Folder,@"^(imola|magione|ks_vallelunga|mugello|trento-bondone)$"))p.Zone="Europe/Rome";
            else if(!Centers.ContainsKey(z)&&!Names.Contains(z))p.Zone=ZoneAt(x,y);
            return p;
        }
        return null;
    }
    internal static Site Resolve(string ac,TrackData track,int choice){
        var p=Known(track.Folder)??FromCsp(ac,track);
        if(p==null){
            string dir=Path.Combine(ac,@"content\tracks",track.Folder,"ui",track.Layout);
            string path=Path.Combine(dir,"ui_track.json");
            string json=File.Exists(path)?File.ReadAllText(path):"";
            var m=Regex.Match(json,"(?is)\"geotags\"\\s*:\\s*\\[\\s*\"?([^\",]+)\"?\\s*,\\s*\"?([^\"\\]]+)");
            if(m.Success){
                p=new Site{Lat=Coord(Regex.Unescape(m.Groups[1].Value)),Lon=Coord(Regex.Unescape(m.Groups[2].Value)),Source="赛道坐标"};
                if(!p.Valid)p=null;
            }
            if(p==null&&Regex.IsMatch(json,"(?i)\"city\"\\s*:\\s*\"(Nanjing|南京)\""))p=Map(32.06,118.8,"Asia/Shanghai");
            if(p!=null&&p.Zone==null)p.Zone=ZoneAt(p.Lat,p.Lon);
            if(p!=null&&Regex.IsMatch(json,"(?i)\"country\"\\s*:\\s*\"(china|中国)\""))p.Zone="Asia/Shanghai";
        }
        if(choice>0&&choice<Choices.Length){
            string z=Choices[choice];
            if(p==null)return Centers[z];
            p.Zone=z;p.Source="手动时区";
        }
        if(p==null||string.IsNullOrEmpty(p.Zone)||p.Zone.StartsWith("Etc/"))
            throw new InvalidDataException("无法确定 "+track.FullName+" 的当地时区。请在「天气与时间 → 赛道时区」手动选择最接近赛道的城市。");
        return p;
    }
    internal static void Configure(TrackData track,int zone,ref string yml){
        var site=Resolve(Visibility.GameDir(),track,zone);
        string dir=Path.Combine(AppFiles.Root,"engine","cfg");
        Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,"data_track_params.ini");
        string old=File.Exists(path)?File.ReadAllText(path):"";
        string key=track.Folder;
        if(!ModCatalog.ValidFolderId(key))throw new InvalidDataException("赛道编号无效。");
        string section="["+key+"]\r\nNAME="+key+"\r\nLATITUDE="+site.Lat.ToString("0.#######",C)
            +"\r\nLONGITUDE="+site.Lon.ToString("0.#######",C)+"\r\nTIMEZONE="+site.Zone+"\r\n";
        string content=Regex.Replace(old,@"(?ims)^\["+Regex.Escape(key)+@"\][^\n]*\n.*?(?=^\[|\z)","").TrimEnd();
        content=content.Replace("; LAN Race Control uses the configured UTC fallback.","; Track local time / IANA");
        content=content+"\r\n"+section;
        if(content!=old){
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(tmp,content,new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        yml=Regex.Replace(yml,@"(?m)^([ \t]*)MissingTrackParams:[^\r\n]*","$1MissingTrackParams: false");
        yml=Regex.Replace(yml,@"(?m)^(?:ForceServerTrackParams|EnableWeatherFx):[^\r\n]*\r?\n?","");
        yml="EnableWeatherFx: true\r\nForceServerTrackParams: true\r\n"+yml;
    }
}
