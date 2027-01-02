using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;
public class Option {
    public int section,min,max,def;
    public string key,title,unit;
    public string[] choices;
    public Option(int section,string key,string title,int def,int min,int max,string unit=""){
        this.section=section;this.key=key;this.title=title;this.def=def;this.min=min;this.max=max;this.unit=unit;
    }
    public Option(int s,string k,string t,int d,string items):this(s,k,t,d,0,0){choices=items.Split('|');max=choices.Length-1;}
}
public partial class RaceSettings {
    public const int MaxAI=20,MaxHumans=20;
    const int TemplateAI=15;
    public string trackKey;
    [ScriptIgnore] public TrackData Course {get{return TrackData.Get(trackKey);}}
    public int humanCount=2,aiCount=15;
    [ScriptIgnore] public int AILimit {get{return string.IsNullOrEmpty(trackKey)?MaxAI:Course.AILimit(humanCount);}}
    [ScriptIgnore] public int Total {get{return aiCount+humanCount;}}
    public int[] extraSlots=new int[MaxHumans-2];
    public string[] extraModels=new string[MaxHumans-2],extraSkins=new string[MaxHumans-2];
    string currentId;
    public string HumanModel(int i){return i==0?hostModel:i==1?guestModel:extraModels[i-2];}
    public string HumanSkin(int i){return i==0?hostSkin:i==1?guestSkin:extraSkins[i-2];}
    public int HumanSlot(int i){return i==0?hostSlot:i==1?guestSlot:extraSlots[i-2];}
    void AssignSlot(int i,int slot){
        if(i==0)hostSlot=slot;else if(i==1)guestSlot=slot;else extraSlots[i-2]=slot;
    }
    void AssignCar(int i,string model,string skin){
        if(i==0){hostModel=model;hostSkin=skin;}
        else if(i==1){guestModel=model;guestSkin=skin;}
        else{extraModels[i-2]=model;extraSkins[i-2]=skin;}
    }
    void CheckDimensions(){
        if(humanCount<1||humanCount>MaxHumans)throw new InvalidDataException("真人数量范围为 1 到 "+MaxHumans+"。");
        if(extraSlots==null||extraModels==null||extraSkins==null||extraSlots.Length!=MaxHumans-2||
            extraModels.Length!=MaxHumans-2||extraSkins.Length!=MaxHumans-2)
            throw new InvalidDataException("真人车位数据不完整。");
    }
    void FitSlots(){
        CheckDimensions();
        if(humanCount!=2)guestChooses=false;
        if(humanCount==1)guestSlot=2;
        if(currentId=="silverstone"&&humanCount==2){hostSlot=1;guestSlot=2;}
        // Reserve existing positions first. Fill conflicts with free positions.
        var occupied=new HashSet<int>();
        var displaced=new List<int>();
        for(int i=0;i<humanCount;i++)if(HumanSlot(i)<1||!occupied.Add(HumanSlot(i)))displaced.Add(i);
        int free=1;
        foreach(int i in displaced){
            while(occupied.Contains(free))free++;
            AssignSlot(i,free);occupied.Add(free);
        }
        // Fit the smaller grid preserving relative order.
        var order=Enumerable.Range(0,humanCount).OrderBy(HumanSlot).ToArray();
        int upper=Total;
        for(int j=order.Length-1;j>=0;j--){
            int i=order[j],pos=Math.Min(upper,HumanSlot(i));
            AssignSlot(i,pos);upper=pos-1;
        }
    }
    public void ResizeHumans(int n){
        if(n<1||n>MaxHumans)throw new ArgumentOutOfRangeException("n","真人数量范围为 1 到 "+MaxHumans+"。");
        humanCount=string.IsNullOrEmpty(trackKey)?n:Math.Min(n,Course.HumanLimit);
        aiCount=Math.Min(aiCount,AILimit);
        FitSlots();
        if(currentId!=null)FillDrivers(currentId);
    }
    public void ResizeGrid(int n){
        if(n<0||n>MaxAI)throw new ArgumentOutOfRangeException("n","AI 数量范围为 0 到 "+MaxAI+"。");
        aiCount=Math.Min(n,AILimit);
        FitSlots();
    }
    public void SetTrack(TrackData t){
        if(trackKey!=t.Key)this["Zone"]=0;
        if(t.Special)this["Rolling"]=0;
        trackKey=t.Key;
        humanCount=Math.Min(humanCount,t.HumanLimit);
        aiCount=Math.Min(aiCount,t.AILimit(humanCount));
        FitSlots();
        if(t.Special){this["Order"]=this["Reverse"]=this["Practice"]=this["Qualify"]=0;}
    }
    public static readonly string[] Touring={
        "tcr_audi_rs3_lms_2021","tcr_cupra_leon_competicion","tcr_honda_civic_type_r_fk7","tcr_hyundai_elantra_n",
        "tcr_lynk","tcr_megane","tcr_peugeot_308_gti","tcr_romeo_ferraris_veloce"
    };
    public static readonly string[] Prototypes={"yzd_oreca_07_2022","yzd_oreca_07_2021","yzd_oreca_07_2017","yzd_oreca_07_imsa"};
    public static string[] ids={"nls","nlsgt","spa","silverstone","tcr","lmp2"};
    public static string[] venues={"纽北 NLS · GT-R 组","纽北 NLS  ·  GT","斯帕  ·  GT","银石  ·  2026","纽北 NLS · TCR","斯帕 · LMP2"};
    public static string[] tracks={"ks_nordschleife-endurance_cup","ks_nordschleife-endurance_cup","spa","ks_silverstone-silverstone_f1_2026","ks_nordschleife-endurance_cup","spa"};
    public static string[] hostCars={"ks_corvette_c7_stingray","ferrari_458_gt2","bmw_m3_gt2","ferrari_sf26",Touring[0],Prototypes[0]};
    public static string[] guestCars={"lotus_exige_v6_cup","ks_mclaren_f1_gtr","ferrari_458_gt2","ferrari_sf26",Touring[1],Prototypes[1]};
    public static string[] hNames={"Corvette C7","Ferrari 458 GT2","BMW M3 GT2","Ferrari SF26","Audi RS 3 LMS","ORECA 07 2022"};
    public static string[] gNames={"Exige V6 Cup","McLaren F1 GTR","Ferrari 458 GT2","Ferrari SF26","CUPRA León","ORECA 07 2021"};
    public static string[] exe={"开房-纽北NLS.exe","开房-纽北GT.exe","开房-斯帕.exe","开房-银石.exe"};
    public static int[] weatherId={15,16,17,18,19,21,20,23,31,4,6,7,8,1};
    public static string[] pages={"AI 对手","逐车设置","天气与时间","比赛流程","赛道与损耗","驾驶辅助"};
    // Keep indices stable for saved profiles. Only the four Oreca planner profiles consume these values.
    internal static readonly string[] CornerG={"1.00","1.75","2.20","2.38","2.44","2.48","2.50","2.52","2.54","2.55","2.56","2.58","2.60","2.62","2.64","2.66","2.68","2.70","2.72"};
    internal static readonly string[] BrakeMps={"8.5","12.0","15.4","17.0","18.0","18.5","19.0","19.2","19.4","19.6","19.8","20.0"};
    internal string PrototypeValue(bool corner){
        bool imsa=string.Equals(trackKey,"rt_daytona-layout_imsa_2026",StringComparison.OrdinalIgnoreCase);
        int ix=this[corner?"CornerG":"BrakeMps"];
        if(ix>0)return (corner?CornerG:BrakeMps)[ix-1];
        return corner?(imsa?"2.20":"1.75"):(imsa?"19.0":"15.4");
    }
    public static readonly Option[] schema={
        new Option(0,"Skill","驾驶强度",86,0,100,"%"),new Option(0,"Aggression","进攻性",60,0,100,"%"),
        new Option(0,"SkillVar","强度浮动",0,0,100,"%"),new Option(0,"AggVar","进攻性浮动",0,0,100,"%"),
        new Option(0,"SpeedVar","配速下浮",0,0,15,"%"),new Option(0,"Straight","直线速度",0,"随强度调整|允许跑满极速|自然加速 · 戴通纳 Oreca 07"),
        new Option(0,"Fidelity","物理计算精度",1,"节省资源|均衡|高精度|高精度 · 动态轮胎"),new Option(0,"Hz","同步频率",2,"20 Hz|30 Hz|60 Hz"),
        new Option(0,"DriverGuide","AI 驾驶参考",1,"原服务端|按车型与赛道 · 自动"),
        new Option(0,"Attack","AI 超车策略",1,"原版策略|积极争位 · 安全避让"),
        new Option(0,"CornerG","LMP2 过弯抓地",0,"自动|"+string.Join("|",CornerG.Select(x=>x+" g"))),
        new Option(0,"BrakeMps","LMP2 制动减速度",0,"自动|"+string.Join("|",BrakeMps.Select(x=>x+" m/s²"))),
        new Option(2,"Weather","天气",0,"晴朗|少云|晴间多云|多云|阴天|薄雾|浓雾|霾|大风|毛毛雨  ·  RainFX|小雨  ·  RainFX|中雨  ·  RainFX|大雨  ·  RainFX|雷雨  ·  RainFX"),
        new Option(2,"Mult","时间流速",0,"固定时间|正常  ×1|×2|×5|×10|×15|×30|×60"),
        new Option(2,"Hour","起始小时",14,0,23,"时"),new Option(2,"Minute","起始分钟",0,0,59,"分"),
        new Option(2,"Air","气温",22,0,45,"°C"),new Option(2,"Road","路面温度",28,0,65,"°C"),
        new Option(2,"Wind","风速",0,0,55,"km/h"),new Option(2,"Dir","风向",0,0,359,"°"),
        new Option(2,"Zone","赛道时区",0,string.Join("|",TrackClock.Choices)),
        new Option(2,"Season","比赛日期 · 当地",0,"6 月 21 日 · 原预设|1 月 15 日|2 月 15 日|3 月 15 日|4 月 15 日|5 月 15 日|6 月 15 日|7 月 15 日|8 月 15 日|9 月 15 日|10 月 15 日|11 月 15 日|12 月 15 日|"+F1Calendar.DateOptions()),
        new Option(3,"Practice","练习 · 0 关闭",0,0,120,"分"),new Option(3,"Qualify","排位 · 0 关闭",0,0,120,"分"),
        new Option(3,"Laps","正赛圈数",5,1,150,"圈"),new Option(3,"Wait","发车倒计时",30,20,180,"秒"),
        new Option(3,"Grace","完赛宽限",150,30,1200,"秒"),new Option(3,"Result","成绩页停留",30,5,180,"秒"),
        new Option(3,"Order","正赛发车顺位",0,"手动指定|按上一节最佳圈"),new Option(3,"Reverse","加赛",0,"常规循环|每轮加赛 · 按最佳圈逆序"),
        new Option(3,"Rolling","暖胎圈 · 房主",0,"关闭 · 静止发车|完整 1 圈 · 双列交错|短暖胎 · 最后赛段|短暖胎 · 第 2 赛段|短暖胎 · 第 3 赛段"),
        new Option(3,"Pace","暖胎圈分段速度",140,50,210,"km/h"),
        new Option(9,"Drive673","动态轮胎版本",1,0,1),new Option(9,"Drive674","标准物理版本",1,0,1),
        new Option(9,"RollMode","发车节奏",0,"自动|IMSA|WEC|旧版"),
        new Option(9,"RollCustom","自定义暖胎",0,0,1),
        new Option(9,"RollEntry","驶出发车格",140,50,180,"km/h"),
        new Option(9,"RollPack","收队速度",110,50,160,"km/h"),
        new Option(9,"RollLine","冲线目标",190,80,240,"km/h"),
        new Option(9,"RollSignal","放行距离",180,0,400,"m"),
        new Option(4,"Grip","初始抓地力",100,75,100,"%"),new Option(4,"Gain","抓地提升 1% 所需圈数",10,1,1000,"圈"),
        new Option(4,"Transfer","场次间抓地继承",80,0,100,"%"),new Option(4,"TyresOut","允许出界轮数",2,0,4,"轮"),
        new Option(4,"Fuel","燃油消耗",0,0,300,"%"),new Option(4,"Wear","轮胎磨损",114,0,300,"%"),
        new Option(4,"Damage","机械损伤",0,0,100,"%"),
        new Option(5,"Abs","ABS 防抱死",2,"禁用|按车型原厂|允许"),new Option(5,"Tc","牵引力控制",2,"禁用|按车型原厂|允许"),
        new Option(5,"Stability","稳定控制",1,"禁用|允许"),new Option(5,"Clutch","自动离合",1,"禁用|允许"),
        new Option(5,"Blankets","暖胎毯",1,"关闭|开启"),new Option(5,"Mirror","强制虚拟后视镜",1,"关闭|开启")
    };
    public bool guestChooses;
    public bool inLap=true;
    public int hostSlot=1,guestSlot=2;
    public string hostModel,guestModel,hostSkin,guestSkin;
    public static readonly string[] Supercars={"ks_nissan_gtr","ks_porsche_991_turbo_s","ks_audi_r8_plus","ferrari_458","mercedes_sls"};
    public void SetHuman(int i,string model,string skin,int slot){
        if(i<0||i>=humanCount)throw new ArgumentOutOfRangeException("i");
        if(slot<1||slot>Total)throw new ArgumentOutOfRangeException("slot","发车位范围为 1 到 "+Total+"。");
        if(currentId=="silverstone"&&humanCount==2&&slot!=i+1)throw new InvalidDataException("双人 SF26 按入场顺序分配前两个车位。");
        string id=currentId??(hostModel=="ferrari_sf26"?"silverstone":Touring.Contains(hostModel)?"tcr":Prototypes.Contains(hostModel)?"lmp2":"spa");
        if(!Allowed(id,model))throw new InvalidDataException("请从本组别中选择车型。");
        if(id=="silverstone")skin=i%2==0?"16":"44";
        else if(!Garage.SkinsFor(model).Contains(skin))skin=DefaultSkin(i,model);
        for(int j=0;j<humanCount;j++)if(i!=j&&HumanSlot(j)==slot){AssignSlot(j,HumanSlot(i));break;}
        AssignSlot(i,slot);AssignCar(i,model,skin);
    }
    internal static bool Allowed(string id,string model){
        if(id=="silverstone")return model=="ferrari_sf26";
        if(string.IsNullOrEmpty(model)||!Garage.All.ContainsKey(model))return false;
        if(id=="tcr")return Touring.Contains(model);
        if(id=="lmp2")return Prototypes.Contains(model);
        if(id=="nls")return Supercars.Contains(model);
        if(id=="nlsgt"||id=="spa")return Garage.IsBuiltIn(model)&&!Touring.Contains(model)&&!Prototypes.Contains(model);
        var custom=GroupStore.Find(id);
        if(custom!=null&&custom.cars!=null&&custom.cars.Length>0)return custom.cars.Contains(model,StringComparer.OrdinalIgnoreCase)||(Garage.EnduranceGroup(id)&&Garage.All[model].rssGt);
        return true;
    }
    string DefaultSkin(int i,string model){
        var skins=Garage.SkinsFor(model);
        if(skins.Length==0)throw new InvalidDataException("车型缺少涂装 "+model);
        var used=Enumerable.Range(0,humanCount).Where(j=>j!=i&&HumanModel(j)==model).Select(HumanSkin).ToArray();
        return skins.FirstOrDefault(s=>!used.Contains(s))??skins[used.Length%skins.Length];
    }
    void FillDrivers(string id){
        if(id=="silverstone"){
            for(int i=0;i<Math.Max(2,humanCount);i++)AssignCar(i,"ferrari_sf26",i%2==0?"16":"44");
            return;
        }
        if(humanCount<3)return;
        string[] cycle=id=="lmp2"?Prototypes:id=="tcr"?Touring:id=="nls"?Supercars:
            GroupStore.IsDynamic(id)?GroupStore.CarPoolFor(id):
            Garage.All.Values.Where(c=>c.builtIn&&c.group==Garage.All[hostModel].group).OrderBy(c=>c.id,StringComparer.Ordinal).Select(c=>c.id).ToArray();
        if(cycle.Length==0)cycle=new[]{hostModel};
        cycle=cycle.OrderBy(c=>c==hostModel||c==guestModel).ToArray();
        for(int i=2;i<humanCount;i++){
            string model=HumanModel(i),skin=HumanSkin(i);
            if(!Allowed(id,model)){model=cycle[(i-2)%cycle.Length];skin=null;}
            if(!Garage.SkinsFor(model).Contains(skin))skin=DefaultSkin(i,model);
            AssignCar(i,model,skin);
        }
    }
    public void ForRoom(string id){
        int v=Array.IndexOf(ids,id);
        bool dynamicGroup=v<0;
        if(dynamicGroup&&GroupStore.Find(id)==null)throw new InvalidDataException("未知赛事");
        string defTrack=TrackData.Default(id);
        if(!string.IsNullOrEmpty(trackKey)&&TrackData.Find(trackKey)==null)ModCatalog.Refresh();
        if(string.IsNullOrEmpty(trackKey)||TrackData.Find(trackKey)==null)trackKey=defTrack;
        if(id!="silverstone"&&!GroupStore.IsDynamic(id)&&trackKey==tracks[3])trackKey=defTrack;
        currentId=id;SetTrack(Course);
        if(dynamicGroup){
            var pool=GroupStore.CarPoolFor(id);
            if(pool.Length==0)throw new InvalidDataException("本机未扫描到可用车型。");
            if(!Allowed(id,hostModel)){hostModel=pool[0];hostSkin=null;}
            if(!Allowed(id,guestModel)){guestModel=pool.Length>1?pool[1]:pool[0];guestSkin=null;}
        }else if(string.IsNullOrEmpty(hostModel)||string.IsNullOrEmpty(guestModel)||id=="silverstone"||hostModel=="ferrari_sf26"||guestModel=="ferrari_sf26"){
            hostModel=hostCars[v];guestModel=guestCars[v];
        }
        if(id=="silverstone"){
            if(humanCount==2){hostSlot=1;guestSlot=2;}guestChooses=false;
        }else if(id=="lmp2"){
            if(!Prototypes.Contains(hostModel)){hostModel=hostCars[v];hostSkin=null;}
            if(!Prototypes.Contains(guestModel)){guestModel=guestCars[v];guestSkin=null;}
        }else if(id=="tcr"){
            if(!Touring.Contains(hostModel)){hostModel=hostCars[v];hostSkin=null;}
            if(!Touring.Contains(guestModel)){guestModel=guestCars[v];guestSkin=null;}
        }else if(id=="nls"){
            if(!Supercars.Contains(hostModel)){hostModel=Supercars[0];hostSkin=null;}
            if(!Supercars.Contains(guestModel)){guestModel=Supercars[1];guestSkin="00_miami_blue";}
        }else if(!dynamicGroup){
            if(!Garage.IsBuiltIn(hostModel)||Touring.Contains(hostModel)||Prototypes.Contains(hostModel)){hostModel=hostCars[v];hostSkin=null;}
            if(!Garage.IsBuiltIn(guestModel)||Touring.Contains(guestModel)||Prototypes.Contains(guestModel)){guestModel=guestCars[v];guestSkin=null;}
        }
        if(id!="silverstone"){
            if(!Garage.All.ContainsKey(hostModel)||!Garage.All.ContainsKey(guestModel))throw new InvalidDataException("未知车型。");
            var a=Garage.SkinsFor(hostModel);var b=Garage.SkinsFor(guestModel);
            if(a.Length==0||b.Length==0)throw new InvalidDataException("所选车型缺少可用涂装。");
            if(!a.Contains(hostSkin))hostSkin=a[0];
            if(!b.Contains(guestSkin))guestSkin=hostModel==guestModel?b.FirstOrDefault(x=>x!=hostSkin)??b[0]:b[0];
        }
        FillDrivers(id);
        ValidateAIChoices(id);
    }
    public Dictionary<string,int> values=new Dictionary<string,int>();
    public int[] strength=Enumerable.Repeat(-1,MaxAI).ToArray(),aggression=Enumerable.Repeat(-1,MaxAI).ToArray();
    public int this[string name]{get{return values[name];}set{values[name]=value;}}
    public RaceSettings(){foreach(Option f in schema)values[f.key]=f.def;}
    public static string Root {get{return AppFiles.Root;}}
    public static string Profile(string id){return Path.Combine(Root,"profiles",id+".json");}
    public static RaceSettings Defaults(string id){
        if(id==F1Calendar.GroupId)return F1Calendar.Defaults();
        if(KunosStreetPacks.IsPack(id))return KunosStreetPacks.BuildDefaults(id);
        if(id==F3Pack.GroupId)return F3Pack.BuildDefaults();
        if(id==DihaoPack.Id)return DihaoPack.BuildDefaults();
        var cfg=new RaceSettings();if(id.StartsWith("nls")||id=="tcr")cfg["Grace"]=600;
        string p=Path.Combine(Root,"比赛设置.ini");
        if(File.Exists(p)){
            var s=File.ReadAllText(p);
            foreach(var k in new[]{"Skill","Aggression","Laps","Wait"}){
                var match=Regex.Match(s,@"(?mi)^"+k+@"[ \t]*=[ \t]*(\d+)[ \t]*\r?$");
                if(match.Success)cfg[k]=int.Parse(match.Groups[1].Value);
            }
        }
        if(id.StartsWith("nls")||id=="tcr")cfg["Laps"]=4;
        cfg.ForRoom(id);cfg.Validate();return cfg;
    }
    public static RaceSettings Load(string id){
        if(id==DihaoPack.Id)DihaoPack.RequireRacing();
        string p=Profile(id);
        var r=File.Exists(p)?Read(p):Defaults(id);
        r.UpgradeEnduranceGrid(id);
        r.ForRoom(id);
        return r;
    }
    public static RaceSettings Read(string path){
        if(new FileInfo(path).Length>65536)throw new InvalidDataException("预设文件过大。");
        return ReadString(File.ReadAllText(path));
    }
    public static RaceSettings ReadString(string data){
        var s=new JavaScriptSerializer().Deserialize<RaceSettings>(data);
        if(s==null)throw new InvalidDataException("预设无效。");
        // Preserve the calibrated Daytona setup. Other groups use native
        // server tyre response unless explicitly selected again in 6.7.4.
        if(s.values!=null&&!s.values.ContainsKey("Drive674")&&s.values.ContainsKey("Fidelity")){
            if(s.trackKey=="rt_daytona-layout_imsa_2026"&&Prototypes.Contains(s.hostModel)){
                if(!s.values.ContainsKey("Drive673")&&s.values["Fidelity"]==1)s.values["Fidelity"]=3;
            }else if(s.values["Fidelity"]==3)s.values["Fidelity"]=2;
        }
        if(s.values!=null&&s.values.ContainsKey("Order")&&s.values["Order"]==2)s.values["Order"]=1;
        if(s.values!=null&&!s.values.ContainsKey("RollMode")&&s.trackKey=="rt_daytona-layout_imsa_2026"
            &&s.values.ContainsKey("Straight")&&(s.values["Straight"]==1||s.values.ContainsKey("Skill")&&s.values["Skill"]==100)&&Prototypes.Contains(s.hostModel))
            s.values["Straight"]=2;
        if(s.values!=null)foreach(var opt in schema.Where(o=>o.section==9||o.key=="Zone"||o.key=="Season"||o.key=="Rolling"||o.key=="Pace"||o.key=="Attack"||o.key=="DriverGuide"||o.key=="CornerG"||o.key=="BrakeMps"))
            if(!s.values.ContainsKey(opt.key))s.values[opt.key]=opt.def;
        // A missing aiCount in a previous release means the default grid of 15 AI.
        s.strength=UpgradeRows(s.strength);s.aggression=UpgradeRows(s.aggression);
        if(s.aiCount>MaxAI&&s.aiCount<=22){s.aiCount=MaxAI;s.FitSlots();}
        s.Validate();return s;
    }
    static int[] UpgradeRows(int[] a){
        if(a!=null&&a.Length==22)return a.Take(MaxAI).ToArray();
        return a!=null&&a.Length==TemplateAI&&MaxAI>TemplateAI?a.Concat(Enumerable.Repeat(-1,MaxAI-TemplateAI)).ToArray():a;
    }
    public void Validate(){
        ValidateAIChoices(currentId);
        if(aiCount<0||aiCount>MaxAI)throw new InvalidDataException("AI 数量范围为 0 到 "+MaxAI+"。");
        CheckDimensions();
        var grid=new HashSet<int>();
        for(int i=0;i<humanCount;i++)if(HumanSlot(i)<1||HumanSlot(i)>Total||!grid.Add(HumanSlot(i)))
            throw new InvalidDataException("真人发车位必须不同，范围 1 到 "+Total+"。");
        if(values==null||values.Count!=schema.Length)throw new InvalidDataException("预设字段不全。");
        foreach(var f in schema)if(!values.ContainsKey(f.key)||this[f.key]<f.min||this[f.key]>f.max)throw new InvalidDataException(f.title+" 超出范围。");
        foreach(var ar in new[]{strength,aggression})if(ar==null||ar.Length!=MaxAI||ar.Any(x=>x< -1||x>100))throw new InvalidDataException("每车设置需要 "+MaxAI+" 行，数值为 0 到 100，-1 表示跟随全局。");
    }
    public void Save(string path){
        Validate();Directory.CreateDirectory(Path.GetDirectoryName(path));
        string f=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(f,new JavaScriptSerializer().Serialize(this),new UTF8Encoding(false));
        if(File.Exists(path))File.Replace(f,path,null);else File.Move(f,path);
        ProfileSync.Mirror(path);
    }
    public string Label(string key){var o=schema.First(x=>x.key==key);return o.choices==null?this[key]+o.unit:o.choices[this[key]];}
    public bool Uniform(){return aiCount==0||(this["SkillVar"]+this["AggVar"]+this["SpeedVar"]==0&&strength.Take(aiCount).All(x=>x<0)&&aggression.Take(aiCount).All(x=>x<0));}
    public void Unify(){this["SkillVar"]=this["AggVar"]=this["SpeedVar"]=0;for(int i=0;i<aiCount;i++)strength[i]=aggression[i]=-1;}
    static string Frac(int n){return n<0?"-1":(n/100.0).ToString("0.00",CultureInfo.InvariantCulture);}
    public static string Set(string str,string key,object val,bool yaml=false){
        var re=new Regex(@"(?m)^([ \t]*"+Regex.Escape(key)+(yaml?":[ \t]*":"=")+@")[^\r\n]*");
        if(re.Matches(str).Count!=1)throw new InvalidDataException("模板字段有误 "+key);
        return re.Replace(str,m=>m.Groups[1].Value+val.ToString());
    }
    [ScriptIgnore] public int ServerLaps {get{return this["Laps"]+(this["Rolling"]==1?1:0);}}
    public void Apply(string id,long owner=0,long[] owners=null,Action<string> progress=null){
        ForRoom(id);Validate();
        if(!ids.Contains(id)&&GroupStore.Find(id)==null)throw new InvalidDataException("未知比赛");
        bool classic=ids.Contains(id);
        string templateId=classic?id:"spa";
        string presetFolder=GroupStore.PresetFolderFor(id);
        string templateDir=Path.Combine(Root,"engine","presets",templateId);
        string dir=Path.Combine(Root,"engine","presets",presetFolder);
        Directory.CreateDirectory(dir);
        string ini=File.ReadAllText(Path.Combine(templateDir,"server_cfg.ini.default"));
        string list=File.ReadAllText(Path.Combine(templateDir,"entry_list.ini.default"));
        string yml=File.ReadAllText(Path.Combine(templateDir,"extra_cfg.yml.default"));
        var basis=Regex.Split(list,@"(?m)(?=^\[CAR_\d+\])").Where(r=>r.Trim().Length>0).ToArray();
        if(basis.Length!=TemplateAI+2||!ini.Contains("MAX_CLIENTS="+(TemplateAI+2))||!ini.Contains("REGISTER_TO_LOBBY=0")||!yml.Contains("RequiredRacePlayers: 2")||!yml.Contains("NetworkBindAddress: \"127.0.0.1\"")||!yml.Contains("AllowMidRaceBotTakeover: false"))
            throw new InvalidDataException("房间模板不完整，请重新解压房主包。");
        if(owners!=null&&(owners.Length!=humanCount||owners.Any(x=>x<=0)||owners.Distinct().Count()!=humanCount))
            throw new InvalidDataException("每个真人车位必须对应不同的 Steam 账号。");
        var rows=new string[Total];
        for(int i=0;i<Total;i++){
            int bot=i-humanCount;
            // The first two templates are human. Only use AI templates for the remaining drivers.
            int source=bot<0?i%2:bot<TemplateAI?bot+2:basis.Length-2+(bot-TemplateAI)%2;
            if(!basis[source].StartsWith("[CAR_"+source+"]")||!basis[source].Contains(bot<0?"AI=none":"AI=fixed"))throw new InvalidDataException("车位顺序有误");
            rows[i]=basis[source];
            if(bot<0){
                var model=(source==0?hostCars:guestCars)[Array.IndexOf(ids,templateId)];
                if(!Regex.IsMatch(rows[i],@"(?m)^MODEL="+Regex.Escape(model)+@"\r?$"))throw new InvalidDataException("真人车型与房间不符");
                long guid=owners!=null?owners[i]:i==0&&owner>0&&hostModel==guestModel&&id!="silverstone"?owner:0;
                rows[i]=Set(rows[i],"GUID",guid==0?"":guid.ToString(CultureInfo.InvariantCulture));
                continue;
            }
            rows[i]=Set(rows[i],"DRIVERNAME","AI "+(bot+1).ToString("00",CultureInfo.InvariantCulture));
            rows[i]=Set(rows[i],"GUID","");
            int a=strength[bot], b=aggression[bot];
            rows[i]=Set(rows[i],"AI_DIFFICULTY",Frac(a<0&&this["SkillVar"]==0?this["Skill"]:a));
            rows[i]=Set(rows[i],"AI_AGGRESSION",Frac(b<0&&this["AggVar"]==0?this["Aggression"]:b));
        }
        var uniqueModels=Garage.Prepare(id,this,ref ini,ref yml,rows);
        list=string.Join("\r\n\r\n",rows.Select(v=>v.Trim()))+"\r\n";
        int hz=new[]{20,30,60}[this["Hz"]];
        int seconds=this["Hour"]*3600+this["Minute"]*60;
        int mult=new[]{0,1,2,5,10,15,30,60}[this["Mult"]];
        if(ServerLaps>150)throw new InvalidDataException("滚动发车另加 1 圈暖胎，正赛最多可设 149 圈。");
        long date=F1Calendar.Timestamp(this["Season"]);
        string gfx="3_clear_type="+weatherId[this["Weather"]]+"_start="+date+"_time="+seconds+"_mult="+mult;
        var dict=new Dictionary<string,object>{
            {"LAPS",ServerLaps},{"WAIT_TIME",this["Wait"]},{"RACE_OVER_TIME",this["Grace"]},{"RESULT_SCREEN_TIME",this["Result"]},
            {"MAX_CLIENTS",Total},{"REVERSED_GRID_RACE_POSITIONS",this["Reverse"]*Total},{"CLIENT_SEND_INTERVAL_HZ",hz},
            {"GRAPHICS",gfx},{"SUN_ANGLE",(int)Math.Round((seconds/3600.0-13)*16)},{"TIME_OF_DAY_MULT",mult},
            {"BASE_TEMPERATURE_AMBIENT",this["Air"]},{"BASE_TEMPERATURE_ROAD",this["Road"]-this["Air"]},
            {"WIND_BASE_SPEED_MIN",this["Wind"]},{"WIND_BASE_SPEED_MAX",this["Wind"]},{"WIND_BASE_DIRECTION",this["Dir"]},
            {"SESSION_START",this["Grip"]},{"LAP_GAIN",this["Gain"]},{"SESSION_TRANSFER",this["Transfer"]},
            {"FUEL_RATE",this["Fuel"]},{"DAMAGE_MULTIPLIER",this["Damage"]},{"TYRE_WEAR_RATE",this["Wear"]},
            {"ALLOWED_TYRES_OUT",this["TyresOut"]},{"ABS_ALLOWED",this["Abs"]},{"TC_ALLOWED",this["Tc"]},
            {"STABILITY_ALLOWED",this["Stability"]},{"AUTOCLUTCH_ALLOWED",this["Clutch"]},{"TYRE_BLANKETS_ALLOWED",this["Blankets"]},{"FORCE_VIRTUAL_MIRROR",this["Mirror"]}
        };
        foreach(var kv in dict)ini=Set(ini,kv.Key,kv.Value);
        string sessions="";
        if(this["Practice"]>0)sessions+="[PRACTICE]\r\nNAME=Practice\r\nTIME="+this["Practice"]+"\r\nIS_OPEN=1\r\nINFINITE=0\r\n\r\n";
        if(this["Qualify"]>0)sessions+="[QUALIFY]\r\nNAME=Qualifying\r\nTIME="+this["Qualify"]+"\r\nIS_OPEN=1\r\n\r\n";
        ini=ini.Replace("NAME=5-lap race","NAME="+ServerLaps+"-lap race").Replace("[RACE]",sessions+"[RACE]");
        yml=Set(yml,"RequiredRacePlayers",humanCount,true);
        yml=Set(yml,"EnableAi",aiCount>0?"true":"false",true);
        // Spectator cameras follow an AI, while the server measures distance
        // from the driver's own car. Never decimate a whole solo/pair field.
        // Larger rooms retain their original upload budget.
        if(aiCount>0){
            bool fullField=humanCount<=2;
            int bubble=fullField?30000:(Total>24?650:850),far=fullField?hz:(Total>24?12:20);
            if(!Regex.IsMatch(yml,@"(?m)^NetworkBubbleDistance:"))yml="NetworkBubbleDistance: "+bubble+"\r\n"+yml;
            else if(fullField)yml=Set(yml,"NetworkBubbleDistance",bubble,true);
            if(!Regex.IsMatch(yml,@"(?m)^OutsideNetworkBubbleRefreshRateHz:"))yml="OutsideNetworkBubbleRefreshRateHz: "+far+"\r\n"+yml;
            else if(fullField)yml=Set(yml,"OutsideNetworkBubbleRefreshRateHz",far,true);
        }
        yml=yml.Replace("  Race:", "  Race:\r\n    FullSpeedOnStraights: "+(this["Straight"]!=0?"true":"false"));
        var ai=new Dictionary<string,object>{
            {"Difficulty",Frac(this["Skill"])},{"Aggression",Frac(this["Aggression"])},
            {"DifficultyVariancePercent",this["SkillVar"]},{"AggressionVariancePercent",this["AggVar"]},
            {"MaxSpeedVariationPercent",Frac(this["SpeedVar"])},{"UpdateHz",60},
            {"Fidelity",new[]{"Efficient","Balanced","High","High"}[this["Fidelity"]]},
            {"JoinSlotSelection","First"}
        };
        foreach(var kv in ai)yml=Set(yml,kv.Key,kv.Value,true);
        yml="EnablePlugins: ["+(this["Practice"]==0&&this["Qualify"]==0?"NJDirectRace, ":"")+(this["Order"]==0?"NJFixedGrid, ":"")+"NJLiveControl]\r\n"+yml;
        if(this["Order"]==0&&this["Reverse"]==1)throw new InvalidDataException("倒序加赛请先将发车顺位改为按上一节最佳圈。");
        Course.Prepare(id,dir,aiCount,ref ini,ref yml,humanCount,uniqueModels,progress);
        TrackClock.Configure(Course,this["Zone"],ref yml);
        FormationInstall.Configure(this,uniqueModels,ref yml);
        var utf=new UTF8Encoding(false);
        File.WriteAllText(Path.Combine(dir,"welcome.txt"),"Assetto Corsa Multiplayer AI | "+humanCount+" drivers + "+aiCount+" race bots. Wait for all drivers. Source + build: https://github.com/preseznik/ACServerBots/tree/race-control-v0.1.32\r\n",utf);
        File.WriteAllText(Path.Combine(dir,"server_cfg.ini"),ini,utf);
        File.WriteAllText(Path.Combine(dir,"entry_list.ini"),list,utf);
        File.WriteAllText(Path.Combine(dir,"extra_cfg.yml"),yml,utf);
    }
}

