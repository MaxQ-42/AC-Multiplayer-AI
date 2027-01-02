using System.Linq;
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class Circuit:Control{
    // One decode per control. Keep the completed artwork on the UI thread only.
    sealed class Art:IDisposable{
        public TrackData Track;
        public Size Size;
        public Bitmap Picture;
        public void Dispose(){if(Picture!=null)Picture.Dispose();}
    }
    readonly LinkedList<Art> recent=new LinkedList<Art>();
    readonly Timer poll=new Timer{Interval=32};
    Task<Art> pending;
    TrackData track;
    Art current;
    int lastResize;bool settling;
    bool hot,closed;
    public bool ReadOnlyPreview;
    string seasonTitle,seasonDetail;
    internal void SetEvent(TrackData t,string group,int season){
        var round=group==F1Calendar.GroupId?F1Calendar.Find(t.Key):null;
        string title=round==null?null:round.Code+"  "+round.Title.Split('·')[0].Trim();
        string detail=round==null?null:round.Title.Split('·')[1].Trim()+"  ·  "+round.SessionLabel(season);
        if(seasonTitle!=title||seasonDetail!=detail){
            seasonTitle=title;seasonDetail=detail;Invalidate();
        }
        Set(t);
    }
    internal bool PreviewReady{get{return track==null||current!=null;}}
    public Circuit(){
        DoubleBuffered=true;ResizeRedraw=true;Cursor=Cursors.Hand;AccessibleRole=AccessibleRole.PushButton;TabStop=true;
        poll.Tick+=(o,e)=>Advance();
    }
    public void Set(TrackData t){
        if(track==t)return;
        track=t;
        AccessibleName=t==null?"":(ReadOnlyPreview?"赛道预览  ":"切换赛道  ")+t.FullName;
        Request();
    }
    protected override void OnSizeChanged(EventArgs e){
        base.OnSizeChanged(e);
        if(track==null||closed)return;
        // Keep drawing the previous track surface throughout the gesture.
        lastResize=Environment.TickCount;settling=true;current=null;
        if(!poll.Enabled)poll.Start();
    }
    internal void Trim(){
        var keep=current??recent.FirstOrDefault(a=>a.Track==track);
        foreach(var a in recent)if(a!=keep)a.Dispose();
        recent.Clear();
        if(keep!=null)recent.AddFirst(keep);
    }
    void Request(){
        if(closed)return;
        settling=false;current=null;
        if(track!=null){
            var hit=recent.FirstOrDefault(a=>a.Track==track&&a.Size==ClientSize);
            if(hit!=null){recent.Remove(hit);recent.AddFirst(hit);current=hit;}
        }
        if(!PreviewReady||pending!=null)poll.Start();else poll.Stop();
        Invalidate();
    }
    void Advance(){
        if(closed)return;
        if(pending!=null){
            if(!pending.IsCompleted)return;
            var art=pending.Result;
            pending=null;
            if(art.Track==track&&art.Size==ClientSize){
                current=art;recent.AddFirst(art);
                if(recent.Count>5){recent.Last.Value.Dispose();recent.RemoveLast();}
                Invalidate();
            }else art.Dispose();
        }
        if(PreviewReady||Width<2||Height<2){poll.Stop();return;}
        if(settling){
            if(Theme.Resizing||unchecked(Environment.TickCount-lastResize)<85)return;
            Request();
            if(PreviewReady)return;
        }
        var wanted=track;var size=ClientSize;
        pending=Task.Run(()=>Render(wanted,size));
    }
    static Art Render(TrackData wanted,Size size){
        var art=new Art{Track=wanted,Size=size};
        try{
            string folder=wanted.UI;
            art.Picture=new Bitmap(size.Width,size.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(art.Picture)){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.Clear(Theme.Card);
                var rect=new Rectangle(Point.Empty,size);
                PaintFile(g,Path.Combine(folder,"preview.png"),size,false);
                using(var b=new LinearGradientBrush(rect,Color.FromArgb(255,24,26,32),Color.FromArgb(116,12,14,19),0f))g.FillRectangle(b,rect);
                using(var b=new LinearGradientBrush(rect,Color.FromArgb(66,16,18,26),Color.FromArgb(116,11,12,15),90f))g.FillRectangle(b,rect);
                if(!PaintFile(g,Path.Combine(folder,"outline_cropped.png"),size,true))
                    PaintFile(g,Path.Combine(folder,"outline.png"),size,true);
            }
        }catch{art.Dispose();art.Picture=null;}
        return art;
    }
    static bool PaintFile(Graphics g,string path,Size size,bool route){
        if(!File.Exists(path))return false;
        try{
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var img=Image.FromStream(f)){
                var crop=new Rectangle(0,0,img.Width,img.Height);
                if(route){
                    // AC outlines often have generous transparent padding.
                    using(var probe=new Bitmap(img,128,128)){
                        int l=127,t=127,r=0,b=0;
                        for(int y=0;y<128;y++)for(int x=0;x<128;x++){
                            if(probe.GetPixel(x,y).A<16)continue;
                            l=Math.Min(l,x);r=Math.Max(r,x);t=Math.Min(t,y);b=Math.Max(b,y);
                        }
                        if(r>l&&b>t)crop=Rectangle.FromLTRB(Math.Max(0,l-2)*img.Width/128,Math.Max(0,t-2)*img.Height/128,
                            Math.Min(128,r+3)*img.Width/128,Math.Min(128,b+3)*img.Height/128);
                    }
                }
                double ratio=route?Math.Min((size.Width<315?69.0:111.0)/crop.Width,(size.Height-14.0)/crop.Height):
                    Math.Max((double)size.Width/img.Width,(double)size.Height/img.Height);
                int w=Math.Max(1,(int)Math.Round(crop.Width*ratio)),h=Math.Max(1,(int)Math.Round(crop.Height*ratio));
                g.DrawImage(img,new Rectangle(route?size.Width-(size.Width<315?44:68)-w/2:(size.Width-w)/2,(size.Height-h)/2,w,h),crop,GraphicsUnit.Pixel);
                return true;
            }
        }catch{return false;}
    }
    protected override void Dispose(bool disposing){
        if(disposing&&!closed){
            closed=true;poll.Dispose();
            if(pending!=null)pending.ContinueWith(job=>job.Result.Dispose(),TaskScheduler.Default);
            foreach(var art in recent)art.Dispose();
            recent.Clear();current=null;
        }
        base.Dispose(disposing);
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);if(!ReadOnlyPreview){hot=true;Invalidate();}}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=false;Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void OnKeyDown(KeyEventArgs e){
        if(!ReadOnlyPreview&&(e.KeyCode==Keys.Space||e.KeyCode==Keys.Enter)){
            e.SuppressKeyPress=true;OnClick(e);
        }else base.OnKeyDown(e);
    }
    protected override void OnPaint(PaintEventArgs e){
        if(track==null||Width<140||Height<30)return;
        var g=e.Graphics;
        g.Clear(Parent==null?Theme.Bg:Parent.BackColor);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var r=new RectangleF(0.5f,0.5f,Width-1.5f,Height-1.5f);
        using(var path=Theme.Round(r,8)){
            var state=g.Save();
            g.SetClip(path);
            if(current!=null&&current.Picture!=null)g.DrawImageUnscaled(current.Picture,0,0);
            else {
                var last=recent.FirstOrDefault(a=>a.Track==track&&a.Picture!=null);
                if(last!=null){g.InterpolationMode=InterpolationMode.Bilinear;g.DrawImage(last.Picture,ClientRectangle,0,0,last.Picture.Width,last.Picture.Height,GraphicsUnit.Pixel);}
                else using(var b=new SolidBrush(Theme.Card))g.FillRectangle(b,r);
            }
            int offset=Math.Max(0,(Height-96)/2);
            using(var b=new SolidBrush(Theme.Accent))g.FillRectangle(b,18,16+offset,16,3);
            string tag=ReadOnlyPreview?"本机布局":seasonTitle!=null?"F1 2027  ·  切换赛道":"切换赛道";
            var tagFont=Theme.Face(9,true);
            int tagW=TextRenderer.MeasureText(tag,tagFont,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;
            Theme.Draw(g,tag,tagFont,Color.FromArgb(220,223,230),42,7+offset,tagW+4,21);
            if(!ReadOnlyPreview)Theme.Draw(g,"\uE70D",Theme.Icons(8),Theme.Dim,42+tagW+6,8+offset,16,20);
            bool compact=Width<315;
            string caption=seasonTitle??track.Name;
            Theme.Draw(g,caption,Theme.Face(compact?(caption.Length>7?13:14.5f):(caption.Length>7?14.5f:16.5f),true),Theme.Text,16,30+offset,Width-(compact?95:142),34);
            Theme.Draw(g,seasonDetail??((track.Variant==""?"":track.Variant+" · ")+(track.Special?"自由练习":track.Boxes+" 车位")),Theme.Face(compact?8.8f:9.5f),Color.FromArgb(196,200,210),17,65+offset,Width-(compact?88:142),22);
            g.Restore(state);
            using(var pen=new Pen(!ReadOnlyPreview&&(hot||Focused)?Theme.Hot:Theme.CardEdge))g.DrawPath(pen,path);
        }
    }
}
// A native, borderless edit occupies the entire middle of the strip. NumericUpDown
// reserves space for its native spinner even when the spinner has been hidden.
internal sealed class StepInput:TextBox{
    decimal minimum,maximum=150,current;
    public event EventHandler ValueChanged;
    public decimal Minimum{
        get{return minimum;}
        set{minimum=value;maximum=Math.Max(maximum,value);Value=current;}
    }
    public decimal Maximum{
        get{return maximum;}
        set{maximum=value;minimum=Math.Min(minimum,value);Value=current;}
    }
    decimal Bound(decimal value){return Math.Max(minimum,Math.Min(maximum,decimal.Truncate(value)));}
    public decimal Value{
        get{return current;}
        set{
            decimal old=current;
            current=Bound(value);
            string formatted=current.ToString("0");
            if(Text!=formatted)Text=formatted;
            if(old!=current&&ValueChanged!=null)ValueChanged(this,EventArgs.Empty);
        }
    }
    internal decimal Pending{
        get{
            decimal n;
            return decimal.TryParse(Text,System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out n)?Bound(n):current;
        }
    }
    // Applying "2" while typing "20" would change the grid and discard drivers.
    public void Commit(){Value=Pending;}
    internal void MoveBy(int delta){Value=Pending+delta;}
    protected override void OnLostFocus(EventArgs e){
        if(!Disposing&&!IsDisposed)Commit();
        base.OnLostFocus(e);
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
        switch(keyData){
            case Keys.Enter:Commit();break;
            case Keys.Escape:Value=current;break;
            case Keys.Up:MoveBy(1);break;
            case Keys.Down:MoveBy(-1);break;
            case Keys.Control|Keys.A:break;
            default:return base.ProcessCmdKey(ref msg,keyData);
        }
        SelectAll();
        return true;
    }
    protected override void OnKeyPress(KeyPressEventArgs e){
        if(!char.IsControl(e.KeyChar)&&(e.KeyChar<'0'||e.KeyChar>'9'))e.Handled=true;
        base.OnKeyPress(e);
    }
}
internal sealed class Stepper:Panel{
    static readonly Color Strip=Theme.Inset;
    sealed class StepButton:Button{
        bool hot,down;
        public StepButton(string glyph,string hint){
            DoubleBuffered=true;Text=glyph;AccessibleName=hint;
            FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
            UseVisualStyleBackColor=false;BackColor=Strip;Cursor=Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e){hot=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hot=false;down=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){down=e.Button==MouseButtons.Left;Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnMouseCaptureChanged(EventArgs e){down=false;Invalidate();base.OnMouseCaptureChanged(e);}
        protected override void OnEnabledChanged(EventArgs e){if(!Enabled)hot=down=false;Invalidate();base.OnEnabledChanged(e);}
        protected override void OnPaint(PaintEventArgs e){
            Graphics g=e.Graphics;
            g.Clear(Strip);
            if(Enabled&&(hot||(Focused&&ShowFocusCues)))
                Theme.Surface(g,new RectangleF(0.5f,0.5f,Width-1.5f,Height-1.5f),down?Theme.Red:Theme.Edge,Color.Transparent,5);
            int x=Width/2,y=Height/2,r=Math.Min(6,Math.Min(x,y)-3);
            g.SmoothingMode=SmoothingMode.None;
            using(var pen=new Pen(!Enabled?Color.FromArgb(65,70,80):hot?Theme.Text:Theme.Dim,2)){
                g.DrawLine(pen,x-r,y,x+r,y);
                if(Text=="+")g.DrawLine(pen,x,y-r,x,y+r);
            }
        }
    }
    public readonly StepInput Number;
    readonly StepButton dec,inc;
    public void RefreshLimits(){
        decimal n=Number.Pending;
        dec.Enabled=n>Number.Minimum;inc.Enabled=n<Number.Maximum;
    }
    public Stepper(int low,int high,string name){
        DoubleBuffered=true;ResizeRedraw=true;BackColor=Theme.Card;Height=43;Width=130;
        dec=new StepButton("−","减少"+name){TabIndex=0};
        inc=new StepButton("+","增加"+name){TabIndex=2};
        Number=new StepInput{TabIndex=1,Minimum=low,Maximum=high,BackColor=Strip,ForeColor=Theme.Text,
            Font=Theme.Display(18),TextAlign=HorizontalAlignment.Center,BorderStyle=BorderStyle.None,
            AccessibleName=name,ImeMode=ImeMode.Disable,MaxLength=9};
        Controls.AddRange(new Control[]{dec,Number,inc});
        dec.Click+=(o,e)=>Number.MoveBy(-1);
        inc.Click+=(o,e)=>Number.MoveBy(1);
        Number.TextChanged+=(o,e)=>RefreshLimits();
        Number.GotFocus+=(o,e)=>Invalidate();Number.LostFocus+=(o,e)=>Invalidate();
        FitStrip();
        RefreshLimits();
    }
    protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);if(Number!=null)FitStrip();}
    static readonly Dictionary<int,Size> numberSizes=new Dictionary<int,Size>();
    void FitStrip(){
        int button=Math.Max(16,Math.Min((Width-50)/2,Math.Min(Width/4,Height-6)));
        int center=Math.Max(1,Width-2*(button+4));
        int pt=Math.Min(22,Math.Max(11,(int)Math.Round(Height*18.0/43)));
        while(pt>9){
            Size measured;
            if(!numberSizes.TryGetValue(pt,out measured))
                numberSizes[pt]=measured=TextRenderer.MeasureText("888",Theme.Display(pt),Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
            if(measured.Width+4<=center&&measured.Height+4<=Height)break;
            pt--;
        }
        var face=Theme.Display(pt);
        if(Number.Font!=face)Number.Font=face;
        dec.SetBounds(3,3,button,Math.Max(1,Height-6));
        inc.SetBounds(Width-button-3,3,button,Math.Max(1,Height-6));
        int preferred=Number.PreferredHeight;
        Number.SetBounds(button+4,(Height-preferred)/2,center,preferred);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        if(Width>14&&Height>14)
            Theme.Surface(e.Graphics,new RectangleF(.5f,.5f,Width-1.5f,Height-1.5f),Strip,
                Number!=null&&Number.Focused?Theme.Red:Theme.Edge,7);
    }
}
internal sealed class MenuStyle:ProfessionalColorTable{
    public override Color MenuItemSelected{get{return Color.FromArgb(60,37,43);}}
    public override Color MenuItemBorder{get{return Theme.Red;}}
    public override Color ToolStripDropDownBackground{get{return Theme.Card;}}
    public override Color MenuBorder{get{return Theme.Edge;}}
    public override Color ImageMarginGradientBegin{get{return Theme.Card;}}
    public override Color ImageMarginGradientMiddle{get{return Theme.Card;}}
    public override Color ImageMarginGradientEnd{get{return Theme.Card;}}
}

