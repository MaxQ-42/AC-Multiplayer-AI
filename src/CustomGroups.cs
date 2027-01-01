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

internal static class CmCatalogUi {
    internal static readonly string[] SeriesFilters={"全部系列","F1 / 方程式","WEC / 原型耐力","IndyCar","GT 赛车","TCR / 房车","超跑 / 街车","拉力 / 漂移","其他赛车"};
    internal sealed class FacetItem {
        public string Key,Label,BadgePath;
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
        res.Add(new FacetItem{Key="",Label=mode==0?"全部品牌":mode==1?"全部国家/地区":"全部标签",Count=all.Count});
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
                string label=string.IsNullOrEmpty(grp.Key)?"其他地区":ModCatalog.CountryDisplay(grp.Key)+" · "+grp.Key;
                res.Add(new FacetItem{Key=key,Label=label,Count=grp.Count()});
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
        res.Add(new FacetItem{Key="",Label=mode==0?"全部国家/地区":mode==1?"全部标签":"全部年份",Count=all.Count});
        if(mode==0){
            foreach(var grp in all.GroupBy(t=>string.IsNullOrEmpty(t.Country)?"":t.Country,StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g=>g.Count()).ThenBy(g=>ModCatalog.CountryDisplay(g.Key))){
                string key=string.IsNullOrEmpty(grp.Key)?"__NONE__":grp.Key;
                string label=string.IsNullOrEmpty(grp.Key)?"其他地区":ModCatalog.CountryDisplay(grp.Key)+" · "+grp.Key;
                res.Add(new FacetItem{Key=key,Label=label,Count=grp.Count()});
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
                res.Add(new FacetItem{Key=grp.Key.ToString(),Label=grp.Key+" 赛季/版本",Count=grp.Count()});
            int noYear=all.Count(t=>t.Year==0);
            if(noYear>0)res.Add(new FacetItem{Key="0",Label="未标年份",Count=noYear});
        }
        return res;
    }
    internal static void DrawFacetRow(Graphics g,Rectangle bounds,FacetItem item,bool selected,bool showBadge){
        using(var b=new SolidBrush(selected?Color.FromArgb(61,27,35):Theme.Card))g.FillRectangle(b,bounds);
        if(selected)using(var b=new SolidBrush(Theme.Accent))g.FillRectangle(b,0,bounds.Y,3,bounds.Height);
        int textX=10;
        if(showBadge&&!string.IsNullOrEmpty(item.BadgePath)){
            var thumb=ModCatalog.BadgeThumb(item.BadgePath,20);
            if(thumb!=null){
                g.DrawImageUnscaled(thumb,10,bounds.Y+(bounds.Height-20)/2);
                textX=36;
            }
        }
        string cnt=item.Count.ToString();
        int cntW=38;
        Theme.Draw(g,item.Label,Theme.Face(9.1f,selected||string.IsNullOrEmpty(item.Key)),selected?Theme.Hot:Theme.Text,textX,bounds.Y,Math.Max(20,bounds.Width-textX-cntW-4),bounds.Height);
        Theme.Draw(g,cnt,Theme.Face(8.4f),selected?Theme.Text:Theme.Muted,bounds.Width-cntW-4,bounds.Y,cntW,bounds.Height,true);
    }
}

// Quick dialog to save the current free-mix lineup or race setup as a reusable named custom group
// (e.g. "F1 2026 赛季", "WEC 2025 勒芒混跑", "IndyCar 2025").
internal sealed class SaveGroupDialog:Form {
    TextBox nameBox;
    DarkCheck includeGrid,lockLineupCars;
    Label previewInfo;
    internal GroupEntry ResultGroup;
    internal bool SaveRaceConfig{get{return includeGrid.Checked;}}
    internal SaveGroupDialog(string suggestedName,string trackName,string[] lineupCars,string currentGroupName){
        string[] distinct=(lineupCars??new string[0]).Where(c=>!string.IsNullOrEmpty(c)&&Garage.All.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        SuspendLayout();
        LocalAppearance.Window(this,"保存为新比赛组别",new Size(564,406));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},24,20,4,24);
        Theme.LabelAt(this,"另存为新比赛组别",36,12,280,38,15.5f,true,Theme.Text);
        Theme.LabelAt(this,"把当前自由混组命名保存，下次直接从顶部「赛事组别」一键切回。",24,52,516,24,9.2f,false,Theme.Dim);