// Durable cross-version local profile persistence (%LocalAppData%\ACRace\UserProfiles).
// Keeps all saved built-in and custom group presets safe across restarts and version upgrades.
public static class ProfileSync {
    static string SharedDir{
        get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ACRace","UserProfiles");}
    }
    static bool AllowedName(string name){
        if(string.IsNullOrEmpty(name))return false;
        if(name.Equals("last-group.txt",StringComparison.OrdinalIgnoreCase))return true;
        if(name.Equals("last-page.txt",StringComparison.OrdinalIgnoreCase))return true;
        if(name.Equals("custom-groups.json",StringComparison.OrdinalIgnoreCase))return true;
        if(name.Equals("free.json",StringComparison.OrdinalIgnoreCase))return true;
        if(name.Equals(F1Calendar.GroupId+".json",StringComparison.OrdinalIgnoreCase))return true;
        if(KunosStreetPacks.IsProfileFileName(name))return true;
        if(name.Equals(F3Pack.GroupId+".json",StringComparison.OrdinalIgnoreCase))return true;
        if(name.Equals(DihaoPack.Id+".json",StringComparison.OrdinalIgnoreCase))return true;
        if(RaceSettings.ids.Any(id=>name.Equals(id+".json",StringComparison.OrdinalIgnoreCase)))return true;
        return Regex.IsMatch(name,@"^custom_[a-z0-9_]{2,32}\.json$",RegexOptions.IgnoreCase);
    }
    static void SafeCopy(string src,string dst){
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        string tmp=dst+"."+Guid.NewGuid().ToString("N").Substring(0,8)+".tmp";
        File.Copy(src,tmp,true);
        if(File.Exists(dst))File.Replace(tmp,dst,null);else File.Move(tmp,dst);
        try{File.SetLastWriteTimeUtc(dst,File.GetLastWriteTimeUtc(src));}catch{}
    }
    public static void Mirror(string localPath){
        if(AppFiles.PreviewMode||string.IsNullOrEmpty(localPath)||!File.Exists(localPath))return;
        try{
            string profilesRoot=Path.GetFullPath(Path.Combine(AppFiles.Root,"profiles")).TrimEnd('\\')+"\\";
            string full=Path.GetFullPath(localPath);
            if(!full.StartsWith(profilesRoot,StringComparison.OrdinalIgnoreCase))return;
            string name=Path.GetFileName(full);
            if(!AllowedName(name))return;
            long cap=name.Equals("custom-groups.json",StringComparison.OrdinalIgnoreCase)?524288L:65536L;
            if(new FileInfo(full).Length>cap)return;
            SafeCopy(full,Path.Combine(SharedDir,name));
        }catch{}
    }
    public static void SyncOnStart(string localProfilesDir){
        if(AppFiles.PreviewMode||string.IsNullOrEmpty(localProfilesDir))return;
        try{
            Directory.CreateDirectory(localProfilesDir);
            Directory.CreateDirectory(SharedDir);
            // 1. Pull newer or missing user presets from durable LocalAppData store
            foreach(string src in Directory.GetFiles(SharedDir)){
                string name=Path.GetFileName(src);
                if(!AllowedName(name))continue;
                string dst=Path.Combine(localProfilesDir,name);
                if(!File.Exists(dst)||File.GetLastWriteTimeUtc(src)>File.GetLastWriteTimeUtc(dst).AddSeconds(1))
                    SafeCopy(src,dst);
            }
            // 2. Push newer local presets back to durable LocalAppData store
            foreach(string src in Directory.GetFiles(localProfilesDir)){
                string name=Path.GetFileName(src);
                if(!AllowedName(name))continue;
                string dst=Path.Combine(SharedDir,name);
                if(!File.Exists(dst)||File.GetLastWriteTimeUtc(src)>File.GetLastWriteTimeUtc(dst).AddSeconds(1))
                    SafeCopy(src,dst);
            }
        }catch{}
    }
    public static void SyncWindowFile(string localWindowFile){
        if(AppFiles.PreviewMode||string.IsNullOrEmpty(localWindowFile))return;
        try{
            string shared=Path.Combine(SharedDir,"window-53.txt");
            if(File.Exists(shared)&&(!File.Exists(localWindowFile)||File.GetLastWriteTimeUtc(shared)>File.GetLastWriteTimeUtc(localWindowFile).AddSeconds(1)))
                SafeCopy(shared,localWindowFile);
        }catch{}
    }
    public static void MirrorWindowFile(string localWindowFile){
        if(AppFiles.PreviewMode||string.IsNullOrEmpty(localWindowFile)||!File.Exists(localWindowFile))return;
        try{
            if(new FileInfo(localWindowFile).Length>256)return;
            SafeCopy(localWindowFile,Path.Combine(SharedDir,"window-53.txt"));
        }catch{}
    }
}
