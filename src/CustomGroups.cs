using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public sealed class GroupEntry {
    public string id;
    public string name;
    public string defaultTrack;
    public string[] cars;
    [ScriptIgnore] public bool builtIn;
    public override string ToString(){return name??id;}
}

public static class GroupStore {
    static readonly JavaScriptSerializer json=new JavaScriptSerializer();
    static List<GroupEntry> customCache;
    static string FilePath{get{return Path.Combine(AppFiles.Root,"profiles","custom-groups.json");}}

    public static readonly GroupEntry[] Classics={
        new GroupEntry{id="nls",name="GT-R 街车",defaultTrack="ks_nordschleife-endurance_cup",builtIn=true},
        new GroupEntry{id="nlsgt",name="GT 混合组",defaultTrack="ks_nordschleife-endurance_cup",builtIn=true},
        new GroupEntry{id="spa",name="GT 经典组",defaultTrack="spa",builtIn=true},
        new GroupEntry{id="silverstone",name="SF26 方程式",defaultTrack="ks_silverstone-silverstone_f1_2026",builtIn=true},
        new GroupEntry{id="tcr",name="TCR Virtual",defaultTrack="ks_nordschleife-endurance_cup",builtIn=true},
        new GroupEntry{id="lmp2",name="LMP2 · ORECA",defaultTrack="spa",builtIn=true},
        new GroupEntry{id="free",name="自由混选 · 全部车辆",defaultTrack="spa",cars=new string[0],builtIn=true}
    };

    public static bool IsClassicSix(string id){
        return id=="nls"||id=="nlsgt"||id=="spa"||id=="silverstone"||id=="tcr"||id=="lmp2";
    }
    public static bool IsDynamic(string id){
        return !string.IsNullOrEmpty(id)&&!IsClassicSix(id);
    }

    public static List<GroupEntry> LoadCustom(){
        if(customCache!=null)return customCache;
        var list=new List<GroupEntry>();
        try{
            if(File.Exists(FilePath)){
                var loaded=json.Deserialize<List<GroupEntry>>(File.ReadAllText(FilePath,Encoding.UTF8));
                if(loaded!=null){
                    var seen=new HashSet<string>(Classics.Select(c=>c.id),StringComparer.OrdinalIgnoreCase);
                    foreach(var g in loaded){
                        if(g==null||string.IsNullOrWhiteSpace(g.id)||string.IsNullOrWhiteSpace(g.name))continue;
                        if(!Regex.IsMatch(g.id,@"^custom_[a-z0-9_]{2,32}$"))continue;
                        if(!seen.Add(g.id))continue;
                        g.name=g.name.Trim();
                        g.cars=(g.cars??new string[0]).Where(c=>!string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        if(string.IsNullOrWhiteSpace(g.defaultTrack))g.defaultTrack="spa";
                        g.builtIn=false;
                        list.Add(g);
                    }
                }
            }
        }catch{}
        customCache=list;
        return customCache;
    }

    public static void SaveCustom(List<GroupEntry> items){
        var clean=new List<GroupEntry>();
        var seen=new HashSet<string>(Classics.Select(c=>c.id),StringComparer.OrdinalIgnoreCase);
        foreach(var g in items){
            if(g==null||string.IsNullOrWhiteSpace(g.name))continue;
            string id=string.IsNullOrWhiteSpace(g.id)||!Regex.IsMatch(g.id,@"^custom_[a-z0-9_]{2,32}$")
                ?"custom_"+Guid.NewGuid().ToString("N").Substring(0,8):g.id;
            if(!seen.Add(id))continue;
            clean.Add(new GroupEntry{
                id=id,name=g.name.Trim(),
                defaultTrack=string.IsNullOrWhiteSpace(g.defaultTrack)?"spa":g.defaultTrack,
                cars=(g.cars??new string[0]).Where(c=>!string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                builtIn=false
            });
        }
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
        string tmp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,json.Serialize(clean),new UTF8Encoding(false));
        if(File.Exists(FilePath))File.Replace(tmp,FilePath,null);else File.Move(tmp,FilePath);
        customCache=clean;
    }

    public static GroupEntry[] All(){
        return Classics.Concat(LoadCustom()).ToArray();
    }

    public static GroupEntry Find(string id){
        if(string.IsNullOrEmpty(id))return null;
        return All().FirstOrDefault(g=>string.Equals(g.id,id,StringComparison.OrdinalIgnoreCase));
    }

    public static string PresetFolderFor(string id){
        return IsClassicSix(id)?id:"custom";
    }

    public static string[] CarPoolFor(string id){
        if(id=="silverstone")return new[]{"ferrari_sf26"};
        if(id=="lmp2")return RaceSettings.Prototypes;
        if(id=="tcr")return RaceSettings.Touring;
        if(id=="nls")return RaceSettings.Supercars;
        if(id=="nlsgt"||id=="spa"){
            return Garage.All.Values.Where(v=>v.builtIn&&v.group!="tcr"&&v.group!="lmp2")
                .OrderBy(g=>g.group=="road"?0:g.group=="sport"?1:2).ThenBy(g=>g.name).Select(g=>g.id).ToArray();
        }
        var custom=Find(id);
        if(custom!=null&&custom.cars!=null&&custom.cars.Length>0){
            var valid=custom.cars.Where(c=>Garage.All.ContainsKey(c)).ToArray();
            if(valid.Length>0)return valid;
        }
        return Garage.All.Values.OrderBy(g=>g.name,StringComparer.OrdinalIgnoreCase).Select(g=>g.id).ToArray();
    }
}

internal sealed class CarPickerDialog:Form {
    ListBox list;
    TextBox filter;
    DarkButton[] tabs;
    CarImage preview;
    Label count,title,meta,idLabel;
    Button accept;
    string[] pool;
    int tabMode; // 0=all, 1=mod, 2=builtin
    bool searching;
    internal string Selected;
    internal CarPickerDialog(string[] allowedIds,string currentId,string heading="选择车辆"){
        pool=allowedIds??new string[0];
        SuspendLayout();
        LocalAppearance.Window(this,heading,new Size(840,552));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},24,22,4,24);
        Theme.LabelAt(this,heading,36,14,240,38,16,true,Theme.Text);
        count=Theme.LabelAt(this,"",290,20,524,28,9.5f,false,Theme.Dim);count.TextAlign=ContentAlignment.MiddleRight;