        var card=Theme.PanelAt(this,24,84,516,248);
        Theme.LabelAt(card,"组别名称（例如：F1 2026、WEC 2025、IndyCar 2025）",16,12,484,24,9.3f,true,Theme.Text);
        var nameWrap=Theme.PanelAt(card,16,40,484,36);
        nameBox=Theme.Add(nameWrap,new TextBox{
            ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,
            Font=Theme.Face(10.8f,true),Text=suggestedName??""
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

        Theme.Line(card,16,118,484);
        lockLineupCars=Theme.Add(card,new DarkCheck{
            Text="将本场已选 "+distinct.Length+" 款车型收录为此组别专属车池（取消则全车库自由可选）",
            Checked=distinct.Length>0,Font=Theme.Face(9.3f,true),ForeColor=Theme.Text,Cursor=Cursors.Hand
        },16,128,484,30);
        includeGrid=Theme.Add(card,new DarkCheck{
            Text="同时保存当前赛道（"+trackName+"）、圈数、天气与逐车 AI 阵容",
            Checked=true,Font=Theme.Face(9.3f),ForeColor=Theme.Dim,Cursor=Cursors.Hand
        },16,162,484,30);

        string sample=distinct.Length==0?"（未指定特定车型，保持全车库可选）":string.Join("、",distinct.Take(4).Select(Garage.DisplayName))+(distinct.Length>4?" 等 "+distinct.Length+" 款":"");
        previewInfo=Theme.LabelAt(card,"当前阵容车型："+sample,16,198,484,40,8.7f,false,Theme.Muted);
        previewInfo.TextAlign=ContentAlignment.TopLeft;

        var cancel=Theme.Btn(this,"取消",276,346,112,42,()=>Close(),false);((DarkButton)cancel).Subtle=true;
        var ok=Theme.Btn(this,"保存并切换组别",398,346,142,42,()=>{
            string nm=nameBox.Text.Trim();
            if(string.IsNullOrEmpty(nm)){
                MessageBox.Show(this,"请先输入新组别的名称，例如「F1 2026」或「WEC 2025」。","保存新组别",MessageBoxButtons.OK,MessageBoxIcon.Information);
                nameBox.Focus();return;
            }
            ResultGroup=GroupStore.AddCustomGroup(nm,"",lockLineupCars.Checked?distinct:new string[0]);
            DialogResult=DialogResult.OK;Close();
        },true);
        AcceptButton=ok;CancelButton=cancel;
        Shown+=(o,e)=>{nameBox.Focus();nameBox.SelectAll();};
        ResumeLayout(true);
    }
}

// Content Manager inspired 3-pane car selector:
// Left: Brand (with ui/badge.png logos) / Country / Tag facets
// Center: Multi-filter car list (series, year, source, sort, multi-token search)
// Right: Large preview + specs matrix + clickable CM tag pills
internal sealed class CarPickerDialog:Form {
    ListBox facetList,list;
    TextBox filter;
    DarkButton[] facetTabs;
    ComboBox seriesBox,yearBox,sourceBox,sortBox;
    CarImage preview;
    PictureBox brandBadge;
    Label count,title,subMeta,specsLabel,idLabel;
    FlowLayoutPanel tagFlow;
    Button accept;
    string[] pool;
    int facetMode; // 0=brand, 1=country, 2=tag
    string activeFacetKey="";
    bool searching,buildingFacets;
    internal string Selected;
    internal CarPickerDialog(string[] allowedIds,string currentId,string heading="选择车辆"){
        pool=(allowedIds??new string[0]).Where(c=>Garage.All.ContainsKey(c)).ToArray();
        SuspendLayout();
        LocalAppearance.Window(this,heading,new Size(1080,652));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},22,18,4,24);
        Theme.LabelAt(this,heading,34,10,240,38,16,true,Theme.Text);
        count=Theme.LabelAt(this,"",290,16,766,26,9.5f,false,Theme.Dim);count.TextAlign=ContentAlignment.MiddleRight;

