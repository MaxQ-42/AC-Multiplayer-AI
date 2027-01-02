using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

// The stable identifier for a bot is its AI number, not its physical grid slot.
// Missing fields from 5.4 and earlier deserialize as an all-automatic roster.
public partial class RaceSettings {
    public int aiFleet,aiPaintOffset;
    public string[] aiModels=new string[MaxAI],aiSkins=new string[MaxAI];
    public void ResetAICars(){
        Array.Clear(aiModels,0,MaxAI);Array.Clear(aiSkins,0,MaxAI);
        aiFleet=0;aiPaintOffset=0;
    }
    internal void ValidateAIChoices(string id){
        if(aiFleet<0||aiFleet>2||aiPaintOffset<0||aiPaintOffset>1000000||
           aiModels==null||aiSkins==null||aiModels.Length!=MaxAI||aiSkins.Length!=MaxAI)
            throw new InvalidDataException("AI 车阵数据不完整，请检查预设。");
        for(int i=0;i<MaxAI;i++){
            var m=aiModels[i];var skin=aiSkins[i];
            if(string.IsNullOrEmpty(m)&&string.IsNullOrEmpty(skin))continue;
            if(string.IsNullOrEmpty(m)||(id!=null&&!Allowed(id,m))||(m!="ferrari_sf26"&&!Garage.All.ContainsKey(m)))
                throw new InvalidDataException("AI "+(i+1).ToString("00")+" 的车型不属于当前组别，请先切换到对应组别。");
            if(!string.IsNullOrEmpty(skin)&&!Garage.SkinsFor(m).Contains(skin))
                throw new InvalidDataException("AI "+(i+1).ToString("00")+" 的涂装与车型不匹配，请检查预设。");
        }
    }
}

partial class Garage {
    static readonly string[] FormulaSkins={"16","44"};
    bool liveSkins;
    static string[] LocalPaint(string id,string[] preferred){
        var live=ModCatalog.ScanSkins(id);
        if(preferred==null||preferred.Length==0)return live;
        if(live.Length==0){
            var ac=Visibility.GameDir();
            if(string.IsNullOrEmpty(ac)||!Directory.Exists(Path.Combine(ac,"content","cars",id,"skins")))return preferred;
            return live;
        }
        var valid=new HashSet<string>(live,StringComparer.Ordinal);
        return preferred.Where(x=>valid.Remove(x)).Concat(live.Where(x=>valid.Contains(x))).ToArray();
    }
    public static string[] SkinsFor(string m){
        Garage g;
        if(!All.TryGetValue(m,out g))return m=="ferrari_sf26"?LocalPaint(m,FormulaSkins):ModCatalog.ScanSkins(m);
        if(!g.liveSkins){
            g.skins=LocalPaint(m,g.skins??(m=="ferrari_sf26"?FormulaSkins:null));
            g.liveSkins=true;
        }
        return g.skins;
    }
    public static string DisplayName(string m){
        if(m=="ferrari_sf26")return "Ferrari SF26";
        Garage g;return All.TryGetValue(m,out g)?g.name:m;
    }
    public static string[] Models(string id,RaceSettings r){return Resolve(id,r).Models;}
    public sealed class Roster {
        public readonly string[] Models,Skins;
        public readonly int[] Slots;
        public readonly bool[] Duplicate;
        public Roster(int size){
            Models=new string[size];Skins=new string[size];Slots=new int[size];Duplicate=new bool[size];
        }
        public int Uses(string model,string skin,int except){
            int count=0;
            for(int j=0;j<Models.Length;j++)if(j!=except&&Models[j]==model&&Skins[j]==skin)count++;
            return count;
        }
    }

