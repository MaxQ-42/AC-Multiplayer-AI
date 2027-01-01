using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Collections.Generic;
internal static class Theme{
    internal static bool Resizing;
    internal static void TrimPreviews(Control root){
        CarImage.ClearCache();
        TrimTree(root);
    }
    static void TrimTree(Control control){
        if(control==null||control.IsDisposed)return;
        var car=control as CarImage;
        if(car!=null){car.Trim();return;}
        var track=control as Circuit;
        if(track!=null){track.Trim();return;}
        if(control.HasChildren)foreach(Control child in control.Controls)TrimTree(child);
    }
    public static readonly Color Bg=Color.FromArgb(17,18,22),Side=Color.FromArgb(13,14,17),Card=Color.FromArgb(26,28,33),
        Edge=Color.FromArgb(48,52,61),CardEdge=Color.FromArgb(39,42,50),Text=Color.FromArgb(242,244,248),
        Dim=Color.FromArgb(156,164,178),Muted=Color.FromArgb(115,123,137),
        Hot=Color.FromArgb(246,123,128),Red=Color.FromArgb(176,16,36),Online=Color.FromArgb(98,210,158);
    internal static readonly Color Inset=Color.FromArgb(19,21,26),Accent=Color.FromArgb(212,28,48);
    static readonly string Family=FindFamily();
    static string FindFamily(){using(var f=new Font("HarmonyOS Sans SC",10))return f.Name.Contains("HarmonyOS")?f.Name:"Microsoft YaHei UI";}
    // Resizing reuses a small set of font sizes. A numeric key avoids allocating
    // localized strings for every label of every frame.
    static readonly Dictionary<float,Font>[] fonts={
        new Dictionary<float,Font>(),new Dictionary<float,Font>(),new Dictionary<float,Font>(),
        new Dictionary<float,Font>(),new Dictionary<float,Font>()
    };
    static Font CachedFont(int kind,string family,float size,bool bold){
        var set=fonts[kind];Font face;
        if(!set.TryGetValue(size,out face))set[size]=face=new Font(family,size,bold?FontStyle.Bold:FontStyle.Regular);
        return face;
    }
    public static Font Display(float size,bool bold=true){return CachedFont(bold?0:1,"Bahnschrift",size,bold);}
    public static Font Icons(float size){return CachedFont(2,"Segoe MDL2 Assets",size,false);}
    public static Font Face(float size,bool bold=false){return CachedFont(bold?3:4,Family,size,bold);}
    public static GraphicsPath Round(RectangleF r,float radius){
        float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        var p=new GraphicsPath();
        if(d<=0.5f){p.AddRectangle(r);return p;}
        p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
    }
    public static GraphicsPath TopRound(RectangleF r,float radius){
        float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        var p=new GraphicsPath();
        if(d<=0.5f){p.AddRectangle(r);return p;}
        p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);
        p.AddLine(r.Right,r.Bottom,r.X,r.Bottom);p.CloseFigure();return p;
    }
    public static void Surface(Graphics g,RectangleF r,Color fill,Color edge,float radius){
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Round(r,radius)){
            if(fill.A>0)using(var b=new SolidBrush(fill))g.FillPath(b,path);
            if(edge.A>0)using(var p=new Pen(edge))g.DrawPath(p,path);
        }
    }
    public static void Draw(Graphics g,string text,Font font,Color c,int x,int y,int w,int h,bool center=false){
        TextRenderer.DrawText(g,text,font,new Rectangle(x,y,w,h),c,(center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left)|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
    }
    public static T Add<T>(Control p,T c,int x,int y,int w,int h) where T:Control{
        c.SetBounds(x,y,w,h);p.Controls.Add(c);return c;
    }
    public static Panel PanelAt(Control p,int x,int y,int w,int h){
        return Add(p,new CardPanel{BackColor=Card},x,y,w,h);
    }
    public static void Line(Control p,int x,int y,int w){Add(p,new Panel{BackColor=CardEdge},x,y,w,1);}
    public static Label LabelAt(Control p,string val,int x,int y,int w,int h,float fs,bool bold,Color clr){
        return Add(p,new Label{Text=val,Font=Face(fs,bold),ForeColor=clr,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true},x,y,w,h);
    }
    public static Button Btn(Control p,string val,int x,int y,int w,int h,Action fn,bool primary){
        var b=Add(p,new DarkButton{Primary=primary,Text=val,FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,Cursor=Cursors.Hand,
            BackColor=primary?Red:Color.FromArgb(37,40,47),ForeColor=Text,Font=Face(10,true)},x,y,w,h);
        b.FlatAppearance.BorderSize=0;b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(198,23,40):Color.FromArgb(60,64,73);
        b.FlatAppearance.MouseDownBackColor=primary?Color.Maroon:Edge;
        b.Click+=(o,e)=>{try{fn();}catch(Exception ex){MessageBox.Show(b.FindForm(),ex.Message,AppFiles.Name);}};
        return b;
    }
    public static LogoMark Logo(Control p,int x,int y,int size){
        return Add(p,new LogoMark(),x,y,size,size);
    }
    public static ComboBox Drop(Control p,string[] vals,int x,int y,int w){
        var c=Add(p,new DarkDrop{Font=Face(10),DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,
            BackColor=Inset,ForeColor=Text,DropDownHeight=340},x,y,w,30);
        DropItems(c,27,340);
        c.Items.AddRange(vals);return c;
    }
    internal static void DropItems(ComboBox c,int row,int limit){
        c.DrawMode=DrawMode.OwnerDrawFixed;c.ItemHeight=row;
        DarkScroll.Drop(c,limit);
        c.DrawItem+=(o,e)=>{
            int j=e.Index<0?c.SelectedIndex:e.Index;
            bool hi=(e.State&DrawItemState.Selected)!=0&&(e.State&DrawItemState.ComboBoxEdit)==0;
            using(var br=new SolidBrush(hi?Red:Inset))e.Graphics.FillRectangle(br,e.Bounds);
            if(j>=0&&j<c.Items.Count)TextRenderer.DrawText(e.Graphics,c.Items[j].ToString(),c.Font,new Rectangle(e.Bounds.X+8,e.Bounds.Y,e.Bounds.Width-12,e.Bounds.Height),c.Enabled?Text:Dim,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        };
    }
}
internal sealed class CardPanel:SmoothPanel{
    public CardPanel(){ResizeRedraw=true;SetStyle(ControlStyles.Opaque,true);}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(Parent==null?Theme.Bg:Parent.BackColor);
        if(Width<4||Height<4)return;
        Theme.Surface(g,new RectangleF(0.5f,0.5f,Width-1.5f,Height-1.5f),BackColor,Theme.CardEdge,8);
    }
}
internal sealed class LogoMark:Control{
    // The normal build names the PNG "mark". A direct /resource:app.png keeps the file name.
    static readonly Bitmap source=LoadMark("mark")??LoadMark("app.png");
    static Bitmap LoadMark(string name){
        using(var s=AppFiles.Resource(name)){
            if(s==null)return null;
            try{
                using(var img=Image.FromStream(s))return new Bitmap(img);
            }catch(ArgumentException){return null;}
            catch(System.Runtime.InteropServices.ExternalException){return null;}
        }
    }
    Bitmap rendered;
    Size renderedSize;
    public LogoMark(){
        DoubleBuffered=true;ResizeRedraw=true;TabStop=false;
        SetStyle(ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint,true);
    }
    void EnsureRendered(){
        if(rendered!=null&&renderedSize==ClientSize)return;
        if(rendered!=null){rendered.Dispose();rendered=null;}
        if(Width<4||Height<4)return;
        renderedSize=ClientSize;
        rendered=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(rendered)){
            g.Clear(Color.Transparent);
            g.SmoothingMode=SmoothingMode.HighQuality;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.CompositingQuality=CompositingQuality.HighQuality;
            int side=Math.Min(Width,Height);
            int ox=(Width-side)/2,oy=(Height-side)/2;
            using(var ia=new ImageAttributes()){
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(source,new Rectangle(ox,oy,side,side),0,0,source.Width,source.Height,GraphicsUnit.Pixel,ia);
            }
        }
    }
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(Parent==null?Theme.Side:Parent.BackColor);
        if(source==null){
            var form=FindForm();
            if(form!=null&&form.Icon!=null&&Width>0&&Height>0)e.Graphics.DrawIcon(form.Icon,ClientRectangle);
            return;
        }
        EnsureRendered();
        if(rendered!=null)e.Graphics.DrawImageUnscaled(rendered,0,0);
    }
    protected override void Dispose(bool disposing){
        if(disposing&&rendered!=null){rendered.Dispose();rendered=null;}
        base.Dispose(disposing);
    }
}
internal sealed class CarImage:Control{
    // The immutable source is shared after decode. All leases are owned on
    // the UI thread; eviction cannot invalidate a currently displayed car.
    sealed class Source{
        public readonly Bitmap Image;
        public readonly int Pixels;
        int leases=1;
        public Source(Bitmap b){Image=b;Pixels=b.Width*b.Height;}
        public Source Hold(){leases++;return this;}
        public void Release(){if(--leases==0)Image.Dispose();}
    }
    static readonly Dictionary<string,Source> cache=new Dictionary<string,Source>();
    static int pixels;
    static void Evict(){
        string key=recent.First.Value;recent.RemoveFirst();
        var old=cache[key];cache.Remove(key);pixels-=old.Pixels;old.Release();
    }
    internal static void ClearCache(){while(recent.Count!=0)Evict();}
    static readonly LinkedList<string> recent=new LinkedList<string>();
    string token,model,paint,position="";
    int version;
    bool ready=true;
    Source source;
    Bitmap image{get{return source==null?null:source.Image;}}
    Bitmap scaled;
    void DropFrame(){if(scaled!=null){scaled.Dispose();scaled=null;}}
    void DropImage(){DropFrame();if(source!=null){source.Release();source=null;}}
    internal void Trim(){
        DropFrame();
        if(!Visible&&token!=null){version++;DropImage();ready=false;}
    }
    public bool GarageView;
    public string Driver="",ActionHint="";
    public string Position{get{return position;}set{if(position!=value){position=value;Invalidate();}}}
    bool hover;
    public string PreviewId{get;private set;}
    internal bool PreviewReady{get{return ready;}}
    public CarImage(){decodeTick.Tick+=AdvanceImage;DoubleBuffered=true;ResizeRedraw=true;BackColor=Theme.Side;TabStop=false;}
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);if(!string.IsNullOrEmpty(ActionHint)&&Enabled){hover=true;Invalidate();}}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);if(hover){hover=false;Invalidate();}}
    public void ShowCar(string car,string skin){
        string id=car+"|"+skin;
        if(token==id)return;
        version++;token=id;model=car;paint=skin;ready=false;
        DropImage();
        Invalidate();LoadLatest();
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(!ready)BeginInvoke((Action)LoadLatest);}
    protected override void OnVisibleChanged(EventArgs e){
        base.OnVisibleChanged(e);
        if(Visible&&!ready)LoadLatest();
    }
    static Bitmap Decode(string car,string skin){
        try{
            if(string.IsNullOrEmpty(car)||string.IsNullOrEmpty(skin)||Path.GetFileName(skin)!=skin||skin==".."||Path.GetFileName(car)!=car||car=="..")return null;
            string ac=Visibility.GameDir();
            if(string.IsNullOrEmpty(ac))return null;
            string file=Path.Combine(ac,"content","cars",car,"skins",skin,"preview.jpg");
            if(!File.Exists(file))return null;
            using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var src=Image.FromStream(f,false,false)){
                // Keep an uncropped source for the whole resize gesture. Limit memory per preview.
                double scale=Math.Min(1.0,Math.Min(1100.0/src.Width,680.0/src.Height));
                int w=(int)Math.Ceiling(src.Width*scale),h=(int)Math.Ceiling(src.Height*scale);
                var result=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
                try{
                    using(var g=Graphics.FromImage(result)){
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src,new Rectangle(0,0,w,h),0,0,src.Width,src.Height,GraphicsUnit.Pixel);
                    }
                    return result;
                }catch{result.Dispose();throw;}
            }
        }catch{return null;}
    }
    // Decode on a worker. A UI timer owns publication, cache eviction and all GDI leases,
    // even before Application.Run installs a synchronization context.
    readonly Timer decodeTick=new Timer{Interval=16};
    System.Threading.Tasks.Task<Bitmap> pending;
    int ticket;
    void LoadLatest(){
        if(ready||IsDisposed||Disposing||!IsHandleCreated||!Visible||Width<=0||Height<=0)return;
        if(pending==null){
            Source hit;
            if(cache.TryGetValue(token,out hit)){Publish(hit);return;}
        }
        if(!decodeTick.Enabled)decodeTick.Start();
    }
    void Publish(Source cached){
        DropImage();
        if(cached!=null){
            recent.Remove(token);recent.AddLast(token);
            source=cached.Hold();
            while(recent.Count>8||pixels>3*1024*1024)Evict();
        }
        PreviewId=token;ready=true;decodeTick.Stop();Invalidate();
    }
    void AdvanceImage(object sender,EventArgs e){
        bool show=Visible&&!IsDisposed&&IsHandleCreated&&!Disposing;
        if(pending!=null){
            if(!pending.IsCompleted)return;
            var task=pending;pending=null;
            var loaded=task.Result;
            if(show&&version==ticket&&!ready){
                Source match;
                if(cache.TryGetValue(token,out match)){if(loaded!=null)loaded.Dispose();}
                else if(loaded!=null){cache[token]=match=new Source(loaded);pixels+=match.Pixels;}
                Publish(match);return;
            }
            if(loaded!=null)loaded.Dispose();
        }
        if(!show||ready){decodeTick.Stop();return;}
        Source hit;
        if(cache.TryGetValue(token,out hit)){Publish(hit);return;}
        var a=model;var b=paint;ticket=version;
        pending=System.Threading.Tasks.Task.Run(()=>Decode(a,b));
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        if(Width<4||Height<4)return;
        GraphicsState clipped=null;
        if(GarageView){
            g.Clear(Theme.Bg);
            clipped=g.Save();
            using(var clip=Theme.TopRound(new RectangleF(0.5f,0.5f,Width-1.5f,Height),8))g.SetClip(clip);
            g.Clear(BackColor);
        }
        if(image==null){
            Theme.Draw(g,!ready?"正在载入涂装…":token==null?"等待选车":"本机暂无涂装预览",Theme.Face(11),Theme.Dim,0,0,Width,Height,true);
        }else{
            if(scaled!=null&&scaled.Size!=ClientSize)DropFrame();
            if(scaled==null){
                // Drag frames draw directly with cheap bilinear sampling. Only the
                // settled size gets a high-quality surface reused by tab changes.
                if(Theme.Resizing||((long)Width*Height)>1200000)DrawCar(g,true);
                else{
                    scaled=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
                    using(var bg=Graphics.FromImage(scaled)){bg.Clear(BackColor);DrawCar(bg,false);}
                }
            }
            if(scaled!=null)g.DrawImageUnscaled(scaled,0,0);
        }
        if(GarageView&&Width>140&&Height>60){
            using(var grad=new LinearGradientBrush(new Rectangle(0,0,Width,56),Color.FromArgb(190,10,12,16),Color.FromArgb(0,10,12,16),90f))
                g.FillRectangle(grad,0,0,Width,55);
            using(var grad=new LinearGradientBrush(new Rectangle(0,Height-28,Width,28),Color.FromArgb(0,Theme.Card),Theme.Card,90f))
                g.FillRectangle(grad,0,Height-27,Width,27);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var b=new SolidBrush(Theme.Accent))g.FillRectangle(b,16,15,3,15);
            string driver=Driver??"";
            int cut=driver.IndexOf('/');
            if(cut>=0)driver=driver.Substring(0,cut).Trim()+"   "+driver.Substring(cut+1).Trim();
            Theme.Draw(g,driver,Theme.Face(10,true),Theme.Text,27,10,Width-110,24);
            if(!string.IsNullOrEmpty(Position)){
                bool assigned=Position.StartsWith("P");
                using(var brush=new SolidBrush(assigned?Theme.Red:Theme.Edge))
                    g.FillPolygon(brush,new[]{new Point(Width-66,10),new Point(Width-1,10),new Point(Width-1,38),new Point(Width-76,38)});
                Theme.Draw(g,assigned?Position:"待选",assigned?Theme.Display(14):Theme.Face(9,true),Theme.Text,Width-65,10,60,28,true);
            }
            if(!string.IsNullOrEmpty(ActionHint)&&Enabled&&Width>180&&Height>110){
                int pw=82,ph=24,px=Width-pw-12,py=Height-ph-10;
                Theme.Surface(g,new RectangleF(px,py,pw,ph),
                    hover?Color.FromArgb(228,198,40,48):Color.FromArgb(198,16,18,24),
                    hover?Theme.Accent:Color.FromArgb(160,82,90,108),6);
                Theme.Draw(g,ActionHint,Theme.Face(8.4f,true),hover?Theme.Text:Color.FromArgb(238,242,250),px,py,pw,ph,true);
            }
        }
        if(clipped!=null){
            g.Restore(clipped);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var outline=Theme.TopRound(new RectangleF(0.5f,0.5f,Width-1.5f,Height+8),8))
            using(var pen=new Pen(hover&&!string.IsNullOrEmpty(ActionHint)?Theme.Accent:Theme.CardEdge))g.DrawPath(pen,outline);
        }
    }
    void DrawCar(Graphics g,bool quick){
            // Fill at the normal aspect ratio. At very wide or tall sizes protect the nose and roof.
            double scale=Math.Max((double)Width/image.Width,(double)Height/image.Height);
            scale=Math.Min(scale,Math.Min(1.12*Width/image.Width,1.31*Height/image.Height));
            int w=Math.Max(1,(int)Math.Ceiling(image.Width*scale)),h=Math.Max(1,(int)Math.Ceiling(image.Height*scale));
            int x=(Width-w)/2,y=Height<h?(Height-h)*2/3:(Height-h)/2;
            g.InterpolationMode=quick?InterpolationMode.Bilinear:InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            if(w<Width){
                g.DrawImage(image,new Rectangle(0,y,x+1,h),0,0,1,image.Height,GraphicsUnit.Pixel);
                g.DrawImage(image,new Rectangle(x+w-1,y,Width-x-w+1,h),image.Width-1,0,1,image.Height,GraphicsUnit.Pixel);
            }
            if(h<Height){
                g.DrawImage(image,new Rectangle(x,0,w,y+1),0,0,image.Width,1,GraphicsUnit.Pixel);
                g.DrawImage(image,new Rectangle(x,y+h-1,w,Height-y-h+1),0,image.Height-1,image.Width,1,GraphicsUnit.Pixel);
            }
            g.DrawImage(image,new Rectangle(x,y,w,h),0,0,image.Width,image.Height,GraphicsUnit.Pixel);
            g.PixelOffsetMode=PixelOffsetMode.Default;
    }
    protected override void Dispose(bool d){
        if(d){
            decodeTick.Dispose();
            if(pending!=null){
                pending.ContinueWith(job=>{if(job.Status==System.Threading.Tasks.TaskStatus.RanToCompletion&&job.Result!=null)job.Result.Dispose();},System.Threading.Tasks.TaskScheduler.Default);
                pending=null;
            }
            DropImage();
        }
        base.Dispose(d);
    }
}
internal sealed class Meter:Control{
    int val;
    bool over;
    public int Minimum,Maximum;
    public event EventHandler ValueChanged;
    public int Value {get{return val;}set{
        int v=Math.Max(Minimum,Math.Min(Maximum,value));if(v==val)return;val=v;Invalidate();
        if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);
    }}
    public Meter(){DoubleBuffered=true;ResizeRedraw=true;Cursor=Cursors.Hand;TabStop=true;AccessibleRole=AccessibleRole.Slider;}
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;Invalidate();}
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);over=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int span=Math.Max(1,Width-18);
        int x=9+(int)Math.Round(span*(double)(val-Minimum)/Math.Max(1,Maximum-Minimum)),y=Height/2;
        Theme.Surface(g,new RectangleF(8,y-2,Width-16,4),Color.FromArgb(58,63,73),Color.Transparent,2);
        if(x>9)Theme.Surface(g,new RectangleF(8,y-2,x-8,4),Enabled?Theme.Accent:Theme.Muted,Color.Transparent,2);
        float r=Enabled&&(over||Capture)?6.5f:5.5f;
        if(Enabled&&(Capture||Focused))using(var halo=new SolidBrush(Color.FromArgb(56,212,28,48)))g.FillEllipse(halo,x-r-3,y-r-3,(r+3)*2,(r+3)*2);
        using(var b=new SolidBrush(Enabled?Theme.Text:Theme.Dim))g.FillEllipse(b,x-r,y-r,r*2,r*2);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle,Theme.Dim,BackColor);
    }
    void SetAt(int x){Value=Minimum+(int)Math.Round((Maximum-Minimum)*(x-9.0)/Math.Max(1,Width-18));}
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left){Focus();Capture=true;SetAt(e.X);Invalidate();}}
    protected override void OnMouseMove(MouseEventArgs e){if(Capture&&e.Button==MouseButtons.Left)SetAt(e.X);}
    protected override void OnMouseUp(MouseEventArgs e){Capture=false;Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);Invalidate();}
    protected override bool IsInputKey(Keys k){return (k>=Keys.Left&&k<=Keys.Down)||base.IsInputKey(k);}
    protected override void OnKeyDown(KeyEventArgs e){
        if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Down)Value--;if(e.KeyCode==Keys.Right||e.KeyCode==Keys.Up)Value++;
    }
    protected override void OnGotFocus(EventArgs e){Invalidate();}
    protected override void OnLostFocus(EventArgs e){Invalidate();}
}
internal sealed class DarkButton:Button{
    public string Symbol="",RightSymbol="";
    public bool Flat,Nav,Primary,Selected,Danger,Subtle;
    bool over,down;
    string measuredText;Font measuredFont;int textWidth;
    public DarkButton(){DoubleBuffered=true;ResizeRedraw=true;SetStyle(ControlStyles.Opaque,true);}
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=down=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){down=true;Invalidate();}}
    protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);down=false;Invalidate();}
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);if(!Enabled)over=down=false;Invalidate();}
    int MeasureText(){
        if(measuredText!=Text||measuredFont!=Font){
            measuredText=Text;measuredFont=Font;
            textWidth=TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width;
        }
        return textWidth;
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        var normal=Parent==null?Theme.Bg:Parent.BackColor;
        g.Clear(normal);
        if(Width<6||Height<6)return;
        Color fill=Enabled?(Selected?Color.FromArgb(46,24,30):Subtle?Theme.Card:BackColor):Color.FromArgb(24,26,31);
        Color fg=Enabled?((over||Selected)&&(Flat||Subtle)?Theme.Text:ForeColor):Color.FromArgb(105,112,126);
        if(Enabled&&over){
            if(Danger){fill=Color.FromArgb(196,43,28);fg=Color.White;}
            else if(!Selected)fill=Primary?Color.FromArgb(198,22,44):Flat?Color.FromArgb(31,34,41):Subtle?Color.FromArgb(36,39,46):Color.FromArgb(50,54,63);
            else if(!Nav)fill=Color.FromArgb(56,28,35);
        }
        if(Enabled&&down){
            if(Danger){fill=Color.FromArgb(158,34,22);fg=Color.White;}
            else fill=Primary?Color.FromArgb(145,10,28):Color.FromArgb(35,38,45);
        }
        Color edge=Color.Transparent;
        if(Focused&&ShowFocusCues)edge=Theme.Hot;
        else if(Selected&&!Nav)edge=Color.FromArgb(155,212,28,48);
        else if(!Flat&&Enabled){
            if(Primary)edge=Color.FromArgb(72,255,168,170);
            else if(Subtle)edge=over?Color.FromArgb(66,72,84):Theme.CardEdge;
            else edge=Color.FromArgb(over?48:24,255,255,255);
        }
        if(!Flat||over||Selected||edge.A>0)Theme.Surface(g,new RectangleF(0.5f,0.5f,Width-1.5f,Height-1.5f),fill,edge,5);
        float iconPt=Math.Max(8.5f,Math.Min(13f,Font.Size*1.04f));
        if(Nav){
            if(Selected)Theme.Surface(g,new RectangleF(2,9,3,Height-18),Theme.Accent,Color.Transparent,1.5f);
            int ix=Width<108?8:Width<145?10:14;
            int tx=Width<108?30:Width<145?35:42;
            Theme.Draw(g,Symbol,Theme.Icons(Width<108?10f:11.5f),Selected?Color.FromArgb(255,148,154):fg,ix,0,20,Height,true);
            Theme.Draw(g,Text,Font,fg,tx,0,Width-tx-4,Height);
        }else if(Symbol!=""&&Text==""&&RightSymbol==""){
            Theme.Draw(g,Symbol,Theme.Icons(iconPt),fg,1,0,Width-2,Height,true);
        }else if(Symbol!=""||RightSymbol!=""){
            int tw=MeasureText();
            bool hasL=Symbol!="",hasR=RightSymbol!="";
            int lw=hasL?18:0,rw=hasR?14:0;
            int lg=hasL?5:0,rg=hasR?6:0;
            int total=lw+lg+tw+rg+rw;
            if(Width<total+10){
                if(hasR&&Width>=tw+rw+12){
                    int x=Math.Max(6,(Width-tw-rw-4)/2);
                    Theme.Draw(g,Text,Font,fg,x,0,Width-x-rw-6,Height);
                    Theme.Draw(g,RightSymbol,Theme.Icons(Math.Max(8f,iconPt-2f)),Enabled?Theme.Dim:fg,Width-rw-6,0,rw,Height,true);
                }else Theme.Draw(g,Text,Font,fg,3,0,Width-6,Height,true);
            }else{
                int x=(Width-total)/2;
                if(hasL){
                    Theme.Draw(g,Symbol,Theme.Icons(iconPt),fg,x,0,lw,Height,true);
                    x+=lw+lg;
                }
                Theme.Draw(g,Text,Font,fg,x,0,tw+2,Height);
                if(hasR)Theme.Draw(g,RightSymbol,Theme.Icons(Math.Max(8f,iconPt-2f)),Enabled&&!Primary?(over?Theme.Text:Theme.Dim):fg,x+tw+rg,0,rw,Height,true);
            }
        }else Theme.Draw(g,Text,Font,fg,1,0,Width-2,Height,true);
    }
}
internal sealed class DarkDrop:ComboBox{
    bool hover;
    // Editable comboboxes host a separate native edit control. UserPaint only
    // draws the surrounding field and arrow, so supply the edit brush too.
    IntPtr editBackground;
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]static extern IntPtr CreateSolidBrush(int color);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]static extern int SetBkColor(IntPtr dc,int color);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]static extern int SetTextColor(IntPtr dc,int color);
    protected override void Dispose(bool disposing){
        base.Dispose(disposing);
        if(editBackground!=IntPtr.Zero){DeleteObject(editBackground);editBackground=IntPtr.Zero;}
    }
    public DarkDrop(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);if(!Enabled)hover=false;Invalidate();}
    protected override void OnDropDown(EventArgs e){base.OnDropDown(e);Invalidate();}
    protected override void OnDropDownClosed(EventArgs e){base.OnDropDownClosed(e);Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void OnSelectedIndexChanged(EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(Parent==null?Theme.Card:Parent.BackColor);
        if(Width<15||Height<12)return;
        var fill=Enabled?Theme.Inset:Color.FromArgb(22,24,29);
        var border=Focused||DroppedDown?Theme.Accent:hover&&Enabled?Color.FromArgb(84,91,104):Enabled?Theme.Edge:Theme.CardEdge;
        Theme.Surface(g,new RectangleF(0.5f,0.5f,Width-1.5f,Height-1.5f),fill,border,5);
        if(DropDownStyle==ComboBoxStyle.DropDownList&&SelectedIndex>=0)Theme.Draw(g,GetItemText(SelectedItem),Font,Enabled?Theme.Text:Theme.Muted,11,0,Width-34,Height);
        Trim(g);
    }
    protected override void WndProc(ref Message m){
        if((m.Msg==0x133||m.Msg==0x138)&&DropDownStyle==ComboBoxStyle.DropDown){
            int bg=ColorTranslator.ToWin32(Theme.Inset);
            if(editBackground==IntPtr.Zero)editBackground=CreateSolidBrush(bg);
            if(editBackground!=IntPtr.Zero){
                SetBkColor(m.WParam,bg);
                SetTextColor(m.WParam,ColorTranslator.ToWin32(Enabled?Theme.Text:Theme.Dim));
                m.Result=editBackground;return;
            }
        }
        if((m.Msg==0x20A||m.Msg==0x20E)&&!DroppedDown){m.Result=IntPtr.Zero;return;}
        base.WndProc(ref m);
    }
    void Trim(Graphics g){
        int x=Width-14,y=Height/2,d=DroppedDown?-2:2;
        using(var pen=new Pen(Enabled?(hover?Theme.Text:Theme.Dim):Theme.Muted,1.4f)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            pen.LineJoin=LineJoin.Round;
            g.DrawLines(pen,new[]{new Point(x-4,y-d),new Point(x,y+d),new Point(x+4,y-d)});
        }
    }
}
internal sealed class DarkNumber:NumericUpDown{
    bool hover,spinOver;
    protected override void OnMouseWheel(MouseEventArgs e){
        var arg=e as HandledMouseEventArgs;if(arg!=null)arg.Handled=true;
    }
    public DarkNumber(){
        BackColor=Theme.Inset;
        ForeColor=Theme.Text;
        BorderStyle=BorderStyle.FixedSingle;
        foreach(Control c in Controls){
            c.MouseEnter+=(o,e)=>{hover=true;if(!(c is TextBox))spinOver=true;Invalidate(true);};
            c.MouseLeave+=(o,e)=>{hover=false;spinOver=false;Invalidate(true);};
            c.GotFocus+=(o,e)=>Invalidate(true);
            c.LostFocus+=(o,e)=>Invalidate(true);
            if(!(c is TextBox)){
                c.Paint+=(o,e)=>{
                    int x=c.Width/2,y=c.Height/2;
                    e.Graphics.Clear(Enabled?Theme.Inset:Color.FromArgb(22,24,29));
                    using(var pen=new Pen(!Enabled?Theme.Muted:spinOver?Theme.Text:Theme.Dim,1.3f)){
                        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                        pen.LineJoin=LineJoin.Round;
                        e.Graphics.DrawLines(pen,new[]{new Point(x-3,y-3),new Point(x,y-6),new Point(x+3,y-3)});
                        e.Graphics.DrawLines(pen,new[]{new Point(x-3,y+3),new Point(x,y+6),new Point(x+3,y+3)});
                    }
                };
            }
        }
    }
    protected override void OnEnabledChanged(EventArgs e){
        base.OnEnabledChanged(e);
        Color bg=Enabled?Theme.Inset:Color.FromArgb(22,24,29);
        BackColor=bg;
        foreach(Control c in Controls)c.BackColor=bg;
        if(!Enabled)hover=spinOver=false;
        Invalidate(true);
    }
    protected override void WndProc(ref Message m){
        base.WndProc(ref m);
        if(m.Msg==0x0F||m.Msg==0x85){
            using(var g=Graphics.FromHwnd(Handle)){
                var border=ContainsFocus?Theme.Accent:hover&&Enabled?Color.FromArgb(84,91,104):Enabled?Theme.Edge:Theme.CardEdge;
                using(var pen=new Pen(border))g.DrawRectangle(pen,0,0,Width-1,Height-1);
            }
        }
    }
}
internal sealed class DarkCheck:CheckBox{
    bool over;
    public DarkCheck(){FlatStyle=FlatStyle.Flat;DoubleBuffered=true;ResizeRedraw=true;SetStyle(ControlStyles.Opaque,true);}
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;Invalidate();}
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);if(!Enabled)over=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        int ph=18,pw=34,y=(Height-ph)/2;
        g.Clear(Parent==null?BackColor:Parent.BackColor);
        Color track=Enabled?(Checked?Theme.Red:(over?Color.FromArgb(62,68,80):Color.FromArgb(46,51,61))):Color.FromArgb(34,37,44);
        Color border=Enabled&&!Checked?(over?Color.FromArgb(95,103,118):Theme.Edge):Color.Transparent;
        Theme.Surface(g,new RectangleF(1,y,pw,ph),track,border,ph/2f);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var b=new SolidBrush(Enabled?Theme.Text:Theme.Muted))g.FillEllipse(b,Checked?pw-14:4,y+3,12,12);
        TextRenderer.DrawText(g,Text,Font,new Rectangle(pw+9,0,Math.Max(1,Width-pw-10),Height),Enabled?(over?Theme.Text:ForeColor):Theme.Muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle,Theme.Dim,BackColor);
    }
}

