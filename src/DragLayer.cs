using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;

// Live sizing only. Draw the existing title, navigation, active surface and action strip
// as separate layers. Never recreate, disable or move the native editors per mouse event.
partial class Dashboard{
    sealed class DragLayer:Control {
        [DllImport("user32.dll",EntryPoint="PrintWindow")]static extern bool PrintPart(IntPtr source,IntPtr dest,uint flags);
        [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr h);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")]static extern int SetStretchBltMode(IntPtr dc,int mode);
        [DllImport("gdi32.dll")]static extern bool StretchBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int a,int b,int c,int d,int op);
        [DllImport("gdi32.dll")]static extern bool BitBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int a,int b,int op);
        IntPtr srcDC,bitmap,oldObject,targetDC;
        Bitmap snapshot;
        Rectangle caption,body,footer,menu;
        int height;
        public bool Tabs;
        public bool Compact;
        public int SideWidth;
        public DragLayer(){
            SetStyle(ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.ResizeRedraw,true);
            TabStop=false;Enabled=false;Visible=false;
        }
        public bool Start(Dashboard owner){
            caption=owner.titleBar.Bounds;menu=owner.full?owner.rail.Bounds:Rectangle.Empty;
            body=owner.workPane.Bounds;footer=owner.actions.Bounds;
            Tabs=owner.smallTabs;Compact=caption.Height<56;
            SideWidth=menu.Width;
            height=footer.Bottom+Frame;
            int width=caption.Right+Frame;
            if(width<200||height<200||(long)width*height>9000000)return false;
            snapshot=new Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using(var g=Graphics.FromImage(snapshot)){
                g.Clear(Theme.Bg);
                var dc=g.GetHdc();bool ok;
                try{ok=PrintPart(owner.Handle,dc,1);}finally{g.ReleaseHdc(dc);}
                if(!ok)return false;
            }
            if(snapshot.GetPixel(footer.Left+2,footer.Top+3).R==0||(!menu.IsEmpty&&snapshot.GetPixel(menu.Left+2,menu.Top+5).R==0))return false;
            bitmap=snapshot.GetHbitmap();
            snapshot.Dispose();snapshot=null;
            srcDC=CreateCompatibleDC(IntPtr.Zero);
            if(srcDC==IntPtr.Zero||bitmap==IntPtr.Zero)return false;
            oldObject=SelectObject(srcDC,bitmap);
            return oldObject!=IntPtr.Zero;
        }
        public void Release(){
            Visible=false;
            if(srcDC!=IntPtr.Zero){
                if(oldObject!=IntPtr.Zero)SelectObject(srcDC,oldObject);
                DeleteDC(srcDC);srcDC=oldObject=IntPtr.Zero;
            }
            if(bitmap!=IntPtr.Zero){DeleteObject(bitmap);bitmap=IntPtr.Zero;}
            if(snapshot!=null){snapshot.Dispose();snapshot=null;}
        }
        protected override void Dispose(bool disposing){if(disposing)Release();base.Dispose(disposing);}
        void Blit(Graphics g,Rectangle src,Rectangle dst){
            if(src.Width<1||src.Height<1||dst.Width<1||dst.Height<1)return;
            if(src.Size==dst.Size)BitBlt(targetDC,dst.X,dst.Y,dst.Width,dst.Height,srcDC,src.X,src.Y,0xcc0020);
            else StretchBlt(targetDC,dst.X,dst.Y,dst.Width,dst.Height,srcDC,src.X,src.Y,src.Width,src.Height,0xcc0020);
        }
        protected override void OnPaint(PaintEventArgs e){
            if(srcDC==IntPtr.Zero)return;
            var g=e.Graphics;
            g.CompositingMode=CompositingMode.SourceCopy;
            g.InterpolationMode=InterpolationMode.Bilinear;g.PixelOffsetMode=PixelOffsetMode.Half;
            g.Clear(Theme.Bg);
            int width=Width-2*Frame;
            int left=menu.IsEmpty||Tabs?0:menu.Width;
            int span=Math.Min(width,(menu.IsEmpty?1810:2380)+left);
            int x=Frame+(width-span)/2;
            int split=Math.Min(475,caption.Width/2);
            int title=caption.Width-split;
            int space=width-split;
            using(var b=new SolidBrush(Theme.Side))g.FillRectangle(b,Frame,Frame,width,caption.Height);
            targetDC=g.GetHdc();
            try{
            SetStretchBltMode(targetDC,3);
            Blit(g,new Rectangle(Frame,Frame,Math.Min(title,space),caption.Height),new Rectangle(Frame,Frame,Math.Min(title,space),caption.Height));
            Blit(g,new Rectangle(Frame+title,Frame,split,caption.Height),new Rectangle(Frame+space,Frame,split,caption.Height));
            if(!menu.IsEmpty){
                if(Tabs)Blit(g,menu,new Rectangle(x,menu.Top,span,menu.Height));
                else{
                    int h=Height-menu.Top-Frame;
                    int end=94;
                    Blit(g,new Rectangle(menu.X,menu.Y,left,menu.Height-end),new Rectangle(x,menu.Y,left,h-end));
                    Blit(g,new Rectangle(menu.X,menu.Bottom-end,left,end),new Rectangle(x,menu.Y+h-end,left,end));
                }
            }
            var target=new Rectangle(x+left,body.Y,span-left,Height-Frame-footer.Height-body.Y);
            Blit(g,body,target);
            Blit(g,footer,new Rectangle(target.Left,target.Bottom,target.Width,footer.Height));
            }finally{g.ReleaseHdc(targetDC);targetDC=IntPtr.Zero;}
        }
    }
    DragLayer dragLayer;
    bool captureBusy;
    bool TryDrag(){
        if(!arranged||!Visible||captureBusy||IsDisposed||!IsHandleCreated||WindowState!=FormWindowState.Normal)return false;
        if(dragLayer==null){dragLayer=new DragLayer();Controls.Add(dragLayer);dragLayer.BringToFront();}
        int w=ClientSize.Width-2*Frame,h=ClientSize.Height-2*Frame;
        bool tabs=false,compact=h<(full?768:580);
        if(!dragLayer.Visible){
            captureBusy=true;
            try{
                if(!dragLayer.Start(this)){dragLayer.Release();return false;}
            }catch(ExternalException){dragLayer.Release();return false;}
            finally{captureBusy=false;}
        }
        if(tabs!=dragLayer.Tabs||compact!=dragLayer.Compact||
            (full?RailWidth(w):0)!=dragLayer.SideWidth){
            dragLayer.Release();return false;
        }
        dragLayer.Bounds=ClientRectangle;
        if(!dragLayer.Visible)dragLayer.Visible=true;
        return true;
    }
    void SettleDrag(){
        resizeTick.Stop();
        if(!Theme.Resizing)return;
        Theme.Resizing=false;
        FrameNow();
        if(dragLayer!=null)dragLayer.Release();
        Invalidate(true);
    }
}