    sealed class Palette {
        public readonly string[] Names;
        readonly int[] count;
        readonly bool[] fixedChoice;
        public int Free;
        public int Total;
        readonly int[] numbers,usedNumbers;
        public Palette(string model,int[] sharedNumbers,bool f1){
            Names=f1?F1Calendar.Paints(model):SkinsFor(model);Free=Names.Length;
            if(Free==0)throw new InvalidDataException("缺少可用涂装 "+model);
            count=new int[Free];fixedChoice=new bool[Free];
            // Different LMP2 events sometimes share virtually the same livery and number.
            usedNumbers=sharedNumbers;
            if(usedNumbers!=null){
                numbers=new int[Free];
                for(int i=0;i<Free;i++){
                    int at=Names[i].IndexOf('#'),v=0;
                    if(at<0)continue;
                    for(int k=at+1;k<Names[i].Length&&k<=at+3&&Names[i][k]>='0'&&Names[i][k]<='9';k++)v=v*10+(Names[i][k]-'0');
                    numbers[i]=v;
                }
            }
        }
        // Reserve manual choices (including later rows) before filling any automatic ones.
        public void Reserve(string skin){
            Total++;
            if(string.IsNullOrEmpty(skin)){Free--;return;}
            int k=Array.IndexOf(Names,skin);
            if(k<0)throw new InvalidDataException("涂装不适用于这辆车。");
            fixedChoice[k]=true;
            if(numbers!=null)usedNumbers[numbers[k]]++;
            if(count[k]++==0)Free--;
        }
        public string Next(int offset){
            int best=-1,bestRank=int.MaxValue;
            for(int p=0;p<Names.Length;p++){
                int k=(p+offset)%Names.Length;
                // Exact (model, skin) uniqueness first, then avoid a number already in the field.
                int rank=count[k]*128+(fixedChoice[k]?1:0)+(numbers==null?0:numbers[k]==0?92:2*usedNumbers[numbers[k]]);
                if(rank<bestRank){best=k;bestRank=rank;}
                if(rank==0)break;
            }
            if(numbers!=null)usedNumbers[numbers[best]]++;
            count[best]++;return Names[best];
        }
    }
    // One deterministic plan is used for the garage, verification and server INI.
    // Recompute on final guest confirmation so the final human cars get first pick.
    public static Roster Resolve(string id,RaceSettings r){
        r.ValidateAIChoices(id);
        var pool=DefaultPool(id,r);
        var plan=new Roster(r.Total);
        int n=r.humanCount;
        var taken=new bool[r.Total+1];
        var usedNumbers=id=="lmp2"?new int[1000]:null;
        var palettes=new Dictionary<string,Palette>(StringComparer.Ordinal);
        Func<string,Palette> paints=m=>{
            Palette p;if(!palettes.TryGetValue(m,out p))palettes.Add(m,p=new Palette(m,usedNumbers,id==F1Calendar.GroupId));return p;
        };
        for(int j=0;j<n;j++){
            var m=plan.Models[j]=r.HumanModel(j);
            var skin=plan.Skins[j]=r.HumanSkin(j);
            int slot=plan.Slots[j]=r.HumanSlot(j);
            if(slot<1||slot>r.Total||taken[slot])throw new InvalidDataException("真人发车位有冲突。");
            taken[slot]=true;
            paints(m).Reserve(skin);
        }
        if(r.aiFleet==1)pool=new[]{plan.Models[0]};
        else if(r.aiFleet==2)pool=plan.Models.Take(n).Distinct().ToArray();
        int nextSlot=1;
        for(int i=0;i<r.aiCount;i++){
            while(taken[nextSlot])nextSlot++;
            int j=n+i;plan.Slots[j]=nextSlot++;
            if(string.IsNullOrEmpty(r.aiModels[i]))continue;
            var m=plan.Models[j]=r.aiModels[i];
            var skin=plan.Skins[j]=r.aiSkins[i];
            paints(m).Reserve(skin);
        }
        for(int i=0;i<r.aiCount;i++){
            int j=n+i;
            if(plan.Models[j]==null){
                // Keep the original class rotation unless the assigned model has no fresh skin.
                string m=pool[i%pool.Length];
                if((id==F1Calendar.GroupId||KunosStreetPacks.IsPack(id))&&r.aiFleet==0){
                    // Count human and manually reserved slots before distributing each automatic seat.
                    m=pool.OrderBy(k=>paints(k).Total).ThenBy(k=>paints(k).Free<=0).First();
                }
                if(paints(m).Free<=0){
                    string alternate=null;
                    for(int q=1;q<pool.Length;q++){
                        string test=pool[(i+q)%pool.Length];
                        if(paints(test).Free>0&&(alternate==null||paints(test).Total<paints(alternate).Total))alternate=test;
                    }
                    if(alternate!=null)m=alternate;
                }
                plan.Models[j]=m;paints(m).Reserve(null);
            }
            if(string.IsNullOrEmpty(plan.Skins[j]))
                plan.Skins[j]=paints(plan.Models[j]).Next(r.aiPaintOffset);
        }
        for(int j=n;j<r.Total;j++)plan.Duplicate[j]=plan.Uses(plan.Models[j],plan.Skins[j],j)>0;
        return plan;
    }
}

