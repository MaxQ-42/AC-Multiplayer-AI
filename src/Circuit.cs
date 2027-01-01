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
            string tag=ReadOnlyPreview?"布局预览":"切换赛道";
            var tagFont=Theme.Face(9,true);
            int tagW=TextRenderer.MeasureText(tag,tagFont,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;
            Theme.Draw(g,tag,tagFont,Color.FromArgb(220,223,230),42,7+offset,tagW+4,21);
            if(!ReadOnlyPreview)Theme.Draw(g,"\uE70D",Theme.Icons(8),Theme.Dim,42+tagW+6,8+offset,16,20);
            bool compact=Width<315;
            Theme.Draw(g,track.Name,Theme.Face(compact?(track.Name.Length>7?13:14.5f):(track.Name.Length>7?14.5f:16.5f),true),Theme.Text,16,30+offset,Width-(compact?95:142),34);
            Theme.Draw(g,(track.Variant==""?"":track.Variant+" · ")+(track.Special?"自由练习":track.Boxes+" 车位"),Theme.Face(compact?8.8f:9.5f),Color.FromArgb(196,200,210),17,65+offset,Width-(compact?88:142),22);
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
    static readonly string[] CategoryFilters={"全部类别","F1 大奖赛","正规赛道","山路 / 漂移","公路 / 漫游","椭圆 / Indy","自由练习"};
    CourseList list;
    CourseRail rail;
    ListBox facetList;
    TextBox filter;
    DarkButton[] facetTabs;
    ComboBox catBox,sourceBox,sortBox;
    Label hint,count,title,regionMeta,details,key;
    FlowLayoutPanel tagFlow;
    Circuit preview;
    internal TrackData Selected;
    internal bool PreviewReady{get{return Selected==null||preview.PreviewReady;}}
    string mode,activeFacetKey="";
    Button accept;
    bool searching,buildingFacets;
    int facetMode; // 0=country, 1=tag, 2=year
    readonly int humans;
    internal CourseDialog(TrackData initial,string group,int humanCount=2){
        humans=humanCount;
        mode=group;
        SuspendLayout();
        LocalAppearance.Window(this,"选择赛道",new Size(1060,624));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},22,18,4,24);
        Theme.LabelAt(this,"选择赛道",34,10,240,38,16,true,Theme.Text);
        count=Theme.LabelAt(this,"",290,16,746,26,9.5f,false,Theme.Dim);
        count.TextAlign=ContentAlignment.MiddleRight;

        // Top CM multi-filter toolbar
        var bar=Theme.PanelAt(this,22,56,336,38);
        Theme.LabelAt(bar,"\uE721",10,5,22,26,10.5f,false,Theme.Dim).Font=Theme.Icons(10.5f);
        filter=Theme.Add(bar,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(10f),AccessibleName="搜索赛道、城市、国家、年份或标签"},38,9,250,22);
        var prompt=Theme.LabelAt(bar,"搜赛道/国家/城市/年份/标签 (如 f1 2026)",36,4,252,30,9f,false,Theme.Muted);
        prompt.BringToFront();prompt.MouseDown+=(o,e)=>filter.Focus();
        var clear=Theme.Btn(bar,"清空",290,3,42,30,()=>{filter.Clear();filter.Focus();},false);
        ((DarkButton)clear).Flat=true;clear.Font=Theme.Face(8.8f);clear.Visible=false;
        Shown+=(o,e)=>{list.Focus();prompt.Visible=filter.TextLength==0;};
        filter.GotFocus+=(o,e)=>prompt.Visible=false;filter.LostFocus+=(o,e)=>prompt.Visible=filter.TextLength==0;

        catBox=Theme.Drop(this,CategoryFilters,368,58,144);catBox.SelectedIndex=0;catBox.AccessibleName="按赛道类别筛选";
        sourceBox=Theme.Drop(this,new[]{"全部来源","内置精选","本机 Mod"},520,58,118);sourceBox.SelectedIndex=0;sourceBox.AccessibleName="按来源筛选";
        sortBox=Theme.Drop(this,new[]{"默认排序","车位 多→少","里程 长→短","名称 A-Z"},646,58,128);sortBox.SelectedIndex=0;sortBox.AccessibleName="赛道排序";
        var resetBtn=(DarkButton)Theme.Btn(this,"重置筛选",782,57,80,36,ResetFilters,false);resetBtn.Subtle=true;resetBtn.Font=Theme.Face(8.8f,true);
        var rescan=(DarkButton)Theme.Btn(this,"刷新赛道",870,57,84,36,()=>{
            Cursor=Cursors.WaitCursor;
            try{ModCatalog.Refresh();RebuildFacets("");Search(Selected);}finally{Cursor=Cursors.Default;}
        },false);rescan.Subtle=true;rescan.Font=Theme.Face(8.8f,true);

        // Left pane: CM Country / Tag / Year facets
        var leftCard=Theme.PanelAt(this,22,104,214,480);
        string[] fTabs={"国家","标签","年份"};
        facetTabs=new DarkButton[3];
        for(int i=0;i<3;i++){
            int m=i;
            var tb=(DarkButton)Theme.Btn(leftCard,fTabs[i],8+i*67,8,63,28,()=>{facetMode=m;UpdateFacetTabs();RebuildFacets("");Search(Selected);},false);
            tb.Subtle=true;tb.Font=Theme.Face(8.8f,true);facetTabs[i]=tb;
        }
        UpdateFacetTabs();
        facetList=Theme.Add(leftCard,new ListBox{
            AccessibleName="赛道分类列表",Font=Theme.Face(9.1f),DrawMode=DrawMode.OwnerDrawFixed,
            ItemHeight=32,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card
        },4,42,206,432);
        DarkScroll.Attach(facetList);
        facetList.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=facetList.Items.Count)return;
            CmCatalogUi.DrawFacetRow(e.Graphics,e.Bounds,(CmCatalogUi.FacetItem)facetList.Items[e.Index],(e.State&DrawItemState.Selected)!=0,false);
        };
        facetList.SelectedIndexChanged+=(o,e)=>{
            if(buildingFacets)return;
            var fi=facetList.SelectedItem as CmCatalogUi.FacetItem;
            activeFacetKey=fi==null?"":fi.Key;
            Search(Selected);
        };

        // Middle pane: Track layouts list + CourseRail dark scrollbar
        var viewport=Theme.Add(this,new Panel{AutoScroll=false,BackColor=Theme.Card},246,104,420,480);
        list=Theme.Add(viewport,new CourseList{AccessibleName="赛道布局列表",Font=Theme.Face(9.6f),DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=44,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card},0,0,viewport.Width+SystemInformation.VerticalScrollBarWidth,viewport.Height);
        rail=Theme.Add(this,new CourseRail(list),viewport.Right,viewport.Top,17,viewport.Height);
        Shown+=(o,e)=>rail.Sync();
        list.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=list.Items.Count)return;
            var t=(TrackData)list.Items[e.Index];
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(61,27,35):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            if(sel)using(var b=new SolidBrush(Theme.Accent))e.Graphics.FillRectangle(b,0,e.Bounds.Y,3,e.Bounds.Height);
            Theme.Draw(e.Graphics,t.Name,Theme.Face(9.6f,true),sel?Theme.Hot:Theme.Text,12,e.Bounds.Y+3,288,20);
            var subParts=new List<string>();
            if(!string.IsNullOrEmpty(t.Variant))subParts.Add(t.Variant);
            if(!string.IsNullOrEmpty(t.CountryCN)&&t.CountryCN!="其他地区")subParts.Add(t.CountryCN);
            if(t.Year>0)subParts.Add(t.Year.ToString());
            if(!string.IsNullOrEmpty(t.Distance))subParts.Add(t.Distance);
            Theme.Draw(e.Graphics,string.Join(" · ",subParts),Theme.Face(8.3f),sel?Theme.Text:Theme.Muted,12,e.Bounds.Y+23,288,18);
            string badge=t.Special?"练习":t.Boxes+" 位";
            Theme.Draw(e.Graphics,badge,Theme.Face(8.5f,true),t.Special?Theme.Muted:Theme.Text,306,e.Bounds.Y+3,104,20,true);
            string subBadge=t.LocalMod?"Mod":t.Kind=="mod"?"模组":"内置";
            Theme.Draw(e.Graphics,subBadge,Theme.Face(8f),t.LocalMod?Theme.Online:Theme.Muted,306,e.Bounds.Y+23,104,17,true);
        };
        Theme.LabelAt(this,"单击预览，双击使用。左侧可按国家 / Tag / 年份筛选，支持空格多词搜索。",22,592,660,22,8.8f,false,Theme.Muted);

        // Right pane: CM preview, metadata & clickable tags
        var rightCard=Theme.PanelAt(this,694,104,344,424);
        preview=Theme.Add(rightCard,new Circuit{ReadOnlyPreview=true,Cursor=Cursors.Default,TabStop=false,AccessibleRole=AccessibleRole.Graphic},0,0,344,114);
        title=Theme.LabelAt(rightCard,"",14,124,316,28,12f,true,Theme.Text);
        regionMeta=Theme.LabelAt(rightCard,"",14,152,316,22,8.9f,false,Theme.Dim);
        details=Theme.LabelAt(rightCard,"",14,178,316,24,9.6f,true,Theme.Text);
        Theme.Line(rightCard,14,208,316);
        Theme.LabelAt(rightCard,"标签（点击可按该 Tag 筛选）",14,216,316,18,8.3f,false,Theme.Muted);
        tagFlow=Theme.Add(rightCard,new FlowLayoutPanel{BackColor=Theme.Card,AutoScroll=true,WrapContents=true,Padding=new Padding(0)},12,236,320,56);
        DarkScroll.Panel(tagFlow);
        hint=Theme.LabelAt(rightCard,"",14,298,316,58,8.9f,false,Theme.Dim);hint.TextAlign=ContentAlignment.TopLeft;
        key=Theme.LabelAt(rightCard,"",14,362,316,54,8.5f,false,Theme.Muted);key.TextAlign=ContentAlignment.TopLeft;

        var cancel=Theme.Btn(this,"取消",694,538,114,46,()=>Close(),false);((DarkButton)cancel).Subtle=true;
        accept=Theme.Btn(this,"使用此布局",820,538,218,46,Choose,true);
        AcceptButton=accept;CancelButton=cancel;

        list.SelectedIndexChanged+=(o,e)=>{if(!searching)UpdateChoice();};
        list.MouseDoubleClick+=(o,e)=>{
            if(e.Button==MouseButtons.Left&&list.IndexFromPoint(e.Location)>=0&&list.IndexFromPoint(e.Location)==list.SelectedIndex)Choose();
        };
        filter.KeyDown+=(o,e)=>{
            if(e.KeyCode==Keys.Down&&list.Items.Count>0){list.Focus();e.SuppressKeyPress=true;}
        };
        filter.TextChanged+=(o,e)=>{clear.Visible=filter.TextLength>0;Search(Selected);};
        catBox.SelectedIndexChanged+=(o,e)=>{RebuildFacets(activeFacetKey);Search(Selected);};
        sourceBox.SelectedIndexChanged+=(o,e)=>{RebuildFacets(activeFacetKey);Search(Selected);};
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
            filter.Clear();catBox.SelectedIndex=0;sourceBox.SelectedIndex=0;sortBox.SelectedIndex=0;
            activeFacetKey="";
        }finally{searching=false;}
        RebuildFacets("");
        Search(Selected);
    }
    IEnumerable<TrackData> BaseFilteredTracks(){
        string cat=catBox.SelectedIndex>0?CategoryFilters[catBox.SelectedIndex]:"";
        int srcMode=sourceBox.SelectedIndex;
        foreach(var t in TrackData.All){
            if(!t.LocalMod&&t.Kind=="mod"&&t.Key==TrackData.Default("silverstone")&&mode!="silverstone")continue;
            if(srcMode==1&&t.LocalMod)continue;
            if(srcMode==2&&!t.LocalMod)continue;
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
                if(!t.MatchesQuery(term))continue;
                matched.Add(t);
            }
            int sm=sortBox.SelectedIndex;
            IEnumerable<TrackData> ordered=sm==1?matched.OrderByDescending(t=>t.Boxes).ThenBy(t=>t.FullName,StringComparer.OrdinalIgnoreCase):
                sm==2?matched.OrderByDescending(t=>t.Meters).ThenBy(t=>t.FullName,StringComparer.OrdinalIgnoreCase):
                sm==3?matched.OrderBy(t=>t.FullName,StringComparer.OrdinalIgnoreCase):
                (IEnumerable<TrackData>)matched;
            foreach(var t in ordered)list.Items.Add(t);
            if(list.Items.Count>0)list.SelectedIndex=start!=null&&list.Items.Contains(start)?list.Items.IndexOf(start):0;
            count.Text="显示 "+list.Items.Count+" / "+TrackData.All.Count+" 个赛道布局";
        }finally{list.EndUpdate();searching=false;rail.Sync();}
        UpdateChoice();
    }
    void UpdateChoice(){
        Selected=list.SelectedItem as TrackData;
        preview.Set(Selected);
        preview.Visible=accept.Enabled=Selected!=null;
        tagFlow.SuspendLayout();
        try{
            foreach(Control c in tagFlow.Controls)c.Dispose();
            tagFlow.Controls.Clear();
            if(Selected==null){
                title.Text="没有匹配的布局";regionMeta.Text=details.Text=key.Text="";
                hint.Text="尝试点击「重置筛选」或更换关键词。";return;
            }
            title.Text=Selected.FullName;
            var rParts=new List<string>();
            if(!string.IsNullOrEmpty(Selected.CountryCN))rParts.Add(Selected.CountryCN);
            if(!string.IsNullOrEmpty(Selected.City))rParts.Add(Selected.City);
            if(Selected.Year>0)rParts.Add(Selected.Year+" 年");
            if(!string.IsNullOrEmpty(Selected.Category))rParts.Add(Selected.Category);
            regionMeta.Text=string.Join("  ·  ",rParts);
            details.Text=(Selected.Distance.Length==0?"":Selected.Distance+"  ·  ")+(Selected.Special?"自由练习 · 最多 "+Selected.HumanLimit+" 人":Selected.Boxes+" 车位 · "+Math.Min(humans,Selected.HumanLimit)+" 真人 + 0–"+Selected.AILimit(Math.Min(humans,Selected.HumanLimit))+" AI");
            hint.Text=Selected.Special?"此布局缺少 AI 路线或为练习布局，仅支持自由练习/纯真人。":Selected.LocalMod?"自动识别的本机 Mod 赛道。首次开房将自动烘焙 AI 物理并缓存，下次秒开。":"超出车位数时优先减少 AI。真人数超出上限时也会调低。";
            key.Text="布局编号："+Selected.Key+(string.IsNullOrEmpty(Selected.Author)?"":"\r\n作者："+Selected.Author);
            if(Selected.Tags!=null){
                foreach(string raw in Selected.Tags.Take(10)){
                    string s=CmCatalogUi.CleanTag(raw);
                    if(s.Length<2||s.Length>24)continue;
                    var pill=new DarkButton{
                        Text=s,Subtle=true,Font=Theme.Face(8.1f),Height=22,
                        Width=Math.Min(120,Math.Max(42,TextRenderer.MeasureText(s,Theme.Face(8.1f)).Width+14)),
                        Margin=new Padding(2)
                    };
                    string captured=s;
                    pill.Click+=(o,e)=>{
                        facetMode=1;UpdateFacetTabs();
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


