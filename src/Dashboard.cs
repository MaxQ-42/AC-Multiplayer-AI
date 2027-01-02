using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
partial class Dashboard:Form{
    static Color ink=Theme.Bg,side=Theme.Side,card=Theme.Card,text=Theme.Text,sub=Theme.Dim,mint=Theme.Hot,sky=Theme.Hot;
    static string[] tips={
        "「车型与涂装」可逐车选择。点击「统一水平」只清除水平差异，保留车辆和涂装。",
        "点击左侧 AI，在右侧为它选择车型和涂装。",
        "按赛道当地时间同步，双方保留自己的 Pure 与画质。雨天需各自安装 RainFX。",
        "滚动发车额外跑 1 圈。点「分段设置」调整节奏，过线再超车。房主可按 Ctrl + Shift + F8 放行。",
        "损伤与消耗为 0 时关闭。100% 对应常规倍率。",
        "这里管理全房许可。房主使用手动挡预设，车手使用自己的本机设置。",
        "车手可选同款。点击车辆预览或「选车」可直接进入 CM 车库。",
        "进入赛道后请保留联机窗口。全员发车后可原地重赛。",
        "本机画质和天气风格只对自己生效。安装包仅私发给参赛车手。"
    };
    static string[] heads={"AI 对手","逐车设置","天气与时间","比赛流程","赛道与损耗","驾驶辅助","车辆与发车位","联机状态","设置与分享"};
    int venue=4,pg=0;bool busy=true,dirty;
    GroupEntry[] groupList=GroupStore.All();
    string Id{get{return groupList[Math.Max(0,Math.Min(groupList.Length-1,venue))].id;}}
    string GroupName{get{return groupList[Math.Max(0,Math.Min(groupList.Length-1,venue))].name;}}
    RaceSettings settings;
    Label head,status,tip,connection,hotkey,gridSize,capacity;
    StepInput count,humans;
    Label humanLimit;
    Panel guestCard,singleCard,dualTools,multiTools;
    Button quickRace,sessionLength,swapCars,firstPair,midPair,lastPair,prevSeat,nextSeat,searchHostCar,searchGuestCar,manageGroups;
    DarkButton updateBadge,saveAsGroupBtn,saveGroupAI;
    Action arrangeHeader;
    ComboBox seat;
    int seatIndex=1;
    string openLabel{get{return settings.humanCount>2?"开房等选座":invite.Checked?"开房等选车":"开房并进入";}}
    Circuit circuit;
    Label emptyAI;
    Button nextDrivers;
    int rememberAI=-1;
    System.Windows.Forms.Timer autoSaveTick;
    string LastUsed{get{return Path.Combine(AppFiles.Root,"profiles","last-group.txt");}}
    string LastPageFile{get{return Path.Combine(AppFiles.Root,"profiles","last-page.txt");}}

    readonly ToolTip tooltip=new ToolTip{AutoPopDelay=11000,InitialDelay=500,ReshowDelay=200};
    ComboBox pick;
    Panel[] panels=new Panel[9];
    Button[] nav=new Button[9];
    Dictionary<string,NumericUpDown> boxes=new Dictionary<string,NumericUpDown>();
    Dictionary<string,Meter> bars=new Dictionary<string,Meter>();
    Dictionary<string,ComboBox> combos=new Dictionary<string,ComboBox>();
    StepInput lap;
    CarImage[] cars=new CarImage[2];
    Label[] slots=new Label[2];
    Button join,stop,read,solo,unify,save;

