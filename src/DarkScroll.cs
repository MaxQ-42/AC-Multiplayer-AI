using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Native children belong to the same combo used by the wheel router.
internal static class ComboParts{
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")]static extern bool GetComboBoxInfo(IntPtr hwnd,ref ComboInfo info);
    internal static IntPtr Popup(ComboBox box){
        var info=new ComboInfo{size=Marshal.SizeOf(typeof(ComboInfo))};
        return box.IsHandleCreated&&GetComboBoxInfo(box.Handle,ref info)?info.list:IntPtr.Zero;
    }
    internal static void InsetEdit(ComboBox box){
        var info=new ComboInfo{size=Marshal.SizeOf(typeof(ComboInfo))};
        if(box.IsHandleCreated&&GetComboBoxInfo(box.Handle,ref info)&&info.edit!=IntPtr.Zero)
            SendMessage(info.edit,0xD3,(IntPtr)1,(IntPtr)8); // EM_SETMARGINS, left margin
    }
    [StructLayout(LayoutKind.Sequential)]struct ComboInfo{
        public int size;public Rectangle item,button;public int state;public IntPtr box,edit,list;
    }
}

// Only attach to this launcher's window handles. The OS still owns the scroll
// range, hit targets, capture, accessibility, keyboard, touch and page actions.
internal sealed class DarkScroll : NativeWindow {
    internal static readonly Color Track=Color.FromArgb(21,23,28);
    static readonly Color Thumb=Color.FromArgb(100,109,125),Hot=Color.FromArgb(151,159,174);
    internal static void DrawThumb(Graphics g,Rectangle bar,bool vertical,int start,int end,bool over,bool held){
        int size=vertical?bar.Width:bar.Height;
        int w=Math.Min(size-2,(over||held)?9:6);
        if(w<1||end<=start)return;
        float pad=(size-w)/2f;
        var r=vertical?new RectangleF(bar.X+pad,bar.Y+start,w,end-start):
                       new RectangleF(bar.X+start,bar.Y+pad,end-start,w);
        Theme.Surface(g,r,held?Theme.Accent:over?Hot:Thumb,Color.Transparent,w/2f);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect {
        internal int left,top,right,bottom;
        internal Rectangle Relative(Rect frame){
            return Rectangle.FromLTRB(left-frame.left,top-frame.top,right-frame.left,bottom-frame.top);
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Bar {
        internal int size;
        internal Rect bounds;
        internal int arrow,start,end,reserved;
        internal int state,first,up,thumb,down,last;
    }
    [DllImport("user32.dll")]static extern bool GetScrollBarInfo(IntPtr hwnd,int id,ref Bar info);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")]static extern IntPtr GetWindowDC(IntPtr hwnd);
    [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]static extern int SetWindowTheme(IntPtr hwnd,string app,string id);
    const int Vertical=0x200000,Horizontal=0x100000;
    static readonly int BarSize=Marshal.SizeOf(typeof(Bar));
    readonly bool popup;
    bool painting,over;
    DarkScroll(bool isPopup){popup=isPopup;}
    static void DarkBase(IntPtr h){
        if(h==IntPtr.Zero)return;
        // Native redraws during an OS drag loop also have a dark background.
        try{SetWindowTheme(h,"DarkMode_Explorer",null);}
        catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
    }
    void Bind(IntPtr h){
        if(h==Handle)return;
        if(Handle!=IntPtr.Zero)ReleaseHandle();
        if(h==IntPtr.Zero)return;
        DarkBase(h);
        AssignHandle(h);
    }
    internal static void Panel(ScrollableControl panel){
        Attach(panel);
    }
    internal static void Attach(Control control){
        var skin=new DarkScroll(false);
        control.HandleCreated+=(s,e)=>skin.Bind(control.Handle);
        if(control.IsHandleCreated)skin.Bind(control.Handle);
    }
    internal static void Drop(ComboBox box,int limit){
        var skin=new DarkScroll(true);
        // The list is a separate ComboLBox, recreated on style / DPI changes.
        box.HandleCreated+=(s,e)=>skin.Bind(ComboParts.Popup(box));
        if(box.DropDownStyle==ComboBoxStyle.DropDown)
            box.GotFocus+=(s,e)=>ComboParts.InsetEdit(box);
        box.DropDown+=(s,e)=>{
            skin.Bind(ComboParts.Popup(box));
            int row=Math.Max(1,box.ItemHeight);
            int count=Math.Max(1,Math.Min(box.Items.Count,(limit-2)/row));
            int height=count*row+2;
            if(box.DropDownHeight!=height)box.DropDownHeight=height;
        };
        if(box.IsHandleCreated)skin.Bind(ComboParts.Popup(box));
    }
    static Rectangle PaintBar(IntPtr h,Graphics g,Rect frame,bool vertical,Point pointer){
        var bar=new Bar{size=BarSize};
        if(!GetScrollBarInfo(h,vertical?-5:-6,ref bar)||(bar.state&0x8000)!=0)return Rectangle.Empty;
        Rectangle r=bar.bounds.Relative(frame);
        if(r.Width<=0||r.Height<=0||!frame.Relative(frame).Contains(r))return Rectangle.Empty;
        bool hot=r.Contains(pointer);
        int span=vertical?r.Height:r.Width;
        using(var brush=new SolidBrush(Track))g.FillRectangle(brush,r);
        DrawThumb(g,r,vertical,Math.Max(0,bar.start),Math.Min(span,bar.end),hot,(bar.thumb&8)!=0);
        if(hot&&bar.arrow>=8&&span>2*bar.arrow){
            using(var pen=new Pen(Theme.Muted,1.3f)){
                for(int dir=-1;dir<=1;dir+=2){
                    int d=dir<0?bar.arrow/2:span-bar.arrow/2;
                    var mid=new Point(r.X+(vertical?r.Width/2:d),r.Y+(vertical?d:r.Height/2));
                    int x=mid.X,y=mid.Y;
                    g.DrawLines(pen,vertical?
                        new[]{new Point(x-3,y-dir),new Point(x,y+2*dir),new Point(x+3,y-dir)}:
                        new[]{new Point(x-dir,y-3),new Point(x+2*dir,y),new Point(x-dir,y+3)});
                }
            }
        }
        return r;
    }
    void Draw(IntPtr printDc){
        IntPtr h=Handle;
        if(h==IntPtr.Zero||painting)return;
        int bars=GetWindowLong(h,-16)&(Vertical|Horizontal);
        if(bars==0&&!popup)return;
        Rect frame;
        if(!GetWindowRect(h,out frame)||frame.right<=frame.left||frame.bottom<=frame.top)return;
        var dc=printDc!=IntPtr.Zero?printDc:GetWindowDC(h);
        if(dc==IntPtr.Zero)return;
        painting=true;
        try{
            using(var g=Graphics.FromHdc(dc)){
                var pos=Cursor.Position;pos.Offset(-frame.left,-frame.top);
                Rectangle v=Rectangle.Empty,x=Rectangle.Empty;
                if((bars&Vertical)!=0)v=PaintBar(h,g,frame,true,pos);
                if((bars&Horizontal)!=0)x=PaintBar(h,g,frame,false,pos);
                if(!v.IsEmpty&&!x.IsEmpty)
                    using(var b=new SolidBrush(Track))g.FillRectangle(b,v.Left,x.Top,v.Width,x.Height);
                if(popup)using(var p=new Pen(Theme.Edge))g.DrawRectangle(p,0,0,frame.right-frame.left-1,frame.bottom-frame.top-1);
            }
        }finally{
            if(printDc==IntPtr.Zero)ReleaseDC(h,dc);
            painting=false;
        }
    }
    protected override void WndProc(ref Message m){
        base.WndProc(ref m);
        if(Handle==IntPtr.Zero||painting)return;
        switch(m.Msg){
            case 0x317: // WM_PRINT: only when the non-client frame was requested
                if((m.LParam.ToInt64()&2)!=0)Draw(m.WParam);
                return;
            case 0xA0: // WM_NCMOUSEMOVE
                bool hot=m.WParam==(IntPtr)6||m.WParam==(IntPtr)7;
                if(!over&&!hot)return;
                over=hot;break;
            case 0x2A2: case 0x200:
                if(!over)return;
                over=false;break;
            case 0x85: case 0x86: case 0x0F: case 0x47: case 0x31A:
            case 0x114: case 0x115: case 0x20A: case 0x20E:
            case 0xA1: case 0xA2: case 0x215:
                break;
            case 0x100: case 0x186: case 0x197:
                if(!popup)return;break;
            default:return;
        }
        Draw(IntPtr.Zero);
    }
}

