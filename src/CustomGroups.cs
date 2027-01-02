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
    static readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=4*1024*1024};
    static List<GroupEntry> customCache;
    static string FilePath{get{return Path.Combine(AppFiles.Root,"profiles","custom-groups.json");}}

    public static readonly GroupEntry[] Classics=BuildClassics();
    static GroupEntry[] BuildClassics(){
        var list=new List<GroupEntry>{
            new GroupEntry{id="nls",name="GT-R 街车",defaultTrack="ks_nordschleife-endurance_cup",builtIn=true},
            new GroupEntry{id="nlsgt",name="GT 混合组",defaultTrack="ks_nordschleife-endurance_cup",builtIn=true},
            new GroupEntry{id="spa",name="GT 经典组",defaultTrack="spa",builtIn=true},
            new GroupEntry{id="silverstone",name="SF26 方程式",defaultTrack="ks_silverstone-silverstone_f1_2026",builtIn=true},
            new GroupEntry{id="tcr",name="TCR Virtual",defaultTrack="ks_nordschleife-endurance_cup",builtIn=true},
            new GroupEntry{id="lmp2",name="LMP2 · ORECA",defaultTrack="spa",builtIn=true},
            new GroupEntry{id="free",name="自由混选 · 全部车辆",defaultTrack="spa",cars=new string[0],builtIn=true},
            new GroupEntry{id=F1Calendar.GroupId,name=F1Calendar.GroupName,defaultTrack=F1Calendar.Rounds[0].Keys[0],cars=F1Calendar.Cars,builtIn=true}
        };
        list.AddRange(KunosStreetPacks.GroupEntries());
        list.Add(DihaoPack.Entry());
        list.Add(new GroupEntry{id=F3Pack.GroupId,name=F3Pack.GroupName,defaultTrack="melbourne-layout_f1_2026",cars=new[]{F3Pack.PrimaryCarId},builtIn=true});
        return list.ToArray();
    }

    public static void Reload(){customCache=null;}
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
        ProfileSync.Mirror(FilePath);
    }

    public static GroupEntry AddCustomGroup(string name,string defaultTrack,string[] cars){
        var list=LoadCustom().Select(g=>new GroupEntry{
            id=g.id,name=g.name,defaultTrack=g.defaultTrack,cars=(g.cars??new string[0]).ToArray()
        }).ToList();
        string id="custom_"+Guid.NewGuid().ToString("N").Substring(0,8);
        var entry=new GroupEntry{
            id=id,
            name=string.IsNullOrWhiteSpace(name)?"自定义比赛组":name.Trim(),
            defaultTrack=string.IsNullOrWhiteSpace(defaultTrack)?"spa":defaultTrack,
            cars=(cars??new string[0]).Where(c=>!string.IsNullOrWhiteSpace(c)&&Garage.All.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            builtIn=false
        };
        list.Add(entry);
        SaveCustom(list);
        return entry;
    }

    public static GroupEntry UpdateCustomGroup(string id,string name,string defaultTrack,string[] cars){
        var list=LoadCustom().Select(g=>new GroupEntry{
            id=g.id,name=g.name,defaultTrack=g.defaultTrack,cars=(g.cars??new string[0]).ToArray()
        }).ToList();
        var target=list.FirstOrDefault(g=>string.Equals(g.id,id,StringComparison.OrdinalIgnoreCase));
        if(target==null)return AddCustomGroup(name,defaultTrack,cars);
        if(!string.IsNullOrWhiteSpace(name))target.name=name.Trim();
        if(!string.IsNullOrWhiteSpace(defaultTrack))target.defaultTrack=defaultTrack;
        if(cars!=null)target.cars=cars.Where(c=>!string.IsNullOrWhiteSpace(c)&&Garage.All.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        SaveCustom(list);
        return target;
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
        if(id==F1Calendar.GroupId)return F1Calendar.AvailableCars();
        if(KunosStreetPacks.IsPack(id))return KunosStreetPacks.AvailableCars(id);
        if(id==F3Pack.GroupId)return F3Pack.CarPool();
        if(id==DihaoPack.Id)return DihaoPack.PlayerCars();
        if(id=="nlsgt"||id=="spa"){
            return Garage.All.Values.Where(v=>v.builtIn&&v.group!="tcr"&&v.group!="lmp2")
                .OrderBy(g=>g.group=="road"?0:g.group=="sport"?1:2).ThenBy(g=>g.name).Select(g=>g.id).ToArray();
        }
        var custom=Find(id);
        if(custom!=null&&custom.cars!=null&&custom.cars.Length>0){
            var valid=Garage.PlayerPool(custom).Where(c=>Garage.All.ContainsKey(c)).ToArray();
            if(valid.Length>0)return valid;
        }
        return Garage.All.Values.OrderBy(g=>g.name,StringComparer.OrdinalIgnoreCase).Select(g=>g.id).ToArray();
    }
}

internal sealed class MetricCard:Control {
    public string Glyph="",Caption="",ValueText="";
    public MetricCard(){DoubleBuffered=true;ResizeRedraw=true;TabStop=false;BackColor=Theme.Card;}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(Theme.Card);
        if(Width<20||Height<20)return;
        Theme.Surface(g,new RectangleF(0.5f,0.5f,Width-1.5f,Height-1.5f),Theme.Inset,Theme.CardEdge,6);
        int x=8;
        if(!string.IsNullOrEmpty(Glyph)){
            Theme.Draw(g,Glyph,Theme.Icons(9.2f),Theme.Hot,8,6,16,16,true);
            x=25;
        }
        Theme.Draw(g,Caption,Theme.Face(8.1f),Theme.Muted,x,5,Width-x-6,16);
        Theme.Draw(g,string.IsNullOrEmpty(ValueText)?"—":ValueText,Theme.Face(10f,true),Theme.Text,8,22,Width-14,Height-24);
    }
}