    Race race;
    bool preview,closing,pending,done,restarting,applying,wasReady;
    bool full{get{return AppFiles.HostPackage;}}
    bool active{get{return race!=null&&race.Active;}}
    bool serving{get{return active&&race.host&&race.Serving&&race.Ready;}}
    static Font Face(float size,bool bold=false){return Theme.Face(size,bold);}
    static T Put<T>(Control p,T c,int x,int y,int w,int h) where T:Control{return Theme.Add(p,c,x,y,w,h);}
    static Label L(Control p,string t,int x,int y,int w,int h,float fs=10,bool bold=false,Color? color=null){
        return Theme.LabelAt(p,t,x,y,w,h,fs,bold,color??text);
    }
    Button B(Control p,string t,int x,int y,int w,int h,Action fn,bool primary=false){return Theme.Btn(p,t,x,y,w,h,fn,primary);}
    static ComboBox Drop(Control p,string[] vals,int x,int y,int w){return Theme.Drop(p,vals,x,y,w);}
    static NumericUpDown Num(Control p,int x,int y,int w,int lo,int hi){
        return Put(p,new DarkNumber{Font=Face(10.5f,true),Minimum=lo,Maximum=hi,ForeColor=text,BackColor=Theme.Inset,
            TextAlign=HorizontalAlignment.Center},x,y,w,28);
    }
    void Try(Action a){try{a();}catch(Exception e){MessageBox.Show(this,e.Message,AppFiles.Name,MessageBoxButtons.OK,MessageBoxIcon.Information);}}
    void Edited(){if(busy)return;dirty=true;UpdateLabels();SyncStatus();ScheduleAutoSave();}
    void ScheduleAutoSave(){
        if(preview||!full||busy)return;
        if(autoSaveTick==null){
            autoSaveTick=new System.Windows.Forms.Timer{Interval=650};
            autoSaveTick.Tick+=(o,e)=>{
                autoSaveTick.Stop();
                if(!IsDisposed&&dirty&&!busy&&!preview)try{SaveHereSilent();}catch{}
            };
        }
        autoSaveTick.Stop();
        autoSaveTick.Start();
    }
    void SaveLastGroup(){
        if(preview)return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(LastUsed));
            File.WriteAllText(LastUsed,Id,new System.Text.UTF8Encoding(false));
            ProfileSync.Mirror(LastUsed);
        }catch{}
    }
    void SaveLastPage(int page){
        if(preview||!full||page<0||page>8||page==7)return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(LastPageFile));
            File.WriteAllText(LastPageFile,page.ToString(),new System.Text.UTF8Encoding(false));
            ProfileSync.Mirror(LastPageFile);
        }catch{}
    }
    void FlushAutoSave(){
        if(autoSaveTick!=null)autoSaveTick.Stop();
        if(preview||!full||!dirty)return;
        try{SaveHereSilent();}catch{}
    }
    void SaveHereSilent(){
        CommitInputs();ControlRoom.ValidateRoom(settings,Id);
        settings.Save(RaceSettings.Profile(Id));
        SaveLastGroup();
        dirty=false;UpdateLabels();SyncStatus();status.Text="已自动保存";
    }
    void UpdateLabels(){
        if(!full)return;
        if(lap.Value!=settings["Laps"]){bool b=busy;busy=true;lap.Value=settings["Laps"];busy=b;}
        cars[0].ShowCar(settings.hostModel,settings.hostSkin);
        cars[0].Position=settings.Course.Special?"":"P"+settings.hostSlot.ToString("00");
        if(settings.humanCount>1){
            string label="车手    /    "+(seatIndex+1).ToString("00");
            if(cars[1].Driver!=label){cars[1].Driver=label;cars[1].Invalidate();}
            cars[1].ShowCar(settings.HumanModel(seatIndex),settings.HumanSkin(seatIndex));
            cars[1].Position=settings.Course.Special?"":invite.Checked?"—":"P"+settings.HumanSlot(seatIndex).ToString("00");
        }
        UpdateRollCaption();
        circuit.SetEvent(settings.Course,Id,settings["Season"]);
        timeLabel.Text=settings["Hour"].ToString("00")+":"+settings["Minute"].ToString("00");
        weather.Text=settings.Label("Weather").Split(' ')[0];
        UpdateClockCaption();
        summary.Text=settings.aiCount>0?"AI "+settings["Skill"]+"% · 进攻 "+settings["Aggression"]+"%":"未启用 AI";
        capacity.Text=settings.Course.Special?"练习":"上限 "+settings.AILimit;
        humanLimit.Text="上限 "+settings.Course.HumanLimit;
        int free=settings.Course.Boxes-settings.Total;
        gridSize.Text=free>0?"余 "+free+" 车位":"车位已满";
        status.Text=dirty?"● 未保存":"已保存";
        status.ForeColor=dirty?mint:Theme.Muted;
        UpdateSaveGroupButtons();
        if(dirty&&!busy&&!preview)ScheduleAutoSave();
    }
    void UpdateSaveGroupButtons(){
        bool showDyn=full&&GroupStore.IsDynamic(Id);
        if(saveAsGroupBtn!=null)saveAsGroupBtn.Visible=showDyn&&pg==6;
        if(saveGroupAI!=null)saveGroupAI.Visible=showDyn&&pg==1;
    }
    void ChooseTrack(){
        using(var d=new CourseDialog(settings.Course,Id,settings.humanCount)){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            var t=d.Selected;if(t.Key==settings.trackKey&&d.Session==null)return;
            int old=settings.aiCount,oldHumans=settings.humanCount;
            if(t.Special&&!settings.Course.Special)rememberAI=old;
            bool restore=settings.Course.Special&&!t.Special&&rememberAI>=0;
            settings.SetTrack(t);if(restore){settings.ResizeGrid(Math.Min(rememberAI,settings.AILimit));rememberAI=-1;}
            if(d.Session!=null)d.Session.Apply(settings,d.Sprint);
            dirty=true;RefreshForm();
            if(oldHumans>settings.humanCount)Notify("已按布局容量调整为 "+settings.humanCount+" 位真人和 "+settings.aiCount+" 辆 AI。");
            else if(t.Special)Notify("此布局使用自由练习，不生成 AI。");
            else if(old>settings.aiCount)Notify("按当前赛道车位，AI 数量已调整为 "+settings.aiCount+" 辆。");
            else if(d.Session!=null)Notify(d.Session.Code+"  "+d.Session.Title+(d.Sprint?" · 冲刺赛":" · 正赛")+"  "+settings["Hour"]+":00  ·  "+settings["Laps"]+" 圈");
            else if(Id==F3Pack.GroupId){
                var stop=F3Pack.FindStop(t.Key);
                if(stop!=null)Notify("FIA F3 "+stop.Code+" "+stop.Title+" · 推荐冲刺赛 "+stop.SprintLaps+" 圈 / 主赛 "+stop.FeatureLaps+" 圈");
            }else if(KunosStreetPacks.IsPack(Id)){
                var kc=KunosStreetPacks.FindCircuit(t.Key);
                if(kc!=null)Notify("Kunos 原厂 · "+t.FullName+" · 推荐 "+KunosStreetPacks.RecommendedLaps(Id,t.Key)+" 圈");
            }
        }
    }
    void OptionCard(Panel panel,Option opt,int i){
        bool dense=opt.section==0||opt.section==2||opt.section==3;
        bool four=opt.section==0&&i>=8;
        int width=four?227:470;
        var c=Theme.PanelAt(panel,four?(i-8)*243:(i%2)*486,four?332:(i/2)*(dense?83:104),width,dense?77:94);
        var caption=Theme.LabelAt(c,opt.title,18,dense?4:11,width-36,24,9.8f,true,text);
        if(opt.key=="Pace"){BuildRollCard(c,caption);return;}
        if(opt.key=="Zone")zoneCaption=caption;
        if(opt.choices!=null){
            var combo=Drop(c,opt.choices,four?10:18,dense?32:46,width-(four?20:36));
            if(four)combo.DropDownWidth=Math.Max(combo.Width,226);
            if(opt.key=="Fidelity")tooltip.SetToolTip(combo,"高精度 · 动态轮胎使用高精度接地检测，模拟轮胎侧向响应、油门过渡、跟车尾流减阻与载荷转移。只影响服务器 AI。主机负载高时可选均衡，重新开房生效。");
            if(opt.key=="Straight")tooltip.SetToolTip(combo,"戴通纳 2026 的 Oreca 07 根据坡度和弯道半径预判，直道由动力及阻力决定，不套用个人尾流圈速度。其他组合按允许跑满极速处理。");
            if(opt.key=="Rolling")tooltip.SetToolTip(combo,"按当前布局计时门定位，最后赛段或第 2、3 赛段起步。收队后双列交错。短暖胎需 AI 和支持定位的 CSP，末段车速按所选发车规则调整，不占正赛圈数。后视镜下方显示五灯，右侧提示车道。左键拖动各自调整，双击复位。暖胎圈中右键点跟车条可预览灯位。");
            if(opt.key=="DriverGuide")tooltip.SetToolTip(combo,"读取每辆车的 AI 驾驶提示和当前布局的路线，预判弯道、收油和换挡。无需跑单机采样。缺少驾驶提示时沿用服务端车型参数。开房时生效。");
            if(opt.key=="Attack")tooltip.SetToolTip(combo,"增强争位会根据追近速度、剩余直道和前方弯道判断机会。保留服务端的避碰与并排检查，暖胎时暂停额外尝试。");
            if(opt.key=="CornerG"||opt.key=="BrakeMps")tooltip.SetToolTip(combo,"仅作用于四款 Oreca 07 的 AI。自动按赛道选择，手动值随组别保存，换配置重开生效。");
            combos.Add(opt.key,combo);
            combo.SelectedIndexChanged+=(o,e)=>{if(busy)return;settings[opt.key]=combo.SelectedIndex;if(opt.key=="Rolling")UpdateRollCaption();if(opt.key=="Order"||opt.key=="Reverse"){if((opt.key=="Order"||opt.key=="Reverse")&&combo.SelectedIndex!=0)settings.guestChooses=false;dirty=true;RefreshForm();}else Edited();};
        }else{
            var b=Put(c,new Meter{Minimum=opt.min,Maximum=opt.max,BackColor=card,AccessibleName=opt.title},12,dense?32:46,304,30);
            var n=Num(c,328,dense?34:48,79,opt.min,opt.max);
            L(c,opt.unit,416,dense?32:46,44,30,9,false,Theme.Muted);
            boxes.Add(opt.key,n);bars.Add(opt.key,b);
            b.ValueChanged+=(o,e)=>{if(!busy)n.Value=b.Value;};
            n.ValueChanged+=(o,e)=>{
                if(busy)return;
                settings[opt.key]=(int)n.Value;b.Value=(int)n.Value;
                if(opt.key=="Practice"||opt.key=="Qualify"){busy=true;GridRefresh();busy=false;}
                if(opt.key=="Skill"||opt.key=="Aggression")RefreshLevels();
                Edited();
            };
        }
    }
    void RefreshForm(){
        SuspendLayout();busy=true;try{pick.SelectedIndex=venue;GridRefresh();
        humans.Maximum=settings.Course.HumanLimit;humans.Value=settings.humanCount;((Stepper)humans.Parent).RefreshLimits();
        count.Maximum=settings.AILimit;count.Value=settings.aiCount;((Stepper)count.Parent).RefreshLimits();
        count.Parent.Enabled=settings.AILimit>0;
        lap.Parent.Enabled=quickRace.Enabled=sessionLength.Enabled=panels[3].Enabled=!settings.Course.Special;
        emptyAI.Text=settings.Course.AIIssue!=null?settings.Course.AIIssue:settings.Course.Special?"自由练习布局不支持 AI。请选择常规环赛布局。":
            settings.AILimit==0?"真人席位已满。如需 AI，请减少真人数量或更换布局。":"尚未添加 AI，可在顶部调整 AI 数量。";
        ShowDrivers();
        foreach(var kv in boxes){kv.Value.Value=settings[kv.Key];bars[kv.Key].Value=settings[kv.Key];}
        foreach(var kv in combos)kv.Value.SelectedIndex=settings[kv.Key];
        if(combos.ContainsKey("CornerG")){
            bool oreca=Id=="lmp2"||GroupStore.IsDynamic(Id);
            foreach(string key in new[]{"CornerG","BrakeMps"}){
                var ctrl=combos[key];bool corner=key=="CornerG";
                ctrl.Enabled=oreca;
                var automatic=oreca?"自动 · "+(corner?(settings.trackKey=="rt_daytona-layout_imsa_2026"?"2.20":"1.75")+" g":(settings.trackKey=="rt_daytona-layout_imsa_2026"?"19.0":"15.4")+" m/s²"):"仅适用 Oreca 07";
                if(ctrl.Items[0].ToString()!=automatic)ctrl.Items[0]=automatic;
            }
        }
        }finally{busy=false;ResumeLayout(false);}UpdateLabels();SyncStatus();
    }
    void CommitInputs(){
        if(full){
            if(ActiveControl is NumericUpDown||ActiveControl!=null&&ActiveControl.Parent is NumericUpDown)ValidateChildren();
            if(pg==1&&settings.aiCount>0&&botOwnLevel.Checked){botSkill.Commit();botAgg.Commit();}
            humans.Commit();count.Commit();lap.Commit();
        }
    }
    void SaveHere(){CommitInputs();ControlRoom.ValidateRoom(settings,Id);settings.Save(RaceSettings.Profile(Id));SaveLastGroup();dirty=false;UpdateLabels();SyncStatus();status.Text="已保存";}
    bool Confirm(){
        CommitInputs();
        if(!dirty)return true;
        var ans=MessageBox.Show(this,"保存对「"+GroupName+" · "+settings.Course.Name+"」的调整吗？","比赛设置",MessageBoxButtons.YesNoCancel);
        if(ans==DialogResult.Cancel)return false;
        if(ans==DialogResult.Yes)SaveHere();
        return true;
    }
    void ReloadGroups(string selectId){
        string target=selectId??Id;
        groupList=GroupStore.All();
        bool prev=busy;busy=true;
        try{
            pick.BeginUpdate();
            try{
                pick.Items.Clear();
                foreach(var g in groupList)pick.Items.Add(g.name);
            }finally{pick.EndUpdate();}
            int idx=Array.FindIndex(groupList,g=>string.Equals(g.id,target,StringComparison.OrdinalIgnoreCase));
            venue=idx>=0?idx:4;
            pick.SelectedIndex=venue;
            loadedTrack=null;
        }finally{busy=prev;}
    }
    string[] CurrentLineupModels(){
        try{
            return Garage.Resolve(Id,settings).Models.Where(c=>!string.IsNullOrEmpty(c)&&Garage.All.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }catch{
            var list=new List<string>();
            for(int i=0;i<settings.humanCount;i++)list.Add(settings.HumanModel(i));
            return list.Where(c=>!string.IsNullOrEmpty(c)&&Garage.All.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }
    string SuggestGroupName(string[] lineup){
        var carsInfo=(lineup??new string[0]).Where(c=>Garage.All.ContainsKey(c)).Select(c=>Garage.All[c]).ToArray();
        var topSeries=carsInfo.GroupBy(c=>c.series).OrderByDescending(g=>g.Count()).Select(g=>g.Key).FirstOrDefault()??"";
        int topYear=carsInfo.Where(c=>c.year>0).GroupBy(c=>c.year).OrderByDescending(g=>g.Count()).Select(g=>g.Key).FirstOrDefault();
        if(topSeries=="IndyCar")return topYear>0?"IndyCar "+topYear:"IndyCar";
        if(topSeries=="F1 / 方程式")return topYear>0?"F1 "+topYear:"F1 方程式";
        if(topSeries=="WEC / 原型耐力")return topYear>0?"WEC "+topYear:"WEC 耐力混跑";
        if(topSeries=="GT 赛车")return topYear>0?"GT "+topYear:"GT 赛车组";
        if(topSeries=="TCR / 房车")return topYear>0?"TCR "+topYear:"TCR 房车组";
        return "自由混组 "+(GroupStore.LoadCustom().Count+1);
    }
    void SaveCurrentAsGroup(){
        CommitInputs();
        var lineup=CurrentLineupModels();
        using(var dlg=new SaveGroupDialog(SuggestGroupName(lineup),settings.Course.FullName,lineup,Id)){
            if(dlg.ShowDialog(this)!=DialogResult.OK||dlg.ResultGroup==null)return;
            GroupStore.UpdateCustomGroup(dlg.ResultGroup.id,dlg.ResultGroup.name,settings.trackKey,dlg.ResultGroup.cars);
            if(dlg.SaveRaceConfig){
                var copy=RaceSettings.ReadString(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(settings));
                copy.ForRoom(dlg.ResultGroup.id);
                copy.Save(RaceSettings.Profile(dlg.ResultGroup.id));
            }
            ReloadGroups(dlg.ResultGroup.id);
            settings=RaceSettings.Load(Id);
            SaveLastGroup();
            dirty=false;rememberAI=-1;
            RefreshForm();
            Notify("已保存比赛组别「"+dlg.ResultGroup.name+"」至本机持久目录。");
        }
    }
    void OpenGroupManager(){
        FlushAutoSave();
        if(!Confirm())return;
        using(var dlg=new GroupManagerDialog(CurrentLineupModels(),settings.trackKey)){
            dlg.ShowDialog(this);
            if(dlg.Changed){
                string target=dlg.ActivateGroupId??Id;
                ReloadGroups(target);
                settings=RaceSettings.Load(Id);
                SaveLastGroup();
                dirty=false;rememberAI=-1;
                RefreshForm();
            }
        }
        ModCatalog.ClearVisualCache();
    }
    void PickCarWithSearch(bool mine){
        if(Id=="silverstone"||ids==null||ids.Length==0)return;
        int idx=mine?0:seatIndex;
        if(idx>=settings.humanCount)return;
        using(var dlg=new CarPickerDialog(ids,settings.HumanModel(idx),mine?"搜索房主车型":"搜索车手车型")){
            if(dlg.ShowDialog(this)==DialogResult.OK&&!string.IsNullOrEmpty(dlg.Selected)){
                settings.SetHuman(idx,dlg.Selected,null,settings.HumanSlot(idx));
                dirty=true;RefreshForm();
            }
        }
        ModCatalog.ClearVisualCache();
    }
    void OpenUpdater(){
        CommitInputs();
        FlushAutoSave();
        if(full&&dirty&&!Confirm())return;
        Updater.OpenDialog(this,active,m=>{
            if(!IsDisposed&&updateBadge!=null){
                updateBadge.Text="↑ "+m.version;
                updateBadge.ForeColor=Theme.Hot;updateBadge.Font=Face(9.2f,true);
                updateBadge.Visible=true;
                if(arrangeHeader!=null)arrangeHeader();
            }
        },()=>{SaveLastGroup();SaveLastPage(pg);done=true;Close();});
    }
    async void SilentUpdateCheck(){
        if(preview)return;
        await Task.Delay(1800);
        if(IsDisposed||closing)return;
        var cfg=Updater.LoadConfig();
        if(!cfg.autoCheck||cfg.manifestUrls==null||cfg.manifestUrls.Length==0)return;
        try{
            var m=await Task.Run(()=>Updater.CheckNow(cfg,CancellationToken.None));
            if(!IsDisposed&&Updater.IsNewer(m.version,AppFiles.Version)&&updateBadge!=null){
                updateBadge.Text="↑ "+m.version;
                updateBadge.ForeColor=Theme.Hot;updateBadge.Font=Face(9.2f,true);
                updateBadge.Visible=true;
                if(arrangeHeader!=null)arrangeHeader();
            }
        }catch{}
    }

    void LoadFromFile(){
        using(var d=new OpenFileDialog{Filter="比赛设置 (*.json)|*.json",Title="导入比赛参数与用车 · 保留当前赛道"}){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            var data=RaceSettings.Read(d.FileName);data.SetTrack(settings.Course);data.ForRoom(Id);settings=data;dirty=true;RefreshForm();
        }
    }
    void Export(){
        using(var d=new SaveFileDialog{Filter="比赛设置 (*.json)|*.json",FileName=Id+"-settings.json",Title="导出所选赛事的全部参数"}){
            if(d.ShowDialog(this)==DialogResult.OK)settings.Save(d.FileName);
        }
    }
    Label vid,gridnote;
    Button openButton,liveButton,clear;
    CheckBox invite;
    ComboBox own,guest;
    NumericUpDown pos1,pos2;
    string[] ids;

    ComboBox hostPaint,guestPaint;
    string[] fleet;
    string loadedTrack;
    readonly Dictionary<string,string> swatches=new Dictionary<string,string>();
    void CarList(){
        if(loadedTrack==Id)return;
        loadedTrack=Id;
        ids=GroupStore.CarPoolFor(Id);
        var names=ids.Select(k=>k=="ferrari_sf26"?"Ferrari SF26":Garage.DisplayName(k)+"  ·  "+(Garage.All.ContainsKey(k)?Garage.All[k].shift:"赛车")).ToArray();
        foreach(var x in new[]{own,guest}){x.BeginUpdate();try{x.Items.Clear();x.Items.AddRange(names);}finally{x.EndUpdate();}}
    }
    void PaintList(ComboBox c,string model,string key){
        if(c.Tag as string!=model){
            c.BeginUpdate();try{c.Tag=model;c.Items.Clear();
            if(model!="ferrari_sf26")foreach(string skin in Garage.SkinsFor(model)){
                string caption;
                if(!swatches.TryGetValue(model+"|"+skin,out caption))caption=ModCatalog.SkinLabel(model,skin);
                c.Items.Add(caption);
            }else c.Items.Add("原预设");}finally{c.EndUpdate();}
        }
        c.SelectedIndex=model=="ferrari_sf26"?0:Math.Max(0,Array.IndexOf(Garage.SkinsFor(model),key));
    }
    void GaragePanel(Panel p){
        using(var reader=new StreamReader(typeof(Dashboard).Assembly.GetManifestResourceStream("colors"))){
            string ln;
            while((ln=reader.ReadLine())!=null){var v=ln.Split('|');if(v.Length==3)swatches[v[0]+"|"+v[1]]=v[2];}
        }
        fleet=Garage.All.Values.Where(v=>v.group!="tcr"&&v.group!="lmp2").OrderBy(g=>g.group=="road"?0:g.group=="sport"?1:2).ThenBy(g=>g.name).Select(g=>g.id).ToArray();
        var names=new string[0];
        for(int i=0;i<2;i++){
            bool mine=i==0;var box=Theme.PanelAt(p,i*486,0,470,346);
            cars[i]=Put(box,new CarImage{GarageView=true,ActionHint="更换车辆",Driver=mine?"房主    /    01":"车手    /    02",Cursor=Cursors.Hand},0,0,470,210);
            tooltip.SetToolTip(cars[i],"点击打开车库选车（支持品牌徽标、国旗地区、年份与标签筛选）");
            if(!mine){
                guestCard=box;
                invite=Put(p,new DarkCheck{Text="由朋友选车和发车位",Font=Face(9.6f,true),ForeColor=text,Cursor=Cursors.Hand},716,360,240,38);
                invite.CheckedChanged+=(o,e)=>{
                    if(busy)return;
                    settings.guestChooses=invite.Checked;
                    if(invite.Checked)settings["Order"]=settings["Reverse"]=0;
                    dirty=true;RefreshForm();
                };
            }
            var sel=Drop(box,names,17,214,352);sel.AccessibleName=mine?"房主车型":"车手车型";sel.DropDownWidth=439;sel.Font=Face(10.5f,true);sel.ItemHeight=30;
            var findBtn=ActionButton(box,"选车",375,214,78,33,()=>PickCarWithSearch(mine),"\uE804");
            findBtn.Subtle=true;findBtn.Font=Face(9f,true);findBtn.AccessibleName=mine?"打开房主车库选车":"打开车手车库选车";
            tooltip.SetToolTip(findBtn,"打开 CM 风格车库（品牌徽标 / 国旗地区 / 年份 / 标签）");
            if(mine)searchHostCar=findBtn;else searchGuestCar=findBtn;
            L(box,"车辆涂装",18,255,180,22,8.8f,false,Theme.Muted);
            slots[i]=L(box,"发车位",352,255,104,22,8.8f,false,Theme.Muted);
            var paint=Drop(box,new string[0],17,282,314);paint.AccessibleName=mine?"房主涂装":"车手涂装";paint.DropDownWidth=395;
            cars[i].Click+=(o,e)=>{if(Id!="silverstone"&&(mine||!invite.Checked))PickCarWithSearch(mine);};
            if(mine)hostPaint=paint;else guestPaint=paint;
            paint.SelectedIndexChanged+=(o,e)=>{
                if(busy||paint.SelectedIndex<0||Id=="silverstone")return;
                int index=mine?0:seatIndex;
                if(index>=settings.humanCount)return;
                string model=settings.HumanModel(index);
                var skins=Garage.SkinsFor(model);
                if(paint.SelectedIndex>=skins.Length)return;
                var skin=skins[paint.SelectedIndex];
                settings.SetHuman(index,model,skin,settings.HumanSlot(index));
                Edited();
            };
            var n=Num(box,352,284,100,1,RaceSettings.MaxAI+RaceSettings.MaxHumans);
            if(mine){own=sel;pos1=n;}else{guest=sel;pos2=n;}
            sel.SelectedIndexChanged+=(o,e)=>{
                if(busy||sel.SelectedIndex<0)return;
                string a=ids[sel.SelectedIndex];
                int index=mine?0:seatIndex;if(index>=settings.humanCount)return;
                settings.SetHuman(index,a,null,settings.HumanSlot(index));
                dirty=true;RefreshForm();
            };
            n.ValueChanged+=(o,e)=>{
                if(busy)return;
                int j=(int)n.Value;
                int index=mine?0:seatIndex;if(index>=settings.humanCount)return;
                settings.SetHuman(index,settings.HumanModel(index),settings.HumanSkin(index),j);
                settings["Order"]=settings["Reverse"]=0;dirty=true;RefreshForm();
            };
        }
        singleCard=Theme.PanelAt(p,486,0,470,346);
        L(singleCard,"单人参赛",32,58,392,46,18,true);
        L(singleCard,"当前只预留房主的车位。可以添加 AI，也可以独自练习。\r\n如需邀请朋友，请增加顶部的真人数量。",32,113,394,95,10.5f,false,sub);
        B(singleCard,"增加一位真人",32,237,193,43,()=>{if(humans.Maximum>=2)humans.Value=2;});
        dualTools=Put(p,new SmoothPanel{BackColor=ink},0,356,470,46);
        swapCars=B(dualTools,"交换车辆",0,4,98,36,()=>{if(settings.humanCount!=2)return;
            var a=settings.hostModel;settings.hostModel=settings.guestModel;settings.guestModel=a;
            var old=settings.hostSkin;settings.hostSkin=settings.guestSkin;settings.guestSkin=old;dirty=true;RefreshForm();});
        L(dualTools,"发车",116,4,46,36,9,false,Theme.Muted);
        firstPair=B(dualTools,"前排",168,4,66,36,()=>Pair(1,2));
        midPair=B(dualTools,"中排",240,4,66,36,()=>Pair(settings.Total/2,settings.Total/2+1));
        lastPair=B(dualTools,"末排",312,4,66,36,()=>Pair(settings.Total-1,settings.Total));
        quickRace=B(p,"直接正赛",486,360,98,36,()=>{settings["Practice"]=settings["Qualify"]=settings["Order"]=settings["Reverse"]=0;dirty=true;RefreshForm();});
        sessionLength=B(p,"练习与排位",590,360,112,36,()=>QuickLevels(false,true));
        foreach(var b in new[]{swapCars,firstPair,midPair,lastPair,quickRace,sessionLength}){((DarkButton)b).Subtle=true;b.Font=Face(9.4f,true);}
        tooltip.SetToolTip(quickRace,"关闭练习、排位和倒序加赛，按指定发车位进入正赛");
        tooltip.SetToolTip(sessionLength,"调整练习和排位的时长");
        multiTools=Put(p,new SmoothPanel{BackColor=ink},0,356,956,46);
        L(multiTools,"房主在左侧，右侧可逐一安排其他真人。",0,4,450,36,9.5f,false,Theme.Muted);
        prevSeat=B(multiTools,"上一位",486,4,81,36,()=>{if(seat.SelectedIndex>0)seat.SelectedIndex--;});
        seat=Drop(multiTools,new string[0],575,7,288);seat.AccessibleName="选择要编辑的真人席位";seat.DropDownWidth=380;
        nextSeat=B(multiTools,"下一位",871,4,85,36,()=>{if(seat.SelectedIndex<seat.Items.Count-1)seat.SelectedIndex++;});
        ((DarkButton)prevSeat).Subtle=((DarkButton)nextSeat).Subtle=true;
        seat.SelectedIndexChanged+=(o,e)=>{
            if(busy||seat.SelectedIndex<0||settings.humanCount<3||seat.SelectedIndex+1==seatIndex)return;
            seatIndex=seat.SelectedIndex+1;RefreshForm();
        };
        tooltip.SetToolTip(seat,"选择席位后，在上方右侧车辆卡片中修改车型、涂装和发车位。");
        gridnote=L(this,"",221,658,956,24,9f,false,Theme.Muted);
    }
    void Pair(int a,int b){
        if(settings.humanCount!=2)return;
        if(Id=="silverstone"){status.Text="同款 SF26 按进房分配";return;}
        settings.hostSlot=a;settings.guestSlot=b;settings["Order"]=settings["Reverse"]=0;
        dirty=true;RefreshForm();
    }
    void GridRefresh(){
        settings.ForRoom(Id);CarList();
        int n=settings.humanCount;
        bool single=n==1,dual=n==2,multi=n>2,free=Id!="silverstone",grid=!settings.Course.Special;
        seatIndex=Math.Max(1,Math.Min(n-1,seatIndex));
        singleCard.Visible=single;guestCard.Visible=!single;dualTools.Visible=dual;multiTools.Visible=multi;
        quickRace.Visible=sessionLength.Visible=!multi;
        bool straight=settings["Practice"]==0&&settings["Qualify"]==0;
        ((DarkButton)quickRace).Selected=straight&&grid;
        ((DarkButton)sessionLength).Selected=!straight&&grid;
        quickRace.Invalidate();sessionLength.Invalidate();invite.Visible=dual&&free;
        if(!dual||!free)settings.guestChooses=false;
        invite.Checked=settings.guestChooses;
        own.Enabled=hostPaint.Enabled=free;
        if(searchHostCar!=null)searchHostCar.Enabled=free;
        if(searchGuestCar!=null)searchGuestCar.Enabled=free&&!invite.Checked&&!single;
        string hHint=free?"更换车辆":"";
        if(cars[0].ActionHint!=hHint){cars[0].ActionHint=hHint;cars[0].Invalidate();}
        cars[0].Cursor=free?Cursors.Hand:Cursors.Default;
        string gHint=(free&&!invite.Checked&&!single)?"更换车辆":"";
        if(cars[1].ActionHint!=gHint){cars[1].ActionHint=gHint;cars[1].Invalidate();}
        cars[1].Cursor=(free&&!invite.Checked&&!single)?Cursors.Hand:Cursors.Default;
        pos1.Enabled=grid&&(free||!dual);
        swapCars.Enabled=free&&!invite.Checked;
        firstPair.Enabled=midPair.Enabled=lastPair.Enabled=grid&&free&&!invite.Checked;
        guestPaint.Enabled=guest.Enabled=free&&!invite.Checked&&!single;
        pos2.Enabled=pos1.Enabled&&!invite.Checked&&!single;
        pos1.Maximum=pos2.Maximum=settings.Total;
        slots[0].Text=slots[1].Text=grid?"发车位":"车位";
        PaintList(hostPaint,settings.hostModel,settings.hostSkin);
        own.SelectedIndex=Array.IndexOf(ids,settings.hostModel);
        pos1.Value=settings.hostSlot;
        if(!single){
            string model=settings.HumanModel(seatIndex);
            PaintList(guestPaint,model,settings.HumanSkin(seatIndex));
            guest.SelectedIndex=Array.IndexOf(ids,model);
            pos2.Value=settings.HumanSlot(seatIndex);
        }
        if(multi){
            var labels=Enumerable.Range(1,n-1).Select(i=>{
                string key=settings.HumanModel(i);
                string title=key=="ferrari_sf26"?"Ferrari SF26":Garage.DisplayName(key);
                return "车手 "+(i+1).ToString("00")+(grid?"   P"+settings.HumanSlot(i).ToString("00"):"")+"    "+title;
            }).ToArray();
            if(!seat.Items.Cast<string>().SequenceEqual(labels)){
                seat.BeginUpdate();try{seat.Items.Clear();seat.Items.AddRange(labels);}finally{seat.EndUpdate();}
            }
            seat.SelectedIndex=seatIndex-1;
            prevSeat.Enabled=seatIndex>1;nextSeat.Enabled=seatIndex<n-1;
        }
        var modelsNow=Garage.Models(Id,settings);
        string mode=settings["Practice"]==0&&settings["Qualify"]==0?"直接正赛":("练习 "+settings["Practice"]+" 分钟，排位 "+settings["Qualify"]+" 分钟");
        string order=settings["Order"]==0?"手动发车位":"按上一节最佳圈";
        gridnote.Text=settings.Course.Special?"自由练习    /    此布局不支持常规 AI 环赛":mode+"    ·    "+order+"    ·    "+(invite.Checked?"灰色栏为预选，等待朋友确认。":!free&&dual?"SF26 同车，按加入顺序分配前两个车位。":multi?"开房后，由每位车手选择并确认一个预设席位。":settings.aiCount>0?( "AI 使用 "+modelsNow.Skip(n).Distinct().Count()+" 款车型    ·    "+(Id=="lmp2"?"ORECA 07 · LMP2":Id=="tcr"?"TCR Virtual":Id=="nls"?"原厂拨片街车":GroupStore.IsDynamic(Id)?GroupName:"按赛车性能组配车")):single?"仅房主参赛":"仅限真人参赛");
    }
    Button restart;
    bool registered,greenKey;
    string gridKey;
    DateTime nextGridCheck;
    void ReleaseGrid(){
        if(!serving||blocked||race==null||!race.host||ControlRoom.Current!=race)return;
        try{
            var key=FormationInstall.CurrentGrid();
            if(key==null||!FormationInstall.Green(key)){Notify("当前没有正在进行的暖胎圈。");return;}
            Notify("已请求提前绿旗，请以赛道提示为准。总圈数保持不变。");
        }catch(Exception ex){Notify("未能手动放行，过线仍会自动绿旗。"+ex.Message);}
    }
    void UpdateGridLink(bool up){
        if(!full||preview)return;
        if(up&&DateTime.UtcNow<nextGridCheck)return;
        nextGridCheck=up?DateTime.UtcNow.AddSeconds(1):DateTime.MinValue;
        string key=up?FormationInstall.CurrentGrid():null;
        if(key==gridKey)return;
        gridKey=key;
        hotkey.Cursor=key==null?Cursors.Default:Cursors.Hand;
        hotkey.ForeColor=key==null?Theme.Muted:Theme.Online;
        hotkey.Text=key==null?(up&&!registered?"快捷键已占用":"Ctrl + Shift + F9"):(greenKey?"放行  Ctrl + Shift + F8":"点击提前绿旗放行");
    }
    DateTime noticeUntil=DateTime.MinValue;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint code);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr win,out uint pid);
    protected override void WndProc(ref Message m){
        if(FrameMessage(ref m))return;
        if(m.Msg==0x312&&((m.WParam.ToInt32()==3119&&registered)||(m.WParam.ToInt32()==3120&&greenKey))&&serving&&!pending){
            uint pid;
            GetWindowThreadProcessId(GetForegroundWindow(),out pid);
            try{
                using(var p=Process.GetProcessById((int)pid)){
                    if(p.ProcessName=="acs"||p.ProcessName=="acs_x86"||pid==Process.GetCurrentProcess().Id){if(m.WParam.ToInt32()==3120)ReleaseGrid();else RestartHere();}
                }
            }catch(ArgumentException){}catch(InvalidOperationException){}
            return;
        }
        base.WndProc(ref m);
    }
    Label live;
    Panel standby;
    void ClearCapacityNotice(){
        if(live!=null&&(live.Text.StartsWith("按赛道车位已将 AI")||live.Text.StartsWith("按当前赛道车位")||live.Text.StartsWith("已按布局容量调整")))
            noticeUntil=DateTime.MinValue;
    }
    void Notify(string s){
        noticeUntil=DateTime.UtcNow.AddSeconds(9);live.Text=s;
    }
    void Register(bool enable){
        if(enable&&!registered)registered=RegisterHotKey(Handle,3119,0x4006,0x78);
        if(!enable&&registered){UnregisterHotKey(Handle,3119);registered=false;}
        if(enable&&!greenKey&&settings!=null&&settings["Rolling"]!=0)greenKey=RegisterHotKey(Handle,3120,0x4006,0x77);
        if(!enable&&greenKey){UnregisterHotKey(Handle,3120);greenKey=false;}
        if(race!=null)race.Registered=registered;
        if(full)hotkey.Text=enable&&!registered?"快捷键已占用":"Ctrl + Shift + F9";
    }
    async void RestartHere(){
        if(!serving||blocked||TrackData.Get(race.CurrentTrack).Special)return;
        restarting=true;SyncStatus();var r=race;Notify("正在请求全员原地重赛…");
        try{
            var msg=await RaceRestart.Now(()=>ControlRoom.Current==r&&r.Serving);
            if(!IsDisposed&&race==r)Notify(msg);
            await Task.Delay(1500);
        }finally{restarting=false;if(!IsDisposed)SyncStatus();}
    }
    bool leaving,exitRequested,asking,ended,wasHost;
    Label standbyTitle,standbyInfo;
    Button quit,backToSetup,reopen;
    string idleHelp{
        get{
            if(!full)return ended?"已断开。点「重新连接」加入房间，或关闭窗口。":"等房主开房后，点「连接房主」。";
            if(ended&&pg==7)return (wasHost?"房间已关闭。":"连接已断开。")+"可调整设置后重新开房。";
            if(settings.humanCount>2)return "预设右侧各席位后点「开房等选座」，待 "+(settings.humanCount-1)+" 位朋友确认后自动开房。";
            if(settings.Course.Special)return "此布局仅供自由练习。切换到环赛布局后可设置 AI 和正赛圈数。";
            if(settings.humanCount==1)return "单人模式无需等待朋友。确认车辆和发车位后，点「开房并进入」。";
            if(invite.Checked)return "点「开房等选车」后，让朋友点「加入朋友」确认车型和发车位，双方会自动入场。";
            return "① 点击赛道图或车辆图选车图   →   ② 点「开房并进入」   →   ③ 朋友点「加入朋友」";
        }
    }
    bool blocked{get{return pending||applying||restarting||closing||asking;}}
    void SyncStatus(){
        if(IsDisposed||done)return;
        bool on=active,up=serving,host=on&&race.host,can=!blocked;
        bool idle=race==null&&!leaving;
        if(standby!=null){
            standby.Visible=idle;
            if(idle){
                standbyTitle.Text=ended?(wasHost?"房间已关闭":"已断开联机"):(full?"准备开始比赛":"等待连接房主");
                standbyInfo.Text=full?(ended?"比赛设置已保留。可以回到车库调整，或直接开始下一场。":"在车库确认真人数量和用车，邀请朋友时请让他们点「加入朋友」。"):
                    (ended?"再次入场时，等房主开房后点右下角「重新连接」。":"房主开房后，点击下方「连接房主」。连接成功后请保留此窗口。");
            }
        }
        if(full){
            UpdateGridLink(up);
            read.Visible=liveButton.Visible=host;
            if(presetMenu!=null){presetMenu.Visible=!host;presetMenu.Enabled=can;}
            solo.Visible=!on&&!leaving;
            solo.Enabled=openButton.Enabled=can;
            liveButton.Enabled=up&&!TrackData.Get(race.CurrentTrack).Special&&can;
            read.Enabled=up&&can;
            restart.Enabled=up&&!TrackData.Get(race.CurrentTrack).Special&&can;
            var retryBtn=(DarkButton)restart;
            retryBtn.Primary=restart.Enabled;
            retryBtn.Subtle=!restart.Enabled;
            restart.BackColor=restart.Enabled?Theme.Red:Theme.Side;
            save.Enabled=can;
            save.ForeColor=dirty?Theme.Text:Theme.Dim;
            if(backToSetup!=null)backToSetup.Enabled=reopen.Enabled=can;
            join.Text=on&&!host?"查看连接":"加入朋友";
            openButton.Text=on?(host?"换配置重开":"切换到开房"):openLabel;
            if(reopen!=null)reopen.Text=openLabel;
            if(host&&!pending&&race.Ready&&!wasReady){
                wasReady=true;
                if(!dirty&&Id==race.selected&&settings.guestChooses){
                    try{settings=ControlRoom.ReadLive();RefreshForm();}catch{}
                }
            }
        }else{join.Visible=!on&&!leaving;join.Text=race!=null||ended?"重新连接":"连接房主";}
        join.Enabled=can;
        stop.Visible=on||leaving;
        stop.Enabled=on&&can;
        stop.Text=leaving?(wasHost?"正在关房…":"正在断开…"):host?"关闭房间":on&&race.Reconnecting?"停止重连":"断开连接";
        quit.Enabled=!closing&&!asking&&!exitRequested;
        connection.Text=closing?"●   正在退出":leaving?"●   正在断开":on?(race.Reconnecting?"●   重连中":race.Picking||race.WaitingOnPick?"●   选车大厅":race.Ready?(host?"●   房间已开    ":"●   已连接    ")+race.Online+" / "+race.HumanCount:"●   连接中"):
            race!=null?"●   连接已结束":ended?(wasHost?"●   房间已关闭":"●   已断开"):"●   未连接";
        connection.ForeColor=on&&!leaving?(race.Reconnecting?Color.FromArgb(245,193,123):race.Ready||race.WaitingOnPick||race.Picking?Theme.Online:text):sub;
        if(closing||leaving||exitRequested)live.Text=closing||exitRequested?"正在完成当前操作并退出，请稍候…":wasHost?"正在关闭房间并释放联机端口…":"正在断开本机连接…";
        else if(DateTime.UtcNow>=noticeUntil){
            if(on)live.Text=race.Network+(race.Ready?"     /     "+race.Phase:"     /     "+race.StateText);
            else if(race!=null)live.Text=string.IsNullOrEmpty(race.Fault)?"连接已结束，可重新连接。":race.Fault;
            else live.Text=idleHelp;
        }
        if(exitRequested&&!blocked&&!leaving&&IsHandleCreated){
            exitRequested=false;BeginInvoke((Action)Close);
        }
    }
    void ShowPage(int page){
        int old=pg;pg=page;
        SuspendLayout();if(workPane!=null)workPane.SuspendLayout();
        try{
            var oldBtn=(DarkButton)nav[old];var newBtn=(DarkButton)nav[page];
            oldBtn.Selected=false;oldBtn.ForeColor=sub;oldBtn.Font=Face(oldBtn.Font.Size,false);
            newBtn.Selected=true;newBtn.ForeColor=text;newBtn.Font=Face(newBtn.Font.Size,true);
            oldBtn.Invalidate();newBtn.Invalidate();
            if(page==1)ShowDrivers();else{
                nextDrivers.Visible=page==0;
                if(page==0)nextDrivers.Text="逐车设置 ›";
            }
            PositionPage(page);
            panels[page].Visible=true;
            if(old!=page)panels[old].Visible=false;
            status.Visible=page<=6;
            gridSize.Visible=page==6||page==0||page==1;
            timeLabel.Visible=weather.Visible=page==6;
            gridnote.Visible=page==6;tip.Visible=page!=6;
            head.Text=heads[page];
            tip.Text=page==1?DriverMessage():tips[page];clear.Visible=page==2;unify.Visible=page==0||page==1;
            UpdateSaveGroupButtons();
            if(arranged&&!preview&&page!=7)SaveLastPage(page);
            SyncStatus();
        }finally{
            if(workPane!=null)workPane.ResumeLayout(false);ResumeLayout(false);
        }
    }
    void ReadActive(){
        var r=ControlRoom.ReadLive();if(!Confirm())return;
        ReloadGroups(race.selected);
        settings=r;dirty=false;RefreshForm();status.Text="已读取当前房间";
    }
    async void ApplyLive(){
        if(!serving||pending||applying)return;applying=true;SyncStatus();
        try{
            var copy=RaceSettings.ReadString(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(settings));
            string room=Id;Notify("正在应用圈数和天气…");
            string msg=await Task.Run(()=>ControlRoom.ApplyLive(room,copy));
            if(!IsDisposed)Notify(msg);
        }catch(Exception e){if(!IsDisposed)MessageBox.Show(this,e.Message,"调整房间");}
        finally{applying=false;SyncStatus();}
    }
    async Task Disconnect(){
        var last=race;if(last==null)return;
        wasHost=last.host;leaving=true;Register(false);ControlRoom.Current=null;
        last.PauseEntry=true;last.Enabled=false;
        SyncStatus();
        try{await last.Finish();}
        finally{
            race=null;wasReady=false;leaving=false;
            last.Dispose();
        }
    }
    bool Ask(string msg){return MessageBox.Show(this,msg,AppFiles.Name,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK;}
    bool ConfirmEnd(bool exit){
        if(!active)return true;
#if QA
        if(preview)return true;
#endif
        bool host=race.host;
        string action=host?"关闭房间":race.Reconnecting?"停止重连":"断开连接";
        string title=exit?(host?"关闭房间并退出？":"断开连接并退出？"):action+"？";
        using(var f=new Form{Text=AppFiles.Name,ClientSize=new Size(480,218),FormBorderStyle=FormBorderStyle.FixedDialog,
            StartPosition=FormStartPosition.CenterParent,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,BackColor=ink,ForeColor=text,AutoScaleMode=AutoScaleMode.None}){
            L(f,title,24,13,432,48,15,true);
            L(f,(host?"所有车手都会断开，当前比赛将结束。":"只断开本机，房主的房间会保留。")+"\r\n"+(exit?"联机程序将退出，不会强制关闭游戏。":"联机程序会保留，方便下一场重新连接。"),25,63,430,68,10.5f,false,sub);
            var cancel=B(f,"取消",115,150,140,44,()=>{f.DialogResult=DialogResult.Cancel;});
            B(f,action+(exit?"并退出":""),268,150,187,44,()=>{f.DialogResult=DialogResult.OK;},true);
            f.AcceptButton=f.CancelButton=cancel;f.ActiveControl=cancel;
            return f.ShowDialog(this)==DialogResult.OK;
        }
    }
    async void Stop(){
        if(blocked||leaving||!active)return;
        var current=race;
        asking=true;current.PauseEntry=true;
        try{
            if(!ConfirmEnd(false)||race!=current)return;
            pending=true;asking=false;
            await Disconnect();ended=true;noticeUntil=DateTime.MinValue;
            if(full){UpdateLabels();ShowPage(7);}
        }catch(Exception ex){Notify(ex.Message);}
        finally{
            if(race==current)current.PauseEntry=false;
            asking=false;pending=false;SyncStatus();
        }
    }
    bool OtherHost(){
        foreach(var task in Process.GetProcessesByName("AssettoServer"))using(task)try{
            if(task.MainModule.FileName.EndsWith(@"\联机数据\engine\AssettoServer.exe",StringComparison.OrdinalIgnoreCase)&&
                !String.Equals(task.MainModule.FileName,Path.Combine(AppFiles.Root,"engine","AssettoServer.exe"),StringComparison.OrdinalIgnoreCase))return true;
        }catch{}
        return false;
    }
    async void BeginRoom(bool asHost,bool roomOnly){
        CommitInputs();
        if(blocked||leaving)return;
        if(full&&!asHost&&active&&!race.host){ShowPage(7);return;}
        pending=true;SyncStatus();
        try{
            if(full&&!preview&&OtherHost())throw new Exception("检测到另一个版本正在开房。请先在旧版点「关闭房间」，当前比赛和连接将保持不变，直到你主动关闭。");
            int expected=asHost?settings.humanCount:0;
            bool choose=asHost&&expected==2&&settings.guestChooses;
            string requested=asHost?Id:null;
            if(!preview&&!roomOnly&&!active){
                var issue=await Task.Run((Func<string>)Health.GameProblem);
                if(exitRequested)return;
                if(!string.IsNullOrEmpty(issue))throw new Exception(issue);
            }
            if(asHost){
                ControlRoom.ValidateRoom(settings,Id);
                if(!preview){
                    var roster=Garage.Resolve(Id,settings);string course=settings.trackKey;
                    live.Text="正在核对本场车辆、涂装和赛道…";
                    await Task.Run(()=>LocalContent.Require(roster.Models,roster.Skins,course,false));
                    if(exitRequested)return;
                }
                if(requested=="lmp2"){
                    live.Text="正在检查 LMP2 车辆…";
                    await Task.Run((Action)LmpCheck.Require);
                    if(exitRequested)return;
                }
                if(requested=="tcr"){
                    live.Text="正在校验 TCR 车包…";
                    await Task.Run((Action)TcrCheck.Require);
                    if(exitRequested)return;
                }
            }
            if(active){
                if(ControlRoom.Game||race.host&&!await race.CanSwitch())throw new Exception("请先让所有车手退出赛道，再换房。当前连接已保留。");
                if(full&&!Ask("确认结束当前连接，使用新设置重新连接？"))return;
                if(race.host&&!await race.CanSwitch())throw new Exception("房间状态已改变，本次保留原房间。");
            }
            if(full&&!preview)using(var old=ControlRoom.Previous()){
                if(old!=null){
                    if(!Ask("检测到 3.2 正在运行。确定在核实无人后关闭旧房，切换到新版？"))return;
                    int pid=old.Id;await Task.Run(()=>ControlRoom.ReleaseEmpty(pid));
                }
            }
            if(asHost){
                if(Id!=requested||expected!=settings.humanCount||choose!=settings.guestChooses)throw new Exception("赛事选择已变化，请重新点击开房。");
                SaveHere();
            }
            if(exitRequested)return;
            await Disconnect();
            if(exitRequested)return;
            var r=new Race(asHost,requested,choose,roomOnly);
            race=r;ended=false;ControlRoom.Current=r;noticeUntil=DateTime.MinValue;
            Mount(r);
            r.Updated+=()=>LinkStatus(r);
            r.Alert+=(s)=>{if(race==r&&!leaving)Problem(s);};
            if(full)ShowPage(7);
            r.Start();if(asHost&&!preview)Register(true);
            Watch(r);
        }catch(Exception ex){if(!IsDisposed)Problem(ex.Message);}
        finally{pending=false;SyncStatus();}
    }
    async void Watch(Race r){
        try{await r.Work;}
        catch(Exception e){r.Fault=e.Message;}
        if(race==r&&!IsDisposed&&!leaving){Register(false);r.ErrorState();noticeUntil=DateTime.MinValue;SyncStatus();if(!string.IsNullOrWhiteSpace(r.Fault))Problem(r.Fault);}
    }
    async void OnClosingWindow(object sender,FormClosingEventArgs e){
        CommitInputs();
        if(done)return;
        e.Cancel=true;
        if(asking||closing)return;
        if(pending||applying||restarting||leaving){exitRequested=true;SyncStatus();return;}
        var current=race;
        asking=true;if(current!=null)current.PauseEntry=true;
        try{
            if(!ConfirmEnd(true))return;
            if(full){FlushAutoSave();SaveLastGroup();SaveLastPage(pg);}
            if(full&&!Confirm())return;
            closing=true;asking=false;Enabled=false;SyncStatus();
            await Disconnect();done=true;
            if(IsHandleCreated)BeginInvoke((Action)Close);
        }catch(Exception ex){closing=false;Enabled=true;MessageBox.Show(this,ex.Message,AppFiles.Name);}
        finally{
            asking=false;
            if(!closing){if(race!=null)race.PauseEntry=false;SyncStatus();}
        }
    }
    void ResetRace(){
        if(MessageBox.Show(this,"恢复本场默认值？点击保存后才会写入。","恢复默认",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        var t=settings.Course;settings=RaceSettings.Defaults(Id);settings.SetTrack(t);
        if(Id==F1Calendar.GroupId){var round=F1Calendar.Find(t.Key);if(round!=null)round.Apply(settings,false);}
        dirty=true;RefreshForm();
    }
    void LocalPanel(Panel p){
        string[] titles={"本机画质","天气与雾效","预设与本机车图","在线更新与分享"};
        string[] glyphs={"\uE7F4","\uE753","\uE8F1","\uE895"};
        string[] about={"","一键排查 Pure 联机雾效并自动备份。","导入导出当前预设，或刷新新装 Mod 车图。","点击「检查更新」秒级同步新版；首次联机私发安装包。"};
        for(int i=0;i<4;i++){
            var c=Theme.PanelAt(p,(i%2)*486,i/2*213,470,201);
            var ic=L(c,glyphs[i],20,17,24,28,13,false,Theme.Hot);ic.Font=Theme.Icons(13);
            L(c,titles[i],48,12,340,38,13,true);
            var desc=L(c,about[i],20,54,428,58,9.8f,false,sub);
            if(i==0){
                vid=desc;vid.Text=VideoSettings.Summary();
                var b=B(c,"调整本机画质",20,136,428,40,()=>{VideoSettings.Open(this);vid.Text=VideoSettings.Summary();});((DarkButton)b).Subtle=true;
            }else if(i==1){var b=B(c,"检查或恢复雾效",20,136,428,40,()=>Visibility.Open(this));((DarkButton)b).Subtle=true;}
            else if(i==2){
                var b1=B(c,"导入",20,136,96,40,LoadFromFile);var b2=B(c,"导出",124,136,96,40,Export);var b3=B(c,"恢复默认",228,136,102,40,ResetRace);
                var b4=B(c,"刷新模组",338,136,110,40,()=>RefreshLibrary(true));
                ((DarkButton)b1).Subtle=((DarkButton)b2).Subtle=((DarkButton)b3).Subtle=((DarkButton)b4).Subtle=true;
            }else{
                var upd=ActionButton(c,"检查更新",20,136,114,40,OpenUpdater,"\uE895",true);
                var exp=B(c,"导出安装包",142,136,106,40,()=>AppFiles.ExportGuest(this));((DarkButton)exp).Subtle=true;
                var b=B(c,"连接设置",256,136,92,40,()=>NetworkDialog.Open(this));((DarkButton)b).Subtle=true;
                var link=B(c,"快捷方式",356,136,92,40,()=>AppFiles.Shortcut(this));((DarkButton)link).Subtle=true;
            }
        }
    }
    async void WelcomeOrJoin(object sender,EventArgs args){
        if(Environment.GetCommandLineArgs().Any(x=>x.StartsWith("--updated-from=",StringComparison.Ordinal))&&
           !NetworkRuntime.Ready(AppFiles.Root)){
            Notify("更新完成，正在检查并修复联机组件…");
            try{
                await Task.Run(()=>NetworkRuntime.AfterUpdate(AppFiles.Root));
                if(IsDisposed||closing||exitRequested||active||pending)return;
                Notify("联机组件修复完成，已通过启动检查。");
            }catch(Exception ex){
                if(!IsDisposed&&!closing&&!exitRequested&&!active&&!pending)
                    Problem("在线更新已完成，联机组件修复未完成。\n"+ex.Message);
                return;
            }
        }
        bool joining=UserChoices.Join;
        if(AppFiles.Welcome){
            using(var w=new HealthDialog(true,false,null,null,null)){w.ShowDialog(this);joining=w.Join;}
        }
        if(joining&&!IsDisposed&&!closing&&!ControlRoom.Game)BeginInvoke((Action)(()=>BeginRoom(false,false)));
    }
    bool showingIssue;
    void Problem(string reason){
        if(preview||showingIssue||IsDisposed||closing||exitRequested||string.IsNullOrWhiteSpace(reason))return;
        if(ControlRoom.Game||WindowState==FormWindowState.Minimized){Notify(reason);return;}
        showingIssue=true;
        try{HelpProblem.Show(this,reason,CheckLocal);}finally{showingIssue=false;}
    }
    void CheckLocal(){
        bool guestView=!full||active&&!race.host;
        string id=guestView?(race==null?null:race.VenueId)??"tcr":Id;
        string[] models=guestView?(race==null?null:race.RequiredModels)??RaceSettings.Touring:Garage.Models(id,settings);
        using(var dialog=new HealthDialog(false,active,id,guestView?(race==null?null:race.CurrentTrack):settings.trackKey,models))dialog.ShowDialog(this);
    }
    [DllImport("user32.dll")]static extern bool ReleaseCapture();
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr handle,int msg,IntPtr wp,IntPtr lp);
    DarkButton ActionButton(Control parent,string label,int x,int y,int w,int h,Action act,string symbol,bool main=false){
        var b=(DarkButton)B(parent,label,x,y,w,h,act,main);b.Symbol=symbol;return b;
    }
    void OpenGuide(){
        using(var f=new Form()){
            LocalAppearance.Window(f,"快速上手",new Size(592,404));
            Theme.Add(f,new Panel{BackColor=Theme.Accent},24,20,4,24);
            L(f,"3 步快速上手",36,12,300,38,16,true);
            string[] icons={"\uE804","\uE768","\uE895"};
            string[] titles={"① 点赛道图 / 车辆图选车图","② 一人开房，朋友点「加入朋友」","③ 自定义赛季组别 & 一键在线更新"};
            string[] steps={
                "点击左上赛道图或车辆大图直接进入 CM 风格车库（支持品牌徽标、国旗地区、年份与标签筛选）；所有修改自动保存在本机。",
                "确认人数与 AI 后点右下角「开房并进入」；朋友点顶部红色「加入朋友」即可自动拉起 CM 进房。点击已展开弹窗的按钮可再次收起。",
                "在「自由混选」配好车阵后点「另存为新组别」可保存 F1 / WEC / IndyCar 等赛季组合；点顶部「更新」按钮可随时从 GitHub 秒级热更新。"
            };
            for(int i=0;i<3;i++){
                var cardBox=Theme.PanelAt(f,24,62+i*88,544,78);
                var ic=L(cardBox,icons[i],16,18,36,40,18,false,Theme.Hot);ic.Font=Theme.Icons(18);ic.TextAlign=ContentAlignment.MiddleCenter;
                L(cardBox,titles[i],62,10,466,24,10.5f,true);
                L(cardBox,steps[i],62,34,466,38,9f,false,sub);
            }
            var close=B(f,"开始使用",426,342,142,40,()=>f.Close(),true);f.AcceptButton=f.CancelButton=close;
            f.ShowDialog(this);
        }
    }
    Panel titleBar,rail;
    void Header(){
        int x=ClientSize.Width;
        var bar=titleBar=Put(this,new SmoothPanel{BackColor=side},0,0,x,56);
        var logo=Theme.Logo(bar,16,10,36);
        var title=L(bar,AppFiles.Name,62,8,210,40,13.5f,true);
        var version=L(bar,AppFiles.Version,0,14,48,28,10,true,Theme.Muted);
        version.Font=Theme.Display(11);version.AccessibleName="版本号";
        updateBadge=ActionButton(bar,"更新",0,11,76,34,OpenUpdater,"\uE895");
        updateBadge.Flat=true;updateBadge.ForeColor=sub;updateBadge.Font=Face(9.2f,false);updateBadge.Visible=true;
        tooltip.SetToolTip(updateBadge,"检查在线更新（GitHub Releases，~0.6 MB 热更新）");
        connection=L(bar,"",x-450,11,176,34,9.5f,false,sub);connection.TextAlign=ContentAlignment.MiddleRight;
        Control role;
        if(full){
            var jb=ActionButton(bar,"加入朋友",x-260,11,112,34,()=>BeginRoom(false,false),"\uE8FA");
            jb.Primary=true;jb.BackColor=Theme.Red;jb.Font=Face(9.6f,true);
            tooltip.SetToolTip(jb,"朋友已经开房？点击加入，无需输入 IP。要自动加入，到设置与分享的连接设置中开启。");
            role=join=jb;
        }else role=L(bar,"车手端",x-235,11,76,34,10,true,Theme.Muted);
        var help=ActionButton(bar,full?"指南":"帮助",0,11,full?80:76,34,OpenGuide,"\uE897");
        help.Flat=true;help.ForeColor=sub;help.Font=Face(9.4f,false);
        Theme.Line(bar,0,55,x);
        foreach(Control ctrl in bar.Controls)if(!(ctrl is Button))ctrl.MouseDown+=DragBar;
        bar.MouseDown+=DragBar;
        var mini=ActionButton(bar,"\uE921",x-136,11,42,34,()=>WindowState=FormWindowState.Minimized,"");
        maximize=ActionButton(bar,"\uE922",x-92,11,42,34,ToggleZoom,"");
        var closeBtn=ActionButton(bar,"\uE8BB",x-48,11,42,34,()=>Close(),"");
        quit=closeBtn;
        mini.Flat=maximize.Flat=closeBtn.Flat=true;
        closeBtn.Danger=true;
        mini.ForeColor=maximize.ForeColor=closeBtn.ForeColor=sub;
        mini.Font=maximize.Font=closeBtn.Font=Theme.Icons(10);
        mini.AccessibleName="最小化";maximize.AccessibleName="最大化";quit.AccessibleName="关闭";
        tooltip.SetToolTip(mini,"最小化并保留当前联机");
        tooltip.SetToolTip(maximize,"最大化或还原窗口，也可以双击标题栏");
        tooltip.SetToolTip(quit,"关闭窗口（联机中会先确认）");
        // Native labels paint an opaque background. Size the title first and give the version its own space.
        Action arrange=()=>{
            int width=bar.ClientSize.Width;
            quit.Left=width-48;maximize.Left=quit.Left-44;mini.Left=maximize.Left-44;
            role.Left=mini.Left-role.Width-12;
            int end=role.Left-12;
            int vWidth=version.GetPreferredSize(Size.Empty).Width+4;
            title.Width=Math.Max(1,Math.Min(title.GetPreferredSize(Size.Empty).Width+2,end-62-vWidth-14));
            version.SetBounds(title.Right+8,(bar.Height-28)/2,vWidth,28);
            int afterVer=version.Right+6;
            bool showUpdate=afterVer+updateBadge.Width+8<=end-120;
            updateBadge.Visible=showUpdate;
            if(showUpdate){
                updateBadge.Left=afterVer;
                afterVer=updateBadge.Right+4;
            }
            help.Left=afterVer;
            bool showHelp=help.Right+8<=end-130;
            int statusLeft=Math.Max((showHelp?help.Right:afterVer)+8,end-176);
            connection.SetBounds(statusLeft,(bar.Height-34)/2,Math.Max(1,end-statusLeft),34);
            connection.Visible=end-statusLeft>=96;
            help.Visible=showHelp;
            foreach(var c in new Control[]{logo,title,updateBadge,help,role,mini,maximize,quit})c.Top=(bar.Height-c.Height)/2;
        };
        arrangeHeader=arrange;
        bar.SizeChanged+=(o,e)=>arrange();bar.HandleCreated+=(o,e)=>arrange();arrange();
    }
    void DragBar(object sender,MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;
        if(e.Clicks>=2){ToggleZoom();return;}
        ReleaseCapture();
        var pt=Cursor.Position;SendMessage(Handle,0xA1,(IntPtr)2,(IntPtr)((pt.Y<<16)|(pt.X&65535)));
    }
    void MakeStandby(Panel p,int w){
        standby=Theme.PanelAt(p,0,0,w,414);
        int m=w/2;
        Theme.Logo(standby,m-34,62,68);
        standbyTitle=L(standby,"",m-360,148,720,46,17,true);standbyTitle.TextAlign=ContentAlignment.MiddleCenter;
        standbyInfo=L(standby,"",m-380,200,760,36,10.2f,false,sub);standbyInfo.TextAlign=ContentAlignment.MiddleCenter;
        if(full){
            backToSetup=B(standby,"返回车库",m-182,272,158,44,()=>ShowPage(6));((DarkButton)backToSetup).Subtle=true;
            reopen=B(standby,"开房并进入",m-10,272,192,44,()=>BeginRoom(true,false),true);
        }
    }
    void GuestLayout(){
        panels[7]=Put(this,new SmoothPanel(),22,76,844,414);
        MakeStandby(panels[7],844);
        live=L(this,"",22,506,844,26,9.2f,false,Theme.Muted);
        foreach(var b in new[]{
            B(this,"画质设置",22,542,125,38,()=>VideoSettings.Open(this)),
            B(this,"天气与雾效",157,542,145,38,()=>Visibility.Open(this)),
            B(this,"创建桌面快捷方式",312,542,177,38,()=>AppFiles.Shortcut(this)),
            B(this,"联机检查",499,542,129,38,CheckLocal)
        })((DarkButton)b).Subtle=true;
        join=B(this,"连接房主",682,540,184,42,()=>BeginRoom(false,false),true);
        stop=ActionButton(this,"断开连接",682,540,184,42,Stop,"\uE8D8");
        tooltip.SetToolTip(stop,"断开本机连接，保留房主的房间");
        SyncStatus();
        Shown+=(o,e)=>{if(!preview)BeginRoom(false,false);};
    }
    void HostLayout(){
        var left=rail=Put(this,new SmoothPanel{BackColor=side},0,56,195,ClientSize.Height-56);
        L(left,"赛事",27,19,127,24,8.8f,true,Theme.Muted);
        L(left,"环境与车辆",27,275,138,24,8.8f,true,Theme.Muted);
        L(left,"联机",27,488,125,24,8.8f,true,Theme.Muted);
        string[] glyphs={"\uE9D9","\uE716","\uE706","\uE916","\uE809","\uEC4A","\uE804","\uE968","\uE713"};
        int[] yy={147,194,311,100,358,405,53,521,568};
        for(int k=0;k<9;k++){
            int page=k;
            var b=ActionButton(left,heads[k],12,yy[k],172,41,()=>{if(pg!=page)ShowPage(page);},glyphs[k]);
            tooltip.SetToolTip(b,heads[k]);b.AccessibleName=heads[k];
            nav[k]=b;b.Nav=b.Flat=true;b.Font=Face(10.2f,false);b.ForeColor=sub;
            var p=panels[k]=Put(this,new SmoothPanel{Visible=false},221,236,956,414);
            if(k==6)GaragePanel(p);else if(k==1)DriverPanel(p);
            else if(k==7){
                MakeStandby(p,956);
            }else if(k==8)LocalPanel(p);
            else{int num=0;foreach(var f in RaceSettings.schema.Where(x=>x.section==k))OptionCard(p,f,num++);}
        }
        Theme.Line(left,25,256,142);Theme.Line(left,25,466,142);
        restart=ActionButton(left,"一键重赛",15,634,164,42,RestartHere,"\uE72C",false);
        hotkey=L(left,"Ctrl + Shift + F9",8,682,178,24,8.5f,false,Theme.Muted);hotkey.TextAlign=ContentAlignment.MiddleCenter;
        hotkey.Click+=(a,b)=>{if(gridKey!=null)ReleaseGrid();};
        circuit=Put(this,new Circuit(),221,76,292,96);
        circuit.Click+=(o,e)=>Try(ChooseTrack);
        tooltip.SetToolTip(circuit,"点击切换赛道与布局。可按赛道名搜索。");
        var group=Theme.PanelAt(this,523,76,188,96);
        L(group,"赛事组别",12,8,98,22,8.8f,true,Theme.Muted);
        manageGroups=B(group,"管理",130,6,48,22,OpenGroupManager);
        ((DarkButton)manageGroups).Flat=true;manageGroups.Font=Face(8.5f,false);manageGroups.ForeColor=sub;
        tooltip.SetToolTip(manageGroups,"新建、编辑自定义比赛组别，或刷新本机 Mod 车库与赛道");
        pick=Drop(group,groupList.Select(g=>g.name).ToArray(),12,31,164);pick.Font=Face(10.2f,true);pick.DropDownWidth=240;
        summary=ActionButton(group,"",8,66,172,24,()=>QuickLevels(true),"");summary.Flat=true;
        summary.Font=Face(8.8f,false);summary.ForeColor=sub;
        tooltip.SetToolTip(summary,"点击快速调整 AI 强度与进攻性");
        var people=Theme.PanelAt(this,721,76,146,96);
        L(people,"真人数量",10,9,74,24,9.5f,true,text);
        humanLimit=L(people,"",82,10,54,22,8.2f,false,Theme.Muted);humanLimit.TextAlign=ContentAlignment.MiddleRight;
        humans=Put(people,new Stepper(1,RaceSettings.MaxHumans,"真人数量"),10,41,126,42).Number;
        tooltip.SetToolTip(humans,"包含房主在内的真人总数。车位不足时将优先保留真人，减少 AI。");
        humans.ValueChanged+=(o,e)=>{
            if(busy||settings.humanCount==(int)humans.Value)return;
            int old=settings.aiCount;
            ClearCapacityNotice();
            settings.ResizeHumans((int)humans.Value);
            dirty=true;RefreshForm();
            if(old>settings.aiCount)Notify("按赛道车位已将 AI 减至 "+settings.aiCount+" 辆，保留 "+settings.humanCount+" 位真人。");
        };
        var ai=Theme.PanelAt(this,877,76,146,96);
        L(ai,"AI 数量",10,9,74,24,9.5f,true,text);
        capacity=L(ai,"",82,10,54,22,8.2f,false,Theme.Muted);capacity.TextAlign=ContentAlignment.MiddleRight;
        count=Put(ai,new Stepper(0,RaceSettings.MaxAI,"AI 数量"),10,41,126,42).Number;
        tooltip.SetToolTip(count,"可输入 0 到 20。上限会随真人数量和赛道车位自动调整。");
        count.ValueChanged+=(o,e)=>{
            if(busy||settings.aiCount==(int)count.Value)return;
            ClearCapacityNotice();settings.ResizeGrid((int)count.Value);dirty=true;RefreshForm();
        };
        var laps=Theme.PanelAt(this,1033,76,144,96);
        L(laps,"正赛圈数",10,9,124,24,9.5f,true,text);
        lap=Put(laps,new Stepper(1,150,"正赛圈数"),10,41,124,42).Number;
        lap.ValueChanged+=(o,e)=>{if(!busy)boxes["Laps"].Value=lap.Value;};
        head=L(this,"",221,186,144,40,14.5f,true);
        status=L(this,"",368,191,96,30,9f,true,Theme.Muted);
        gridSize=L(this,"",472,191,120,30,9f,false,Theme.Muted);
        timeLabel=ActionButton(this,"",958,190,96,32,()=>QuickLevels(false),"\uE823");timeLabel.Subtle=true;timeLabel.Font=Theme.Display(11.5f);
        weather=ActionButton(this,"",1062,190,115,32,QuickWeather,"");weather.Subtle=true;weather.RightSymbol="\uE70D";weather.Font=Face(9.4f);
        tooltip.SetToolTip(timeLabel,"快速调整发车时间");tooltip.SetToolTip(weather,"快速选择天气");
        saveAsGroupBtn=ActionButton(this,"另存为新组别",816,190,134,32,SaveCurrentAsGroup,"\uE74E");saveAsGroupBtn.Subtle=true;saveAsGroupBtn.Font=Face(9.1f,true);saveAsGroupBtn.Visible=false;
        saveGroupAI=ActionButton(this,"另存为新组别",898,190,134,32,SaveCurrentAsGroup,"\uE74E");saveGroupAI.Subtle=true;saveGroupAI.Font=Face(9.1f,true);saveGroupAI.Visible=false;
        tooltip.SetToolTip(saveAsGroupBtn,"将当前自由混组的车型、赛道与 AI 阵容命名保存为独立比赛组别（如 F1 2026、WEC、IndyCar）");
        tooltip.SetToolTip(saveGroupAI,"将当前自由混组的车型、赛道与 AI 阵容命名保存为独立比赛组别（如 F1 2026、WEC、IndyCar）");
        nextDrivers=B(this,"逐车设置 ›",898,190,136,32,()=>{ShowPage(1);});((DarkButton)nextDrivers).Subtle=true;nextDrivers.Font=Face(9.3f,true);
        clear=B(this,"重置晴天 14:00",1002,190,175,32,()=>{settings["Weather"]=settings["Minute"]=settings["Mult"]=settings["Wind"]=settings["Dir"]=0;settings["Hour"]=14;settings["Air"]=22;settings["Road"]=28;dirty=true;RefreshForm();});((DarkButton)clear).Subtle=true;clear.Font=Face(9.3f,true);
        unify=B(this,"统一水平",1042,190,135,32,()=>{settings.Unify();dirty=true;RefreshForm();});((DarkButton)unify).Subtle=true;unify.Font=Face(9.3f,true);
        tip=L(this,"",221,658,956,24,9f,false,Theme.Muted);
        Theme.Line(this,221,690,956);
        save=ActionButton(this,"保存设置",221,702,114,40,SaveHere,"\uE74E");((DarkButton)save).Subtle=true;save.Font=Face(9.5f,true);
        presetMenu=ActionButton(this,"比赛预设",343,702,124,40,QuickPresets,"");presetMenu.Subtle=true;presetMenu.RightSymbol="\uE70D";presetMenu.Font=Face(9.5f,true);
        read=B(this,"读取房间",343,702,108,40,ReadActive);((DarkButton)read).Subtle=true;read.Font=Face(9.5f,true);
        liveButton=B(this,"应用圈数天气",459,702,136,40,ApplyLive);((DarkButton)liveButton).Subtle=true;liveButton.Font=Face(9.5f,true);
        tooltip.SetToolTip(save,"保存当前组别的设置    Ctrl + S");
        var checkBtn=ActionButton(this,"联机检查",644,702,118,40,CheckLocal,"\uE9D9");checkBtn.Subtle=true;checkBtn.Font=Face(9.5f,true);
        solo=B(this,"仅开房",772,702,116,40,()=>BeginRoom(true,true));((DarkButton)solo).Subtle=true;solo.Font=Face(9.5f,true);
        stop=ActionButton(this,"关闭房间",772,702,116,40,Stop,"\uE8D8");stop.ForeColor=Color.FromArgb(255,210,212);stop.BackColor=Color.FromArgb(68,28,35);stop.Font=Face(9.5f,true);
        openButton=ActionButton(this,"开房并进入",900,700,277,44,()=>BeginRoom(true,false),"\uE768",true);
        openButton.Font=Face(11,true);
        tooltip.SetToolTip(solo,"只启动房间，不启动本机游戏。稍后可在联机状态中进入比赛。");
        tooltip.SetToolTip(stop,"关闭房间会断开全部车手。加入朋友时只断开本机。");
        tooltip.SetToolTip(unify,"只清除单车驾驶水平和浮动，保留 AI 车型和涂装。");
        tooltip.SetToolTip(restart,"全员已发车时生效。保留原车位，重置本场成绩。");
        tooltip.SetToolTip(invite,"开启后由车手端确认车型、涂装和发车位。两人可以使用同款车。");
        tooltip.SetToolTip(liveButton,"将圈数、时间和天气提交到当前房间。其他设置重开房后生效。");
        live=L(this,"",221,750,956,24,9f,false,Theme.Muted);
        pick.SelectedIndexChanged+=(o,e)=>{
            if(busy||pick.SelectedIndex==venue)return;
            Try(()=>{try{
                FlushAutoSave();
                int selected=pick.SelectedIndex;if(selected>=0&&selected<groupList.Length&&Confirm()){
                    var next=RaceSettings.Load(groupList[selected].id);
                    venue=selected;settings=next;rememberAI=-1;dirty=false;SaveLastGroup();RefreshForm();
                }
            }finally{busy=true;pick.SelectedIndex=venue;busy=false;}});
        };
        if(!preview&&File.Exists(LastUsed)){
            string lastId=File.ReadAllText(LastUsed).Trim();
            int last=Array.FindIndex(groupList,g=>string.Equals(g.id,lastId,StringComparison.OrdinalIgnoreCase));
            if(last>=0)venue=last;
        }
        if(Id==F1Calendar.GroupId&&F1Calendar.AvailableCars().Length==0)venue=0;
        if(Id==DihaoPack.Id&&(!DihaoPack.HasRacing||TrackData.Find(DihaoPack.Track)==null)){
            // A removed mod must not prevent opening the launcher or reset the saved grid.
            venue=0;
            Shown+=(o,e)=>Problem("帝豪 L 性能版或纽北布局不可用，已临时切换组别。补齐本机内容后可重新选择，原预设保留。");
        }
        try{settings=RaceSettings.Load(Id);}
        catch(Exception e){
            if(preview)throw;
            settings=RaceSettings.Defaults(Id);
            string error=e.Message;
            Shown+=(o,e2)=>Problem("无法载入本组赛事预设，本次使用出厂值。旧文件仍在原位置。"+error);
        }
        int startPage=6;
        if(!preview&&File.Exists(LastPageFile)){
            int savedPg;
            if(int.TryParse(File.ReadAllText(LastPageFile).Trim(),out savedPg)&&savedPg>=0&&savedPg<=8&&savedPg!=7)startPage=savedPg;
        }
        RefreshForm();ShowPage(startPage);
        if(!preview)Shown+=(o,e)=>SilentUpdateCheck();
        if(!preview&&OtherHost()){
            connection.Text="●   旧版房间运行中";
            Notify("已保留旧版房间。准备切换时，请先在旧版点「关闭房间」，再用 "+AppFiles.Version+" 开房。");
        }
        if(!preview)using(var old=ControlRoom.Previous())if(old!=null){
            Notify("3.2 仍在运行。全员离场后点「开房并进入」，确认即可切换空房。");
            connection.Text="●   旧版运行中";
        }
    }
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int val,int len);
    internal Dashboard(bool qa){
        preview=qa;SuspendLayout();AutoScaleMode=AutoScaleMode.None;AutoScroll=false;DoubleBuffered=true;
        Text=AppFiles.Name;BackColor=ink;ForeColor=text;Font=Face(10);
        ClientSize=full?new Size(1202,788):new Size(888,600);
        MaximizeBox=true;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.CenterScreen;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartEvents();
        Header();if(full)HostLayout();else GuestLayout();
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        InitializeSurface(area.Size);
        ResumeLayout(true);
        StartPosition=FormStartPosition.Manual;
        Location=new Point(area.Left+Math.Max(0,(area.Width-Width)/2),area.Top+Math.Max(0,(area.Height-Height)/2));
        if(!preview){
            FormClosing+=OnClosingWindow;
            if(full){Shown+=WelcomeOrJoin;Shown+=WatchLibrary;}
        }
        FormClosed+=(o,e)=>{CloseQuick();tooltip.Dispose();};
    }
#if QA
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp);
    static IEnumerable<Control> AllVisible(Control root){
        foreach(Control c in root.Controls){
            if(!c.Visible)continue;
            yield return c;
            foreach(var child in AllVisible(c))yield return child;
        }
    }
    static void WaitPreview(Func<bool> ready){
        var sw=Stopwatch.StartNew();
        while(!ready()&&sw.ElapsedMilliseconds<5500){Application.DoEvents();Thread.Sleep(12);}
        if(!ready())throw new Exception("Preview timeout");
        Application.DoEvents();
    }
    int wheelCount;
    void WheelTest(Control form){
        var all=AllVisible(form).Where(c=>c.Enabled&&(c is NumericUpDown||c is ComboBox||c is TextBox||c is Meter)).ToArray();
        foreach(var c in all){
            var step=c as StepInput;
            var n=c as NumericUpDown??c.Parent as NumericUpDown;
            var d=c as ComboBox;
            var b=c as Meter;
            Func<decimal> read=()=>step!=null?step.Value:n!=null?n.Value:d!=null?d.SelectedIndex:b!=null?b.Value:0;
            int page=pg;
            decimal before=read();
            c.Focus();Application.DoEvents();
            foreach(var v in new[]{-120,120,30,-30,240,-240}){
                if(!PostMessage(c.Handle,0x20a,(IntPtr)(v<<16),IntPtr.Zero))throw new Exception("post wheel");
                Application.DoEvents();
                if(pg!=page||before!=read())throw new Exception("Wheel changed "+c.GetType().Name+" / "+pg);
                wheelCount++;
            }
        }
    }
    void VerifyHeader(){
        var items=titleBar.Controls.Cast<Control>().Where(c=>c.Visible&&c.Height>1).ToArray();
        var bounds=titleBar.RectangleToScreen(titleBar.ClientRectangle);
        var v=items.OfType<Label>().Single(c=>c.AccessibleName=="版本号");
        if(v.Text!=AppFiles.Version||!items.Contains(quit)||!items.Contains(connection))throw new Exception("Missing title bar controls");
        foreach(var c in items){
            var actual=c.RectangleToScreen(c.ClientRectangle);
            if(!bounds.Contains(actual))throw new Exception("Clipped header "+c.Text);
            if((c==v||c.Text==AppFiles.Name)&&c.GetPreferredSize(Size.Empty).Width>actual.Width)
                throw new Exception("Clipped title text "+c.Text);
            foreach(var other in items)if(c!=other&&actual.IntersectsWith(other.RectangleToScreen(other.ClientRectangle)))
                throw new Exception("Overlapping header "+c.Text+" / "+other.Text);
        }
    }
    void ExerciseShortcuts(){
        var state=settings;bool changed=dirty;
        var original=Size;
        int[] prev={settings["Skill"],settings["Aggression"],settings["Hour"],settings["Minute"],settings["Weather"],settings["Practice"],settings["Qualify"]};
        foreach(var point in new[]{summary,timeLabel,sessionLength,weather,presetMenu}){
            ((Button)point).PerformClick();
            if(quickPanel==null)throw new Exception("Missing quick panel "+point.Text);
            var box=((ToolStripControlHost)quickPanel.Items[0]).Control;
            if(point==presetMenu){
                if(box.Controls.OfType<Button>().Count()!=5)throw new Exception("preset actions");
            }else{
                string select="确定";
                if(point==weather)select="多云";
                else{
                    var fields=box.Controls.OfType<Stepper>().OrderBy(z=>z.Top).ToArray();
                    fields[0].Number.Text=point==summary?"93":point==timeLabel?"16":"5";
                    fields[1].Number.Text=point==summary?"67":point==timeLabel?"18":"10";
                }
                var btn=box.Controls.OfType<Button>().Single(b=>b.Text==select);
                typeof(Button).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(btn,new object[]{EventArgs.Empty});
            }
            CloseQuick();
        }
        if(settings["Skill"]!=93||settings["Aggression"]!=67||settings["Hour"]!=16||settings["Minute"]!=18||settings["Weather"]!=3||settings["Practice"]!=5||settings["Qualify"]!=10||pg!=6)throw new Exception("Quick control synchronization");
        quickRace.PerformClick();if(settings["Practice"]+settings["Qualify"]!=0)throw new Exception("quick race");
        string[] names={"Skill","Aggression","Hour","Minute","Weather","Practice","Qualify"};
        for(int j=0;j<names.Length;j++)state[names[j]]=prev[j];
        dirty=changed;RefreshForm();
        foreach(var size in new[]{new Size(1250,812),new Size(912,605)}){
            Size=size;Application.DoEvents();Refresh();
            SendMessage(Handle,0x231,IntPtr.Zero,IntPtr.Zero);
            Size=new Size(size.Width+23,size.Height+9);
            Application.DoEvents();
            if(dragLayer==null||!dragLayer.Visible||!rail.Visible)throw new Exception("Sizing layer missing");
            using(var shot=new Bitmap(Width,Height)){
                dragLayer.DrawToBitmap(shot,ClientRectangle);
                if(shot.GetPixel(rail.Left+2,rail.Top+45).R==0||shot.GetPixel(2,2).R>100)throw new Exception("Blank rail or bright frame");
                shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"drag"+size.Width+".png"));
            }
            SendMessage(Handle,0x232,IntPtr.Zero,IntPtr.Zero);
            Application.DoEvents();if(dragLayer.Visible||!rail.Visible||resizeTick.Enabled||Theme.Resizing)throw new Exception("Sizing did not end");
        }
        Size=original;Application.DoEvents();
    }
    void CheckResize(){
        var initial=Size;
        string model=full?settings.hostModel:null;
        int num=full?settings.Total:0;
        int laps=full?settings["Laps"]:0;
        var sizes=full?new[]{new Size(940,555),new Size(1324,758),new Size(890,540),new Size(1600,970),new Size(1920,1080),new Size(3440,1392),new Size(1230,810),initial}:new[]{new Size(790,485),new Size(1150,700),new Size(1450,950),initial};
        foreach(var sz in sizes){
            Size=sz;Application.DoEvents();VerifyHeader();
            if(Size!=sz||Size!=ClientSize)throw new Exception("frame "+Size+" / "+ClientSize+" expected "+sz);
            int i=0;
            foreach(var p in new[]{new Point(1,Height/2),new Point(Width-2,Height/2),new Point(Width/2,1),new Point(1,1),new Point(Width-2,1),new Point(Width/2,Height-2),new Point(1,Height-2),new Point(Width-2,Height-2)}){
                Point q=PointToScreen(p);
                if(SendMessage(Handle,0x84,IntPtr.Zero,(IntPtr)((q.Y<<16)|(q.X&65535))).ToInt32()!=10+(i++))throw new Exception("resize edge");
            }
            if(!ClientRectangle.Contains(RectangleToClient(quit.RectangleToScreen(quit.ClientRectangle)))||
                !ClientRectangle.Contains(RectangleToClient(actions.RectangleToScreen(actions.ClientRectangle)))||
                workPane.HorizontalScroll.Visible||workPane.Bottom>actions.Top)throw new Exception("overflow "+sz);
            if(full){
                if(!rail.Visible||nav.Any(b=>!b.Visible||!rail.ClientRectangle.Contains(b.Bounds))||!rail.ClientRectangle.Contains(restart.Bounds)||rail.Right>workPane.Left||rail.Width<90)throw new Exception("Lost left rail "+sz);
                if(settings.Total!=num||settings.hostModel!=model||laps!=settings["Laps"])throw new Exception("state drift");
                foreach(var field in new[]{humans,count,lap}){
                    if(field.Controls.Count!=0||field.BorderStyle!=BorderStyle.None||!field.Parent.ClientRectangle.Contains(field.Bounds))throw new Exception("stepper clip");
                }
                if(workPane.VerticalScroll.Visible)workPane.AutoScrollPosition=new Point(0,175);
                else if(workPane.AutoScrollPosition.Y!=0)throw new Exception("scroll drift");
            }
            if(sz.Width==1600||sz.Width==1450||sz.Width==790||sz.Width==1920||sz.Width==3440||sz.Width==890)Snap("resize"+sz.Width);
        }
        if(full&&smallTabs)throw new Exception("side nav missing");
    }
    void TestArea(int w,int h){
        using(var t=new Dashboard(true)){
            t.FitArea(new Size(w,h));t.Location=new Point(-12000,-12000);t.ShowInTaskbar=false;t.Show();Application.DoEvents();
            t.VerifyHeader();
            if(!full){t.Snap("compactGuest"+w+"x"+h);t.Close();return;}
            var vp=t.Controls.OfType<Viewport>().Single();
            if(!t.quit.Visible||!t.ClientRectangle.Contains(t.RectangleToClient(t.quit.RectangleToScreen(t.quit.ClientRectangle))))throw new Exception("Clipped quit");
            if(!t.ClientRectangle.Contains(t.RectangleToClient(t.openButton.RectangleToScreen(t.openButton.ClientRectangle))))throw new Exception("Clipped CTA");
            if(w>=920&&vp.HorizontalScroll.Visible)throw new Exception("Unexpected horizontal scroll");
            if(vp.VerticalScroll.Visible){
                var router=new WheelRouter();
                Point pt=t.own.PointToScreen(new Point(8,10));int old=t.own.SelectedIndex;
                var msg=Message.Create(t.own.Handle,0x20a,(IntPtr)(-120<<16),(IntPtr)((pt.Y<<16)|(pt.X&65535)));
                WheelRouter.TestHit=t.cars[0].Handle;
                try{router.PreFilterMessage(ref msg);}finally{WheelRouter.TestHit=IntPtr.Zero;}
                if(SystemInformation.MouseWheelScrollLines!=0&&vp.AutoScrollPosition.Y>=0||old!=t.own.SelectedIndex)throw new Exception("Viewport wheel failed");
                vp.AutoScrollPosition=Point.Empty;
            }
            t.Snap("compact"+w+"x"+h);
            t.ShowPage(3);Application.DoEvents();
            var segments=t.rollTitle.Parent.Controls.OfType<Button>().Single(x=>x.Text=="分段设置");
            if(t.rollTitle.Bounds.IntersectsWith(segments.Bounds)||t.rollValue.Bounds.IntersectsWith(segments.Bounds)
                ||!segments.Parent.ClientRectangle.Contains(segments.Bounds))throw new Exception("分段设置控件重叠");
            t.Snap("segments"+w+"x"+h);
            t.ShowPage(0);
            if(vp.VerticalScroll.Visible)vp.AutoScrollPosition=new Point(0,vp.VerticalScroll.Maximum);
            t.Snap("compactDriver"+w+"x"+h);vp.AutoScrollPosition=Point.Empty;
            t.ShowPage(1);t.Snap("compactAI"+w+"x"+h);t.Close();
        }
    }
    void CaptureDialog(Type kind,string file){
        using(var dlg=(Form)Activator.CreateInstance(kind,true)){
            dlg.StartPosition=FormStartPosition.Manual;dlg.Location=new Point(-12000,-12000);dlg.ShowInTaskbar=false;
            dlg.Show();Application.DoEvents();
            WheelTest(dlg);
            using(var shot=new Bitmap(dlg.Width,dlg.Height)){dlg.DrawToBitmap(shot,new Rectangle(Point.Empty,shot.Size));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file+".png"));}
            dlg.Close();
        }
    }
    public void UiTest(){
        StartPosition=FormStartPosition.Manual;Location=new Point(-12000,-12000);ShowInTaskbar=false;
        Shown+=async(o,e)=>{
            try{
                if(!preview)throw new Exception("Test config");
                if(!full){
                    for(int k=0;k<2;k++){
                        BeginRoom(false,true);
                        for(int i=0;i<100&&(pending||!active);i++)await Task.Delay(50);
                        if(!active||join.Visible||!stop.Visible||!quit.Enabled)throw new Exception("Missing guest actions");
                        await Task.Delay(1100);
                        if(race.Launched)throw new Exception("Unexpected game launch");
                        Snap("connecting"+k);
                        stop.PerformClick();
                        for(int i=0;i<300&&(pending||leaving);i++)await Task.Delay(60);
                        if(pending||active||!join.Visible||stop.Visible||standbyTitle.Text!="已断开联机")throw new Exception("Guest stop failed");
                        Snap("disconnected"+k);
                    }
                    File.WriteAllText(Path.Combine(AppFiles.Root,"ui-pass.txt"),"OK");
                    FormClosing+=OnClosingWindow;quit.PerformClick();return;
                }
                foreach(string id in RaceSettings.ids){
                    var profile=RaceSettings.Load(id);ControlRoom.ValidateRoom(profile,id);profile.Apply(id);
                }
                for(int times=1;times<=3;times++){
                    if(times==3){settings.ResizeHumans(1);settings.ResizeGrid(0);RefreshForm();}
                    if(times==2){venue=2;settings=RaceSettings.Load(Id);dirty=false;RefreshForm();}
                    invite.Checked=false;solo.PerformClick();
                    for(int i=0;i<170&&!serving;i++){await Task.Delay(350);if(race!=null&&race.Work.IsCompleted)break;}
                    if(!serving)throw new Exception("No room "+(race==null?"null":race.Fault));
                    if(pg!=7||race.Launched||race.HumanCount!=settings.humanCount)throw new Exception("Unexpected mode");
                    Snap("live"+times);
                    if(times==1){
                        ShowPage(2);lap.Value=6;combos["Weather"].SelectedIndex=1;boxes["Hour"].Value=15;
                        liveButton.PerformClick();
                        while(applying)await Task.Delay(250);
                        var current=ControlRoom.ReadLive();
                        if(current["Laps"]!=6||current["Hour"]!=15||current["Weather"]!=1)throw new Exception("未生效 "+live.Text);
                        save.PerformClick();read.PerformClick();if(settings["Laps"]!=6)throw new Exception("读取失败");
                        await Task.Delay(2500);ShowPage(7);Snap("changed");
                        restart.PerformClick();while(restarting)await Task.Delay(250);
                        File.WriteAllText(Path.Combine(AppFiles.Root,"重赛保护.txt"),live.Text);
                    }
                    if(!await race.CanSwitch())throw new Exception("Not empty");
                    stop.PerformClick();
                    WaitPreview(()=>!pending&&!leaving);
                    if(standbyTitle.Text!="房间已关闭"||!quit.Enabled||!reopen.Enabled)throw new Exception("Missing after-close buttons");
                    Snap("closed"+times);
                    if(active||serving||!solo.Visible)throw new Exception("Disconnect failed");
                }
                File.WriteAllText(Path.Combine(AppFiles.Root,"ui-pass.txt"),"OK");
            }catch(Exception ex){File.WriteAllText(Path.Combine(AppFiles.Root,"ui-fail.txt"),ex.ToString());}
            await Disconnect();dirty=false;FormClosing+=OnClosingWindow;quit.PerformClick();
        };
        Application.Run(this);
    }
    public void Preview(){
        StartPosition=FormStartPosition.Manual;Location=new Point(-12000,-12000);ShowInTaskbar=false;
        Show();Application.DoEvents();
        VerifyHeader();
        if(!borderSuppressed)throw new Exception("Failed to apply dark frame");
        if(!full){TestArea(860,580);TestArea(800,580);}
        if(full){
            foreach(int i in new[]{6,0,1,2,3,4,5,7,8}){
                ShowPage(i);Application.DoEvents();Snap("page"+i);WheelTest(this);
            }
            foreach(string id in RaceSettings.ids){var r=RaceSettings.Load(id);ControlRoom.ValidateRoom(r,id);}
            ShowPage(6);
            ExerciseShortcuts();
            int oldLap=(int)lap.Value;
            var plus=lap.Parent.Controls.OfType<Button>().Single(c=>c.Text=="+");plus.PerformClick();
            if(lap.Value!=oldLap+1||settings["Laps"]!=oldLap+1)throw new Exception("Step failed");
            lap.Value=oldLap;
            var beforeDrop=own.SelectedIndex;
            SendMessage(own.Handle,0x100,(IntPtr)(int)Keys.Down,IntPtr.Zero);
            SendMessage(own.Handle,0x101,(IntPtr)(int)Keys.Down,IntPtr.Zero);
            if(own.SelectedIndex==beforeDrop&&beforeDrop<own.Items.Count-1)throw new Exception("Keyboard blocked");
            for(int j=0;j<45;j++){own.SelectedIndex=j%own.Items.Count;Application.DoEvents();}
            WaitPreview(()=>cars[0].PreviewReady);
            if(cars[0].PreviewId!=settings.hostModel+"|"+settings.hostSkin)throw new Exception("Stale preview");
            CaptureDialog(typeof(VideoSettings),"video");CaptureDialog(typeof(Visibility),"fog");
            TestArea(1202,720);TestArea(1090,620);TestArea(1024,680);TestArea(930,605);TestArea(890,660);
            ShowPage(6);lap.Value=7;if(settings["Laps"]!=7||boxes["Laps"].Value!=7)throw new Exception("圈数同步失败");
            // A one-driver profile has no occupied guest slot.
            if(settings.humanCount==1){
                if(guestCard.Visible||invite.Visible)throw new Exception("Unexpected guest slot");
                humans.Value=2;
            }
            if(settings.humanCount<2)throw new Exception("Two driver QA requires a valid grid");
            pos1.Value=2;if(settings.hostSlot==settings.guestSlot)throw new Exception("同位冲突");
            invite.Checked=true;Snap("invite");
            foreach(int k in new[]{4,1,2,3,0,5}){venue=k;settings=RaceSettings.Load(Id);RefreshForm();Snap("venue"+k);}
            if(Id!="lmp2"||ids.Length!=4||own.Items.Count!=4||guest.Items.Count!=4)throw new Exception("LMP2 car pool");
            lap.Text="150";lap.Commit();if(settings["Laps"]!=150)throw new Exception("manual 150");
            lap.Text="170";lap.Commit();if(lap.Value!=150)throw new Exception("lap clamp");
            lap.Text="6";var key=Message.Create(lap.Handle,0x100,(IntPtr)27,IntPtr.Zero);lap.PreProcessMessage(ref key);if(lap.Text!="150")throw new Exception("Esc");
            lap.Value=5;humans.Text="10";humans.Commit();count.Text="14";count.Commit();
            if(settings.humanCount!=10||settings.aiCount!=14)throw new Exception("manual grid");
            humans.Value=2;count.Value=15;CheckResize();TestRoster();
            venue=4;settings=RaceSettings.Load(Id);RefreshForm();
            count.Value=20;ShowPage(1);SelectBot(19);Snap("drivers20");
            ShowPage(6);humans.Value=1;
            if(settings.Total!=21||!singleCard.Visible||guestCard.Visible||invite.Checked||invite.Visible)throw new Exception("Single driver settings");
            count.Value=0;if(pos1.Value!=1||pos1.Maximum!=1)throw new Exception("Single grid");
            count.Value=20;Snap("single");
            humans.Value=20;
            if(settings.humanCount!=20||settings.aiCount!=4||count.Maximum!=4||!seat.Visible||invite.Visible||seat.Items.Count!=19)throw new Exception("20 drivers / 4 AI");
            seat.SelectedIndex=18;guest.SelectedIndex=own.SelectedIndex;
            if(guestPaint.Items.Count>1)guestPaint.SelectedIndex=1;
            var chosenSkin=settings.HumanSkin(19);
            pos2.Value=pos1.Value;
            if(settings.HumanSlot(19)==settings.hostSlot||settings.HumanModel(19)!=settings.hostModel||seatIndex!=19)throw new Exception("Seat 20 selection");
            seat.SelectedIndex=0;seat.SelectedIndex=18;
            if(settings.HumanSkin(19)!=chosenSkin||pos2.Value!=settings.HumanSlot(19)||guest.SelectedIndex!=own.SelectedIndex)throw new Exception("Seat 20 persistence");
            Snap("multi20");WheelTest(this);
            humans.Value=2;count.Value=20;
            if(settings.humanCount!=2||seat.Visible||!invite.Visible||!guestCard.Visible)throw new Exception("Two drivers");
            settings.SetTrack(TrackData.Get("magione"));RefreshForm();if(settings.aiCount!=16||pos1.Maximum!=18)throw new Exception("赛道上限错误");
            count.Value=0;ShowPage(6);if(settings.Total!=2||pos2.Maximum!=2)throw new Exception("零 AI 测试失败");
            foreach(var track in TrackData.All){
                if(track.Kind=="mod"||track.LocalMod)continue;
                settings.SetTrack(track);RefreshForm();
            }
            var freeCfg=RaceSettings.Defaults("free");
            ControlRoom.ValidateRoom(freeCfg,"free");
            int probeTop;
            var probeProfile=ModCatalog.BuildVehicleProfile(freeCfg.hostModel,out probeTop);
            if(!probeProfile.Contains("GearRpmPerKph:")||probeTop<80)throw new Exception("Auto vehicle profile failed");
            string fakeHash=new string('A',64);
            string fakeManifest="{\"version\":\"9.9.0\",\"notes\":\"test\",\"universal\":{\"sha256\":\""+fakeHash+"\",\"size\":1024,\"urls\":[\"https://github.com/MaxQ-42/AC-Multiplayer-AI/releases/download/v9.9.0/ACMultiplayerAI-9.9.0.exe\"]}}";
            var parsed=Updater.ParseManifest(fakeManifest,"");
            if(!Updater.IsNewer(parsed.version,AppFiles.Version)||Updater.IsNewer("6.2",AppFiles.Version))throw new Exception("Updater version compare failed");
            using(var picker=new CourseDialog(TrackData.All[0],"tcr")){
                picker.StartPosition=FormStartPosition.Manual;picker.Location=new Point(-12000,-12000);picker.Show();Application.DoEvents();
                var list=AllVisible(picker).OfType<CourseList>().Single();
                var router=new WheelRouter();var msg=Message.Create(list.Handle,0x20a,(IntPtr)(-120<<16),IntPtr.Zero);
                list.TopIndex=0;int chosen=list.SelectedIndex;WheelRouter.TestHit=list.Handle;
                try{router.PreFilterMessage(ref msg);}finally{WheelRouter.TestHit=IntPtr.Zero;}
                if(list.SelectedIndex!=chosen||(list.TopIndex==0&&SystemInformation.MouseWheelScrollLines!=0))throw new Exception("Track list focus");
                var rail=AllVisible(picker).OfType<CourseRail>().Single();rail.TestInput();
                var filter=AllVisible(picker).OfType<TextBox>().Single();
                filter.Text="ks_nordschleife-endurance_cup";Application.DoEvents();
                if(list.Items.Count!=1||list.TopIndex!=0)throw new Exception("Single search");
                filter.Text="no such circuit 0206";Application.DoEvents();if(list.Items.Count!=0)throw new Exception("Empty search");
                filter.Clear();Application.DoEvents();
                int sweep=Math.Min(45,list.Items.Count);
                for(int j=0;j<sweep;j++){list.SelectedIndex=j;Application.DoEvents();}
                list.SelectedIndex=0;list.TopIndex=0;WaitPreview(()=>picker.PreviewReady);
                using(var shot=new Bitmap(picker.Width,picker.Height)){picker.DrawToBitmap(shot,new Rectangle(0,0,shot.Width,shot.Height));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tracks.png"));}
                picker.Close();
            }
            using(var cp=new CarPickerDialog(Garage.All.Keys.ToArray(),freeCfg.hostModel,"选择车辆")){
                cp.StartPosition=FormStartPosition.Manual;cp.Location=new Point(-12000,-12000);cp.Show();Application.DoEvents();
                using(var shot=new Bitmap(cp.Width,cp.Height)){cp.DrawToBitmap(shot,new Rectangle(0,0,shot.Width,shot.Height));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"carpicker.png"));}
                cp.SelectFacetTab(1);Application.DoEvents();
                using(var shot=new Bitmap(cp.Width,cp.Height)){cp.DrawToBitmap(shot,new Rectangle(0,0,shot.Width,shot.Height));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"carpicker_flags.png"));}
                cp.Close();
            }
            using(var gm=new GroupManagerDialog(new[]{freeCfg.hostModel,freeCfg.guestModel},"spa")){
                gm.StartPosition=FormStartPosition.Manual;gm.Location=new Point(-12000,-12000);gm.Show();Application.DoEvents();
                using(var shot=new Bitmap(gm.Width,gm.Height)){gm.DrawToBitmap(shot,new Rectangle(0,0,shot.Width,shot.Height));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"groups.png"));}
                gm.Close();
            }
            using(var sg=new SaveGroupDialog("F1 2026","斯帕 · 大奖赛",new[]{freeCfg.hostModel,freeCfg.guestModel},"free")){
                sg.StartPosition=FormStartPosition.Manual;sg.Location=new Point(-12000,-12000);sg.Show();Application.DoEvents();
                using(var shot=new Bitmap(sg.Width,sg.Height)){sg.DrawToBitmap(shot,new Rectangle(0,0,shot.Width,shot.Height));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"savegroup.png"));}
                sg.Close();
            }
            using(var ud=new UpdateDialog(false,null,null)){
                ud.StartPosition=FormStartPosition.Manual;ud.Location=new Point(-12000,-12000);ud.Show();Application.DoEvents();
                using(var shot=new Bitmap(ud.Width,ud.Height)){ud.DrawToBitmap(shot,new Rectangle(0,0,shot.Width,shot.Height));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"updater.png"));}
                ud.Close();
            }
            if(F1Calendar.AvailableCars().Length>0){
                venue=Array.FindIndex(groupList,g=>g.id==F1Calendar.GroupId);
                settings=RaceSettings.Load(Id);RefreshForm();ShowPage(6);Snap("f1_2027");
                using(var f1Picker=new CourseDialog(settings.Course,Id,2)){
                    f1Picker.StartPosition=FormStartPosition.Manual;f1Picker.Location=new Point(-12000,-12000);f1Picker.Show();Application.DoEvents();
                    WaitPreview(()=>f1Picker.PreviewReady);
                    using(var shot=new Bitmap(f1Picker.Width,f1Picker.Height)){f1Picker.DrawToBitmap(shot,new Rectangle(0,0,shot.Width,shot.Height));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tracks_f1_2027.png"));}
                    f1Picker.Close();
                }
            }
            using(var f3Picker=new CourseDialog(TrackData.Find(F3Pack.DefaultTrackKey())??TrackData.All[0],F3Pack.GroupId,2)){
                f3Picker.StartPosition=FormStartPosition.Manual;f3Picker.Location=new Point(-12000,-12000);f3Picker.Show();Application.DoEvents();
                WaitPreview(()=>f3Picker.PreviewReady);
                using(var shot=new Bitmap(f3Picker.Width,f3Picker.Height)){f3Picker.DrawToBitmap(shot,new Rectangle(0,0,shot.Width,shot.Height));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tracks_f3.png"));}
                f3Picker.Close();
            }
            using(var ksPicker=new CourseDialog(TrackData.Find(KunosStreetPacks.DefaultTrackKey("ks_super"))??TrackData.All[0],"ks_super",2)){
                ksPicker.StartPosition=FormStartPosition.Manual;ksPicker.Location=new Point(-12000,-12000);ksPicker.Show();Application.DoEvents();
                WaitPreview(()=>ksPicker.PreviewReady);
                using(var shot=new Bitmap(ksPicker.Width,ksPicker.Height)){ksPicker.DrawToBitmap(shot,new Rectangle(0,0,ksPicker.Width,ksPicker.Height));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tracks_kunos.png"));}
                ksPicker.Close();
            }
            int ksIdx=Array.FindIndex(groupList,g=>g.id=="ks_super");
            if(ksIdx>=0){venue=ksIdx;settings=RaceSettings.Load(Id);RefreshForm();ShowPage(6);Snap("ks_super");}
            venue=6;settings=RaceSettings.Load(Id);RefreshForm();ShowPage(6);Snap("freeGroup");
            int f3Idx=Array.FindIndex(groupList,g=>g.id==F3Pack.GroupId);
            if(f3Idx>=0){venue=f3Idx;settings=RaceSettings.Load(Id);RefreshForm();ShowPage(6);Snap("f3_2026");}
#if QA
            int geely=Array.FindIndex(groupList,g=>g.id==DihaoPack.Id);
            if(geely>=0&&DihaoPack.PlayerCars().Length==2&&TrackData.Find(DihaoPack.Track)!=null){
                venue=geely;settings=RaceSettings.Defaults(Id);RefreshForm();
                ShowPage(0);Snap("dihao_grid");
                ShowPage(1);SelectBot(14);Snap("dihao_opponents");
            }
#endif
            ShowPage(7);
        }
        var rtest=new Race(full,full?"nls":null,false,false);
        Mount(rtest);
        if(!full){
            var method=typeof(Race).GetMethod("ShowSelection",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            method.Invoke(rtest,new object[]{new string[]{"NJ5",Guid.NewGuid().ToString("N"),"tcr","tcr_audi_rs3_lms_2021","1","tcr_cupra_leon_competicion","2","4","16_audi_SGP","25_CupraCompetitionteam","17","ks_nordschleife-endurance_cup"}});
        }
        standby.Visible=false;
        if(!full){live.Text="选好车辆、涂装和发车位，点击「确认选择并进入比赛」。";join.Visible=false;stop.Visible=stop.Enabled=true;stop.Text="断开连接";connection.Text="●   选车大厅";connection.ForeColor=Theme.Online;}
        Snap("room");WheelTest(this);if(!full)CheckResize();
        if(!full){
            rtest.DemoSeats();live.Text="每位车手确认一个独立席位，全部到齐后开赛。";Snap("moreSeats");WheelTest(this);
            rtest.Dispose();ended=true;SyncStatus();Snap("ended");
            if(!join.Visible||!quit.Visible||stop.Visible)throw new Exception("Guest controls");
        }
        if(full)Race.TestReservations();
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"wheel.txt"),"OK "+wheelCount);
        Close();
    }
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr hwnd,IntPtr dc,uint flags);
    void Snap(string name){
        WaitPreview(()=>AllVisible(this).OfType<CarImage>().All(v=>v.PreviewReady)&&(!full||circuit.PreviewReady));
        Refresh();Application.DoEvents();System.Threading.Thread.Sleep(65);Application.DoEvents();
        using(var b=new Bitmap(Width,Height)){
            for(int attempt=0;attempt<4;attempt++){
                using(var g=Graphics.FromImage(b)){var hdc=g.GetHdc();try{if(!PrintWindow(Handle,hdc,attempt==3?3u:1u))throw new Exception("Native paint failed");}finally{g.ReleaseHdc(hdc);}}
                bool ok=b.GetPixel(actions.Left+2,actions.Top+2).R>0;
                foreach(var drop in AllVisible(this).Where(k=>k is ComboBox||k is DarkButton)){
                    var qp=PointToClient(drop.PointToScreen(new Point(6,drop.Height/2)));
                    if(workPane.Bounds.Contains(qp)&&b.GetPixel(qp.X,qp.Y).R==0)ok=false;
                }
                if(ok)break;
                if(attempt==3)throw new Exception("Incomplete native rendering on "+name);
                Refresh();Application.DoEvents();System.Threading.Thread.Sleep(45);
            }
            b.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png"));
        }
    }
#endif
}
