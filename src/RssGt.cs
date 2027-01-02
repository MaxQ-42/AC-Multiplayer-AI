using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

partial class Garage {
    // User-facing names only. Never alter CM metadata, model ids or physics.
    static readonly Dictionary<string,string> gtNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"adonis_v8_evo","Aston Martin Vantage GT3 Evo|阿斯顿 马丁 AMR"},
        {"aero_v10_evo2","Audi R8 LMS GT3 Evo II|奥迪"},
        {"akuro_v6_evo2","Honda NSX GT3 Evo II|本田 讴歌 Acura"},
        {"bayer_i6_evo","BMW M4 GT3 Evo|宝马 G82"},
        {"bayer_v8","BMW M6 GT3|宝马 Bayer V8"},
        {"furiano_96_v6","Ferrari 296 GT3|法拉利"},
        {"hyperion_v8","Ford Mustang GT3|福特 野马"},
        {"lanzo_v10","Lamborghini Huracán GT3|兰博基尼 小牛 Huracan"},
        {"lanzo_v10_evo2","Lamborghini Huracán GT3 Evo2|兰博基尼 小牛 Huracan"},
        {"lux_v8","Lexus RC F GT3|雷克萨斯 RCF"},
        {"lux_v8_evo","Lexus RC F GT3 Evo|雷克萨斯 RCF"},
        {"macca_72_evo_v8","McLaren 720S GT3 Evo|迈凯伦 麦克拉伦"},
        {"mercer_v8","Mercedes-AMG GT3|奔驰 梅赛德斯 AMG"},
        {"protech_p92_f6","Porsche 911 (992) GT3 R|保时捷 911 992 GT3R"},
        {"cortex_v8","Chevrolet Corvette Z06 GT3.R|科尔维特 克尔维特 雪佛兰 C8 GT3R"},
        {"lanzo_v8","Lamborghini Temerario GT3|兰博基尼"}
    };
    internal bool rssGt;
    void IndexGt(){
        if(builtIn)return;
        const string prefix="rss_gtm_";
        string key=id.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)?id.Substring(prefix.Length):"";
        if(key.Length==0){
            // A renamed folder must carry the studio author and a matching car model.
            if(!string.Equals(author.Trim(),"Race Sim Studio",StringComparison.OrdinalIgnoreCase)
               ||id.StartsWith("rss_gtmx",StringComparison.OrdinalIgnoreCase))return;
            try{
                string ac=Visibility.GameDir();
                if(string.IsNullOrEmpty(ac))return;
                string folder=Path.Combine(ac,"content","cars",id);
                foreach(string file in Directory.EnumerateFiles(folder,"rss_gtm_*.kn5")){
                    string m=Path.GetFileNameWithoutExtension(file).Substring(prefix.Length);
                    if(gtNames.ContainsKey(m)){key=m;break;}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            if(key.Length==0)return;
        }
        rssGt=true;
        string rec;
        string[] labels=gtNames.TryGetValue(key,out rec)?rec.Split('|'):new[]{name,""};
        tagsText+=" "+name+" "+brand+" "+series+" "+labels[1]+" GT3 RSS GT-M Race Sim Studio";
        name="RSS · "+labels[0];
        brand="Race Sim Studio";
        series="RSS GT-M";
        tags=tags.Concat(new[]{"RSS GT-M"}).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static bool EnduranceGroup(string id){
        return id=="custom_gt3_imsa"||id=="custom_gt3_wec"||id=="custom_gt3_n24";
    }
    // Only extend the human chooser. The opponent rotation stays in the saved order.
    internal static string[] PlayerPool(GroupEntry g){
        if(g.id==DihaoPack.Id)return DihaoPack.PlayerCars();
        if(!EnduranceGroup(g.id))return g.cars;
        var all=All;
        return g.cars.Where(all.ContainsKey).Concat(all.Values.Where(c=>c.rssGt).Select(c=>c.id).OrderBy(x=>x,StringComparer.Ordinal))
          .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(k=>all[k].rssGt).ToArray();
    }
}

public partial class RaceSettings {
    // Only migrate the matching pinned double roster once. Keep the full
    // model pool available to players and to later manual grid edits.
    public bool gt3Grid677;
    internal void UpgradeEnduranceGrid(string id){
        if(gt3Grid677||!Garage.EnduranceGroup(id))return;
        gt3Grid677=true;
        if(aiCount!=20||aiModels.Take(20).Any(string.IsNullOrEmpty)||
           aiModels.Take(10).Distinct().Count()!=10||
           !aiModels.Take(10).SequenceEqual(aiModels.Skip(10)))return;
        int lex=Array.LastIndexOf(aiModels,"lmgt3_lexus_gt3_evo");
        int gr=Array.LastIndexOf(aiModels,"toyota_gr_gt3");
        if(lex<10||gr<10)return;
        var slots=Enumerable.Range(0,humanCount).Select(HumanSlot).ToArray();
        for(int i=0;i<humanCount;i++){
            int before=slots[i]-1-slots.Count(slot=>slot<slots[i]);
            AssignSlot(i,slots[i]-(lex<before?1:0)-(gr<before?1:0));
        }
        int next=0;
        for(int i=0;i<aiCount;i++){
            if(i==lex||i==gr)continue;
            aiModels[next]=aiModels[i];aiSkins[next]=aiSkins[i];
            strength[next]=strength[i];aggression[next]=aggression[i];
            next++;
        }
        aiCount=next;
        for(;next<MaxAI;next++){
            aiModels[next]=aiSkins[next]=null;
            strength[next]=aggression[next]=-1;
        }
        FitSlots();
    }
}
