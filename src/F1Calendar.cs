using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

// F1 2027 local start times and venues. Laps are estimates under FIA Section B, issue 02.
// Keep the round numbers stable. Alternative layouts must represent the same Grand Prix.
internal static class F1Calendar {
    internal const string GroupId="f1_2027", GroupName="F1 · 2027 赛历", Filter="F1 2027 赛历";
    const int FirstDate=13; // Original Season indices 0..12 retain their meaning.
    internal sealed class Round {
        internal readonly int Number,Hour,SprintHour,Laps,SprintLaps;
        internal readonly DateTime Day;
        internal readonly string Title;
        internal readonly string[] Keys;
        internal Round(int number,int mmdd,int hour,int sprint,int meters,string title,params string[] keys){
            Number=number;Day=new DateTime(2027,mmdd/100,mmdd%100);Hour=hour;SprintHour=sprint;
            Title=title;Keys=keys;
            Laps=(number==8?260000:290000)/meters+1;
            SprintLaps=sprint==0?0:100000/meters+1;
        }
        internal string Code {get{return "R"+Number.ToString("00");}}
        internal string DateText {get{return Day.ToString("MM.dd",CultureInfo.InvariantCulture);}}
        internal string Weekend {get{return Day.AddDays(-2).ToString("MM.dd",CultureInfo.InvariantCulture)+"–"+DateText;}}
        internal bool Matches(TrackData track,string query){
            string text=Code+" "+Title+" F1 2027 "+Weekend+" 正赛 "+(SprintHour>0?"冲刺 Sprint ":"")+track.Key;
            return query.Split(new[]{' ','\t','　'},StringSplitOptions.RemoveEmptyEntries)
                .All(tok=>text.IndexOf(tok,StringComparison.OrdinalIgnoreCase)>=0||track.MatchesQuery(tok));
        }
        internal string SessionLabel(int index){
            if(index>=FirstDate&&index-FirstDate<Dates.Length){
                DateTime date=Dates[index-FirstDate];
                if(date==Day)return DateText+" 正赛";
                if(SprintHour!=0&&date==Day.AddDays(-1))return date.ToString("MM.dd",CultureInfo.InvariantCulture)+" 冲刺";
            }
            return "自定日期";
        }
        internal void Apply(RaceSettings settings,bool sprint){
            if(sprint&&SprintHour==0)throw new InvalidOperationException("该站没有冲刺赛。");
            DateTime day=sprint?Day.AddDays(-1):Day;
            settings["Season"]=FirstDate+Array.IndexOf(Dates,day);
            settings["Zone"]=0;settings["Hour"]=sprint?SprintHour:Hour;settings["Minute"]=0;
            settings["Laps"]=sprint?SprintLaps:Laps;
        }
    }
    // Number, local race date (MMDD), race hour, sprint hour (0 if none), reference metres.
    internal static readonly Round[] Rounds={
        new Round(1,314,18,15,5412,"巴林 · 萨基尔","fn_bahrain-bahrain_f1_2025","fn_bahrain-gp","bahrain_fn-gp"),
        new Round(2,321,21,0,6174,"沙特阿拉伯 · 吉达","jeddah_2021_chq-jeddah_f1_2025","jeddah_2021_chq-jeddah_f1_2024","jeddah_2021_chq"),
        new Round(3,404,15,12,5278,"澳大利亚 · 墨尔本","melbourne-layout_f1_2026","fn_albertpark-layout_f1_2026","melbourne-layout_f1_2025","fn_albertpark"),
        new Round(4,411,15,11,5807,"日本 · 铃鹿","rt_suzuka-layout_f1_2026","rt_suzuka-layout_f1_2024","rt_suzuka-suzukagp"),
        new Round(5,418,15,0,5451,"中国 · 上海","shanghai_v2_25-layout_f1_2026","shanghai_v2_26-gp_sm","shanghai_v2_26-gp_drs","shanghai_v2-gp"),
        new Round(6,502,16,0,5412,"美国 · 迈阿密","miami_f1-layout_f1_2026","miami_f1-layout_f1_2025"),
        new Round(7,523,15,12,4361,"加拿大 · 蒙特利尔","montreal-montreal_f1_2026","montreal_26","montreal-montreal_fa_2026","montreal"),
        new Round(8,606,15,12,3337,"摩纳哥 · 蒙特卡洛","monaco_2020-monaco_f1_2026","monaco_2020-monaco_f1_2025","monaco_2020"),
        new Round(9,620,15,0,4653,"葡萄牙 · 波尔蒂芒","algarve_portimao_2023","acf_portimao-layout_f1_2021","acf_portimao"),
        new Round(10,704,15,12,5891,"英国 · 银石","ks_silverstone-silverstone_f1_2026","ks_silverstone-gp_fa_2026","ks_silverstone-gp"),
        new Round(11,711,15,0,4318,"奥地利 · 红牛环","fn_redbullring-austria_f1_2026","ks_red_bull_ring-layout_gp_fa_2026","ks_red_bull_ring-layout_gp"),
        new Round(12,725,15,0,7004,"比利时 · 斯帕","spa-layout_f1_2026","spa-spa_fa_2026","spa"),
        new Round(13,801,15,0,4381,"匈牙利 · 亨格罗宁","fn_hungaroring-layout_f1_2026","fn_hungaroring-f1","fn_hungaroring"),
        new Round(14,905,15,12,5793,"意大利 · 蒙扎","monza-monza_f1_2026","monza-monza_fa_2026","monza"),
        new Round(15,912,15,0,5414,"西班牙 · 马德里","madrid_2026","madrid_street_circuit_2026-layout_f1_2026","madrid_street_circuit_2026"),
        new Round(16,926,15,0,6003,"阿塞拜疆 · 巴库","baku_2022-layout_f1_2026","baku_2019-layout_f1_2026","baku_2022"),
        new Round(17,1003,15,0,5338,"土耳其 · 伊斯坦布尔","istanbul_park-layout_f1_2023","istanbul_park-layout_f1_2021","istanbul_park-1"),
        new Round(18,1010,20,0,4927,"新加坡 · 滨海湾","singapore_2020-layout_f1_2026","singapore_2020-layout_f1_2025","singapore_2020-layout_f1_2024"),
        new Round(19,1024,15,0,5513,"美国 · 奥斯汀","fn_cota-layout_f1_2026","fn_cota-gp","acu_cota_2021-layout_f1_2022"),
        new Round(20,1031,14,0,4304,"墨西哥 · 墨西哥城","acu_mexico_2021-layout_f1_2026","fn_mexico","acu_mexico_2021-layout_f1_2025"),
        new Round(21,1107,14,11,4309,"巴西 · 圣保罗英特拉格斯","vhe_interlagos-layout_f1_2026","vhe_interlagos-layout_f1_2025","vhe_interlagos-gp"),
        new Round(22,1120,20,0,6201,"美国 · 拉斯维加斯","lasvegas23-layout_f1_2026","lasvegas23-layout_f1_2025","lasvegas23"),
        new Round(23,1205,19,17,5419,"卡塔尔 · 卢赛尔","fn_losail-layout_f1_2025","fn_losail-layout_f1_2024","fn_losail"),
        new Round(24,1212,17,14,5281,"阿布扎比 · 亚斯码头","chq_abu_dhabi_2024","abu_dhabi_2021_chq-layout_f1_2025","abu_dhabi_2021_chq")
    };
    static readonly DateTime[] Dates=Rounds.SelectMany(r=>r.SprintHour>0?new[]{r.Day.AddDays(-1),r.Day}:new[]{r.Day}).ToArray();
    internal static string DateOptions(){
        return string.Join("|",Dates.Select(day=>{
            var r=Rounds.First(round=>round.Day>=day);
            return day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+" · "+r.Code+(day==r.Day?" 正赛":" 冲刺");
        }));
    }
    internal static long Timestamp(int season){
        if(season==0)return 1782000000L;
        DateTime day=season<FirstDate?new DateTime(2026,season,15):Dates[season-FirstDate];
        return (day-new DateTime(1970,1,1)).Ticks/TimeSpan.TicksPerSecond;
    }
    internal static Round Find(string key){
        return Rounds.FirstOrDefault(r=>r.Keys.Contains(key,StringComparer.OrdinalIgnoreCase));
    }
    internal static IEnumerable<TrackData> Tracks(string group,int humans){
        string ac=Visibility.GameDir();
        foreach(var r in Rounds){
            TrackData pick=null;
            foreach(string k in r.Keys){
                var t=TrackData.Find(k);
                if(t==null||t.Special||t.Boxes<humans||t.AIIssue!=null)continue;
                if(!t.LocalMod&&t.Kind=="mod"&&group!="silverstone"&&!GroupStore.IsDynamic(group))continue;
                string root=t.DirectoryOn(ac);
                if(!File.Exists(Path.Combine(root,"ai","fast_lane.ai"))||!File.Exists(Path.Combine(root,"data","surfaces.ini")))continue;
                if(pick==null||t.Boxes>pick.Boxes)pick=t;
                if(t.Boxes>=22)break;
            }
            if(pick!=null)yield return pick;
        }
    }
    internal static string DefaultTrack(){
        var t=Tracks(GroupId,2).FirstOrDefault();
        return t==null?"spa":t.Key;
    }

