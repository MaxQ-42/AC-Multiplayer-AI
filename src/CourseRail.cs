using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// The native list keeps selection, accessibility and keyboard navigation.
// A fixed viewport clips its non-client scrollbar on all Windows themes.
internal sealed class CourseList:ListBox {
    internal CourseRail Rail;
    protected override void WndProc(ref Message m){
        base.WndProc(ref m);
        if(Rail==null||Rail.IsDisposed||!IsHandleCreated||Disposing)return;
        switch(m.Msg){
            case 0x0005: case 0x000F: case 0x0100: case 0x0115:
            case 0x0186: case 0x0197: case 0x020A: case 0x0113:
                Rail.Sync();break;
        }
    }
}

internal sealed class CourseRail:Control {
    internal readonly CourseList List;
    const int Pad=3;
    int top=-1,total=-1,page=-1,offset=-1,direction,aim;
    bool hot;
    readonly Timer repeat=new Timer();
    int MaxTop{get{return Math.Max(0,total-page);}}
    int ThumbHeight{get{return Math.Min(Height-Pad*2,Math.Max(28,(Height-Pad*2)*page/Math.Max(1,total)));}}
    int Travel{get{return Math.Max(1,Height-Pad*2-ThumbHeight);}}
    int ThumbY{get{return Pad+(int)Math.Round(Travel*(double)top/Math.Max(1,MaxTop));}}
    internal CourseRail(CourseList list){
        List=list;List.Rail=this;
        TabStop=false;AccessibleRole=AccessibleRole.ScrollBar;AccessibleName="赛道列表滚动条";
        BackColor=DarkScroll.Track;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque|ControlStyles.ResizeRedraw,true);
        repeat.Tick+=(o,e)=>{repeat.Interval=90;PageToward();};
    }
    internal void Sync(){
        if(IsDisposed||List.IsDisposed)return;
        int n=List.Items.Count,p=Math.Max(1,List.ClientSize.Height/Math.Max(1,List.ItemHeight));
        int first=n==0?0:Math.Max(0,Math.Min(List.TopIndex,Math.Max(0,n-p)));
        if(total==n&&page==p&&top==first)return;
        top=first;page=p;total=n;
        if(MaxTop==0){StopDrag();Cursor=Cursors.Default;}else Cursor=Cursors.Hand;
        Invalidate();
    }
    internal void Scroll(int amount){
        Sync();if(MaxTop==0)return;
        List.TopIndex=Math.Max(0,Math.Min(MaxTop,top+amount));Sync();
    }
    void PageToward(){
        if(direction==0||MaxTop==0||(direction>0?aim<ThumbY+ThumbHeight:aim>=ThumbY)){repeat.Stop();return;}
        Scroll(direction*page);
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(MaxTop==0?Theme.Card:BackColor);
        if(MaxTop==0)return;
        DarkScroll.DrawThumb(g,ClientRectangle,true,ThumbY,ThumbY+ThumbHeight,hot,offset>=0);
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);Sync();
        if(e.Button!=MouseButtons.Left||MaxTop==0)return;
        Capture=true;aim=e.Y;
        if(e.Y>=ThumbY&&e.Y<ThumbY+ThumbHeight)offset=e.Y-ThumbY;
        else{direction=e.Y<ThumbY?-1:1;PageToward();repeat.Interval=410;repeat.Start();}
        Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);aim=e.Y;
        if(offset<0||MaxTop==0)return;
        int pos=Math.Max(0,Math.Min(Travel,e.Y-Pad-offset));
        int next=(int)Math.Round(pos*(double)MaxTop/Travel);
        if(next!=top){List.TopIndex=next;Sync();}
    }
    void StopDrag(){repeat.Stop();offset=-1;direction=0;Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)StopDrag();}
    protected override void OnMouseUp(MouseEventArgs e){
        base.OnMouseUp(e);if(e.Button==MouseButtons.Left){StopDrag();Capture=false;}
    }
    protected override void Dispose(bool disposing){
        if(disposing){List.Rail=null;repeat.Dispose();}
        base.Dispose(disposing);
    }
#if QA
    internal void TestInput(){
        int chosen=List.SelectedIndex;
        Action<int> press=y=>OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,Width/2,y,0));
        Action<int> move=y=>OnMouseMove(new MouseEventArgs(MouseButtons.Left,0,Width/2,y,0));
        Action<int> release=y=>OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,Width/2,y,0));
        List.TopIndex=0;Sync();
        if(page<7||total<45||MaxTop!=total-page)throw new Exception("Unexpected layout count ("+total+"/"+page+"/"+MaxTop+")");
        press(Height-7);release(Height-7);
        if(List.TopIndex!=page)throw new Exception("Next page");
        press(3);release(3);
        if(List.TopIndex!=0)throw new Exception("Previous page");
        press(ThumbY+10);move(Height+300);release(Height+300);
        if(List.TopIndex!=MaxTop)throw new Exception("Drag to last layout");
        press(ThumbY+8);move(-100);release(-100);
        if(List.TopIndex!=0||List.SelectedIndex!=chosen)throw new Exception("Drag changed selection");
        var router=new WheelRouter();var msg=Message.Create(List.Handle,0x20a,(IntPtr)(-120<<16),IntPtr.Zero);
        WheelRouter.TestHit=Handle;
        try{router.PreFilterMessage(ref msg);}finally{WheelRouter.TestHit=IntPtr.Zero;}
        if(List.SelectedIndex!=chosen||(SystemInformation.MouseWheelScrollLines!=0&&List.TopIndex==0))throw new Exception("Wheel over scrollbar");
        List.TopIndex=0;Sync();
    }
#endif
}