internal sealed class CourseDialog:Form{
    static readonly string[] CategoryFilters={"全部类别","FIA F3 赛历",F1Calendar.Filter,KunosStreetPacks.Filter,"F1 大奖赛","正规赛道","山路 / 漂移","公路 / 漫游","椭圆 / Indy","自由练习"};
    CourseList list;
    CourseRail rail;
    ListBox facetList;
    TextBox filter;
    DarkButton[] facetTabs;
    DarkButton modOnly;
    ComboBox catBox,sortBox;
    Label count,title,regionMeta,key;
    PictureBox flagPic;
    MetricCard mDist,mPits,mAi;
    FlowLayoutPanel tagFlow;
    Circuit preview;
    internal TrackData Selected;
    internal bool PreviewReady{get{return Selected==null||preview.PreviewReady;}}
    string mode,activeFacetKey="";
    Button accept;
    DarkButton raceChoice,sprintChoice,trackChoice;
    int sessionIndex;
    bool F1View{get{return catBox.SelectedItem as string==F1Calendar.Filter;}}
    bool KunosView{get{return catBox.SelectedItem as string==KunosStreetPacks.Filter;}}
    internal F1Calendar.Round Session{get{return F1View&&Selected!=null&&sessionIndex!=0?F1Calendar.Find(Selected.Key):null;}}
    internal bool Sprint{get{return Session!=null&&sessionIndex==2;}}
    bool searching,buildingFacets;
    int facetMode; // 0=country, 1=tag, 2=year
    readonly int humans;
    readonly ToolTip tip=new ToolTip{AutoPopDelay=8000,InitialDelay=300};
    internal CourseDialog(TrackData initial,string group,int humanCount=2){
        humans=humanCount;
        mode=group;sessionIndex=group==F1Calendar.GroupId?1:0;
        SuspendLayout();
        LocalAppearance.Window(this,"选择赛道",new Size(1056,620));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},22,18,4,24);
        Theme.LabelAt(this,"选择赛道",34,10,200,38,16,true,Theme.Text);
        count=Theme.LabelAt(this,"",250,16,782,26,9.5f,false,Theme.Dim);
        count.TextAlign=ContentAlignment.MiddleRight;

        // Streamlined top bar: Search + Category + Sort + icon actions + Mod toggle
        var bar=Theme.PanelAt(this,22,56,418,38);
        Theme.LabelAt(bar,"\uE721",10,5,22,26,10.5f,false,Theme.Dim).Font=Theme.Icons(10.5f);
        filter=Theme.Add(bar,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(10f),AccessibleName="搜索赛道、地区、年份或标签"},38,9,332,22);
        var prompt=Theme.LabelAt(bar,"搜索赛道 / 城市 / 标签（赛历中可搜站次）",36,4,334,30,9f,false,Theme.Muted);
        prompt.BringToFront();prompt.MouseDown+=(o,e)=>filter.Focus();
        var clear=Theme.Btn(bar,"\uE711",376,3,36,30,()=>{filter.Clear();filter.Focus();},false);
        ((DarkButton)clear).Flat=true;clear.Font=Theme.Icons(9f);clear.Visible=false;
        Shown+=(o,e)=>{list.Focus();prompt.Visible=filter.TextLength==0;};
        filter.GotFocus+=(o,e)=>prompt.Visible=false;filter.LostFocus+=(o,e)=>prompt.Visible=filter.TextLength==0;

        catBox=Theme.Drop(this,CategoryFilters,450,58,154);catBox.SelectedIndex=group==F3Pack.GroupId?1:group==F1Calendar.GroupId?Array.IndexOf(CategoryFilters,F1Calendar.Filter):KunosStreetPacks.IsPack(group)?Array.IndexOf(CategoryFilters,KunosStreetPacks.Filter):0;catBox.AccessibleName="按赛道类别筛选";
        sortBox=Theme.Drop(this,new[]{"默认排序","车位 多→少","里程 长→短","名称 A-Z"},612,58,132);sortBox.SelectedIndex=0;sortBox.AccessibleName="赛道排序";
        var resetBtn=(DarkButton)Theme.Btn(this,"\uE7A7",754,57,38,36,ResetFilters,false);resetBtn.Subtle=true;resetBtn.Font=Theme.Icons(10.5f);
        tip.SetToolTip(resetBtn,"重置全部筛选");
        var rescan=(DarkButton)Theme.Btn(this,"\uE72C",798,57,38,36,()=>{
            Cursor=Cursors.WaitCursor;
            try{ModCatalog.Refresh();RebuildFacets("");Search(Selected);}finally{Cursor=Cursors.Default;}
        },false);rescan.Subtle=true;rescan.Font=Theme.Icons(10.5f);
        tip.SetToolTip(rescan,"刷新本机赛道");
        modOnly=(DarkButton)Theme.Btn(this,"仅 Mod",844,57,100,36,null,false);
        modOnly.Subtle=true;modOnly.Font=Theme.Face(9f,true);
        modOnly.Click+=(o,e)=>{modOnly.Selected=!modOnly.Selected;modOnly.Invalidate();RebuildFacets(activeFacetKey);Search(Selected);};

        // Left pane: Vector Flag Country / Tag / Year facets
        var leftCard=Theme.PanelAt(this,22,104,210,492);
        string[] fTabs={"地区","标签","年份"};
        string[] fIcons={"\uE774","\uE8EC","\uE787"};
        facetTabs=new DarkButton[3];
        for(int i=0;i<3;i++){
            int m=i;
            var tb=(DarkButton)Theme.Btn(leftCard,fTabs[i],6+i*66,8,62,28,()=>{facetMode=m;UpdateFacetTabs();RebuildFacets("");Search(Selected);},false);
            tb.Symbol=fIcons[i];tb.Subtle=true;tb.Font=Theme.Face(8.6f,true);facetTabs[i]=tb;
        }
        UpdateFacetTabs();
        facetList=Theme.Add(leftCard,new ListBox{
            AccessibleName="赛道分类列表",Font=Theme.Face(9.1f),DrawMode=DrawMode.OwnerDrawFixed,
            ItemHeight=32,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card
        },4,42,202,444);
        DarkScroll.Attach(facetList);
        facetList.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=facetList.Items.Count)return;
            int vm=facetMode==0?1:facetMode==1?2:3;
            CmCatalogUi.DrawFacetRow(e.Graphics,e.Bounds,(CmCatalogUi.FacetItem)facetList.Items[e.Index],(e.State&DrawItemState.Selected)!=0,vm);
        };
        facetList.SelectedIndexChanged+=(o,e)=>{
            if(buildingFacets)return;
            var fi=facetList.SelectedItem as CmCatalogUi.FacetItem;
            activeFacetKey=fi==null?"":fi.Key;
            Search(Selected);
        };

        // Middle pane: Track layouts list + CourseRail dark scrollbar
        var viewport=Theme.Add(this,new Panel{AutoScroll=false,BackColor=Theme.Card},242,104,420,492);
        list=Theme.Add(viewport,new CourseList{AccessibleName="赛道布局列表",Font=Theme.Face(9.6f),DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=44,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card},0,0,viewport.Width+SystemInformation.VerticalScrollBarWidth,viewport.Height);
        rail=Theme.Add(this,new CourseRail(list),viewport.Right,viewport.Top,17,viewport.Height);
        Shown+=(o,e)=>rail.Sync();
        list.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=list.Items.Count)return;
            var t=(TrackData)list.Items[e.Index];
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(61,27,35):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            if(sel)using(var b=new SolidBrush(Theme.Accent))e.Graphics.FillRectangle(b,0,e.Bounds.Y,3,e.Bounds.Height);
            int tx=10;
            var race=F1View?F1Calendar.Find(t.Key):null;
            var f3Stop=race==null?F3Pack.FindStop(t.Key):null;
            bool showF3=f3Stop!=null&&(mode==F3Pack.GroupId||catBox.SelectedIndex==1);
            var ksTrack=race==null&&!showF3?KunosStreetPacks.FindCircuit(t.Key):null;
            bool showKs=ksTrack!=null&&(KunosView||KunosStreetPacks.IsPack(mode));
            var fl=Flags.Get(showF3&&string.IsNullOrEmpty(t.Country)?f3Stop.Country:t.Country,20,13);
            if(fl!=null){e.Graphics.DrawImageUnscaled(fl,10,e.Bounds.Y+15);tx=36;}
            if(showF3||race!=null||showKs){
                bool primary=race!=null||(showF3&&f3Stop.Official2026)||(showKs&&KunosStreetPacks.IsRecommendedTrack(mode,t.Key));
                int rw=44;
                Theme.Surface(e.Graphics,new RectangleF(tx,e.Bounds.Y+11,rw,21),
                    primary?Color.FromArgb(182,24,42):Color.FromArgb(44,48,58),
                    primary?Theme.Accent:Theme.Edge,4);
                string tagText=race!=null?race.Code:showF3?f3Stop.Code:KunosStreetPacks.BadgeFor(mode,t.Key);
                Theme.Draw(e.Graphics,tagText,Theme.Face(7.8f,true),Theme.Text,tx,e.Bounds.Y+11,rw,21,true);
                tx+=rw+6;
            }
            string rowTitle=race!=null?race.Title:showF3?f3Stop.Title:t.Name;
            Theme.Draw(e.Graphics,rowTitle,Theme.Face(9.6f,true),sel?Theme.Hot:Theme.Text,tx,e.Bounds.Y+3,Math.Max(40,308-tx),20);
            var subParts=new List<string>();
            if(race!=null)subParts.Add(race.Weekend+"  ·  "+race.Hour+":00 正赛");
            else if(showF3)subParts.Add(f3Stop.Subtitle);
            else if(showKs){
                if(!string.IsNullOrEmpty(t.Variant))subParts.Add(t.Variant);
                subParts.Add(ksTrack.Subtitle);
            }else{
                if(!string.IsNullOrEmpty(t.Variant))subParts.Add(t.Variant);
                if(t.Year>0)subParts.Add(t.Year.ToString());
            }
            if(!string.IsNullOrEmpty(t.Distance)&&!showKs)subParts.Add(t.Distance);
            Theme.Draw(e.Graphics,string.Join(" · ",subParts),Theme.Face(8.3f),sel?Theme.Text:Theme.Muted,tx,e.Bounds.Y+23,Math.Max(40,308-tx),18);
            string badge=t.Special?"练习":t.Boxes+" 位";
            Theme.Draw(e.Graphics,badge,Theme.Face(8.5f,true),t.Special?Theme.Muted:Theme.Text,312,e.Bounds.Y+3,96,20,true);
            string subBadge=race!=null?(race.SprintHour>0?"冲刺 + 正赛":"正赛 "+race.Laps+" 圈"):showF3?(f3Stop.SprintLaps+"/"+f3Stop.FeatureLaps+" 圈"):showKs?("推荐 "+KunosStreetPacks.RecommendedLaps(mode,t.Key)+" 圈"):(t.LocalMod?"Mod":t.Kind=="mod"?"模组":"官方");
            Theme.Draw(e.Graphics,subBadge,Theme.Face(8f),race!=null?(race.SprintHour>0?Theme.Hot:Theme.Dim):showF3?Theme.Hot:showKs?(KunosStreetPacks.IsRecommendedTrack(mode,t.Key)?Theme.Hot:Theme.Dim):(t.LocalMod?Theme.Online:Theme.Muted),312,e.Bounds.Y+23,96,17,true);
        };

        // Right pane: Graphical Track Detail Card with Flag + Metric Tiles + Tags
        var rightCard=Theme.PanelAt(this,689,104,344,436);
        preview=Theme.Add(rightCard,new Circuit{ReadOnlyPreview=true,Cursor=Cursors.Default,TabStop=false,AccessibleRole=AccessibleRole.Graphic},0,0,344,120);
        title=Theme.LabelAt(rightCard,"",14,128,316,28,11.8f,true,Theme.Text);
        flagPic=Theme.Add(rightCard,new PictureBox{SizeMode=PictureBoxSizeMode.CenterImage,BackColor=Theme.Card},14,160,22,15);
        regionMeta=Theme.LabelAt(rightCard,"",42,157,288,22,8.9f,false,Theme.Dim);

        mDist=Theme.Add(rightCard,new MetricCard{Glyph="\uE809",Caption="单圈长度"},14,190,101,50);
        mPits=Theme.Add(rightCard,new MetricCard{Glyph="\uE804",Caption="发车位"},121,190,101,50);
        mAi=Theme.Add(rightCard,new MetricCard{Glyph="\uE716",Caption="AI 上限"},228,190,102,50);

        tagFlow=Theme.Add(rightCard,new FlowLayoutPanel{BackColor=Theme.Card,AutoScroll=true,WrapContents=true,Padding=new Padding(0)},12,252,320,120);
        DarkScroll.Panel(tagFlow);
        raceChoice=(DarkButton)Theme.Btn(rightCard,"",14,253,316,35,()=>PickSession(1),false);
        sprintChoice=(DarkButton)Theme.Btn(rightCard,"",14,294,316,35,()=>PickSession(2),false);
        trackChoice=(DarkButton)Theme.Btn(rightCard,"仅换赛道  ·  保留日期、时刻与圈数",14,335,316,35,()=>PickSession(0),false);
        foreach(var btn in new[]{raceChoice,sprintChoice,trackChoice}){
            btn.Font=Theme.Face(9.1f,true);btn.Visible=false;
        }
        tip.SetToolTip(raceChoice,"按赛道当地时间开赛，推荐圈数按 2027 年赛程距离估算，可在比赛流程中调整。");
        tip.SetToolTip(sprintChoice,"按当地时间设置独立冲刺赛，不会自动开始下一场。");
        key=Theme.LabelAt(rightCard,"",14,382,316,44,8.2f,false,Theme.Muted);key.TextAlign=ContentAlignment.TopLeft;

        var cancel=Theme.Btn(this,"取消",689,550,114,46,()=>Close(),false);((DarkButton)cancel).Subtle=true;
        accept=Theme.Btn(this,"使用此布局",815,550,218,46,Choose,true);
        AcceptButton=accept;CancelButton=cancel;

        list.SelectedIndexChanged+=(o,e)=>{if(!searching)UpdateChoice();};
        list.MouseDoubleClick+=(o,e)=>{
            if(e.Button==MouseButtons.Left&&list.IndexFromPoint(e.Location)>=0&&list.IndexFromPoint(e.Location)==list.SelectedIndex)Choose();
        };
        filter.KeyDown+=(o,e)=>{
            if(e.KeyCode==Keys.Down&&list.Items.Count>0){list.Focus();e.SuppressKeyPress=true;}
        };
        var searchTick=new Timer{Interval=55};
        searchTick.Tick+=(o,e)=>{searchTick.Stop();if(!IsDisposed)Search(Selected);};
        FormClosed+=(o,e)=>{searchTick.Stop();searchTick.Dispose();};
        filter.TextChanged+=(o,e)=>{
            clear.Visible=filter.TextLength>0;
            if(AppFiles.PreviewMode){Search(Selected);}
            else{searchTick.Stop();searchTick.Start();}
        };
        catBox.SelectedIndexChanged+=(o,e)=>{RebuildFacets(activeFacetKey);Search(Selected);};
        sortBox.SelectedIndexChanged+=(o,e)=>Search(Selected);

        RebuildFacets("");
        Search(initial);
        ActiveControl=list;
        ResumeLayout(true);
    }
    void UpdateFacetTabs(){for(int i=0;i<3;i++){facetTabs[i].Selected=i==facetMode;facetTabs[i].Invalidate();}}
    void ResetFilters(){
        searching=true;
        try{
            filter.Clear();catBox.SelectedIndex=0;sortBox.SelectedIndex=0;
            modOnly.Selected=false;modOnly.Invalidate();activeFacetKey="";
        }finally{searching=false;}
        RebuildFacets("");Search(Selected);
    }
    IEnumerable<TrackData> BaseFilteredTracks(){
        string cat=catBox.SelectedIndex>0?CategoryFilters[catBox.SelectedIndex]:"";
        bool onlyMod=modOnly.Selected;
        if(cat==F1Calendar.Filter){
            foreach(var t in F1Calendar.Tracks(mode,humans))if(!onlyMod||t.LocalMod)yield return t;
            yield break;
        }
        if(cat=="FIA F3 赛历"){
            foreach(var t in F3Pack.ResolvedCalendarTracks()){
                if(onlyMod&&!t.LocalMod)continue;
                yield return t;
            }
            yield break;
        }
        if(cat==KunosStreetPacks.Filter){
            if(!onlyMod)foreach(var t in KunosStreetPacks.ResolvedCircuits(mode,humans))yield return t;
            yield break;
        }
        foreach(var t in TrackData.All){
            if(!t.LocalMod&&t.Kind=="mod"&&t.Key==TrackData.Default("silverstone")&&mode!="silverstone"&&!GroupStore.IsDynamic(mode))continue;
            if(onlyMod&&!t.LocalMod)continue;
            if(cat.Length>0&&!string.Equals(t.Category,cat,StringComparison.OrdinalIgnoreCase))continue;
            yield return t;
        }
    }
    void RebuildFacets(string keepKey){
        buildingFacets=true;facetList.BeginUpdate();
        try{
            facetList.Items.Clear();
            var items=CmCatalogUi.TrackFacets(BaseFilteredTracks(),facetMode);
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
    void Search(TrackData start){
        searching=true;list.BeginUpdate();
        try{
            list.Items.Clear();
            string term=filter.Text.Trim();
            var matched=new List<TrackData>();
            foreach(var t in BaseFilteredTracks()){
                if(!string.IsNullOrEmpty(activeFacetKey)){
                    if(facetMode==0){
                        if(activeFacetKey=="__NONE__"){if(!string.IsNullOrEmpty(t.Country))continue;}
                        else if(!string.Equals(t.Country,activeFacetKey,StringComparison.OrdinalIgnoreCase))continue;
                    }else if(facetMode==1&&!CmCatalogUi.TrackHasTag(t,activeFacetKey))continue;
                    else if(facetMode==2&&t.Year.ToString()!=activeFacetKey)continue;
                }
                if(F1View?!F1Calendar.Find(t.Key).Matches(t,term):!t.MatchesQuery(term))continue;
                matched.Add(t);
            }
            int sm=sortBox.SelectedIndex;
            bool f3Cal=catBox.SelectedIndex==1;
            IEnumerable<TrackData> ordered=sm==1?matched.OrderByDescending(t=>t.Boxes).ThenBy(t=>t.FullName,StringComparer.OrdinalIgnoreCase):
                sm==2?matched.OrderByDescending(t=>t.Meters).ThenBy(t=>t.FullName,StringComparer.OrdinalIgnoreCase):
                sm==3?matched.OrderBy(t=>t.FullName,StringComparer.OrdinalIgnoreCase):
                f3Cal?matched.OrderBy(t=>F3Pack.CalendarOrder(t.Key)):
                KunosView?matched.OrderBy(t=>KunosStreetPacks.TrackOrder(mode,t.Key)):
                (IEnumerable<TrackData>)matched;
            foreach(var t in ordered)list.Items.Add(t);
            if(list.Items.Count>0)list.SelectedIndex=start!=null&&list.Items.Contains(start)?list.Items.IndexOf(start):0;
            count.Text=F1View?"F1 2027    ·    "+list.Items.Count+" / 24 站    ·    "+matched.Count(t=>F1Calendar.Find(t.Key).SprintHour>0)+" 个冲刺周末    ·    赛道当地时间":
                KunosView?"Kunos 原厂巡礼    ·    "+list.Items.Count+" 个官方原版环赛布局":
                list.Items.Count+" / "+TrackData.All.Count+" 个布局";
        }finally{list.EndUpdate();searching=false;rail.Sync();}
        UpdateChoice();
    }
    void PickSession(int index){
        sessionIndex=index;
        raceChoice.Selected=index==1;sprintChoice.Selected=index==2;trackChoice.Selected=index==0;
        raceChoice.Invalidate();sprintChoice.Invalidate();trackChoice.Invalidate();
        accept.Text=index==1?"套用正赛":index==2?"套用冲刺赛":"仅换赛道";
    }
    void UpdateChoice(){
        Selected=list.SelectedItem as TrackData;
        var round=F1View&&Selected!=null?F1Calendar.Find(Selected.Key):null;
        tagFlow.Visible=round==null;
        raceChoice.Visible=trackChoice.Visible=round!=null;
        sprintChoice.Visible=round!=null&&round.SprintHour>0;
        accept.Text="使用此布局";
        preview.Set(Selected);
        preview.Visible=accept.Enabled=Selected!=null;
        tagFlow.SuspendLayout();
        try{
            while(tagFlow.Controls.Count>0)tagFlow.Controls[0].Dispose();
            if(Selected==null){
                flagPic.Image=null;title.Text="无匹配布局";regionMeta.Text=key.Text="";
                mDist.ValueText=mPits.ValueText=mAi.ValueText="—";
                mDist.Invalidate();mPits.Invalidate();mAi.Invalidate();return;
            }
            title.Text=Selected.FullName;
            flagPic.Image=Flags.Get(Selected.Country,22,15);
            var rParts=new List<string>();
            if(!string.IsNullOrEmpty(Selected.CountryCN))rParts.Add(Selected.CountryCN);
            if(!string.IsNullOrEmpty(Selected.City))rParts.Add(Selected.City);
            if(Selected.Year>0)rParts.Add(Selected.Year.ToString());
            if(!string.IsNullOrEmpty(Selected.Category))rParts.Add(Selected.Category);
            regionMeta.Text=string.Join(" · ",rParts);

            mDist.ValueText=Selected.Distance.Length==0?"—":Selected.Distance;
            mPits.ValueText=Selected.Boxes+" 位";
            mAi.ValueText=Selected.Special?"仅练习":"0–"+Selected.AILimit(Math.Min(humans,Selected.HumanLimit));
            mDist.Invalidate();mPits.Invalidate();mAi.Invalidate();
            if(round!=null){
                title.Text=round.Code+"   "+round.Title;
                regionMeta.Text="2027   "+round.Weekend+"   ·   "+(round.SprintHour>0?"冲刺周末":"大奖赛周末");
                raceChoice.Text="正赛     "+round.DateText+"     "+round.Hour+":00     ·     "+round.Laps+" 圈";
                sprintChoice.Text="冲刺     "+round.Day.AddDays(-1).ToString("MM.dd")+"     "+round.SprintHour+":00     ·     "+round.SprintLaps+" 圈";
                trackChoice.Top=round.SprintHour>0?335:294;
                key.Text=Selected.Key+"\r\n本机布局  ·  圈数按 2027 年比赛距离估算";
                tip.SetToolTip(key,Selected.FullName);
                PickSession(sessionIndex==2&&round.SprintHour==0?1:sessionIndex);
                return;
            }
            tip.SetToolTip(key,null);
            var f3=mode==F3Pack.GroupId||catBox.SelectedIndex==1?F3Pack.FindStop(Selected.Key):null;
            var ks=f3==null&&(KunosView||KunosStreetPacks.IsPack(mode))?KunosStreetPacks.FindCircuit(Selected.Key):null;
            key.Text=(f3!=null?f3.Code+" · "+f3.Subtitle+" · 推荐冲刺 "+f3.SprintLaps+" 圈 / 主赛 "+f3.FeatureLaps+" 圈\r\n":
                ks!=null?KunosStreetPacks.BadgeFor(mode,Selected.Key)+" · "+ks.Subtitle+" · 推荐 "+KunosStreetPacks.RecommendedLaps(mode,Selected.Key)+" 圈\r\n":"")
                +Selected.Key+(Selected.LocalMod?" · Mod 自动烘焙":"")+(string.IsNullOrEmpty(Selected.Author)?"":" · "+Selected.Author);

            if(Selected.Tags!=null){
                foreach(string raw in Selected.Tags.Take(12)){
                    string s=CmCatalogUi.CleanTag(raw);
                    if(s.Length<2||s.Length>24)continue;
                    var pill=new DarkButton{
                        Text=s,Subtle=true,Font=Theme.Face(8.1f),Height=22,
                        Width=Math.Min(118,Math.Max(42,TextRenderer.MeasureText(s,Theme.Face(8.1f)).Width+14)),
                        Margin=new Padding(2)
                    };
                    string captured=s;
                    pill.Click+=(o,e)=>{
                        facetMode=1;UpdateFacetTabs();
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