internal static class CmCatalogUi {
    internal static readonly string[] SeriesFilters={"全部系列","F1 / 方程式","WEC / 原型耐力","IndyCar","GT 赛车","TCR / 房车","超跑 / 街车","拉力 / 漂移","其他赛车"};
    internal sealed class FacetItem {
        public string Key,Label,BadgePath,FlagKey;
        public int Count;
        public override string ToString(){return Label;}
    }
    internal static string CleanTag(string tag){
        return (tag??"").Trim().TrimStart('#').Trim();
    }
    internal static bool CarHasTag(Garage g,string tag){
        if(g==null||g.tags==null||string.IsNullOrEmpty(tag))return false;
        foreach(string t in g.tags)if(string.Equals(CleanTag(t),tag,StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }
    internal static bool TrackHasTag(TrackData t,string tag){
        if(t==null||t.Tags==null||string.IsNullOrEmpty(tag))return false;
        foreach(string s in t.Tags)if(string.Equals(CleanTag(s),tag,StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }
    internal static List<FacetItem> CarFacets(IEnumerable<Garage> cars,int mode){
        var all=cars.ToList();
        var res=new List<FacetItem>();
        res.Add(new FacetItem{Key="",Label=mode==0?"全部品牌":mode==1?"全部地区":"全部标签",FlagKey="",Count=all.Count});
        if(mode==0){
            foreach(var grp in all.GroupBy(c=>string.IsNullOrEmpty(c.brand)?"其他品牌":c.brand,StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key,StringComparer.OrdinalIgnoreCase)){
                string badge=grp.Select(x=>x.badgePath).FirstOrDefault(p=>!string.IsNullOrEmpty(p))??"";
                res.Add(new FacetItem{Key=grp.Key,Label=grp.Key,BadgePath=badge,Count=grp.Count()});
            }
        }else if(mode==1){
            foreach(var grp in all.GroupBy(c=>string.IsNullOrEmpty(c.country)?"":c.country,StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g=>g.Count()).ThenBy(g=>ModCatalog.CountryDisplay(g.Key))){
                string key=string.IsNullOrEmpty(grp.Key)?"__NONE__":grp.Key;
                string label=string.IsNullOrEmpty(grp.Key)?"其他":ModCatalog.CountryDisplay(grp.Key);
                res.Add(new FacetItem{Key=key,Label=label,FlagKey=grp.Key,Count=grp.Count()});
            }
        }else{
            var tagCounts=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var tagDisplay=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var c in all){
                if(c.tags==null)continue;
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var raw in c.tags){
                    string t=CleanTag(raw);
                    if(t.Length<2||t.Length>28||!seen.Add(t))continue;
                    int n;tagCounts.TryGetValue(t,out n);tagCounts[t]=n+1;
                    if(!tagDisplay.ContainsKey(t))tagDisplay[t]=t;
                }
            }
            foreach(var kv in tagCounts.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).Take(90))
                res.Add(new FacetItem{Key=kv.Key,Label=tagDisplay[kv.Key],Count=kv.Value});
        }
        return res;
    }
    internal static List<FacetItem> TrackFacets(IEnumerable<TrackData> tracks,int mode){
        var all=tracks.ToList();
        var res=new List<FacetItem>();
        res.Add(new FacetItem{Key="",Label=mode==0?"全部地区":mode==1?"全部标签":"全部年份",FlagKey="",Count=all.Count});
        if(mode==0){
            foreach(var grp in all.GroupBy(t=>string.IsNullOrEmpty(t.Country)?"":t.Country,StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g=>g.Count()).ThenBy(g=>ModCatalog.CountryDisplay(g.Key))){
                string key=string.IsNullOrEmpty(grp.Key)?"__NONE__":grp.Key;
                string label=string.IsNullOrEmpty(grp.Key)?"其他":ModCatalog.CountryDisplay(grp.Key);
                res.Add(new FacetItem{Key=key,Label=label,FlagKey=grp.Key,Count=grp.Count()});
            }
        }else if(mode==1){
            var tagCounts=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var tagDisplay=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var t in all){
                if(t.Tags==null)continue;
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var raw in t.Tags){
                    string s=CleanTag(raw);
                    if(s.Length<2||s.Length>28||!seen.Add(s))continue;
                    int n;tagCounts.TryGetValue(s,out n);tagCounts[s]=n+1;
                    if(!tagDisplay.ContainsKey(s))tagDisplay[s]=s;
                }
            }
            foreach(var kv in tagCounts.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).Take(80))
                res.Add(new FacetItem{Key=kv.Key,Label=tagDisplay[kv.Key],Count=kv.Value});
        }else{
            foreach(var grp in all.Where(t=>t.Year>0).GroupBy(t=>t.Year).OrderByDescending(g=>g.Key))
                res.Add(new FacetItem{Key=grp.Key.ToString(),Label=grp.Key.ToString(),Count=grp.Count()});
            int noYear=all.Count(t=>t.Year==0);
            if(noYear>0)res.Add(new FacetItem{Key="0",Label="未标年份",Count=noYear});
        }
        return res;
    }
    internal static void DrawFacetRow(Graphics g,Rectangle bounds,FacetItem item,bool selected,int visualMode){
        // visualMode: 0=brand badge, 1=country flag, 2=tag icon, 3=year icon
        using(var b=new SolidBrush(selected?Color.FromArgb(61,27,35):Theme.Card))g.FillRectangle(b,bounds);
        if(selected)using(var b=new SolidBrush(Theme.Accent))g.FillRectangle(b,0,bounds.Y,3,bounds.Height);
        int textX=10;
        if(visualMode==0&&!string.IsNullOrEmpty(item.BadgePath)){
            var thumb=ModCatalog.BadgeThumb(item.BadgePath,20);
            if(thumb!=null){g.DrawImageUnscaled(thumb,10,bounds.Y+(bounds.Height-20)/2);textX=36;}
        }else if(visualMode==1){
            var flag=Flags.Get(item.FlagKey,22,15);
            if(flag!=null){g.DrawImageUnscaled(flag,10,bounds.Y+(bounds.Height-15)/2);textX=38;}
        }else if(visualMode==2&&!string.IsNullOrEmpty(item.Key)){
            Theme.Draw(g,"\uE8EC",Theme.Icons(9),selected?Theme.Hot:Theme.Muted,10,bounds.Y,18,bounds.Height,true);
            textX=30;
        }else if(visualMode==3&&!string.IsNullOrEmpty(item.Key)){
            Theme.Draw(g,"\uE787",Theme.Icons(9),selected?Theme.Hot:Theme.Muted,10,bounds.Y,18,bounds.Height,true);
            textX=30;
        }
        string cnt=item.Count.ToString();
        int cntW=36;
        Theme.Draw(g,item.Label,Theme.Face(9.2f,selected||string.IsNullOrEmpty(item.Key)),selected?Theme.Hot:Theme.Text,textX,bounds.Y,Math.Max(20,bounds.Width-textX-cntW-4),bounds.Height);
        Theme.Draw(g,cnt,Theme.Face(8.4f),selected?Theme.Text:Theme.Muted,bounds.Width-cntW-4,bounds.Y,cntW,bounds.Height,true);
    }
}

// Save current lineup as a NEW custom group OR UPDATE an existing saved custom group!
internal sealed class SaveGroupDialog:Form {
    DarkButton tabNew,tabUpdate;
    ComboBox existingBox;
    TextBox nameBox;
    DarkCheck includeGrid,lockLineupCars;
    Label previewInfo,targetHint;
    readonly List<GroupEntry> existing;
    bool updateMode;
    internal GroupEntry ResultGroup;
    internal bool SaveRaceConfig{get{return includeGrid.Checked;}}
    internal SaveGroupDialog(string suggestedName,string trackName,string[] lineupCars,string currentGroupId){
        string[] distinct=(lineupCars??new string[0]).Where(c=>!string.IsNullOrEmpty(c)&&Garage.All.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        existing=GroupStore.LoadCustom();
        SuspendLayout();
        LocalAppearance.Window(this,"保存或更新比赛组别",new Size(564,432));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},24,20,4,24);
        Theme.LabelAt(this,"保存比赛组别",36,12,240,38,15.5f,true,Theme.Text);

        // Mode toggle: Create New vs Update Existing
        tabNew=(DarkButton)Theme.Btn(this,"+ 存为新组别",288,15,122,32,()=>{SetMode(false);},false);
        tabUpdate=(DarkButton)Theme.Btn(this,"更新已有组别",418,15,122,32,()=>{SetMode(true);},false);
        tabNew.Subtle=tabUpdate.Subtle=true;tabNew.Font=tabUpdate.Font=Theme.Face(9f,true);
        tabUpdate.Enabled=existing.Count>0;

        var card=Theme.PanelAt(this,24,62,516,294);
        targetHint=Theme.LabelAt(card,"目标组别",16,12,484,22,9.2f,true,Theme.Dim);
        existingBox=Theme.Drop(card,existing.Select(g=>g.name).ToArray(),16,38,484);
        existingBox.Visible=false;
        int curIdx=existing.FindIndex(g=>string.Equals(g.id,currentGroupId,StringComparison.OrdinalIgnoreCase));
        if(existing.Count>0)existingBox.SelectedIndex=curIdx>=0?curIdx:0;
        existingBox.SelectedIndexChanged+=(o,e)=>{
            if(updateMode&&existingBox.SelectedIndex>=0&&existingBox.SelectedIndex<existing.Count)
                nameBox.Text=existing[existingBox.SelectedIndex].name;
        };

        var nameWrap=Theme.PanelAt(card,16,38,484,36);
        nameBox=Theme.Add(nameWrap,new TextBox{
            ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,
            Font=Theme.Face(10.6f,true),Text=suggestedName??""
        },10,8,464,22);

