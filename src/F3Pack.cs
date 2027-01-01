using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

// Official 2026 FIA Formula 3 Championship car pack & calendar built around Formula RSS 3 2026 V6.
public static class F3Pack {
    public const string GroupId="f3_2026";
    public const string GroupName="FIA F3 · 2026";
    public const string PrimaryCarId="rss_formula_rss_3_v6_2026";
    public static readonly string[] FallbackCarIds={PrimaryCarId,"acfl_f3_2025","rss_formula_rss_3_v6"};

    public sealed class CalendarStop {
        public string Code,Title,Subtitle,Country;
        public string[] TrackKeys;
        public int SprintLaps,FeatureLaps;
        public bool Official2026;
    }

    // All 9 official 2026 FIA F3 Championship rounds + Bahrain pre-season test + 7 verified classic F3 circuits.
    // Preferred 2026 layout comes first, followed by universal/fallback layouts so any PC resolves cleanly.
    public static readonly CalendarStop[] Calendar={
        new CalendarStop{Code="R01",Title="墨尔本 · 阿尔伯特公园",Subtitle="2026 FIA F3 揭幕站",Country="Australia",
            TrackKeys=new[]{"melbourne-layout_f1_2026","fn_albertpark","melbourne-layout_f1_2025","melbourne_2019"},SprintLaps=12,FeatureLaps=18,Official2026=true},
        new CalendarStop{Code="R02",Title="摩纳哥 · 蒙特卡洛",Subtitle="2026 FIA F3 第 2 站",Country="Monaco",
            TrackKeys=new[]{"monaco_2020"},SprintLaps=14,FeatureLaps=20,Official2026=true},
        new CalendarStop{Code="R03",Title="巴塞罗那 · 加泰罗尼亚",Subtitle="2026 FIA F3 第 3 站",Country="Spain",
            TrackKeys=new[]{"ks_barcelona-layout_gp_2026","ks_barcelona-layout_gp"},SprintLaps=12,FeatureLaps=18,Official2026=true},
        new CalendarStop{Code="R04",Title="奥地利 · 红牛环",Subtitle="2026 FIA F3 第 4 站",Country="Austria",
            TrackKeys=new[]{"ks_red_bull_ring-layout_gp_fa_2026","ks_red_bull_ring-layout_gp"},SprintLaps=14,FeatureLaps=20,Official2026=true},
        new CalendarStop{Code="R05",Title="英国 · 银石大奖赛",Subtitle="2026 FIA F3 第 5 站",Country="Great Britain",
            TrackKeys=new[]{"ks_silverstone-silverstone_f1_2026","ks_silverstone-gp"},SprintLaps=12,FeatureLaps=18,Official2026=true},
        new CalendarStop{Code="R06",Title="比利时 · 斯帕",Subtitle="2026 FIA F3 第 6 站",Country="Belgium",
            TrackKeys=new[]{"spa"},SprintLaps=9,FeatureLaps=14,Official2026=true},
        new CalendarStop{Code="R07",Title="匈牙利 · 亨格罗宁",Subtitle="2026 FIA F3 第 7 站",Country="Hungary",
            TrackKeys=new[]{"fn_hungaroring"},SprintLaps=13,FeatureLaps=19,Official2026=true},
        new CalendarStop{Code="R08",Title="意大利 · 蒙扎",Subtitle="2026 FIA F3 第 8 站",Country="Italy",
            TrackKeys=new[]{"monza"},SprintLaps=12,FeatureLaps=18,Official2026=true},
        new CalendarStop{Code="R09",Title="西班牙 · 马德里街道赛",Subtitle="2026 FIA F3 收官站 (Madring)",Country="Spain",
            TrackKeys=new[]{"madrid_2026","madrid_street_circuit_2026"},SprintLaps=12,FeatureLaps=18,Official2026=true},
        new CalendarStop{Code="测试",Title="巴林 · 萨基尔",Subtitle="FIA F3 季前测试 / 传统揭幕站",Country="Bahrain",
            TrackKeys=new[]{"fn_bahrain-bahrain_f1_2025","fn_bahrain-bahrain_tests_2026","fn_bahrain-gp"},SprintLaps=12,FeatureLaps=18,Official2026=true},
        new CalendarStop{Code="F3 25",Title="意大利 · 伊莫拉",Subtitle="FIA F3 经典站",Country="Italy",
            TrackKeys=new[]{"fn_imola","imola"},SprintLaps=12,FeatureLaps=18,Official2026=false},
        new CalendarStop{Code="世界杯",Title="中国澳门 · 东望洋",Subtitle="FIA F3 世界杯",Country="Macau",
            TrackKeys=new[]{"rt_macau","macau"},SprintLaps=10,FeatureLaps=15,Official2026=false},
        new CalendarStop{Code="经典",Title="荷兰 · 赞德沃特",Subtitle="FIA F3 经典海滨赛道",Country="Netherlands",
            TrackKeys=new[]{"zandvoort2020-2020","ks_zandvoort"},SprintLaps=13,FeatureLaps=19,Official2026=false},
        new CalendarStop{Code="经典",Title="德国 · 霍根海姆 GP",Subtitle="欧洲 F3 经典站",Country="Germany",
            TrackKeys=new[]{"vhe_hockenheim-gp"},SprintLaps=13,FeatureLaps=19,Official2026=false},
        new CalendarStop{Code="经典",Title="德国 · 纽博格林 GP",Subtitle="欧洲 F3 经典站",Country="Germany",
            TrackKeys=new[]{"ks_nurburgring-layout_gp_a"},SprintLaps=11,FeatureLaps=17,Official2026=false},
        new CalendarStop{Code="经典",Title="英国 · 布兰兹哈奇 GP",Subtitle="英国 F3 经典站",Country="Great Britain",
            TrackKeys=new[]{"ks_brands_hatch-gp"},SprintLaps=14,FeatureLaps=20,Official2026=false},
        new CalendarStop{Code="经典",Title="意大利 · 穆杰罗",Subtitle="FIA F3 经典高速赛道",Country="Italy",
            TrackKeys=new[]{"mugello"},SprintLaps=11,FeatureLaps=17,Official2026=false}
    };

