using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

// Performance-matched Kunos original street car packs (78 official Assetto Corsa road cars across 8 tiers)
// paired with 33 official Kunos original race circuits ("Kunos 原厂巡礼").
public static class KunosStreetPacks {
    public const string Filter="Kunos 原厂巡礼";

    public sealed class Pack {
        public string Id,Name,TierLabel,Subtitle,DefaultTrack,HostCar,GuestCar;
        public string[] Cars,RecommendedTracks;
        public int DefaultAiCount,DefaultLaps,Abs,Tc,Blankets;
    }

    public sealed class KunosCircuit {
        public string TrackKey,Badge,Subtitle;
        public int BaseLaps;
        public bool Highlight;
    }

    // 8 performance-balanced Kunos official road car packs (zero mods, zero drift/slick-only mismatches).
    public static readonly Pack[] Packs={
        new Pack{
            Id="ks_hyper",Name="Kunos · 顶级超跑",TierLabel="Hypercar",
            Subtitle="P/W 1.6–2.0 · 旗舰混动与 V12 顶级街车（8 款原厂）",
            DefaultTrack="spa",HostCar="ferrari_laferrari",GuestCar="ks_mclaren_p1",
            DefaultAiCount=16,DefaultLaps=6,Abs=1,Tc=1,Blankets=1,
            Cars=new[]{
                "ferrari_laferrari","ks_mclaren_p1","ks_porsche_918_spyder","ks_pagani_huayra_bc",
                "pagani_huayra","ks_ferrari_812_superfast","ks_lamborghini_aventador_sv","ks_lamborghini_sesto_elemento"
            },
            RecommendedTracks=new[]{"spa","monza","ks_nordschleife-nordschleife","mugello","ks_silverstone-gp","ks_barcelona-layout_gp"}
        },
        new Pack{
            Id="ks_super",Name="Kunos · 超级跑车",TierLabel="Supercar",
            Subtitle="P/W 2.0–3.0 · 现代中置/旗舰超跑混战（13 款原厂）",
            DefaultTrack="mugello",HostCar="ks_ferrari_488_gtb",GuestCar="ks_lamborghini_huracan_performante",
            DefaultAiCount=16,DefaultLaps=7,Abs=1,Tc=1,Blankets=1,
            Cars=new[]{
                "ks_ferrari_488_gtb","ks_lamborghini_huracan_performante","ks_mclaren_570s","mclaren_mp412c",
                "ks_lamborghini_gallardo_sl","ks_nissan_gtr","ks_porsche_991_turbo_s","ks_porsche_911_gt3_rs",
                "ks_porsche_911_r","ferrari_458","ks_audi_r8_plus","mercedes_sls","ks_ruf_rt12r_awd"
            },
            RecommendedTracks=new[]{"mugello","imola","spa","ks_red_bull_ring-layout_gp","ks_nurburgring-layout_gp_a","ks_nordschleife-nordschleife"}
        },
        new Pack{
            Id="ks_sport",Name="Kunos · 性能跑车",TierLabel="Sports & GT",
            Subtitle="P/W 3.1–3.9 · 性能轿跑与 GT 街车组（15 款原厂）",
            DefaultTrack="imola",HostCar="ks_porsche_cayman_gt4_std",GuestCar="ks_bmw_m4",
            DefaultAiCount=16,DefaultLaps=7,Abs=1,Tc=1,Blankets=0,
            Cars=new[]{
                "ks_porsche_cayman_gt4_std","ks_bmw_m4","ks_bmw_m4_akrapovic","ks_corvette_c7_stingray",
                "ks_alfa_giulia_qv","ks_porsche_991_carrera_s","bmw_m3_e92","bmw_1m_s3",
                "ks_ford_mustang_2015","ks_porsche_718_cayman_s","ks_porsche_718_boxster_s",
                "ks_porsche_panamera","ks_maserati_quattroporte","lotus_evora_s_s2","lotus_evora_gte"
            },
            RecommendedTracks=new[]{"imola","ks_nurburgring-layout_gp_a","ks_red_bull_ring-layout_gp","ks_barcelona-layout_gp","ks_nordschleife-nordschleife","ks_black_cat_county-layout_int"}
        },
        new Pack{
            Id="ks_light",Name="Kunos · 轻量化弯道",TierLabel="Lightweight",
            Subtitle="车重 <1180 kg · 莲花/X-Bow/4C 弯道利器（10 款原厂）",
            DefaultTrack="ks_brands_hatch-gp",HostCar="ktm_xbow_r",GuestCar="lotus_exige_v6_cup",
            DefaultAiCount=16,DefaultLaps=8,Abs=1,Tc=1,Blankets=0,
            Cars=new[]{
                "ktm_xbow_r","lotus_2_eleven","lotus_exige_v6_cup","lotus_exige_s",
                "lotus_exige_s_roadster","lotus_exige_240_s3","lotus_exige_scura",
                "lotus_exige_240","ks_alfa_romeo_4c","lotus_elise_sc_s2"
            },
            RecommendedTracks=new[]{"ks_brands_hatch-gp","ks_laguna_seca","ks_zandvoort","ks_vallelunga-extended_circuit","ks_silverstone-international","ks_nurburgring-layout_sprint_a"}
        },
        new Pack{
            Id="ks_jdm",Name="Kunos · JDM 与轿跑",TierLabel="JDM & Coupe",
            Subtitle="P/W 4.0–5.4 · 日系经典与紧凑性能轿跑（10 款原厂）",
            DefaultTrack="ks_laguna_seca",HostCar="ks_nissan_skyline_r34",GuestCar="ks_mazda_rx7_spirit_r",
            DefaultAiCount=16,DefaultLaps=8,Abs=1,Tc=1,Blankets=0,
            Cars=new[]{
                "ks_nissan_skyline_r34","ks_mazda_rx7_spirit_r","ks_toyota_supra_mkiv","ks_nissan_370z",
                "bmw_1m","bmw_z4","bmw_m3_e30","ks_audi_sport_quattro","ks_toyota_ae86_tuned","lotus_evora_s"
            },
            RecommendedTracks=new[]{"ks_laguna_seca","ks_highlands-layout_int","ks_vallelunga-extended_circuit","ks_brands_hatch-gp","ks_nordschleife-nordschleife","ks_black_cat_county-layout_short"}
        },
        new Pack{
            Id="ks_hatch",Name="Kunos · 入门钢炮",TierLabel="Hot Hatch",
            Subtitle="P/W 5.8–8.0 · 前驱钢炮与轻量化后驱小跑（10 款原厂）",
            DefaultTrack="ks_vallelunga-classic_circuit",HostCar="ks_toyota_gt86",GuestCar="ks_mazda_mx5_nd",
            DefaultAiCount=16,DefaultLaps=8,Abs=1,Tc=1,Blankets=0,
            Cars=new[]{
                "ks_toyota_gt86","ks_mazda_mx5_nd","ks_audi_a1s1","alfa_romeo_giulietta_qv_le",
                "alfa_romeo_giulietta_qv","abarth500_s1","abarth500","ks_alfa_mito_qv",
                "ks_toyota_ae86","ks_mazda_miata"
            },
            RecommendedTracks=new[]{"ks_vallelunga-classic_circuit","ks_brands_hatch-indy","magione","ks_red_bull_ring-layout_national","ks_silverstone-national","ks_vallelunga-club_circuit"}
        },
        new Pack{
            Id="ks_vintage",Name="Kunos · 经典复古",TierLabel="Classic",
            Subtitle="1960s–80s · 纯粹手动挡复古传奇超跑（9 款原厂）",
            DefaultTrack="ks_monza66-road",HostCar="ferrari_f40",GuestCar="ruf_yellowbird",
            DefaultAiCount=14,DefaultLaps=6,Abs=0,Tc=0,Blankets=0,
            Cars=new[]{
                "ferrari_f40","ruf_yellowbird","ks_ferrari_288_gto","ks_ferrari_250_gto",
                "ks_lamborghini_miura_sv","ks_lamborghini_countach","ks_lamborghini_countach_s1",
                "ks_alfa_33_stradale","shelby_cobra_427sc"
            },
            RecommendedTracks=new[]{"ks_monza66-road","ks_silverstone1967","ks_monza66-full","ks_highlands-layout_int","ks_nordschleife-nordschleife","imola"}
        },
        new Pack{
            Id="ks_suv",Name="Kunos · 豪华 SUV",TierLabel="Performance SUV",
            Subtitle="全尺寸四驱高性能 SUV 原厂公路对决（3 款原厂）",
            DefaultTrack="ks_highlands-layout_int",HostCar="ks_porsche_cayenne",GuestCar="ks_maserati_levante",
            DefaultAiCount=14,DefaultLaps=4,Abs=1,Tc=1,Blankets=0,
            Cars=new[]{
                "ks_porsche_cayenne","ks_porsche_macan","ks_maserati_levante"
            },
            RecommendedTracks=new[]{"ks_highlands-layout_int","ks_black_cat_county-layout_int","ks_highlands-layout_long","ks_black_cat_county-layout_short","ks_red_bull_ring-layout_gp","ks_nordschleife-nordschleife"}
        }
    };

