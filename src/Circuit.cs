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
    CourseList list;
    CourseRail rail;
    TextBox filter;
    DarkButton[] tabs;
    Label hint,count,title,details,key;
    Circuit preview;
    internal TrackData Selected;
    internal bool PreviewReady{get{return Selected==null||preview.PreviewReady;}}
    string mode;
    Button accept;
    bool searching;
    int tabMode; // 0=all, 1=builtin, 2=mod
    readonly int humans;
    internal CourseDialog(TrackData initial,string group,int humanCount=2){
        humans=humanCount;
        mode=group;
        SuspendLayout();
        LocalAppearance.Window(this,"选择赛道",new Size(825,565));
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        Theme.Add(this,new Panel{BackColor=Theme.Accent},26,23,4,25);
        Theme.LabelAt(this,"选择赛道",39,15,240,39,17,true,Theme.Text);
        count=Theme.LabelAt(this,"",290,21,508,29,10,false,Theme.Dim);
        count.TextAlign=ContentAlignment.MiddleRight;
        var bar=Theme.PanelAt(this,26,68,380,40);
        Theme.LabelAt(bar,"\uE721",12,6,24,27,11,false,Theme.Dim).Font=Theme.Icons(11);
        filter=Theme.Add(bar,new TextBox{ForeColor=Theme.Text,BackColor=Theme.Card,BorderStyle=BorderStyle.None,Font=Theme.Face(10.5f),AccessibleName="搜索赛道或布局"},44,9,282,26);
        var prompt=Theme.LabelAt(bar,"搜索赛道、布局或英文编号",42,5,284,30,9.5f,false,Theme.Muted);
        prompt.BringToFront();prompt.MouseDown+=(o,e)=>filter.Focus();
        var clear=Theme.Btn(bar,"清空",328,4,47,32,()=>{filter.Clear();filter.Focus();},false);
        ((DarkButton)clear).Flat=true;clear.Font=Theme.Face(9);clear.Visible=false;
        Shown+=(o,e)=>{list.Focus();prompt.Visible=filter.TextLength==0;};
        filter.GotFocus+=(o,e)=>prompt.Visible=false;filter.LostFocus+=(o,e)=>prompt.Visible=filter.TextLength==0;

        string[] tnames={"全部","内置精选","本机 Mod"};
        tabs=new DarkButton[3];
        for(int i=0;i<3;i++){
            int m=i;
            var tb=(DarkButton)Theme.Btn(this,tnames[i],26+i*98,116,92,30,()=>{tabMode=m;UpdateTabs();Search(Selected);},false);
            tb.Subtle=true;tb.Font=Theme.Face(8.8f,true);tabs[i]=tb;
        }
        var rescan=(DarkButton)Theme.Btn(this,"刷新",326,116,80,30,()=>{
            Cursor=Cursors.WaitCursor;
            try{ModCatalog.Refresh();Search(Selected);}finally{Cursor=Cursors.Default;}
        },false);
        rescan.Subtle=true;rescan.Font=Theme.Face(8.8f,true);
        UpdateTabs();

        var viewport=Theme.Add(this,new Panel{AutoScroll=false,BackColor=Theme.Card},26,154,363,356);
        list=Theme.Add(viewport,new CourseList{AccessibleName="赛道布局列表",Font=Theme.Face(10),DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=40,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Theme.Card},0,0,viewport.Width+SystemInformation.VerticalScrollBarWidth,viewport.Height);
        rail=Theme.Add(this,new CourseRail(list),viewport.Right,viewport.Top,17,viewport.Height);
        Shown+=(o,e)=>rail.Sync();
        list.DrawItem+=(o,e)=>{
            if(e.Index<0||e.Index>=list.Items.Count)return;
            var t=(TrackData)list.Items[e.Index];
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?Color.FromArgb(61,27,35):Theme.Card))e.Graphics.FillRectangle(b,e.Bounds);
            if(sel)using(var b=new SolidBrush(Theme.Accent))e.Graphics.FillRectangle(b,0,e.Bounds.Y,3,e.Bounds.Height);
            Theme.Draw(e.Graphics,t.Name,Theme.Face(9.8f,true),sel?Theme.Hot:Theme.Text,12,e.Bounds.Y,148,40);
            Theme.Draw(e.Graphics,t.Variant,Theme.Face(9f),sel?Theme.Text:Theme.Dim,164,e.Bounds.Y,132,40);
            string tag=t.Special?"练习":t.LocalMod?"Mod":t.Kind=="mod"?"模组":t.Boxes+" 位";
            Theme.Draw(e.Graphics,tag,Theme.Face(8.4f),t.LocalMod&&!t.Special?Theme.Online:Theme.Muted,300,e.Bounds.Y,56,40,true);
        };
        Theme.LabelAt(this,"单击预览，双击使用。新装赛道点「刷新」立即生效。",26,518,380,26,9f,false,Theme.Muted);
        preview=Theme.Add(this,new Circuit{ReadOnlyPreview=true,Cursor=Cursors.Default,TabStop=false,AccessibleRole=AccessibleRole.Graphic},426,68,372,111);
        title=Theme.LabelAt(this,"",429,199,369,39,13,true,Theme.Text);
        details=Theme.LabelAt(this,"",430,241,368,32,10.5f,true,Theme.Text);
        Theme.Line(this,430,286,368);
        hint=Theme.LabelAt(this,"",430,301,368,78,9.8f,false,Theme.Dim);
        hint.TextAlign=ContentAlignment.TopLeft;
        key=Theme.LabelAt(this,"",430,384,368,64,9.2f,false,Theme.Muted);
        key.TextAlign=ContentAlignment.TopLeft;
        var cancel=Theme.Btn(this,"取消",428,488,125,46,()=>Close(),false);((DarkButton)cancel).Subtle=true;
        accept=Theme.Btn(this,"使用此布局",565,488,233,46,Choose,true);
        AcceptButton=accept;CancelButton=cancel;
        list.SelectedIndexChanged+=(o,e)=>{if(!searching)UpdateChoice();};
        list.MouseDoubleClick+=(o,e)=>{
            if(e.Button==MouseButtons.Left&&list.IndexFromPoint(e.Location)>=0&&list.IndexFromPoint(e.Location)==list.SelectedIndex)Choose();
        };
        filter.KeyDown+=(o,e)=>{
            if(e.KeyCode==Keys.Down&&list.Items.Count>0){list.Focus();e.SuppressKeyPress=true;}
        };
        filter.TextChanged+=(o,e)=>{clear.Visible=filter.TextLength>0;Search(Selected);};
        Search(initial);
        ActiveControl=list;
        ResumeLayout(true);
    }
    void UpdateTabs(){for(int i=0;i<3;i++){tabs[i].Selected=i==tabMode;tabs[i].Invalidate();}}
    void Search(TrackData start){
        searching=true;list.BeginUpdate();
        try{
            list.Items.Clear();
            string term=filter.Text.Trim();
            foreach(var t in TrackData.All){
                if(!t.LocalMod&&t.Kind=="mod"&&t.Key==TrackData.Default("silverstone")&&mode!="silverstone")continue;
                if(tabMode==1&&t.LocalMod)continue;
                if(tabMode==2&&!t.LocalMod)continue;
                if((t.FullName+" "+t.Key.Replace('_',' ')+" "+t.Key+" "+(t.LocalMod?"mod 模组 ":"")+(t.Special?"双人 练习":"")).IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0)list.Items.Add(t);
            }
            if(list.Items.Count>0)list.SelectedIndex=start!=null&&list.Items.Contains(start)?list.Items.IndexOf(start):0;
            count.Text=(term==""?"可选布局":"搜索结果")+"    /    "+list.Items.Count+" 个";
        }finally{list.EndUpdate();searching=false;rail.Sync();}
        UpdateChoice();
    }
    void UpdateChoice(){
        Selected=list.SelectedItem as TrackData;
        preview.Set(Selected);
        preview.Visible=accept.Enabled=Selected!=null;
        if(Selected==null){
            title.Text="没有匹配的布局";details.Text=key.Text="";
            hint.Text="换个关键词，或点击「清空」查看所有可用布局。";return;
        }
        title.Text=Selected.FullName;
        details.Text=(Selected.Distance.Length==0?"":Selected.Distance+"    /    ")+(Selected.Special?"自由练习    /    最多 "+Selected.HumanLimit+" 人":Selected.Boxes+" 车位  /  "+Math.Min(humans,Selected.HumanLimit)+" 真人 + 0–"+Selected.AILimit(Math.Min(humans,Selected.HumanLimit))+" AI");
        hint.Text=Selected.Special?"此布局缺少 AI 路线或为练习布局，仅支持自由练习/纯真人。":Selected.LocalMod?"自动识别的本机 Mod 赛道。首次开房时将自动准备 AI 物理并缓存，下次秒开。":"超出车位数时优先减少 AI。真人数超出上限时也会调低。";
        key.Text="布局编号\n"+Selected.Key;
    }
    void Choose(){if(Selected!=null){DialogResult=DialogResult.OK;Close();}}
}