        var bar=Theme.PanelAt(this,24,66,420,40);
        Theme.LabelAt(bar,"\uE721",12,6,22,26,10.5f,false,Theme.Dim).Font=Theme.Icons(10.5f);
        filter=Theme.Add(bar,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(10.5f),AccessibleName="搜索车型、品牌或目录名"},42,9,322,26);
        var prompt=Theme.LabelAt(bar,"搜索车名、品牌、组别或目录 ID",40,5,322,30,9.5f,false,Theme.Muted);
        prompt.BringToFront();prompt.MouseDown+=(o,e)=>filter.Focus();
        var clear=Theme.Btn(bar,"清空",368,4,46,32,()=>{filter.Clear();filter.Focus();},false);
        ((DarkButton)clear).Flat=true;clear.Font=Theme.Face(9);clear.Visible=false;
        filter.GotFocus+=(o,e)=>prompt.Visible=false;filter.LostFocus+=(o,e)=>prompt.Visible=filter.TextLength==0;

        string[] tabNames={"全部","模组车","内置/官方"};
        tabs=new DarkButton[3];
        for(int i=0;i<3;i++){
            int m=i;
            var tb=(DarkButton)Theme.Btn(this,tabNames[i],24+i*104,114,98,30,()=>{tabMode=m;UpdateTabs();Search(Selected);},false);
            tb.Subtle=true;tb.Font=Theme.Face(9,true);tabs[i]=tb;
        }
        UpdateTabs();

        list=Theme.Add(this,new ListBox{AccessibleName="车辆列表",Font=Theme.Face(9.8f),DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=40,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card},24,152,420,350);
        DarkScroll.Attach(list);
        list.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=list.Items.Count)return;
            string cid=(string)list.Items[e.Index];
            var g=Garage.All[cid];
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(61,27,35):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            if(sel)using(var b=new SolidBrush(Theme.Accent))e.Graphics.FillRectangle(b,0,e.Bounds.Y,3,e.Bounds.Height);
            Theme.Draw(e.Graphics,g.name,Theme.Face(9.8f,true),sel?Theme.Hot:Theme.Text,12,e.Bounds.Y+2,315,20);
            string subLine=(string.IsNullOrEmpty(g.brand)?g.group:g.brand)+" · "+g.shift+(g.builtIn?"":" · Mod");
            Theme.Draw(e.Graphics,subLine,Theme.Face(8.5f),Theme.Muted,12,e.Bounds.Y+21,315,16);
            Theme.Draw(e.Graphics,g.builtIn?"内置":"Mod",Theme.Face(8.3f),g.builtIn?Theme.Muted:Theme.Online,332,e.Bounds.Y,66,40,true);
        };
        Theme.LabelAt(this,"单击预览，双击确认。按 Esc 取消。",24,510,420,24,9f,false,Theme.Muted);

        var rightCard=Theme.PanelAt(this,460,66,356,396);
        preview=Theme.Add(rightCard,new CarImage{GarageView=true},0,0,356,216);
        title=Theme.LabelAt(rightCard,"",16,226,324,34,12.5f,true,Theme.Text);
        meta=Theme.LabelAt(rightCard,"",16,264,324,52,9.5f,false,Theme.Dim);meta.TextAlign=ContentAlignment.TopLeft;
        Theme.Line(rightCard,16,324,324);
        idLabel=Theme.LabelAt(rightCard,"",16,334,324,50,8.8f,false,Theme.Muted);idLabel.TextAlign=ContentAlignment.TopLeft;

        var cancel=Theme.Btn(this,"取消",460,478,120,44,()=>Close(),false);((DarkButton)cancel).Subtle=true;
        accept=Theme.Btn(this,"使用此车型",592,478,224,44,Choose,true);
        AcceptButton=accept;CancelButton=cancel;
        list.SelectedIndexChanged+=(o,e)=>{if(!searching)UpdatePreview();};
        list.MouseDoubleClick+=(o,e)=>{if(e.Button==MouseButtons.Left&&list.IndexFromPoint(e.Location)>=0)Choose();};
        filter.KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Down&&list.Items.Count>0){list.Focus();e.SuppressKeyPress=true;}};
        filter.TextChanged+=(o,e)=>{clear.Visible=filter.TextLength>0;Search(Selected);};
        Shown+=(o,e)=>{filter.Focus();prompt.Visible=filter.TextLength==0;};
        Search(currentId);
        ResumeLayout(true);
    }
    void UpdateTabs(){for(int i=0;i<3;i++){tabs[i].Selected=i==tabMode;tabs[i].Invalidate();}}
    void Search(string keep){
        searching=true;list.BeginUpdate();
        try{
            list.Items.Clear();
            string term=filter.Text.Trim();
            foreach(string cid in pool){
                Garage g;if(!Garage.All.TryGetValue(cid,out g))continue;
                if(tabMode==1&&g.builtIn)continue;
                if(tabMode==2&&!g.builtIn)continue;
                if(term.Length>0){
                    string hay=g.name+" "+g.id+" "+g.brand+" "+g.group+" "+g.shift+" "+g.tagsText;
                    if(hay.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0)continue;
                }
                list.Items.Add(cid);
            }
            if(list.Items.Count>0){
                int idx=keep!=null?list.Items.IndexOf(keep):-1;
                list.SelectedIndex=idx>=0?idx:0;
            }
            count.Text=(term.Length>0?"匹配车型":"可选车型")+"  /  "+list.Items.Count+" 辆";
        }finally{list.EndUpdate();searching=false;}
        UpdatePreview();
    }
    void UpdatePreview(){
        Selected=list.SelectedItem as string;
        accept.Enabled=Selected!=null;
        if(Selected==null){
            title.Text="没有匹配的车辆";meta.Text="换个关键词或切换上方筛选标签。";idLabel.Text="";return;
        }
        var g=Garage.All[Selected];
        var skins=Garage.SkinsFor(Selected);
        preview.Driver=string.IsNullOrEmpty(g.brand)?g.group.ToUpperInvariant():g.brand;
        preview.Position=g.builtIn?"":"MOD";
        preview.ShowCar(Selected,skins.Length>0?skins[0]:"");
        title.Text=g.name;
        meta.Text="变速箱 "+g.shift+"  ·  极速约 "+g.top+" km/h  ·  "+skins.Length+" 款涂装"+(string.IsNullOrEmpty(g.tagsText)?"":"\r\n标签："+g.tagsText);
        idLabel.Text="目录编号："+g.id;
    }
    void Choose(){if(Selected!=null){DialogResult=DialogResult.OK;Close();}}
}