        // Top CM multi-filter toolbar
        var bar=Theme.PanelAt(this,22,56,332,38);
        Theme.LabelAt(bar,"\uE721",10,5,22,26,10.5f,false,Theme.Dim).Font=Theme.Icons(10.5f);
        filter=Theme.Add(bar,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(10f),AccessibleName="搜索车型、品牌、国家、年份或标签"},38,9,246,22);
        var prompt=Theme.LabelAt(bar,"搜车名/品牌/国家/年份/标签 (如 f1 2026)",36,4,248,30,9f,false,Theme.Muted);
        prompt.BringToFront();prompt.MouseDown+=(o,e)=>filter.Focus();
        var clear=Theme.Btn(bar,"清空",286,3,42,30,()=>{filter.Clear();filter.Focus();},false);
        ((DarkButton)clear).Flat=true;clear.Font=Theme.Face(8.8f);clear.Visible=false;
        filter.GotFocus+=(o,e)=>prompt.Visible=false;filter.LostFocus+=(o,e)=>prompt.Visible=filter.TextLength==0;

        seriesBox=Theme.Drop(this,CmCatalogUi.SeriesFilters,364,58,154);seriesBox.SelectedIndex=0;seriesBox.AccessibleName="按系列筛选";
        yearBox=Theme.Drop(this,new[]{"全部年份"},526,58,118);yearBox.AccessibleName="按年份筛选";
        sourceBox=Theme.Drop(this,new[]{"全部来源","本机 Mod","内置/官方"},652,58,114);sourceBox.SelectedIndex=0;sourceBox.AccessibleName="按来源筛选";
        sortBox=Theme.Drop(this,new[]{"名称 A-Z","年份 新→旧","极速 高→低","品牌 A-Z"},774,58,124);sortBox.SelectedIndex=0;sortBox.AccessibleName="排序方式";
        var resetBtn=(DarkButton)Theme.Btn(this,"重置筛选",906,57,74,36,ResetFilters,false);resetBtn.Subtle=true;resetBtn.Font=Theme.Face(8.8f,true);
        var rescanBtn=(DarkButton)Theme.Btn(this,"刷新",986,57,70,36,()=>{
            Cursor=Cursors.WaitCursor;
            try{
                ModCatalog.Refresh();
                pool=Garage.All.Keys.OrderBy(k=>Garage.All[k].name,StringComparer.OrdinalIgnoreCase).ToArray();
                PopulateYearBox();RebuildFacets("");Search(Selected);
            }finally{Cursor=Cursors.Default;}
        },false);rescanBtn.Subtle=true;rescanBtn.Font=Theme.Face(8.8f,true);

