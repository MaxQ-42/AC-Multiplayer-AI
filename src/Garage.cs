using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Globalization;
partial class Garage{
    public string id,name,group,shift,profile,brand,tagsText;
    public string country="",countryCN="",author="",series="",power="",weight="",pwRatio="",torque="",badgePath="";
    public string[] skins,tags=new string[0];
    public int top,year;
    public bool builtIn;
    static Dictionary<string,Garage> catalog;
    public static void Reload(){catalog=null;}
    public static bool IsBuiltIn(string k){
        if(k=="ferrari_sf26")return true;
        Garage g;return All.TryGetValue(k,out g)&&g.builtIn;
    }
    string searchText;
    [ThreadStatic] static string lastQuery;
    [ThreadStatic] static string[] lastTokens;
    static readonly char[] delimiters={' ','\t','　'};
    public bool MatchesQuery(string query){
        if(string.IsNullOrWhiteSpace(query))return true;
        string hay=searchText;
        if(hay==null)hay=searchText=name+" "+id+" "+id.Replace('_',' ')+" "+brand+" "+country+" "+countryCN+" "+series+" "+group+" "+shift+" "+author+" "+(year>0?year.ToString():"")+" "+tagsText+" "+(builtIn?"内置 官方":"mod 模组");
        if(query!=lastQuery){
            lastTokens=query.Split(delimiters,StringSplitOptions.RemoveEmptyEntries);
            lastQuery=query;
        }
        foreach(string tok in lastTokens)
            if(hay.IndexOf(tok,StringComparison.OrdinalIgnoreCase)<0)return false;
        return true;
    }
    public static Dictionary<string,Garage> All {
        get{
            if(catalog==null){
                var d=new Dictionary<string,Garage>(StringComparer.OrdinalIgnoreCase);
                string catRoot=Path.Combine(RaceSettings.Root,"catalog");
                if(Directory.Exists(catRoot)){
                    foreach(string path in Directory.GetDirectories(catRoot)){
                        string k=Path.GetFileName(path);if(!Regex.IsMatch(k,@"^[a-zA-Z0-9_.-]+$"))continue;
                        Func<string,string> read=f=>File.ReadAllText(Path.Combine(path,f+".txt")).Trim();
                        string p=File.ReadAllText(Path.Combine(path,"profile.txt")).TrimEnd();
                        if(!p.StartsWith("      - Model: \""+k+"\""))throw new InvalidDataException("车辆物理模板不匹配 "+k);
                        int top=(int)Math.Ceiling(double.Parse(Regex.Match(p,@"TopSpeedKph:\s*([0-9.]+)").Groups[1].Value,CultureInfo.InvariantCulture));
                        string grp=read("group");
                        d[k]=new Garage{id=k,name=read("name"),group=grp,shift=read("shift"),profile=p,top=top,
                            brand="",tagsText="",series=grp=="lmp2"?"WEC / 原型耐力":grp=="tcr"?"TCR / 房车":grp=="gt"?"GT 赛车":"超跑 / 街车",
                            builtIn=true,tags=new string[0],
                            skins=File.ReadAllLines(Path.Combine(path,"skins.txt")).Where(x=>!string.IsNullOrWhiteSpace(x)).ToArray()};
                    }
                }
                foreach(var kv in ModCatalog.AllCars()){
                    var m=kv.Value;
                    Garage existing;
                    if(d.TryGetValue(m.Id,out existing)){
                        existing.brand=m.Brand??"";
                        existing.country=m.Country??"";
                        existing.countryCN=m.CountryCN??"";
                        existing.year=m.Year;
                        existing.author=m.Author??"";
                        existing.series=string.IsNullOrEmpty(m.Series)?existing.series:m.Series;
                        existing.power=m.Power??"";
                        existing.weight=m.Weight??"";
                        existing.pwRatio=m.PwRatio??"";
                        existing.torque=m.Torque??"";
                        existing.badgePath=m.BadgePath??"";
                        existing.tags=m.Tags??new string[0];
                        existing.tagsText=string.Join(" ",existing.tags);
                    }else{
                        var tarr=m.Tags??new string[0];
                        d[m.Id]=new Garage{
                            id=m.Id,name=m.Name,group=m.Group,shift=m.Shift,brand=m.Brand??"",
                            country=m.Country??"",countryCN=m.CountryCN??"",year=m.Year,
                            author=m.Author??"",series=m.Series??"其他赛车",
                            power=m.Power??"",weight=m.Weight??"",pwRatio=m.PwRatio??"",torque=m.Torque??"",
                            badgePath=m.BadgePath??"",tags=tarr,tagsText=string.Join(" ",tarr),
                            profile=null,top=m.TopSpeed,builtIn=false,skins=null
                        };
                    }
                }
                foreach(var car in d.Values){
                    car.IndexGt();
                    DihaoPack.Label(car);
                }
                catalog=d;
            }
            return catalog;
        }
    }
    public string EnsureProfile(RaceSettings room){
        if(string.IsNullOrEmpty(profile)){
            int t;
            profile=ModCatalog.BuildVehicleProfile(id,out t);
            if(t>0)top=t;
        }
        // The four legacy Oreca templates shipped the server's road-car fallback values.
        // Tune the race-bot planner only. Leave non-default or custom profiles untouched.
        if(builtIn&&RaceSettings.Prototypes.Contains(id)&&
           Regex.IsMatch(profile,@"(?m)^\s*MaxBrakeDeceleration: 8\.5\r?$")&&
           Regex.IsMatch(profile,@"(?m)^\s*LateralGripG: 1\.0\r?$"))
        {
            // Daytona IMSA 2026 is calibrated against 15 Oreca bots at 100/100 in 60 Hz balanced mode.
            // This is a fixed AI planner preset, never dynamic catch-up or a change to any car's files.
            return profile.Replace("MaxBrakeDeceleration: 8.5","MaxBrakeDeceleration: "+room.PrototypeValue(false))
                          .Replace("LateralGripG: 1.0","LateralGripG: "+room.PrototypeValue(true));
        }
        return profile;
    }
    public static string Short(string k){
        if(k=="ferrari_sf26")return "SF26";
        Garage g;if(!All.TryGetValue(k,out g))return k;
        string s=g.name.Replace("Chevrolet ","").Replace("Porsche ","").Replace("Ferrari ","").Replace("Lotus ","").Replace("Mercedes-Benz ","").Replace("Stingray","").Replace("McLaren ","").Trim();
        return s.Length>19?s.Substring(0,19):s;
    }
    static string[] DefaultPool(string id,RaceSettings r){
        if(r.aiCount<0||r.aiCount>RaceSettings.MaxAI)throw new InvalidDataException("AI 数量超出范围。");
        if(id=="silverstone")return new[]{"ferrari_sf26"};
        var drivers=Enumerable.Range(0,r.humanCount).Select(r.HumanModel).ToArray();
        if(drivers.Any(k=>string.IsNullOrEmpty(k)||!All.ContainsKey(k)))throw new InvalidDataException("请从本车库选车。");
        string a=drivers[0],b=r.humanCount>=2?drivers[1]:a;
        if(id=="tcr"||id=="nls"||id=="lmp2"){
            var pool=id=="lmp2"?RaceSettings.Prototypes:id=="tcr"?RaceSettings.Touring:RaceSettings.Supercars;
            if(drivers.Any(k=>!pool.Contains(k)))throw new InvalidDataException("所选车型不属于当前车组。");
            return pool.OrderBy(k=>drivers.Count(x=>x==k)).ToArray();
        }
        if(id==DihaoPack.Id)return DihaoPack.Opponents();
        if(id==F1Calendar.GroupId)return F1Calendar.AvailableCars();
        if(KunosStreetPacks.IsPack(id))return KunosStreetPacks.AvailableCars(id);
        if(GroupStore.IsDynamic(id)){
            var custom=GroupStore.Find(id);
            if(custom!=null&&custom.cars!=null&&custom.cars.Length>0){
                var pool=custom.cars.Where(c=>All.ContainsKey(c)).ToArray();
                if(pool.Length>0)return pool.OrderBy(k=>drivers.Count(x=>x==k)).ToArray();
            }
            var same=All.Values.Where(c=>c.group==All[a].group).OrderBy(c=>c.id,StringComparer.Ordinal).Select(c=>c.id).ToArray();
            var pick=drivers.Concat(same.Where(x=>!drivers.Contains(x))).Take(8).Distinct().ToArray();
            return pick.Length>0?pick:drivers.Distinct().ToArray();
        }
        if(drivers.Any(k=>RaceSettings.Prototypes.Contains(k)))throw new InvalidDataException("请切换到 LMP2 赛事后选择原型车。");
        if(drivers.Any(k=>RaceSettings.Touring.Contains(k)))throw new InvalidDataException("请切换到 TCR 赛事后选择 TCR 车辆。");
        string group;
        if(drivers.Any(k=>All[k].group=="gt"))
            group=(id=="spa"&&a==RaceSettings.hostCars[2]&&b==RaceSettings.guestCars[2])?"bmw_z4_gt3 mclaren_mp412c_gt3 mercedes_sls_gt3":
               "bmw_m3_gt2 ks_corvette_c7r mercedes_sls_gt3 mclaren_mp412c_gt3 bmw_z4_gt3 ferrari_458_gt2 ks_ferrari_488_gt3 ks_porsche_911_gt3_r_2016";
        else if(drivers.Any(k=>All[k].group=="sport"))
            group="ks_ferrari_488_gtb ks_lamborghini_huracan_performante ks_mclaren_570s ks_porsche_911_r ks_alfa_giulia_qv ks_corvette_c7_stingray";
        else group="lotus_evora_s_s2 ks_ford_mustang_2015 bmw_1m_s3 lotus_exige_s lotus_exige_s_roadster ks_corvette_c7_stingray ks_porsche_cayman_gt4_std lotus_exige_v6_cup";
        var poolGT=group.Split(' ').Where(k=>All.ContainsKey(k)).Distinct().ToArray();
        var list=poolGT.Where(k=>!drivers.Contains(k)).Take(5).ToArray();
        if(list.Length==0)list=poolGT.OrderBy(k=>drivers.Count(x=>x==k)).Take(5).ToArray();
        if(list.Length==0)throw new InvalidDataException("未找到匹配的 AI 车型。");
        return list;
    }
    public static string[] Prepare(string id,RaceSettings r,ref string ini,ref string yml,string[] rows){
        var plan=Resolve(id,r);
        var models=plan.Models;
        if(rows.Length!=r.Total||models.Length!=r.Total)throw new InvalidDataException("车位总数与参赛车辆数量不符。");
        var unique=models.Distinct().ToArray();
        if(id!="silverstone"){
            foreach(string k in unique){
                ModCatalog.SyncCarToEngine(k);
                string dstDir=Path.Combine(RaceSettings.Root,"engine","content","cars",k);
                if(!File.Exists(Path.Combine(dstDir,"data.acd"))&&!Directory.Exists(Path.Combine(dstDir,"data")))
                    throw new InvalidDataException("缺少车辆物理数据 "+k+"，请确认本机已安装此车型。");
            }
            int at=yml.IndexOf("    VehicleProfiles:");
            if(at<0)throw new InvalidDataException("缺少车辆物理模板");
            var profiles=unique.Select(k=>All[k].EnsureProfile(r)).ToArray();
            yml=yml.Substring(0,at)+"    VehicleProfiles:\r\n"+string.Join("\r\n",profiles)+"\r\n";
            yml=RaceSettings.Set(yml,"MaxSpeedKph",Math.Max(200,unique.Max(k=>All[k].top)),true);
            ini=RaceSettings.Set(ini,"CARS",string.Join(";",unique));
        }
        for(int j=0;j<rows.Length;j++){
            rows[j]=RaceSettings.Set(rows[j],"MODEL",models[j]);
            rows[j]=RaceSettings.Set(rows[j],"SKIN",plan.Skins[j]);
        }
        var reordered=new string[rows.Length];
        for(int j=0;j<rows.Length;j++){
            int slot=plan.Slots[j]-1;
            reordered[slot]=Regex.Replace(rows[j],@"^\[CAR_\d+\]","[CAR_"+slot+"]");
        }
        Array.Copy(reordered,rows,rows.Length);
        bool dynamicRoom=GroupStore.IsDynamic(id)||r.Course.LocalMod||unique.Any(k=>!IsBuiltIn(k));
        string prefix=dynamicRoom?"NJ7/"+id+"/"+r.humanCount:
            r.humanCount!=2?"NJ6/"+id+"/"+r.humanCount:
            (id=="tcr"||id=="lmp2"||r.aiCount!=15||r.trackKey!=TrackData.Default(id)?"NJ5/":"NJ3/")+id;
        string label=prefix+"/"+r.hostSlot+"/"+(r.humanCount==1?1:r.guestSlot)+"/"+Guid.NewGuid().ToString("N").Substring(0,6)+" | 神力科莎多人AI联机";
        ini=Regex.Replace(ini,@"(?m)^NAME=AC Multiplayer AI[^\r\n]*","NAME="+label);
        if(!ini.Contains(label))throw new InvalidDataException("房间名称缺失");
        return unique;
    }
}