    // 33 official Kunos original race circuits (all verified built-in Kunos layouts, zero mods).
    public static readonly KunosCircuit[] Circuits={
        new KunosCircuit{TrackKey="spa",Badge="经典GP",Subtitle="比利时阿登高速经典 · 24 车位",BaseLaps=6,Highlight=true},
        new KunosCircuit{TrackKey="ks_nordschleife-nordschleife",Badge="北环",Subtitle="绿色地狱原厂街车试炼场 · 20.8 km",BaseLaps=2,Highlight=true},
        new KunosCircuit{TrackKey="ks_nordschleife-endurance_cup",Badge="北环",Subtitle="纽北 + GP 耐力全线 · 24.4 km",BaseLaps=2,Highlight=true},
        new KunosCircuit{TrackKey="mugello",Badge="经典GP",Subtitle="托斯卡纳起伏高速弯 · 意式超跑主场",BaseLaps=7,Highlight=true},
        new KunosCircuit{TrackKey="imola",Badge="经典GP",Subtitle="伊莫拉经典复合弯与重刹区",BaseLaps=7,Highlight=true},
        new KunosCircuit{TrackKey="monza",Badge="经典GP",Subtitle="速度圣殿长直道尾流大战 · 26 车位",BaseLaps=7,Highlight=true},
        new KunosCircuit{TrackKey="ks_red_bull_ring-layout_gp",Badge="经典GP",Subtitle="奥地利红牛环高低落差与重刹超车",BaseLaps=8,Highlight=true},
        new KunosCircuit{TrackKey="ks_barcelona-layout_gp",Badge="经典GP",Subtitle="加泰罗尼亚全能底盘测试场",BaseLaps=7,Highlight=true},
        new KunosCircuit{TrackKey="ks_nurburgring-layout_gp_a",Badge="经典GP",Subtitle="纽博格林 GP 国际大奖赛全线",BaseLaps=7,Highlight=true},
        new KunosCircuit{TrackKey="ks_silverstone-gp",Badge="经典GP",Subtitle="英国银石高速连续 S 弯",BaseLaps=6,Highlight=true},
        new KunosCircuit{TrackKey="ks_brands_hatch-gp",Badge="经典GP",Subtitle="布兰兹哈奇森林起伏弯 · 轻量化天堂",BaseLaps=8,Highlight=true},
        new KunosCircuit{TrackKey="ks_laguna_seca",Badge="经典GP",Subtitle="加州螺旋弯与中高速技术段",BaseLaps=8,Highlight=true},
        new KunosCircuit{TrackKey="ks_zandvoort",Badge="经典GP",Subtitle="荷兰海滨沙丘复古技术赛道 · 18 车位",BaseLaps=7,Highlight=true},
        new KunosCircuit{TrackKey="ks_vallelunga-extended_circuit",Badge="经典GP",Subtitle="意大利瓦莱伦加原厂测试基地",BaseLaps=8,Highlight=false},
        new KunosCircuit{TrackKey="ks_vallelunga-classic_circuit",Badge="短道",Subtitle="瓦莱伦加经典环道 · 钢炮节奏佳",BaseLaps=9,Highlight=false},
        new KunosCircuit{TrackKey="ks_brands_hatch-indy",Badge="短道",Subtitle="布兰兹哈奇 1.9 km 紧凑贴身短道",BaseLaps=12,Highlight=false},
        new KunosCircuit{TrackKey="ks_red_bull_ring-layout_national",Badge="短道",Subtitle="红牛环国家短线 · 入门跑车推荐",BaseLaps=11,Highlight=false},
        new KunosCircuit{TrackKey="ks_silverstone-national",Badge="短道",Subtitle="银石国家短线 · 紧凑高速节奏",BaseLaps=10,Highlight=false},
        new KunosCircuit{TrackKey="magione",Badge="短道",Subtitle="意大利马焦内技术短道 · 18 车位",BaseLaps=10,Highlight=false},
        new KunosCircuit{TrackKey="ks_highlands-layout_int",Badge="公路",Subtitle="苏格兰高地原厂封闭公路环赛 · 8.1 km",BaseLaps=4,Highlight=true},
        new KunosCircuit{TrackKey="ks_highlands-layout_long",Badge="公路",Subtitle="苏格兰高地长距公路赛 · 12.2 km",BaseLaps=3,Highlight=false},
        new KunosCircuit{TrackKey="ks_highlands-layout_short",Badge="短道",Subtitle="苏格兰高地城镇短环 · 1.7 km",BaseLaps=12,Highlight=false},
        new KunosCircuit{TrackKey="ks_black_cat_county-layout_int",Badge="公路",Subtitle="黑猫郡美式峡谷公路环线 · 6.5 km",BaseLaps=5,Highlight=true},
        new KunosCircuit{TrackKey="ks_black_cat_county-layout_long",Badge="公路",Subtitle="黑猫郡长距公路巡航 · 11.2 km",BaseLaps=3,Highlight=false},
        new KunosCircuit{TrackKey="ks_black_cat_county-layout_short",Badge="公路",Subtitle="黑猫郡快节奏公路线 · 6.5 km",BaseLaps=5,Highlight=false},
        new KunosCircuit{TrackKey="ks_monza66-road",Badge="复古",Subtitle="1966 蒙扎无减速弯经典公路布局",BaseLaps=6,Highlight=true},
        new KunosCircuit{TrackKey="ks_monza66-full",Badge="复古",Subtitle="1966 蒙扎含高倾角椭圆全线 · 10 km",BaseLaps=4,Highlight=false},
        new KunosCircuit{TrackKey="ks_silverstone1967",Badge="复古",Subtitle="1967 经典高速银石 · 20 车位",BaseLaps=7,Highlight=true},
        new KunosCircuit{TrackKey="ks_nurburgring-layout_sprint_a",Badge="短道",Subtitle="纽博格林冲刺布局 · 3.6 km",BaseLaps=8,Highlight=false},
        new KunosCircuit{TrackKey="ks_silverstone-international",Badge="短道",Subtitle="银石国际布局 · 3.6 km",BaseLaps=8,Highlight=false},
        new KunosCircuit{TrackKey="ks_barcelona-layout_moto",Badge="经典GP",Subtitle="巴塞罗那 Moto 高速末段布局",BaseLaps=7,Highlight=false},
        new KunosCircuit{TrackKey="ks_vallelunga-club_circuit",Badge="短道",Subtitle="瓦莱伦加俱乐部极短道 · 1.7 km",BaseLaps=12,Highlight=false},
        new KunosCircuit{TrackKey="ks_monza66-junior",Badge="复古",Subtitle="1966 蒙扎少年短道 · 2.4 km",BaseLaps=10,Highlight=false}
    };