        // Left pane: CM Brand / Country / Tag facets
        var leftCard=Theme.PanelAt(this,22,104,228,504);
        string[] fTabs={"品牌","国家","标签"};
        facetTabs=new DarkButton[3];
        for(int i=0;i<3;i++){
            int m=i;
            var tb=(DarkButton)Theme.Btn(leftCard,fTabs[i],8+i*72,8,68,28,()=>{facetMode=m;UpdateFacetTabs();RebuildFacets("");Search(Selected);},false);
            tb.Subtle=true;tb.Font=Theme.Face(8.8f,true);facetTabs[i]=tb;
        }
        UpdateFacetTabs();
        facetList=Theme.Add(leftCard,new ListBox{
            AccessibleName="分类筛选列表",Font=Theme.Face(9.1f),DrawMode=DrawMode.OwnerDrawFixed,
            ItemHeight=32,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card
        },4,42,220,456);
        DarkScroll.Attach(facetList);
        facetList.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=facetList.Items.Count)return;
            CmCatalogUi.DrawFacetRow(e.Graphics,e.Bounds,(CmCatalogUi.FacetItem)facetList.Items[e.Index],(e.State&DrawItemState.Selected)!=0,facetMode==0);
        };
        facetList.SelectedIndexChanged+=(o,e)=>{
            if(buildingFacets)return;
            var fi=facetList.SelectedItem as CmCatalogUi.FacetItem;
            activeFacetKey=fi==null?"":fi.Key;
            Search(Selected);
        };

        // Middle pane: Car list
        var midCard=Theme.PanelAt(this,260,104,432,504);
        list=Theme.Add(midCard,new ListBox{
            AccessibleName="车辆列表",Font=Theme.Face(9.6f),DrawMode=DrawMode.OwnerDrawFixed,
            ItemHeight=46,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card
        },4,4,424,496);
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
            Theme.Draw(e.Graphics,g.name,Theme.Face(9.6f,true),sel?Theme.Hot:Theme.Text,tx,e.Bounds.Y+3,e.Bounds.Width-tx-66,20);
            var subParts=new List<string>();
            if(!string.IsNullOrEmpty(g.brand))subParts.Add(g.brand);
            if(g.year>0)subParts.Add(g.year.ToString());
            if(!string.IsNullOrEmpty(g.countryCN)&&g.countryCN!="其他地区")subParts.Add(g.countryCN);
            subParts.Add(g.shift);
            if(g.top>0)subParts.Add(g.top+" km/h");
            Theme.Draw(e.Graphics,string.Join(" · ",subParts),Theme.Face(8.3f),Theme.Muted,tx,e.Bounds.Y+24,e.Bounds.Width-tx-66,18);
            string rightBadge=g.builtIn?"内置":(g.series=="F1 / 方程式"?"F1":g.series=="WEC / 原型耐力"?"WEC":g.series=="IndyCar"?"Indy":"Mod");
            Theme.Draw(e.Graphics,rightBadge,Theme.Face(8.2f,true),g.builtIn?Theme.Muted:Theme.Online,e.Bounds.Width-62,e.Bounds.Y,54,46,true);
        };

        // Right pane: CM preview, specs matrix & clickable tag pills
        var rightCard=Theme.PanelAt(this,702,104,354,446);
        preview=Theme.Add(rightCard,new CarImage{GarageView=true},0,0,354,196);
        brandBadge=Theme.Add(rightCard,new PictureBox{SizeMode=PictureBoxSizeMode.Zoom,BackColor=Theme.Card},14,206,30,30);
        title=Theme.LabelAt(rightCard,"",50,202,292,26,11.8f,true,Theme.Text);
        subMeta=Theme.LabelAt(rightCard,"",50,226,292,20,8.7f,false,Theme.Dim);
        Theme.Line(rightCard,14,252,326);
        specsLabel=Theme.LabelAt(rightCard,"",14,260,326,64,9.1f,false,Theme.Text);specsLabel.TextAlign=ContentAlignment.TopLeft;
        Theme.LabelAt(rightCard,"标签（点击可按该 Tag 筛选）",14,328,326,18,8.3f,false,Theme.Muted);
        tagFlow=Theme.Add(rightCard,new FlowLayoutPanel{BackColor=Theme.Card,AutoScroll=true,WrapContents=true,Padding=new Padding(0)},12,348,330,58);
        DarkScroll.Panel(tagFlow);
        idLabel=Theme.LabelAt(rightCard,"",14,412,326,26,8.4f,false,Theme.Muted);

        var cancel=Theme.Btn(this,"取消",702,562,118,46,()=>Close(),false);((DarkButton)cancel).Subtle=true;
        accept=Theme.Btn(this,"使用此车型",832,562,224,46,Choose,true);
        AcceptButton=accept;CancelButton=cancel;
        Theme.LabelAt(this,"单击预览，双击确认。左侧可按品牌 / 国家 / Tag 分类筛选，支持空格多词搜索。",22,616,670,24,8.8f,false,Theme.Muted);

        list.SelectedIndexChanged+=(o,e)=>{if(!searching)UpdatePreview();};
        list.MouseDoubleClick+=(o,e)=>{if(e.Button==MouseButtons.Left&&list.IndexFromPoint(e.Location)>=0)Choose();};
        filter.KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Down&&list.Items.Count>0){list.Focus();e.SuppressKeyPress=true;}};
        filter.TextChanged+=(o,e)=>{clear.Visible=filter.TextLength>0;Search(Selected);};
        seriesBox.SelectedIndexChanged+=(o,e)=>{RebuildFacets(activeFacetKey);Search(Selected);};
        yearBox.SelectedIndexChanged+=(o,e)=>{RebuildFacets(activeFacetKey);Search(Selected);};
        sourceBox.SelectedIndexChanged+=(o,e)=>{RebuildFacets(activeFacetKey);Search(Selected);};
        sortBox.SelectedIndexChanged+=(o,e)=>Search(Selected);
        Shown+=(o,e)=>{filter.Focus();prompt.Visible=filter.TextLength==0;};

        PopulateYearBox();
        RebuildFacets("");
        Search(currentId);
        ResumeLayout(true);
    }
    void UpdateFacetTabs(){for(int i=0;i<3;i++){facetTabs[i].Selected=i==facetMode;facetTabs[i].Invalidate();}}
    void ResetFilters(){
        searching=true;
        try{
            filter.Clear();
            seriesBox.SelectedIndex=0;yearBox.SelectedIndex=0;sourceBox.SelectedIndex=0;sortBox.SelectedIndex=0;
            activeFacetKey="";
        }finally{searching=false;}
        RebuildFacets("");
        Search(Selected);
    }
    void PopulateYearBox(){
        var years=pool.Select(id=>Garage.All[id].year).Where(y=>y>0).Distinct().OrderByDescending(y=>y).ToArray();
        yearBox.BeginUpdate();
        try{
            yearBox.Items.Clear();
            yearBox.Items.Add("全部年份");
            foreach(int y in years)yearBox.Items.Add(y.ToString());
            yearBox.SelectedIndex=0;
        }finally{yearBox.EndUpdate();}
    }
    IEnumerable<Garage> BaseFilteredCars(){
        string series=seriesBox.SelectedIndex>0?CmCatalogUi.SeriesFilters[seriesBox.SelectedIndex]:"";
        int wantYear=0;if(yearBox.SelectedIndex>0)int.TryParse(yearBox.SelectedItem.ToString(),out wantYear);
        int srcMode=sourceBox.SelectedIndex;
        foreach(string cid in pool){
            Garage g;if(!Garage.All.TryGetValue(cid,out g))continue;
            if(srcMode==1&&g.builtIn)continue;
            if(srcMode==2&&!g.builtIn)continue;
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
            count.Text="显示 "+list.Items.Count+" / "+pool.Length+" 辆车";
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
                brandBadge.Image=null;
                title.Text="没有匹配的车辆";subMeta.Text="尝试点击「重置筛选」或更换关键词。";specsLabel.Text="";idLabel.Text="";
                return;
            }
            var g=Garage.All[Selected];
            var skins=Garage.SkinsFor(Selected);
            preview.Driver=string.IsNullOrEmpty(g.brand)?g.series:g.brand;
            preview.Position=g.year>0?g.year.ToString():(g.builtIn?"":"MOD");
            preview.ShowCar(Selected,skins.Length>0?skins[0]:"");
            brandBadge.Image=ModCatalog.BadgeThumb(g.badgePath,28);
            title.Text=g.name;
            var metaParts=new List<string>();
            if(!string.IsNullOrEmpty(g.brand))metaParts.Add(g.brand);
            if(!string.IsNullOrEmpty(g.countryCN))metaParts.Add(g.countryCN);
            if(g.year>0)metaParts.Add(g.year+" 年");
            if(!string.IsNullOrEmpty(g.series))metaParts.Add(g.series);
            subMeta.Text=string.Join("  ·  ",metaParts);
            var line1=new List<string>();
            if(!string.IsNullOrEmpty(g.power))line1.Add("马力 "+g.power);
            if(!string.IsNullOrEmpty(g.weight))line1.Add("车重 "+g.weight);
            var line2Parts=new List<string>{"极速 "+g.top+" km/h",g.shift,skins.Length+" 款涂装"};
            if(!string.IsNullOrEmpty(g.pwRatio))line2Parts.Insert(1,"推重比 "+g.pwRatio);
            specsLabel.Text=(line1.Count>0?string.Join("  ·  ",line1)+"\r\n":"")+string.Join(" · ",line2Parts);
            idLabel.Text="目录："+g.id+(string.IsNullOrEmpty(g.author)?"":"  ·  作者："+g.author);
            if(g.tags!=null){
                foreach(string raw in g.tags.Take(12)){
                    string t=CmCatalogUi.CleanTag(raw);
                    if(t.Length<2||t.Length>24)continue;
                    var pill=new DarkButton{
                        Text=t,Subtle=true,Font=Theme.Face(8.1f),Height=22,
                        Width=Math.Min(120,Math.Max(42,TextRenderer.MeasureText(t,Theme.Face(8.1f)).Width+14)),
                        Margin=new Padding(2)
                    };
                    string captured=t;
                    pill.Click+=(o,e)=>{
                        facetMode=2;UpdateFacetTabs();
                        RebuildFacets(captured);
                        if(!string.Equals(activeFacetKey,captured,StringComparison.OrdinalIgnoreCase)){
                            filter.Text=captured;
                        }else Search(Selected);
                    };
                    tagFlow.Controls.Add(pill);
                }
            }
        }finally{tagFlow.ResumeLayout(true);}
    }
    void Choose(){if(Selected!=null){DialogResult=DialogResult.OK;Close();}}
}