        Theme.LabelAt(card,"快捷模板",16,84,68,24,8.6f,false,Theme.Muted);
        string[] presets={"F1 2026","F1 2025","WEC 2025","IndyCar","GT3 混跑"};
        int px=88;
        foreach(string tag in presets){
            string label=tag;
            int w=label=="WEC 2025"?78:label=="GT3 混跑"?74:70;
            var chip=(DarkButton)Theme.Btn(card,label,px,82,w,26,()=>{nameBox.Text=label;nameBox.Focus();nameBox.SelectionStart=nameBox.TextLength;},false);
            chip.Subtle=true;chip.Font=Theme.Face(8.4f,true);
            px+=w+6;
        }

        Theme.Line(card,16,120,484);
        lockLineupCars=Theme.Add(card,new DarkCheck{
            Text="收录当前 "+distinct.Length+" 款车型为专属车池（关闭则全车库可选）",
            Checked=distinct.Length>0,Font=Theme.Face(9.3f,true),ForeColor=Theme.Text,Cursor=Cursors.Hand
        },16,132,484,30);
        includeGrid=Theme.Add(card,new DarkCheck{
            Text="同步保存赛道（"+trackName+"）、圈数、天气与 AI 阵容",
            Checked=true,Font=Theme.Face(9.3f),ForeColor=Theme.Dim,Cursor=Cursors.Hand
        },16,168,484,30);

        string sample=distinct.Length==0?"全车库自由选":string.Join("、",distinct.Take(4).Select(Garage.DisplayName))+(distinct.Length>4?" 等 "+distinct.Length+" 款":"");
        previewInfo=Theme.LabelAt(card,"阵容车型："+sample+"\r\n数据自动保存至本机持久目录，跨版本升级不丢失。",16,208,484,68,8.7f,false,Theme.Muted);
        previewInfo.TextAlign=ContentAlignment.TopLeft;

        var cancel=Theme.Btn(this,"取消",276,370,112,42,()=>Close(),false);((DarkButton)cancel).Subtle=true;
        var ok=Theme.Btn(this,"保存并应用",398,370,142,42,()=>{
            string nm=nameBox.Text.Trim();
            if(string.IsNullOrEmpty(nm)){
                MessageBox.Show(this,"请输入组别名称，例如「F1 2026」或「WEC 2025」。","保存组别",MessageBoxButtons.OK,MessageBoxIcon.Information);
                nameBox.Focus();return;
            }
            string[] carsToSave=lockLineupCars.Checked?distinct:new string[0];
            if(updateMode&&existingBox.SelectedIndex>=0&&existingBox.SelectedIndex<existing.Count){
                ResultGroup=GroupStore.UpdateCustomGroup(existing[existingBox.SelectedIndex].id,nm,"",carsToSave);
            }else{
                ResultGroup=GroupStore.AddCustomGroup(nm,"",carsToSave);
            }
            DialogResult=DialogResult.OK;Close();
        },true);
        AcceptButton=ok;CancelButton=cancel;

        SetMode(curIdx>=0);
        Shown+=(o,e)=>{nameBox.Focus();nameBox.SelectAll();};
        ResumeLayout(true);
    }
    void SetMode(bool isUpdate){
        updateMode=isUpdate&&existing.Count>0;
        tabNew.Selected=!updateMode;tabUpdate.Selected=updateMode;
        tabNew.Invalidate();tabUpdate.Invalidate();
        existingBox.Visible=updateMode;
        nameBox.Parent.Top=updateMode?80:38;
        targetHint.Text=updateMode?"选择要更新的已有组别（下方可同时重命名）":"新组别名称（例如：F1 2026、WEC 2025、IndyCar）";
        if(updateMode&&existingBox.SelectedIndex>=0&&existingBox.SelectedIndex<existing.Count)
            nameBox.Text=existing[existingBox.SelectedIndex].name;
    }
}