internal sealed class GroupManagerDialog:Form {
    ListBox groupList,carList;
    TextBox nameBox,searchBox;
    Label summaryLabel,statsLabel;
    DarkButton[] filterBtns;
    Button delBtn,saveBtn,useBtn;
    List<GroupEntry> groups;
    HashSet<string> checkedCars=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string[] allCarIds;
    int filterMode; // 0=all, 1=checked, 2=mod, 3=builtin
    bool loading;
    internal string ActivateGroupId;
    internal bool Changed;

    internal GroupManagerDialog(){
        groups=GroupStore.LoadCustom().Select(g=>new GroupEntry{
            id=g.id,name=g.name,defaultTrack=g.defaultTrack,
            cars=(g.cars??new string[0]).ToArray()
        }).ToList();
        allCarIds=Garage.All.Values.OrderBy(g=>g.name,StringComparer.OrdinalIgnoreCase).Select(g=>g.id).ToArray();
        SuspendLayout();
        LocalAppearance.Window(this,"自定义比赛组别",new Size(896,592));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},24,20,4,24);
        Theme.LabelAt(this,"自定义比赛组别",36,12,260,38,16,true,Theme.Text);
        statsLabel=Theme.LabelAt(this,"",300,18,570,26,9.2f,false,Theme.Dim);statsLabel.TextAlign=ContentAlignment.MiddleRight;

        // Left column: custom groups list
        var leftCard=Theme.PanelAt(this,24,62,250,454);
        Theme.LabelAt(leftCard,"我的自定义组别",14,12,180,24,10,true,Theme.Text);
        groupList=Theme.Add(leftCard,new ListBox{Font=Theme.Face(9.8f),DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=38,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card},8,42,234,306);
        DarkScroll.Attach(groupList);
        groupList.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=groupList.Items.Count)return;
            var g=(GroupEntry)groupList.Items[e.Index];
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(61,27,35):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            if(sel)using(var b=new SolidBrush(Theme.Accent))e.Graphics.FillRectangle(b,0,e.Bounds.Y,3,e.Bounds.Height);
            Theme.Draw(e.Graphics,g.name,Theme.Face(9.8f,true),sel?Theme.Hot:Theme.Text,12,e.Bounds.Y+2,212,19);
            int n=g.cars==null?0:g.cars.Length;
            Theme.Draw(e.Graphics,n==0?"全车库自由选":n+" 款指定车型",Theme.Face(8.4f),Theme.Muted,12,e.Bounds.Y+20,212,15);
        };
        Theme.Btn(leftCard,"+ 新建组别",12,358,112,36,AddNewGroup,true);
        delBtn=Theme.Btn(leftCard,"删除组别",130,358,108,36,DeleteGroup,false);((DarkButton)delBtn).Subtle=true;
        var rescan=Theme.Btn(leftCard,"刷新本机车库与赛道",12,404,226,36,RescanLocal,false);((DarkButton)rescan).Subtle=true;

        // Right column: editor
        var rightCard=Theme.PanelAt(this,288,62,584,454);
        Theme.LabelAt(rightCard,"组别名称",16,14,80,26,9.5f,true,Theme.Dim);
        var nameWrap=Theme.PanelAt(rightCard,98,10,270,34);
        nameBox=Theme.Add(nameWrap,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(10.5f,true)},10,7,250,22);
        summaryLabel=Theme.LabelAt(rightCard,"",376,14,194,26,9f,false,Theme.Dim);summaryLabel.TextAlign=ContentAlignment.MiddleRight;

        var searchWrap=Theme.PanelAt(rightCard,16,54,300,34);
        Theme.LabelAt(searchWrap,"\uE721",10,5,20,24,10,false,Theme.Dim).Font=Theme.Icons(10);
        searchBox=Theme.Add(searchWrap,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(9.8f)},34,7,256,22);
        var sprompt=Theme.LabelAt(searchWrap,"搜索车名、品牌、组别或目录 ID",32,4,256,26,9f,false,Theme.Muted);
        sprompt.BringToFront();sprompt.MouseDown+=(o,e)=>searchBox.Focus();
        searchBox.GotFocus+=(o,e)=>sprompt.Visible=false;searchBox.LostFocus+=(o,e)=>sprompt.Visible=searchBox.TextLength==0;

        string[] fnames={"全部","已勾选","模组车","内置"};
        filterBtns=new DarkButton[4];
        for(int i=0;i<4;i++){
            int m=i;
            var fb=(DarkButton)Theme.Btn(rightCard,fnames[i],324+i*62,55,58,32,()=>{filterMode=m;UpdateFilters();PopulateCars();},false);
            fb.Subtle=true;fb.Font=Theme.Face(8.8f,true);filterBtns[i]=fb;
        }
        UpdateFilters();

        carList=Theme.Add(rightCard,new ListBox{Font=Theme.Face(9.5f),DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=34,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card},16,96,552,302);
        DarkScroll.Attach(carList);
        carList.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=carList.Items.Count)return;
            string cid=(string)carList.Items[e.Index];
            var g=Garage.All[cid];
            bool chk=checkedCars.Contains(cid);
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(46,30,36):chk?Color.FromArgb(30,34,42):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            Theme.Surface(e.Graphics,new RectangleF(10,e.Bounds.Y+8,18,18),chk?Theme.Red:Theme.Inset,chk?Theme.Accent:Theme.Edge,4);
            if(chk)Theme.Draw(e.Graphics,"\uE73E",Theme.Icons(9),Theme.Text,10,e.Bounds.Y+8,18,18,true);
            Theme.Draw(e.Graphics,g.name,Theme.Face(9.5f,chk),chk?Theme.Text:Theme.Dim,38,e.Bounds.Y,310,34);
            Theme.Draw(e.Graphics,(string.IsNullOrEmpty(g.brand)?g.group:g.brand)+" · "+g.shift,Theme.Face(8.6f),Theme.Muted,352,e.Bounds.Y,130,34);
            Theme.Draw(e.Graphics,g.builtIn?"内置":"Mod",Theme.Face(8.3f),g.builtIn?Theme.Muted:Theme.Online,486,e.Bounds.Y,44,34,true);
        };
        carList.MouseDown+=(o,e)=>{
            int idx=carList.IndexFromPoint(e.Location);
            if(idx>=0&&idx<carList.Items.Count&&groupList.SelectedIndex>=0){
                ToggleCar((string)carList.Items[idx]);
                carList.Invalidate(carList.GetItemRectangle(idx));
            }
        };
        carList.KeyDown+=(o,e)=>{
            if(e.KeyCode==Keys.Space&&carList.SelectedItem is string&&groupList.SelectedIndex>=0){
                e.SuppressKeyPress=true;
                ToggleCar((string)carList.SelectedItem);
                carList.Invalidate();
            }
        };

        var checkShown=Theme.Btn(rightCard,"全选当前筛选",16,408,118,34,()=>{
            if(groupList.SelectedIndex<0)return;
            foreach(string cid in carList.Items)checkedCars.Add(cid);
            SyncCurrentGroup();carList.Invalidate();
        },false);((DarkButton)checkShown).Subtle=true;checkShown.Font=Theme.Face(9);
        var clearSel=Theme.Btn(rightCard,"清空勾选",142,408,96,34,()=>{
            if(groupList.SelectedIndex<0)return;
            checkedCars.Clear();SyncCurrentGroup();carList.Invalidate();
        },false);((DarkButton)clearSel).Subtle=true;clearSel.Font=Theme.Face(9);
        Theme.LabelAt(rightCard,"留空勾选表示本组可选全部本机车辆",250,408,318,34,8.8f,false,Theme.Muted).TextAlign=ContentAlignment.MiddleRight;

        // Footer
        Theme.LabelAt(this,"提示：新装任何 Mod 车或赛道后点「刷新本机车库与赛道」即可直接加入自定义组别。",24,532,480,34,9f,false,Theme.Muted);
        var closeBtn=Theme.Btn(this,"关闭",516,530,104,40,()=>Close(),false);((DarkButton)closeBtn).Subtle=true;
        useBtn=Theme.Btn(this,"保存并使用",630,530,118,40,()=>{SaveAll(true);},false);((DarkButton)useBtn).Subtle=true;
        saveBtn=Theme.Btn(this,"保存全部",758,530,114,40,()=>{SaveAll(false);},true);
        CancelButton=closeBtn;

        groupList.SelectedIndexChanged+=(o,e)=>{if(!loading)LoadSelectedGroup();};
        nameBox.TextChanged+=(o,e)=>{if(!loading)SyncCurrentGroup();};
        searchBox.TextChanged+=(o,e)=>PopulateCars();

        UpdateStats();
        RefreshGroupList(groups.Count>0?0:-1);
        ResumeLayout(true);
    }

    void UpdateStats(){
        int mods=Garage.All.Values.Count(c=>!c.builtIn);
        int modTracks=TrackData.All.Count(t=>t.LocalMod);
        statsLabel.Text="本机共 "+Garage.All.Count+" 辆车（含 "+mods+" 辆 Mod）  ·  "+TrackData.All.Count+" 个赛道布局（含 "+modTracks+" 个 Mod）";
    }
    void UpdateFilters(){for(int i=0;i<4;i++){filterBtns[i].Selected=i==filterMode;filterBtns[i].Invalidate();}}
    void ToggleCar(string cid){
        if(!checkedCars.Remove(cid))checkedCars.Add(cid);
        SyncCurrentGroup();
    }
    void SyncCurrentGroup(){
        if(groupList.SelectedIndex<0||groupList.SelectedIndex>=groups.Count)return;
        var g=groups[groupList.SelectedIndex];
        g.name=string.IsNullOrWhiteSpace(nameBox.Text)?"未命名组别":nameBox.Text.Trim();
        g.cars=checkedCars.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();
        summaryLabel.Text=g.cars.Length==0?"未勾选（全车库可选）":"已勾选 "+g.cars.Length+" 辆车";
        groupList.Invalidate();
    }
    void RefreshGroupList(int select){
        loading=true;groupList.BeginUpdate();
        try{
            groupList.Items.Clear();
            foreach(var g in groups)groupList.Items.Add(g);
            if(select>=0&&select<groups.Count)groupList.SelectedIndex=select;
        }finally{groupList.EndUpdate();loading=false;}
        LoadSelectedGroup();
    }
    void LoadSelectedGroup(){
        loading=true;
        try{
            bool has=groupList.SelectedIndex>=0&&groupList.SelectedIndex<groups.Count;
            nameBox.Enabled=delBtn.Enabled=useBtn.Enabled=has;
            checkedCars.Clear();
            if(has){
                var g=groups[groupList.SelectedIndex];
                nameBox.Text=g.name;
                if(g.cars!=null)foreach(var c in g.cars)if(Garage.All.ContainsKey(c))checkedCars.Add(c);
                summaryLabel.Text=checkedCars.Count==0?"未勾选（全车库可选）":"已勾选 "+checkedCars.Count+" 辆车";
            }else{
                nameBox.Text="";summaryLabel.Text="请先点击左侧「+ 新建组别」";
            }
        }finally{loading=false;}
        PopulateCars();
    }
    void PopulateCars(){
        carList.BeginUpdate();
        try{
            carList.Items.Clear();
            string term=searchBox.Text.Trim();
            foreach(string cid in allCarIds){
                var g=Garage.All[cid];
                if(filterMode==1&&!checkedCars.Contains(cid))continue;
                if(filterMode==2&&g.builtIn)continue;
                if(filterMode==3&&!g.builtIn)continue;
                if(term.Length>0){
                    string hay=g.name+" "+g.id+" "+g.brand+" "+g.group+" "+g.shift+" "+g.tagsText;
                    if(hay.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0)continue;
                }
                carList.Items.Add(cid);
            }
        }finally{carList.EndUpdate();}
    }
    void AddNewGroup(){
        var g=new GroupEntry{
            id="custom_"+Guid.NewGuid().ToString("N").Substring(0,8),
            name="自定义组别 "+(groups.Count+1),
            defaultTrack="spa",
            cars=new string[0]
        };
        groups.Add(g);
        RefreshGroupList(groups.Count-1);
        nameBox.Focus();nameBox.SelectAll();
    }
    void DeleteGroup(){
        int idx=groupList.SelectedIndex;
        if(idx<0||idx>=groups.Count)return;
        if(MessageBox.Show(this,"删除自定义组别「"+groups[idx].name+"」？","删除组别",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        groups.RemoveAt(idx);
        RefreshGroupList(Math.Min(idx,groups.Count-1));
    }
    void RescanLocal(){
        Cursor=Cursors.WaitCursor;
        try{
            ModCatalog.Refresh();
            allCarIds=Garage.All.Values.OrderBy(g=>g.name,StringComparer.OrdinalIgnoreCase).Select(g=>g.id).ToArray();
            UpdateStats();PopulateCars();Changed=true;
        }finally{Cursor=Cursors.Default;}
    }
    void SaveAll(bool activate){
        SyncCurrentGroup();
        GroupStore.SaveCustom(groups);
        Changed=true;
        if(activate&&groupList.SelectedIndex>=0&&groupList.SelectedIndex<groups.Count){
            ActivateGroupId=groups[groupList.SelectedIndex].id;
            DialogResult=DialogResult.OK;
            Close();
            return;
        }
        MessageBox.Show(this,"自定义组别已保存。","自定义比赛组别",MessageBoxButtons.OK,MessageBoxIcon.Information);
    }
}