    public static TrackData ResolveTrack(CalendarStop stop){
        if(stop==null||stop.TrackKeys==null)return null;
        foreach(string k in stop.TrackKeys){
            var td=TrackData.Find(k);
            if(td!=null&&!td.Special)return td;
        }
        return null;
    }

    public static List<TrackData> ResolvedCalendarTracks(){
        var list=new List<TrackData>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var stop in Calendar){
            var td=ResolveTrack(stop);
            if(td!=null&&seen.Add(td.Key))list.Add(td);
        }
        return list;
    }

    public static CalendarStop FindStop(string trackKey){
        if(string.IsNullOrEmpty(trackKey))return null;
        foreach(var stop in Calendar){
            if(stop.TrackKeys==null)continue;
            foreach(string k in stop.TrackKeys)
                if(string.Equals(k,trackKey,StringComparison.OrdinalIgnoreCase))return stop;
        }
        return null;
    }

    public static int CalendarOrder(string trackKey){
        if(string.IsNullOrEmpty(trackKey))return 999;
        for(int i=0;i<Calendar.Length;i++){
            foreach(string k in Calendar[i].TrackKeys)
                if(string.Equals(k,trackKey,StringComparison.OrdinalIgnoreCase))return i;
        }
        return 999;
    }

    public static string DefaultTrackKey(){
        foreach(var stop in Calendar){
            var td=ResolveTrack(stop);
            if(td!=null)return td.Key;
        }
        return "spa";
    }

    public static string[] CarPool(){
        if(Garage.All.ContainsKey(PrimaryCarId))return new[]{PrimaryCarId};
        var found=FallbackCarIds.Where(c=>Garage.All.ContainsKey(c)).ToArray();
        if(found.Length>0)return found;
        return Garage.All.Values.Where(g=>g.series=="F1 / 方程式").Select(g=>g.id).Take(8).ToArray();
    }

    public static RaceSettings BuildDefaults(){
        var cfg=new RaceSettings();
        cfg.trackKey=DefaultTrackKey();
        cfg.humanCount=2;
        cfg.aiCount=18; // Authentic 20-car FIA F3 grid (fits all 17 calendar circuits including Monaco 22-slot)
        var pool=CarPool();
        string car=pool.Length>0?pool[0]:Garage.All.Keys.FirstOrDefault()??PrimaryCarId;
        cfg.hostModel=cfg.guestModel=car;
        var skins=Garage.SkinsFor(car);
        // Prefer rival top FIA F3 teams (PREMA #1 vs ART #7) when available
        cfg.hostSkin=skins.Contains("2025_1_BAD")?"2025_1_BAD":(skins.Length>0?skins[0]:null);
        cfg.guestSkin=skins.Contains("2025_7_VAN")?"2025_7_VAN":(skins.Length>1?skins[1]:cfg.hostSkin);
        cfg.hostSlot=1;cfg.guestSlot=2;
        var stop=FindStop(cfg.trackKey);
        cfg["Laps"]=stop!=null?stop.SprintLaps:12;
        cfg["Skill"]=90;cfg["Aggression"]=65;cfg["SkillVar"]=4;cfg["AggVar"]=8;cfg["SpeedVar"]=2;
        cfg["Abs"]=0;cfg["Tc"]=0;cfg["Stability"]=0;cfg["Blankets"]=0; // Authentic FIA F3 regulations (no ABS/TC/blankets)
        cfg["Wear"]=100;cfg["Fuel"]=100;cfg["Grip"]=98;cfg["Grace"]=240;
        if(cfg.values.ContainsKey("Attack"))cfg["Attack"]=1;
        if(cfg.values.ContainsKey("Rolling"))cfg["Rolling"]=0; // Authentic FIA F3 standing start
        cfg.ForRoom(GroupId);
        return cfg;
    }
}