// Streamlined, graphical Content Manager 3-pane Car Selector:
// Left: Brand (real badge.png) / Country (crisp Vector Flags!) / Tag
// Middle: Clean car list with brand logo + country flag + compact speed/series pill
// Right: Large preview + brand badge + country flag + 4 visual metric tiles + clickable Tag pills
internal sealed class CarPickerDialog:Form {
    ListBox facetList,list;
    TextBox filter;
    DarkButton[] facetTabs;
    ComboBox seriesBox,yearBox,sortBox;
    CarImage preview;
    PictureBox brandBadge,flagPic;
    Label count,title,subMeta,idLabel;
    MetricCard mPower,mWeight,mTop,mSkins;
    FlowLayoutPanel tagFlow;
    Button accept;
    string[] pool;
    int facetMode; // 0=brand, 1=country, 2=tag
    string activeFacetKey="";
    bool searching,buildingFacets;
    readonly ToolTip tip=new ToolTip{AutoPopDelay=8000,InitialDelay=300};
    internal string Selected;
    internal CarPickerDialog(string[] allowedIds,string currentId,string heading="选择车辆"){
        pool=(allowedIds??new string[0]).Where(c=>Garage.All.ContainsKey(c)).ToArray();
        SuspendLayout();
        LocalAppearance.Window(this,heading,new Size(1068,644));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},22,18,4,24);
        Theme.LabelAt(this,heading,34,10,200,38,16,true,Theme.Text);
        count=Theme.LabelAt(this,"",250,16,794,26,9.5f,false,Theme.Dim);count.TextAlign=ContentAlignment.MiddleRight;

        // Clean top toolbar: Search + 3 dropdowns + 2 icon buttons
        var bar=Theme.PanelAt(this,22,56,374,38);
        Theme.LabelAt(bar,"\uE721",10,5,22,26,10.5f,false,Theme.Dim).Font=Theme.Icons(10.5f);
        filter=Theme.Add(bar,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(10f),AccessibleName="搜索车型、品牌、地区、年份或标签"},38,9,288,22);
        var prompt=Theme.LabelAt(bar,"搜索车型 / 品牌 / 地区 / 标签 (如 f1 2026)",36,4,290,30,9f,false,Theme.Muted);
        prompt.BringToFront();prompt.MouseDown+=(o,e)=>filter.Focus();
        var clear=Theme.Btn(bar,"\uE711",332,3,36,30,()=>{filter.Clear();filter.Focus();},false);
        ((DarkButton)clear).Flat=true;clear.Font=Theme.Icons(9f);clear.Visible=false;
        filter.GotFocus+=(o,e)=>prompt.Visible=false;filter.LostFocus+=(o,e)=>prompt.Visible=filter.TextLength==0;

        seriesBox=Theme.Drop(this,CmCatalogUi.SeriesFilters,406,58,158);seriesBox.SelectedIndex=0;seriesBox.AccessibleName="按系列筛选";
        yearBox=Theme.Drop(this,new[]{"全部年份"},572,58,122);yearBox.AccessibleName="按年份筛选";
        sortBox=Theme.Drop(this,new[]{"名称 A-Z","年份 新→旧","极速 高→低","品牌 A-Z"},702,58,126);sortBox.SelectedIndex=0;sortBox.AccessibleName="排序方式";
        var resetBtn=(DarkButton)Theme.Btn(this,"\uE7A7",838,57,38,36,ResetFilters,false);resetBtn.Subtle=true;resetBtn.Font=Theme.Icons(10.5f);
        tip.SetToolTip(resetBtn,"重置全部筛选");
        var rescanBtn=(DarkButton)Theme.Btn(this,"\uE72C",882,57,38,36,()=>{
            Cursor=Cursors.WaitCursor;
            try{
                ModCatalog.Refresh();
                pool=Garage.All.Keys.OrderBy(k=>Garage.All[k].name,StringComparer.OrdinalIgnoreCase).ToArray();
                PopulateYearBox();RebuildFacets("");Search(Selected);
            }finally{Cursor=Cursors.Default;}
        },false);rescanBtn.Subtle=true;rescanBtn.Font=Theme.Icons(10.5f);
        tip.SetToolTip(rescanBtn,"刷新本机 AC 车库");
        var modOnlyBtn=(DarkButton)Theme.Btn(this,"仅 Mod",928,57,116,36,null,false);
        modOnlyBtn.Subtle=true;modOnlyBtn.Font=Theme.Face(9f,true);
        modOnlyBtn.Click+=(o,e)=>{modOnlyBtn.Selected=!modOnlyBtn.Selected;modOnlyBtn.Invalidate();RebuildFacets(activeFacetKey);Search(Selected);};
        this.modOnly=modOnlyBtn;

        // Left pane: Brand (logo) / Country (flag) / Tag
        var leftCard=Theme.PanelAt(this,22,104,218,514);
        string[] fTabs={"品牌","地区","标签"};
        string[] fIcons={"\uE804","\uE774","\uE8EC"};
        facetTabs=new DarkButton[3];
        for(int i=0;i<3;i++){
            int m=i;
            var tb=(DarkButton)Theme.Btn(leftCard,fTabs[i],6+i*69,8,65,28,()=>{facetMode=m;UpdateFacetTabs();RebuildFacets("");Search(Selected);},false);
            tb.Symbol=fIcons[i];tb.Subtle=true;tb.Font=Theme.Face(8.6f,true);facetTabs[i]=tb;
        }
        UpdateFacetTabs();
        facetList=Theme.Add(leftCard,new ListBox{
            AccessibleName="分类筛选列表",Font=Theme.Face(9.1f),DrawMode=DrawMode.OwnerDrawFixed,
            ItemHeight=32,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card
        },4,42,210,466);
        DarkScroll.Attach(facetList);
        facetList.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=facetList.Items.Count)return;
            CmCatalogUi.DrawFacetRow(e.Graphics,e.Bounds,(CmCatalogUi.FacetItem)facetList.Items[e.Index],(e.State&DrawItemState.Selected)!=0,facetMode);
        };
        facetList.SelectedIndexChanged+=(o,e)=>{
            if(buildingFacets)return;
            var fi=facetList.SelectedItem as CmCatalogUi.FacetItem;
            activeFacetKey=fi==null?"":fi.Key;
            Search(Selected);
        };

        // Middle pane: Car list with brand badge + country flag + clean pill
        var midCard=Theme.PanelAt(this,250,104,432,514);
        list=Theme.Add(midCard,new ListBox{
            AccessibleName="车辆列表",Font=Theme.Face(9.6f),DrawMode=DrawMode.OwnerDrawFixed,
            ItemHeight=46,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card
        },4,4,424,506);
        DarkScroll.Attach(list);
        list.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=list.Items.Count)return;
            string cid=(string)list.Items[e.Index];
            var g=Garage.All[cid];
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(61,27,35):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            if(sel)using(var b=new SolidBrush(Theme.Accent))e.Graphics.FillRectangle(b,0,e.Bounds.Y,3,e.Bounds.Height);
            int tx=10;
            var badge=ModCatalog.BadgeThumb(g.badgePath,22);
            if(badge!=null){e.Graphics.DrawImageUnscaled(badge,10,e.Bounds.Y+12);tx=38;}
            Theme.Draw(e.Graphics,g.name,Theme.Face(9.6f,true),sel?Theme.Hot:Theme.Text,tx,e.Bounds.Y+3,e.Bounds.Width-tx-62,20);
            int subX=tx;
            if(!string.IsNullOrEmpty(g.country)){
                var fl=Flags.Get(g.country,18,12);
                if(fl!=null){e.Graphics.DrawImageUnscaled(fl,subX,e.Bounds.Y+26);subX+=23;}
            }
            var subParts=new List<string>();
            if(g.year>0)subParts.Add(g.year.ToString());
            subParts.Add(g.shift);
            if(g.top>0)subParts.Add(g.top+" km/h");
            Theme.Draw(e.Graphics,string.Join(" · ",subParts),Theme.Face(8.3f),Theme.Muted,subX,e.Bounds.Y+24,e.Bounds.Width-subX-62,18);
            string rightBadge=g.builtIn?"官方":(g.series=="F1 / 方程式"?"F1":g.series=="WEC / 原型耐力"?"WEC":g.series=="IndyCar"?"Indy":"Mod");
            Theme.Draw(e.Graphics,rightBadge,Theme.Face(8.2f,true),g.builtIn?Theme.Muted:Theme.Online,e.Bounds.Width-58,e.Bounds.Y,50,46,true);
        };

        // Right pane: Graphical CM Detail Card
        var rightCard=Theme.PanelAt(this,692,104,352,456);
        preview=Theme.Add(rightCard,new CarImage{GarageView=true},0,0,352,194);
        brandBadge=Theme.Add(rightCard,new PictureBox{SizeMode=PictureBoxSizeMode.Zoom,BackColor=Theme.Card},14,204,30,30);
        title=Theme.LabelAt(rightCard,"",50,200,288,26,11.6f,true,Theme.Text);
        flagPic=Theme.Add(rightCard,new PictureBox{SizeMode=PictureBoxSizeMode.CenterImage,BackColor=Theme.Card},50,228,22,15);
        subMeta=Theme.LabelAt(rightCard,"",77,225,260,20,8.7f,false,Theme.Dim);

        // 4 clean visual metric cards
        mPower=Theme.Add(rightCard,new MetricCard{Glyph="\uE945",Caption="马力"},14,254,158,48);
        mWeight=Theme.Add(rightCard,new MetricCard{Glyph="\uE7C3",Caption="车重"},180,254,158,48);
        mTop=Theme.Add(rightCard,new MetricCard{Glyph="\uEC4A",Caption="极速"},14,308,158,48);
        mSkins=Theme.Add(rightCard,new MetricCard{Glyph="\uE790",Caption="涂装"},180,308,158,48);

        tagFlow=Theme.Add(rightCard,new FlowLayoutPanel{BackColor=Theme.Card,AutoScroll=true,WrapContents=true,Padding=new Padding(0)},12,366,328,58);
        DarkScroll.Panel(tagFlow);
        idLabel=Theme.LabelAt(rightCard,"",14,428,324,22,8.1f,false,Theme.Muted);

        var cancel=Theme.Btn(this,"取消",692,572,116,46,()=>Close(),false);((DarkButton)cancel).Subtle=true;
        accept=Theme.Btn(this,"使用此车型",820,572,224,46,Choose,true);
        AcceptButton=accept;CancelButton=cancel;

        var searchTick=new System.Windows.Forms.Timer{Interval=55};
        searchTick.Tick+=(o,e)=>{searchTick.Stop();if(!IsDisposed)Search(Selected);};
        FormClosed+=(o,e)=>{searchTick.Stop();searchTick.Dispose();};
        list.SelectedIndexChanged+=(o,e)=>{if(!searching)UpdatePreview();};
        list.MouseDoubleClick+=(o,e)=>{if(e.Button==MouseButtons.Left&&list.IndexFromPoint(e.Location)>=0)Choose();};
        filter.KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Down&&list.Items.Count>0){list.Focus();e.SuppressKeyPress=true;}};
        filter.TextChanged+=(o,e)=>{
            clear.Visible=filter.TextLength>0;
            if(AppFiles.PreviewMode){Search(Selected);}
            else{searchTick.Stop();searchTick.Start();}
        };
        seriesBox.SelectedIndexChanged+=(o,e)=>{RebuildFacets(activeFacetKey);Search(Selected);};
        yearBox.SelectedIndexChanged+=(o,e)=>{RebuildFacets(activeFacetKey);Search(Selected);};
        sortBox.SelectedIndexChanged+=(o,e)=>Search(Selected);
        Shown+=(o,e)=>{filter.Focus();prompt.Visible=filter.TextLength==0;};

        PopulateYearBox();
        RebuildFacets("");
        Search(currentId);
        ResumeLayout(true);
    }
    readonly DarkButton modOnly;
    internal void SelectFacetTab(int m){if(m>=0&&m<3){facetMode=m;UpdateFacetTabs();RebuildFacets("");Search(Selected);}}
    void UpdateFacetTabs(){for(int i=0;i<3;i++){facetTabs[i].Selected=i==facetMode;facetTabs[i].Invalidate();}}
    void ResetFilters(){
        searching=true;
        try{
            filter.Clear();seriesBox.SelectedIndex=0;yearBox.SelectedIndex=0;sortBox.SelectedIndex=0;
            modOnly.Selected=false;modOnly.Invalidate();activeFacetKey="";
        }finally{searching=false;}
        RebuildFacets("");Search(Selected);
    }
    void PopulateYearBox(){
        var years=pool.Select(id=>Garage.All[id].year).Where(y=>y>0).Distinct().OrderByDescending(y=>y).ToArray();
        yearBox.BeginUpdate();
        try{
            yearBox.Items.Clear();yearBox.Items.Add("全部年份");
            foreach(int y in years)yearBox.Items.Add(y.ToString());
            yearBox.SelectedIndex=0;
        }finally{yearBox.EndUpdate();}
    }
    IEnumerable<Garage> BaseFilteredCars(){
        string series=seriesBox.SelectedIndex>0?CmCatalogUi.SeriesFilters[seriesBox.SelectedIndex]:"";
        int wantYear=0;if(yearBox.SelectedIndex>0)int.TryParse(yearBox.SelectedItem.ToString(),out wantYear);
        bool onlyMod=modOnly.Selected;
        foreach(string cid in pool){
            Garage g;if(!Garage.All.TryGetValue(cid,out g))continue;
            if(onlyMod&&g.builtIn)continue;
            if(series.Length>0&&!string.Equals(g.series,series,StringComparison.OrdinalIgnoreCase))continue;
            if(wantYear>0&&g.year!=wantYear)continue;
            yield return g;
        }
    }
    void RebuildFacets(string keepKey){
        buildingFacets=true;facetList.BeginUpdate();
        try{
            facetList.Items.Clear();
            var items=CmCatalogUi.CarFacets(BaseFilteredCars(),facetMode);
            int selIdx=0;
            for(int i=0;i<items.Count;i++){
                facetList.Items.Add(items[i]);
                if(!string.IsNullOrEmpty(keepKey)&&string.Equals(items[i].Key,keepKey,StringComparison.OrdinalIgnoreCase))selIdx=i;
            }
            if(facetList.Items.Count>0){
                facetList.SelectedIndex=selIdx;
                activeFacetKey=((CmCatalogUi.FacetItem)facetList.Items[selIdx]).Key;
            }else activeFacetKey="";
        }finally{facetList.EndUpdate();buildingFacets=false;}
    }
    void Search(string keep){
        searching=true;list.BeginUpdate();
        try{
            list.Items.Clear();
            string term=filter.Text.Trim();
            var matched=new List<Garage>();
            foreach(var g in BaseFilteredCars()){
                if(!string.IsNullOrEmpty(activeFacetKey)){
                    if(facetMode==0&&!string.Equals(string.IsNullOrEmpty(g.brand)?"其他品牌":g.brand,activeFacetKey,StringComparison.OrdinalIgnoreCase))continue;
                    if(facetMode==1){
                        if(activeFacetKey=="__NONE__"){if(!string.IsNullOrEmpty(g.country))continue;}
                        else if(!string.Equals(g.country,activeFacetKey,StringComparison.OrdinalIgnoreCase))continue;
                    }
                    if(facetMode==2&&!CmCatalogUi.CarHasTag(g,activeFacetKey))continue;
                }
                if(!g.MatchesQuery(term))continue;
                matched.Add(g);
            }
            int sm=sortBox.SelectedIndex;
            IEnumerable<Garage> ordered=sm==1?matched.OrderByDescending(g=>g.year).ThenBy(g=>g.name,StringComparer.OrdinalIgnoreCase):
                sm==2?matched.OrderByDescending(g=>g.top).ThenBy(g=>g.name,StringComparer.OrdinalIgnoreCase):
                sm==3?matched.OrderBy(g=>g.brand,StringComparer.OrdinalIgnoreCase).ThenBy(g=>g.name,StringComparer.OrdinalIgnoreCase):
                matched.OrderBy(g=>g.name,StringComparer.OrdinalIgnoreCase);
            foreach(var g in ordered)list.Items.Add(g.id);
            if(list.Items.Count>0){
                int idx=keep!=null?list.Items.IndexOf(keep):-1;
                list.SelectedIndex=idx>=0?idx:0;
            }
            count.Text=list.Items.Count+" / "+pool.Length+" 辆";
        }finally{list.EndUpdate();searching=false;}
        UpdatePreview();
    }
    void UpdatePreview(){
        Selected=list.SelectedItem as string;
        accept.Enabled=Selected!=null;
        tagFlow.SuspendLayout();
        try{
            foreach(Control c in tagFlow.Controls)c.Dispose();
            tagFlow.Controls.Clear();
            if(Selected==null){
                brandBadge.Image=null;flagPic.Image=null;
                title.Text="无匹配车辆";subMeta.Text="点击 ↺ 重置筛选";
                mPower.ValueText=mWeight.ValueText=mTop.ValueText=mSkins.ValueText="—";
                mPower.Invalidate();mWeight.Invalidate();mTop.Invalidate();mSkins.Invalidate();
                idLabel.Text="";return;
            }
            var g=Garage.All[Selected];
            var skins=Garage.SkinsFor(Selected);
            preview.Driver=string.IsNullOrEmpty(g.brand)?g.series:g.brand;
            preview.Position=g.year>0?g.year.ToString():(g.builtIn?"":"MOD");
            preview.ShowCar(Selected,skins.Length>0?skins[0]:"");
            brandBadge.Image=ModCatalog.BadgeThumb(g.badgePath,28);
            flagPic.Image=Flags.Get(g.country,22,15);
            title.Text=g.name;
            var metaParts=new List<string>();
            if(!string.IsNullOrEmpty(g.countryCN))metaParts.Add(g.countryCN);
            if(g.year>0)metaParts.Add(g.year.ToString());
            if(!string.IsNullOrEmpty(g.series))metaParts.Add(g.series);
            subMeta.Text=string.Join(" · ",metaParts);

            mPower.ValueText=string.IsNullOrEmpty(g.power)?"—":g.power;
            mWeight.ValueText=string.IsNullOrEmpty(g.weight)?"—":g.weight;
            mTop.ValueText=g.top+" km/h · "+g.shift;
            mSkins.ValueText=skins.Length+" 款涂装";
            mPower.Invalidate();mWeight.Invalidate();mTop.Invalidate();mSkins.Invalidate();
            idLabel.Text=g.id+(string.IsNullOrEmpty(g.author)?"":" · "+g.author);

            if(g.tags!=null){
                foreach(string raw in g.tags.Take(12)){
                    string t=CmCatalogUi.CleanTag(raw);
                    if(t.Length<2||t.Length>24)continue;
                    var pill=new DarkButton{
                        Text=t,Subtle=true,Font=Theme.Face(8.1f),Height=22,
                        Width=Math.Min(118,Math.Max(42,TextRenderer.MeasureText(t,Theme.Face(8.1f)).Width+14)),
                        Margin=new Padding(2)
                    };
                    string captured=t;
                    pill.Click+=(o,e)=>{
                        facetMode=2;UpdateFacetTabs();
                        RebuildFacets(captured);
                        if(!string.Equals(activeFacetKey,captured,StringComparison.OrdinalIgnoreCase))filter.Text=captured;
                        else Search(Selected);
                    };
                    tagFlow.Controls.Add(pill);
                }
            }
        }finally{tagFlow.ResumeLayout(true);}
    }
    void Choose(){if(Selected!=null){DialogResult=DialogResult.OK;Close();}}
}