// Content Manager inspired Custom Group & Season Builder:
// Filter by Series (F1/WEC/IndyCar/GT/TCR), Brand, Country, Year, Tag, Source,
// bind default track, import current race grid, or create a brand-new named group in 1 click.
internal sealed class GroupManagerDialog:Form {
    ListBox groupList,carList;
    TextBox nameBox,searchBox;
    ComboBox seriesBox,brandBox,countryBox,yearBox,stateBox;
    Label summaryLabel,statsLabel,trackLabel;
    Button delBtn,copyBtn,saveBtn,useBtn,pickTrackBtn;
    List<GroupEntry> groups;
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
        groups=GroupStore.LoadCustom().Select(g=>new GroupEntry{
            id=g.id,name=g.name,defaultTrack=g.defaultTrack,
            cars=(g.cars??new string[0]).ToArray()
        }).ToList();
        allCarIds=Garage.All.Values.OrderBy(g=>g.name,StringComparer.OrdinalIgnoreCase).Select(g=>g.id).ToArray();
        SuspendLayout();
        LocalAppearance.Window(this,"自定义比赛组别与赛季组合",new Size(1100,664));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},22,18,4,24);
        Theme.LabelAt(this,"自定义比赛组别管理",34,10,320,38,15.5f,true,Theme.Text);
        statsLabel=Theme.LabelAt(this,"",360,16,716,26,9f,false,Theme.Dim);statsLabel.TextAlign=ContentAlignment.MiddleRight;

        // Left column: custom groups list
        var leftCard=Theme.PanelAt(this,22,58,254,538);
        Theme.LabelAt(leftCard,"我的自定义组别",14,12,180,24,10,true,Theme.Text);
        groupList=Theme.Add(leftCard,new ListBox{
            Font=Theme.Face(9.6f),DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=44,
            IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card
        },8,40,238,360);
        DarkScroll.Attach(groupList);
        groupList.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=groupList.Items.Count)return;
            var g=(GroupEntry)groupList.Items[e.Index];
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(61,27,35):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            if(sel)using(var b=new SolidBrush(Theme.Accent))e.Graphics.FillRectangle(b,0,e.Bounds.Y,3,e.Bounds.Height);
            Theme.Draw(e.Graphics,g.name,Theme.Face(9.6f,true),sel?Theme.Hot:Theme.Text,12,e.Bounds.Y+4,214,20);
            int n=g.cars==null?0:g.cars.Length;
            var td=TrackData.Find(g.defaultTrack);
            string sub=(n==0?"全车库自由":n+" 辆车")+(td!=null?" · "+td.Name:"");
            Theme.Draw(e.Graphics,sub,Theme.Face(8.2f),Theme.Muted,12,e.Bounds.Y+24,214,16);
        };
        Theme.Btn(leftCard,"+ 新建组别",12,410,112,34,()=>AddNewGroup("新比赛组 "+(groups.Count+1),new string[0],currentTrackKey),true);
        copyBtn=Theme.Btn(leftCard,"复制组别",130,410,112,34,DuplicateGroup,false);((DarkButton)copyBtn).Subtle=true;
        delBtn=Theme.Btn(leftCard,"删除组别",12,452,112,34,DeleteGroup,false);((DarkButton)delBtn).Subtle=true;
        var rescan=Theme.Btn(leftCard,"刷新车图",130,452,112,34,RescanLocal,false);((DarkButton)rescan).Subtle=true;
        var fromActive=Theme.Btn(leftCard,"用当前比赛阵容建组",12,494,230,34,()=>{
            string nm="自由混组 "+(groups.Count+1);
            AddNewGroup(nm,currentLineup,currentTrackKey);
        },false);((DarkButton)fromActive).Subtle=true;fromActive.Font=Theme.Face(9f,true);

        // Right column: CM-style editor
        var rightCard=Theme.PanelAt(this,286,58,792,538);
        Theme.LabelAt(rightCard,"组别名称",16,14,72,26,9.4f,true,Theme.Dim);
        var nameWrap=Theme.PanelAt(rightCard,90,10,248,34);
        nameBox=Theme.Add(nameWrap,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(10.2f,true)},10,7,228,22);

        trackLabel=Theme.LabelAt(rightCard,"默认赛道：斯帕",350,14,226,26,9f,false,Theme.Dim);
        pickTrackBtn=Theme.Btn(rightCard,"选默认赛道",582,10,94,34,PickDefaultTrack,false);((DarkButton)pickTrackBtn).Subtle=true;pickTrackBtn.Font=Theme.Face(8.8f,true);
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
        countryBox=Theme.Drop(rightCard,new[]{"全部国家"},452,53,104);countryBox.DropDownWidth=180;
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
            Theme.Draw(e.Graphics,g.name,Theme.Face(9.4f,chk),chk?Theme.Text:Theme.Dim,tx,e.Bounds.Y,340,38);
            string meta=string.Join(" · ",new[]{g.brand,g.year>0?g.year.ToString():"",g.countryCN=="其他地区"?"":g.countryCN,g.series}.Where(s=>!string.IsNullOrEmpty(s)));
            Theme.Draw(e.Graphics,meta,Theme.Face(8.4f),Theme.Muted,412,e.Bounds.Y,268,38);
            Theme.Draw(e.Graphics,g.builtIn?"内置":"Mod",Theme.Face(8.2f),g.builtIn?Theme.Muted:Theme.Online,690,e.Bounds.Y,46,38,true);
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

        var checkShown=Theme.Btn(rightCard,"全选当前筛选",16,492,114,34,()=>{
            if(groupList.SelectedIndex<0)return;
            foreach(string cid in carList.Items)checkedCars.Add(cid);
            SyncCurrentGroup();carList.Invalidate();
        },false);((DarkButton)checkShown).Subtle=true;checkShown.Font=Theme.Face(8.9f,true);
        var clearSel=Theme.Btn(rightCard,"清空勾选",138,492,90,34,()=>{
            if(groupList.SelectedIndex<0)return;
            checkedCars.Clear();SyncCurrentGroup();carList.Invalidate();
        },false);((DarkButton)clearSel).Subtle=true;clearSel.Font=Theme.Face(8.9f);
        var saveFilterAsNew=Theme.Btn(rightCard,"将当前筛选存为新组别",236,492,168,34,CreateGroupFromFilter,false);
        ((DarkButton)saveFilterAsNew).Subtle=true;saveFilterAsNew.Font=Theme.Face(8.9f,true);
        var resetF=Theme.Btn(rightCard,"重置筛选",412,492,84,34,()=>{
            searchBox.Clear();seriesBox.SelectedIndex=0;brandBox.SelectedIndex=0;countryBox.SelectedIndex=0;yearBox.SelectedIndex=0;stateBox.SelectedIndex=0;
        },false);((DarkButton)resetF).Subtle=true;resetF.Font=Theme.Face(8.8f);
        Theme.LabelAt(rightCard,"筛选后点左侧按钮可一键成组",502,492,276,34,8.6f,false,Theme.Muted).TextAlign=ContentAlignment.MiddleRight;

        // Footer
        Theme.LabelAt(this,"提示：每个自定义组别独立保存车型池、默认赛道与比赛预设；未勾选任何车型时表示全车库自由可选。",22,608,680,34,8.9f,false,Theme.Muted);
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
        RefreshGroupList(groups.Count>0?0:-1);
        ResumeLayout(true);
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
            countryBox.Items.Clear();countryBox.Items.Add("全部国家");
            foreach(var grp in all.Where(c=>!string.IsNullOrEmpty(c.country)).GroupBy(c=>c.country,StringComparer.OrdinalIgnoreCase).OrderByDescending(g=>g.Count())){
                cKeys.Add(grp.Key);
                countryBox.Items.Add(ModCatalog.CountryDisplay(grp.Key)+" · "+grp.Key);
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
        statsLabel.Text="本机共 "+Garage.All.Count+" 辆车（含 "+mods+" 辆 Mod）  ·  "+TrackData.All.Count+" 个赛道布局（含 "+modTracks+" 个 Mod）";
    }
    void ToggleCar(string cid){
        if(!checkedCars.Remove(cid))checkedCars.Add(cid);
        SyncCurrentGroup();
    }
    void SyncCurrentGroup(){
        if(groupList.SelectedIndex<0||groupList.SelectedIndex>=groups.Count)return;
        var g=groups[groupList.SelectedIndex];
        g.name=string.IsNullOrWhiteSpace(nameBox.Text)?"未命名组别":nameBox.Text.Trim();
        g.cars=checkedCars.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();
        summaryLabel.Text=g.cars.Length==0?"全车库":"已选 "+g.cars.Length+" 辆";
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
            nameBox.Enabled=delBtn.Enabled=copyBtn.Enabled=useBtn.Enabled=pickTrackBtn.Enabled=has;
            checkedCars.Clear();
            if(has){
                var g=groups[groupList.SelectedIndex];
                nameBox.Text=g.name;
                var td=TrackData.Find(g.defaultTrack);
                trackLabel.Text="默认赛道："+(td!=null?td.FullName:"斯帕");
                if(g.cars!=null)foreach(var c in g.cars)if(Garage.All.ContainsKey(c))checkedCars.Add(c);
                summaryLabel.Text=checkedCars.Count==0?"全车库":"已选 "+checkedCars.Count+" 辆";
            }else{
                nameBox.Text="";trackLabel.Text="默认赛道：—";summaryLabel.Text="请新建组别";
            }
        }finally{loading=false;}
        PopulateCars();
    }
    void PickDefaultTrack(){
        if(groupList.SelectedIndex<0||groupList.SelectedIndex>=groups.Count)return;
        var g=groups[groupList.SelectedIndex];
        var initial=TrackData.Find(g.defaultTrack)??TrackData.Find("spa")??TrackData.All.FirstOrDefault();
        using(var dlg=new CourseDialog(initial,g.id,2)){
            if(dlg.ShowDialog(this)!=DialogResult.OK||dlg.Selected==null)return;
            g.defaultTrack=dlg.Selected.Key;
            trackLabel.Text="默认赛道："+dlg.Selected.FullName;
            groupList.Invalidate();
        }
    }
    void CreateGroupFromFilter(){
        var filtered=new List<string>();
        foreach(string cid in carList.Items)filtered.Add(cid);
        if(filtered.Count==0){
            MessageBox.Show(this,"当前筛选条件下没有匹配的车辆，请先放宽筛选条件。","按筛选建组",MessageBoxButtons.OK,MessageBoxIcon.Information);
            return;
        }
        var parts=new List<string>();
        if(yearBox.SelectedIndex>0)parts.Add(yearBox.SelectedItem.ToString());
        if(seriesBox.SelectedIndex>0)parts.Add(CmCatalogUi.SeriesFilters[seriesBox.SelectedIndex].Split('/')[0].Trim());
        if(brandBox.SelectedIndex>0)parts.Add(brandBox.SelectedItem.ToString());
        if(!string.IsNullOrWhiteSpace(searchBox.Text))parts.Add(searchBox.Text.Trim());
        string suggested=parts.Count>0?string.Join(" ",parts):"自定义组合 "+(groups.Count+1);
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
            name=string.IsNullOrWhiteSpace(name)?"自定义组 "+(groups.Count+1):name.Trim(),
            defaultTrack=string.IsNullOrWhiteSpace(trackKey)?"spa":trackKey,
            cars=(initialCars??new string[0]).Where(c=>Garage.All.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        };
        groups.Add(g);
        RefreshGroupList(groups.Count-1);
        nameBox.Focus();nameBox.SelectAll();
    }
    void DuplicateGroup(){
        if(groupList.SelectedIndex<0||groupList.SelectedIndex>=groups.Count)return;
        var src=groups[groupList.SelectedIndex];
        AddNewGroup(src.name+" 副本",(src.cars??new string[0]).ToArray(),src.defaultTrack);
    }
    void DeleteGroup(){
        if(groupList.SelectedIndex<0||groupList.SelectedIndex>=groups.Count)return;
        int idx=groupList.SelectedIndex;
        if(MessageBox.Show(this,"确定删除自定义组别「"+groups[idx].name+"」吗？","删除组别",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        groups.RemoveAt(idx);
        RefreshGroupList(Math.Min(idx,groups.Count-1));
    }
    void RescanLocal(){
        Cursor=Cursors.WaitCursor;
        try{
            ModCatalog.Refresh();
            allCarIds=Garage.All.Values.OrderBy(g=>g.name,StringComparer.OrdinalIgnoreCase).Select(g=>g.id).ToArray();
            PopulateFilterCombos();
            UpdateStats();
            PopulateCars();
        }finally{Cursor=Cursors.Default;}
    }
    void SaveAll(bool activate){
        SyncCurrentGroup();
        GroupStore.SaveCustom(groups);
        Changed=true;
        if(activate&&groupList.SelectedIndex>=0&&groupList.SelectedIndex<groups.Count)
            ActivateGroupId=groups[groupList.SelectedIndex].id;
        DialogResult=DialogResult.OK;
        Close();
    }
}