    static readonly Dictionary<string,Pack> packMap=Packs.ToDictionary(p=>p.Id,StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,KunosCircuit> circuitMap=Circuits.ToDictionary(c=>c.TrackKey,StringComparer.OrdinalIgnoreCase);

    public static bool IsPack(string id){
        return !string.IsNullOrEmpty(id)&&packMap.ContainsKey(id);
    }

    public static Pack FindPack(string id){
        if(string.IsNullOrEmpty(id))return null;
        Pack p;return packMap.TryGetValue(id,out p)?p:null;
    }

    public static bool IsProfileFileName(string fileName){
        if(string.IsNullOrEmpty(fileName)||!fileName.EndsWith(".json",StringComparison.OrdinalIgnoreCase))return false;
        string stem=fileName.Substring(0,fileName.Length-5);
        return IsPack(stem);
    }

    public static GroupEntry[] GroupEntries(){
        return Packs.Select(p=>new GroupEntry{
            id=p.Id,name=p.Name,defaultTrack=p.DefaultTrack,cars=p.Cars,builtIn=true
        }).ToArray();
    }

    public static string[] AvailableCars(string id){
        var pack=FindPack(id);
        if(pack==null)return new string[0];
        var found=pack.Cars.Where(c=>Garage.All.ContainsKey(c)&&Garage.SkinsFor(c).Length>0).ToArray();
        if(found.Length>0)return found;
        return Garage.All.Values.Where(g=>g.builtIn&&(g.group=="road"||g.group=="sport")).Select(g=>g.id).Take(8).ToArray();
    }

    public static KunosCircuit FindCircuit(string trackKey){
        if(string.IsNullOrEmpty(trackKey))return null;
        KunosCircuit c;return circuitMap.TryGetValue(trackKey,out c)?c:null;
    }

    public static bool IsRecommendedTrack(string packId,string trackKey){
        var pack=FindPack(packId);
        if(pack==null||string.IsNullOrEmpty(trackKey))return false;
        return pack.RecommendedTracks.Any(k=>string.Equals(k,trackKey,StringComparison.OrdinalIgnoreCase));
    }

    public static string BadgeFor(string packId,string trackKey){
        if(IsRecommendedTrack(packId,trackKey))return "推荐";
        var c=FindCircuit(trackKey);
        return c!=null?c.Badge:"原厂";
    }

    public static int RecommendedLaps(string packId,string trackKey){
        var c=FindCircuit(trackKey);
        int baseLaps=c!=null?c.BaseLaps:6;
        if(string.Equals(packId,"ks_hatch",StringComparison.OrdinalIgnoreCase)&&baseLaps>=6)return Math.Max(4,baseLaps-1);
        if(string.Equals(packId,"ks_suv",StringComparison.OrdinalIgnoreCase)&&baseLaps>=6)return Math.Max(3,baseLaps-2);
        return baseLaps;
    }

    public static int TrackOrder(string packId,string trackKey){
        var pack=FindPack(packId);
        if(pack!=null){
            for(int i=0;i<pack.RecommendedTracks.Length;i++)
                if(string.Equals(pack.RecommendedTracks[i],trackKey,StringComparison.OrdinalIgnoreCase))return i;
        }
        for(int i=0;i<Circuits.Length;i++)
            if(string.Equals(Circuits[i].TrackKey,trackKey,StringComparison.OrdinalIgnoreCase))return 100+i;
        return 999;
    }

    public static List<TrackData> ResolvedCircuits(string packId,int humans){
        string ac=Visibility.GameDir();
        var list=new List<TrackData>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> keys=Circuits.Select(c=>c.TrackKey);
        var pack=FindPack(packId);
        if(pack!=null)keys=pack.RecommendedTracks.Concat(keys);
        foreach(string k in keys){
            if(!seen.Add(k))continue;
            var td=TrackData.Find(k);
            if(td==null||td.LocalMod||td.Special||td.Kind=="mod"||td.Boxes<humans||td.AIIssue!=null)continue;
            if(!string.IsNullOrEmpty(ac)){
                string root=td.DirectoryOn(ac);
                if(!File.Exists(Path.Combine(root,"ai","fast_lane.ai"))||!File.Exists(Path.Combine(root,"data","surfaces.ini")))continue;
            }
            list.Add(td);
        }
        return list;
    }

    public static string DefaultTrackKey(string id){
        var pack=FindPack(id);
        if(pack!=null){
            foreach(string k in pack.RecommendedTracks){
                var td=TrackData.Find(k);
                if(td!=null&&!td.Special&&td.AIIssue==null)return td.Key;
            }
        }
        var first=ResolvedCircuits(id,2).FirstOrDefault();
        return first!=null?first.Key:"spa";
    }

    public static RaceSettings BuildDefaults(string id){
        var pack=FindPack(id);
        if(pack==null)throw new InvalidDataException("未知 Kunos 街车组别："+id);
        var cfg=new RaceSettings();
        cfg.trackKey=DefaultTrackKey(id);
        cfg.humanCount=2;
        var track=TrackData.Find(cfg.trackKey);
        int maxAi=track!=null?track.AILimit(cfg.humanCount):RaceSettings.MaxAI;
        cfg.aiCount=Math.Min(pack.DefaultAiCount,maxAi);
        var pool=AvailableCars(id);
        string host=pool.Contains(pack.HostCar,StringComparer.OrdinalIgnoreCase)?pack.HostCar:(pool.Length>0?pool[0]:pack.HostCar);
        string guest=pool.Contains(pack.GuestCar,StringComparer.OrdinalIgnoreCase)?pack.GuestCar:(pool.Length>1?pool[1]:host);
        cfg.hostModel=host;cfg.guestModel=guest;
        var hSkins=Garage.SkinsFor(host);
        var gSkins=Garage.SkinsFor(guest);
        cfg.hostSkin=hSkins.Length>0?hSkins[0]:null;
        cfg.guestSkin=host==guest?(gSkins.Length>1?gSkins[1]:cfg.hostSkin):(gSkins.Length>0?gSkins[0]:null);
        cfg.hostSlot=1;cfg.guestSlot=2;
        cfg["Laps"]=RecommendedLaps(id,cfg.trackKey);
        cfg["Skill"]=88;cfg["Aggression"]=60;cfg["SkillVar"]=3;cfg["AggVar"]=6;cfg["SpeedVar"]=2;
        cfg["Abs"]=pack.Abs;cfg["Tc"]=pack.Tc;cfg["Stability"]=0;cfg["Blankets"]=pack.Blankets;
        cfg["Wear"]=100;cfg["Fuel"]=100;cfg["Grip"]=98;
        cfg["Grace"]=cfg.trackKey.StartsWith("ks_nordschleife",StringComparison.OrdinalIgnoreCase)?600:240;
        if(cfg.values.ContainsKey("DriverGuide"))cfg["DriverGuide"]=1;
        if(cfg.values.ContainsKey("Attack"))cfg["Attack"]=1;
        if(cfg.values.ContainsKey("Rolling"))cfg["Rolling"]=0;
        cfg.ForRoom(id);
        cfg.Validate();
        return cfg;
    }
}