// Editable Group Manager for BOTH saved custom groups AND built-in presets!
internal sealed class GroupManagerDialog:Form {
    ListBox groupList,carList;
    TextBox nameBox,searchBox;
    ComboBox seriesBox,brandBox,countryBox,yearBox,stateBox;
    Label summaryLabel,statsLabel,trackLabel,modeNotice;
    Button delBtn,copyBtn,saveBtn,useBtn,pickTrackBtn,checkShownBtn,clearSelBtn;
    List<GroupEntry> allEntries=new List<GroupEntry>();
    Dictionary<string,string> builtInTrackEdits=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    HashSet<string> checkedCars=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string[] allCarIds,countryKeys=new string[0];
    readonly string[] currentLineup;
    readonly string currentTrackKey;
    bool loading;
    internal string ActivateGroupId;
    internal bool Changed;

    internal GroupManagerDialog(string[] activeLineup=null,string activeTrackKey=null){
        currentLineup=(activeLineup??new string[0]).Where(c=>!string.IsNullOrEmpty(c)&&Garage.All.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        currentTrackKey=activeTrackKey??"spa";
        foreach(var g in GroupStore.LoadCustom())
            allEntries.Add(new GroupEntry{id=g.id,name=g.name,defaultTrack=g.defaultTrack,cars=(g.cars??new string[0]).ToArray(),builtIn=false});
        foreach(var c in GroupStore.Classics){
            string savedTrack=c.defaultTrack;
            try{var rs=RaceSettings.Load(c.id);if(!string.IsNullOrEmpty(rs.trackKey))savedTrack=rs.trackKey;}catch{}
            allEntries.Add(new GroupEntry{id=c.id,name=c.name,defaultTrack=savedTrack,cars=GroupStore.CarPoolFor(c.id),builtIn=true});
        }
        allCarIds=Garage.All.Values.OrderBy(g=>g.name,StringComparer.OrdinalIgnoreCase).Select(g=>g.id).ToArray();

        SuspendLayout();
        LocalAppearance.Window(this,"赛事组别管理",new Size(1100,664));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},22,18,4,24);
        Theme.LabelAt(this,"赛事组别管理",34,10,240,38,15.5f,true,Theme.Text);
        statsLabel=Theme.LabelAt(this,"",280,16,796,26,9f,false,Theme.Dim);statsLabel.TextAlign=ContentAlignment.MiddleRight;