    // The calendar year is independent of the installed car generation.
    static readonly string[][] Teams={
        new[]{"f1_2026_sf26","Leclerc","Hamilton"},new[]{"f1_2026_rb22","Verstappen","Hadjar"},
        new[]{"f1_2026_w17","Russell","Antonelli"},new[]{"f1_2026_mcl40","Norris","Piastri"},
        new[]{"f1_2026_amr26","Alonso","Stroll"},new[]{"f1_2026_a526","Gasly","Colapinto"},
        new[]{"f1_2026_fw48","Sainz","Albon"},new[]{"f1_2026_r26","Hulkenberg","Bortoleto"},
        new[]{"f1_2026_vcarb03","Lawson","Lindblad"},new[]{"f1_2026_mac26","Perez","Bottas"},
        new[]{"f1_2026_vf26","Haas_VF-26_31_Ocon","Haas_VF-26_87_Bearman"}
    };
    internal static readonly string[] Cars=Teams.Select(t=>t[0]).ToArray();
    internal static string[] AvailableCars(){
        return Cars.Where(m=>Garage.All.ContainsKey(m)&&Garage.SkinsFor(m).Length>0).ToArray();
    }
    internal static string[] Paints(string model){
        var skins=Garage.SkinsFor(model);
        var team=Teams.FirstOrDefault(t=>t[0]==model);
        if(team==null)return skins;
        return team.Skip(1).Where(s=>skins.Contains(s)).Union(skins).ToArray();
    }
    internal static RaceSettings Defaults(){
        var pool=AvailableCars();
        if(pool.Length==0)throw new InvalidDataException("未安装 f1_2026 系列。可在其他组别的选赛道窗口使用 F1 2027 赛历。");
        var cfg=new RaceSettings{trackKey=DefaultTrack(),humanCount=2,aiCount=Math.Min(20,2*pool.Length-2),
            hostModel=pool[0],guestModel=pool.Length>1?pool[1]:pool[0]};
        cfg.hostSkin=Paints(cfg.hostModel)[0];
        cfg.guestSkin=Paints(cfg.guestModel).FirstOrDefault(s=>s!=cfg.hostSkin)??Paints(cfg.guestModel)[0];
        cfg["Abs"]=cfg["Tc"]=cfg["Stability"]=cfg["Rolling"]=0;
        cfg["Blankets"]=1;cfg["Wear"]=cfg["Fuel"]=100;cfg["Grace"]=240;
        var r=Find(cfg.trackKey);
        if(r!=null)r.Apply(cfg,false);
        cfg.ForRoom(GroupId);cfg.Validate();return cfg;
    }
}