        // Left column: ALL saved groups (custom editable + built-in)
        var leftCard=Theme.PanelAt(this,22,58,254,538);
        Theme.LabelAt(leftCard,"全部组别（自定义 + 内置）",14,12,226,24,9.6f,true,Theme.Text);
        groupList=Theme.Add(leftCard,new ListBox{
            Font=Theme.Face(9.5f),DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=44,
            IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card
        },8,40,238,360);
        DarkScroll.Attach(groupList);
        groupList.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=groupList.Items.Count)return;
            var g=(GroupEntry)groupList.Items[e.Index];
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(61,27,35):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            if(sel)using(var b=new SolidBrush(Theme.Accent))e.Graphics.FillRectangle(b,0,e.Bounds.Y,3,e.Bounds.Height);
            Theme.Draw(e.Graphics,g.name,Theme.Face(9.5f,true),sel?Theme.Hot:Theme.Text,12,e.Bounds.Y+4,172,20);
            Theme.Draw(e.Graphics,g.builtIn?"内置":"自建",Theme.Face(7.8f,true),g.builtIn?Theme.Muted:Theme.Online,186,e.Bounds.Y+5,44,18,true);
            int n=g.cars==null?0:g.cars.Length;
            var td=TrackData.Find(g.defaultTrack);
            string sub=(g.id=="free"||n==0?"全车库":n+" 辆")+(td!=null?" · "+td.Name:"");
            Theme.Draw(e.Graphics,sub,Theme.Face(8.2f),Theme.Muted,12,e.Bounds.Y+24,216,16);
        };
        Theme.Btn(leftCard,"+ 新建组别",12,410,112,34,()=>AddNewGroup("新组别 "+(allEntries.Count(x=>!x.builtIn)+1),new string[0],currentTrackKey),true);
        copyBtn=Theme.Btn(leftCard,"复制为自建",130,410,112,34,DuplicateGroup,false);((DarkButton)copyBtn).Subtle=true;
        delBtn=Theme.Btn(leftCard,"删除组别",12,452,112,34,DeleteGroup,false);((DarkButton)delBtn).Subtle=true;
        var rescan=Theme.Btn(leftCard,"刷新车图",130,452,112,34,RescanLocal,false);((DarkButton)rescan).Subtle=true;
        var fromActive=Theme.Btn(leftCard,"用当前比赛阵容建组",12,494,230,34,()=>{
            AddNewGroup("自由混组 "+(allEntries.Count(x=>!x.builtIn)+1),currentLineup,currentTrackKey);
        },false);((DarkButton)fromActive).Subtle=true;fromActive.Font=Theme.Face(9f,true);

        // Right column: CM-style editor
        var rightCard=Theme.PanelAt(this,286,58,792,538);
        Theme.LabelAt(rightCard,"组别名称",16,14,72,26,9.4f,true,Theme.Dim);
        var nameWrap=Theme.PanelAt(rightCard,90,10,248,34);
        nameBox=Theme.Add(nameWrap,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(10.2f,true)},10,7,228,22);

        trackLabel=Theme.LabelAt(rightCard,"默认赛道：斯帕",350,14,226,26,9f,false,Theme.Dim);
        pickTrackBtn=Theme.Btn(rightCard,"更换赛道",582,10,94,34,PickDefaultTrack,false);((DarkButton)pickTrackBtn).Subtle=true;pickTrackBtn.Font=Theme.Face(8.8f,true);
        summaryLabel=Theme.LabelAt(rightCard,"",680,14,98,26,8.8f,true,Theme.Hot);summaryLabel.TextAlign=ContentAlignment.MiddleRight;

        // Row 2: CM Multi-dimensional filter bar
        var searchWrap=Theme.PanelAt(rightCard,16,52,186,34);
        Theme.LabelAt(searchWrap,"\uE721",8,5,20,24,10,false,Theme.Dim).Font=Theme.Icons(10);
        searchBox=Theme.Add(searchWrap,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(9.3f)},30,7,148,22);
        var sprompt=Theme.LabelAt(searchWrap,"搜车名/标签 (如 f1 2026)",28,4,150,26,8.5f,false,Theme.Muted);
        sprompt.BringToFront();sprompt.MouseDown+=(o,e)=>searchBox.Focus();
        searchBox.GotFocus+=(o,e)=>sprompt.Visible=false;searchBox.LostFocus+=(o,e)=>sprompt.Visible=searchBox.TextLength==0;

        seriesBox=Theme.Drop(rightCard,CmCatalogUi.SeriesFilters,208,53,114);seriesBox.SelectedIndex=0;seriesBox.DropDownWidth=154;
        brandBox=Theme.Drop(rightCard,new[]{"全部品牌"},328,53,118);brandBox.DropDownWidth=220;
        countryBox=Theme.Drop(rightCard,new[]{"全部地区"},452,53,104);countryBox.DropDownWidth=160;
        yearBox=Theme.Drop(rightCard,new[]{"全部年份"},562,53,104);yearBox.DropDownWidth=116;
        stateBox=Theme.Drop(rightCard,new[]{"全部状态","仅已勾选","本机 Mod","内置/官方"},672,53,104);stateBox.SelectedIndex=0;stateBox.DropDownWidth=116;

        carList=Theme.Add(rightCard,new ListBox{
            Font=Theme.Face(9.3f),DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=38,
            IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card
        },16,96,760,384);
        DarkScroll.Attach(carList);
        carList.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=carList.Items.Count)return;
            string cid=(string)carList.Items[e.Index];
            var g=Garage.All[cid];
            bool chk=checkedCars.Contains(cid);
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(46,30,36):chk?Color.FromArgb(30,34,42):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            Theme.Surface(e.Graphics,new RectangleF(10,e.Bounds.Y+10,18,18),chk?Theme.Red:Theme.Inset,chk?Theme.Accent:Theme.Edge,4);
            if(chk)Theme.Draw(e.Graphics,"\uE73E",Theme.Icons(9),Theme.Text,10,e.Bounds.Y+10,18,18,true);
            int tx=38;
            var badge=ModCatalog.BadgeThumb(g.badgePath,20);
            if(badge!=null){e.Graphics.DrawImageUnscaled(badge,38,e.Bounds.Y+9);tx=64;}
            Theme.Draw(e.Graphics,g.name,Theme.Face(9.4f,chk),chk?Theme.Text:Theme.Dim,tx,e.Bounds.Y,328,38);
            int mx=400;
            if(!string.IsNullOrEmpty(g.country)){
                var fl=Flags.Get(g.country,18,12);
                if(fl!=null){e.Graphics.DrawImageUnscaled(fl,mx,e.Bounds.Y+13);mx+=24;}
            }
            string meta=string.Join(" · ",new[]{g.brand,g.year>0?g.year.ToString():"",g.series}.Where(s=>!string.IsNullOrEmpty(s)));
            Theme.Draw(e.Graphics,meta,Theme.Face(8.4f),Theme.Muted,mx,e.Bounds.Y,680-mx,38);
            Theme.Draw(e.Graphics,g.builtIn?"官方":"Mod",Theme.Face(8.2f),g.builtIn?Theme.Muted:Theme.Online,690,e.Bounds.Y,46,38,true);
        };
        carList.MouseDown+=(o,e)=>{
            int idx=carList.IndexFromPoint(e.Location);
            if(idx>=0&&idx<carList.Items.Count&&CurrentEditableCustom()!=null){
                ToggleCar((string)carList.Items[idx]);
                carList.Invalidate(carList.GetItemRectangle(idx));
            }
        };
        carList.KeyDown+=(o,e)=>{
            if(e.KeyCode==Keys.Space&&carList.SelectedItem is string&&CurrentEditableCustom()!=null){
                e.SuppressKeyPress=true;
                ToggleCar((string)carList.SelectedItem);
                carList.Invalidate();
            }
        };

        checkShownBtn=Theme.Btn(rightCard,"全选筛选",16,492,94,34,()=>{
            if(CurrentEditableCustom()==null)return;
            foreach(string cid in carList.Items)checkedCars.Add(cid);
            SyncCurrentGroup();carList.Invalidate();
        },false);((DarkButton)checkShownBtn).Subtle=true;checkShownBtn.Font=Theme.Face(8.9f,true);
        clearSelBtn=Theme.Btn(rightCard,"清空勾选",116,492,86,34,()=>{
            if(CurrentEditableCustom()==null)return;
            checkedCars.Clear();SyncCurrentGroup();carList.Invalidate();
        },false);((DarkButton)clearSelBtn).Subtle=true;clearSelBtn.Font=Theme.Face(8.9f);
        var saveFilterAsNew=Theme.Btn(rightCard,"按筛选存为新组",208,492,130,34,CreateGroupFromFilter,false);
        ((DarkButton)saveFilterAsNew).Subtle=true;saveFilterAsNew.Font=Theme.Face(8.9f,true);
        var resetF=Theme.Btn(rightCard,"重置筛选",344,492,82,34,()=>{
            searchBox.Clear();seriesBox.SelectedIndex=0;brandBox.SelectedIndex=0;countryBox.SelectedIndex=0;yearBox.SelectedIndex=0;stateBox.SelectedIndex=0;
        },false);((DarkButton)resetF).Subtle=true;resetF.Font=Theme.Face(8.8f);
        modeNotice=Theme.LabelAt(rightCard,"",434,492,344,34,8.5f,false,Theme.Muted);modeNotice.TextAlign=ContentAlignment.MiddleRight;

        // Footer
        Theme.LabelAt(this,"所有修改均自动保存在本机持久目录，跨版本升级不丢失。",22,608,680,34,8.9f,false,Theme.Muted);
        var closeBtn=Theme.Btn(this,"关闭",718,606,104,40,()=>Close(),false);((DarkButton)closeBtn).Subtle=true;
        useBtn=Theme.Btn(this,"保存并使用",832,606,118,40,()=>{SaveAll(true);},false);((DarkButton)useBtn).Subtle=true;
        saveBtn=Theme.Btn(this,"保存全部",960,606,118,40,()=>{SaveAll(false);},true);
        CancelButton=closeBtn;

        groupList.SelectedIndexChanged+=(o,e)=>{if(!loading)LoadSelectedGroup();};
        nameBox.TextChanged+=(o,e)=>{if(!loading)SyncCurrentGroup();};
        searchBox.TextChanged+=(o,e)=>PopulateCars();
        seriesBox.SelectedIndexChanged+=(o,e)=>PopulateCars();
        brandBox.SelectedIndexChanged+=(o,e)=>PopulateCars();
        countryBox.SelectedIndexChanged+=(o,e)=>PopulateCars();
        yearBox.SelectedIndexChanged+=(o,e)=>PopulateCars();
        stateBox.SelectedIndexChanged+=(o,e)=>PopulateCars();

        PopulateFilterCombos();
        UpdateStats();
        RefreshGroupList(allEntries.Count>0?0:-1);
        ResumeLayout(true);
    }

    GroupEntry CurrentEntry(){
        return groupList.SelectedIndex>=0&&groupList.SelectedIndex<allEntries.Count?allEntries[groupList.SelectedIndex]:null;
    }
    GroupEntry CurrentEditableCustom(){
        var g=CurrentEntry();
        return g!=null&&!g.builtIn?g:null;
    }
    void PopulateFilterCombos(){
        var all=allCarIds.Select(id=>Garage.All[id]).ToArray();
        brandBox.BeginUpdate();countryBox.BeginUpdate();yearBox.BeginUpdate();
        try{
            brandBox.Items.Clear();brandBox.Items.Add("全部品牌");
            foreach(var b in all.Select(c=>string.IsNullOrEmpty(c.brand)?"其他品牌":c.brand).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase))
                brandBox.Items.Add(b);
            brandBox.SelectedIndex=0;

            var cKeys=new List<string>{""};
            countryBox.Items.Clear();countryBox.Items.Add("全部地区");
            foreach(var grp in all.Where(c=>!string.IsNullOrEmpty(c.country)).GroupBy(c=>c.country,StringComparer.OrdinalIgnoreCase).OrderByDescending(g=>g.Count())){
                cKeys.Add(grp.Key);
                countryBox.Items.Add(ModCatalog.CountryDisplay(grp.Key));
            }
            countryKeys=cKeys.ToArray();
            countryBox.SelectedIndex=0;

            yearBox.Items.Clear();yearBox.Items.Add("全部年份");
            foreach(int y in all.Select(c=>c.year).Where(y=>y>0).Distinct().OrderByDescending(y=>y))
                yearBox.Items.Add(y.ToString());
            yearBox.SelectedIndex=0;
        }finally{yearBox.EndUpdate();countryBox.EndUpdate();brandBox.EndUpdate();}
    }
    void UpdateStats(){
        int mods=Garage.All.Values.Count(c=>!c.builtIn);
        int modTracks=TrackData.All.Count(t=>t.LocalMod);
        statsLabel.Text=Garage.All.Count+" 辆车（"+mods+" Mod） · "+TrackData.All.Count+" 赛道布局（"+modTracks+" Mod）";
    }
    void ToggleCar(string cid){
        if(!checkedCars.Remove(cid))checkedCars.Add(cid);
        SyncCurrentGroup();
    }
    void SyncCurrentGroup(){
        var g=CurrentEditableCustom();
        if(g==null)return;
        g.name=string.IsNullOrWhiteSpace(nameBox.Text)?"未命名组别":nameBox.Text.Trim();
        g.cars=checkedCars.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();
        summaryLabel.Text=g.cars.Length==0?"全车库":"已选 "+g.cars.Length+" 辆";
        groupList.Invalidate();
    }
    void RefreshGroupList(int select){
        loading=true;groupList.BeginUpdate();
        try{
            groupList.Items.Clear();
            foreach(var g in allEntries)groupList.Items.Add(g);
            if(select>=0&&select<allEntries.Count)groupList.SelectedIndex=select;
        }finally{groupList.EndUpdate();loading=false;}
        LoadSelectedGroup();
    }
    void LoadSelectedGroup(){
        loading=true;
        try{
            var g=CurrentEntry();
            bool has=g!=null;
            bool editable=g!=null&&!g.builtIn;
            nameBox.Enabled=delBtn.Enabled=checkShownBtn.Enabled=clearSelBtn.Enabled=editable;
            copyBtn.Enabled=useBtn.Enabled=pickTrackBtn.Enabled=has;
            checkedCars.Clear();
            if(has){
                nameBox.Text=g.name;
                var td=TrackData.Find(g.defaultTrack);
                trackLabel.Text="赛道："+(td!=null?td.FullName:"斯帕");
                if(g.cars!=null)foreach(var c in g.cars)if(Garage.All.ContainsKey(c))checkedCars.Add(c);
                summaryLabel.Text=g.id=="free"||checkedCars.Count==0?"全车库":checkedCars.Count+" 辆";
                modeNotice.Text=editable?"勾选车型可自由增删车池，留空表示全车库可选":"内置组别可直接更换赛道，或点左侧「复制为自建」自定义车型";
            }else{
                nameBox.Text="";trackLabel.Text="赛道：—";summaryLabel.Text="";modeNotice.Text="";
            }
        }finally{loading=false;}
        PopulateCars();
    }
    void PickDefaultTrack(){
        var g=CurrentEntry();
        if(g==null)return;
        var initial=TrackData.Find(g.defaultTrack)??TrackData.Find("spa")??TrackData.All.FirstOrDefault();
        using(var dlg=new CourseDialog(initial,g.id,2)){
            if(dlg.ShowDialog(this)!=DialogResult.OK||dlg.Selected==null)return;
            g.defaultTrack=dlg.Selected.Key;
            builtInTrackEdits[g.id]=dlg.Selected.Key;
            trackLabel.Text="赛道："+dlg.Selected.FullName;
            groupList.Invalidate();
        }
    }
    void CreateGroupFromFilter(){
        var filtered=new List<string>();
        foreach(string cid in carList.Items)filtered.Add(cid);
        if(filtered.Count==0){
            MessageBox.Show(this,"当前筛选条件下没有匹配车辆。","按筛选建组",MessageBoxButtons.OK,MessageBoxIcon.Information);
            return;
        }
        var parts=new List<string>();
        if(yearBox.SelectedIndex>0)parts.Add(yearBox.SelectedItem.ToString());
        if(seriesBox.SelectedIndex>0)parts.Add(CmCatalogUi.SeriesFilters[seriesBox.SelectedIndex].Split('/')[0].Trim());
        if(brandBox.SelectedIndex>0)parts.Add(brandBox.SelectedItem.ToString());
        if(!string.IsNullOrWhiteSpace(searchBox.Text))parts.Add(searchBox.Text.Trim());
        string suggested=parts.Count>0?string.Join(" ",parts):"自定义组合 "+(allEntries.Count(x=>!x.builtIn)+1);
        AddNewGroup(suggested,filtered.ToArray(),currentTrackKey);
    }
    void PopulateCars(){
        carList.BeginUpdate();
        try{
            carList.Items.Clear();
            string term=searchBox.Text.Trim();
            string wantSeries=seriesBox.SelectedIndex>0?CmCatalogUi.SeriesFilters[seriesBox.SelectedIndex]:"";
            string wantBrand=brandBox.SelectedIndex>0?brandBox.SelectedItem.ToString():"";
            string wantCountry=countryBox.SelectedIndex>0&&countryBox.SelectedIndex<countryKeys.Length?countryKeys[countryBox.SelectedIndex]:"";
            int wantYear=0;if(yearBox.SelectedIndex>0)int.TryParse(yearBox.SelectedItem.ToString(),out wantYear);
            int st=stateBox.SelectedIndex;
            foreach(string cid in allCarIds){
                Garage g;if(!Garage.All.TryGetValue(cid,out g))continue;
                if(st==1&&!checkedCars.Contains(cid))continue;
                if(st==2&&g.builtIn)continue;
                if(st==3&&!g.builtIn)continue;
                if(wantSeries.Length>0&&!string.Equals(g.series,wantSeries,StringComparison.OrdinalIgnoreCase))continue;
                if(wantBrand.Length>0&&!string.Equals(string.IsNullOrEmpty(g.brand)?"其他品牌":g.brand,wantBrand,StringComparison.OrdinalIgnoreCase))continue;
                if(wantCountry.Length>0&&!string.Equals(g.country,wantCountry,StringComparison.OrdinalIgnoreCase))continue;
                if(wantYear>0&&g.year!=wantYear)continue;
                if(!g.MatchesQuery(term))continue;
                carList.Items.Add(cid);
            }
        }finally{carList.EndUpdate();}
    }
    void AddNewGroup(string name,string[] initialCars,string trackKey){
        var g=new GroupEntry{
            id="custom_"+Guid.NewGuid().ToString("N").Substring(0,8),
            name=string.IsNullOrWhiteSpace(name)?"自定义组 "+(allEntries.Count(x=>!x.builtIn)+1):name.Trim(),
            defaultTrack=string.IsNullOrWhiteSpace(trackKey)?"spa":trackKey,
            cars=(initialCars??new string[0]).Where(c=>Garage.All.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            builtIn=false
        };
        int insertAt=allEntries.FindIndex(x=>x.builtIn);
        if(insertAt<0)insertAt=allEntries.Count;
        allEntries.Insert(insertAt,g);
        RefreshGroupList(insertAt);
        nameBox.Focus();nameBox.SelectAll();
    }
    void DuplicateGroup(){
        var src=CurrentEntry();
        if(src==null)return;
        AddNewGroup(src.name+" 自定",(src.cars??new string[0]).ToArray(),src.defaultTrack);
    }
    void DeleteGroup(){
        var g=CurrentEditableCustom();
        if(g==null)return;
        int idx=groupList.SelectedIndex;
        if(MessageBox.Show(this,"确定删除自建组别「"+g.name+"」吗？","删除组别",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        allEntries.RemoveAt(idx);
        RefreshGroupList(Math.Min(idx,allEntries.Count-1));
    }
    void RescanLocal(){
        Cursor=Cursors.WaitCursor;
        try{
            ModCatalog.Refresh();
            allCarIds=Garage.All.Values.OrderBy(g=>g.name,StringComparer.OrdinalIgnoreCase).Select(g=>g.id).ToArray();
            PopulateFilterCombos();UpdateStats();PopulateCars();
        }finally{Cursor=Cursors.Default;}
    }
    void SaveAll(bool activate){
        SyncCurrentGroup();
        GroupStore.SaveCustom(allEntries.Where(x=>!x.builtIn).ToList());
        foreach(var kv in builtInTrackEdits){
            try{
                var td=TrackData.Find(kv.Value);
                if(td!=null){
                    var rs=RaceSettings.Load(kv.Key);
                    rs.SetTrack(td);
                    rs.Save(RaceSettings.Profile(kv.Key));
                }
            }catch{}
        }
        Changed=true;
        var cur=CurrentEntry();
        if(activate&&cur!=null)ActivateGroupId=cur.id;
        DialogResult=DialogResult.OK;
        Close();
    }
}
