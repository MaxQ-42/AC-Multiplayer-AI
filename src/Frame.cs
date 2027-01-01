using System;
using System.Windows.Forms;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Diagnostics;

partial class Dashboard {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr DefWindowProc(IntPtr w,int msg,IntPtr wp,IntPtr lp);
    bool borderSuppressed;
    void ApplyFrame(){
        if(!IsHandleCreated||IsDisposed)return;
        try{
            int on=1,none=unchecked((int)0xfffffffe);
            if(DwmSetWindowAttribute(Handle,20,ref on,4)!=0)DwmSetWindowAttribute(Handle,19,ref on,4);
            borderSuppressed=DwmSetWindowAttribute(Handle,34,ref none,4)==0;
            if(!borderSuppressed){
                int disabled=1;
                borderSuppressed=DwmSetWindowAttribute(Handle,2,ref disabled,4)==0;
            }
        }catch(EntryPointNotFoundException){}catch(DllNotFoundException){}
    }
    bool HandleChrome(ref Message m){
        switch(m.Msg){
            case 0x85: case 0xae: case 0xaf:
                if(WindowState==FormWindowState.Minimized)return false;
                m.Result=IntPtr.Zero;return true;
            case 0x86:
                if(WindowState==FormWindowState.Minimized)return false;
                m.Result=DefWindowProc(m.HWnd,m.Msg,m.WParam,new IntPtr(-1));return true;
            case 0x31e: case 0x31a:
                base.WndProc(ref m);ApplyFrame();return true;
        }
        return false;
    }
    bool background,trimmed;
    void SetBackground(bool value){
        background=value;
        if(race!=null)race.BackgroundMode=value;
        if(value)ReleaseArtwork();
        else if(trimmed){trimmed=false;Invalidate(true);}
    }
    void ReleaseArtwork(){
        if(trimmed||!arranged||Disposing||IsDisposed)return;
        if(WindowState!=FormWindowState.Minimized&&!(background&&race!=null&&race.GameRunning))return;
        trimmed=true;Theme.TrimPreviews(this);
    }
    void LinkStatus(Race r){
        if(IsDisposed||Disposing||race!=r)return;
        ReleaseArtwork();
        SyncStatus();
    }
    readonly System.Windows.Forms.Timer resizeTick=new System.Windows.Forms.Timer{Interval=132};
    long lastDrag;
    bool dragLoop;
    void StartEvents(){
        HandleCreated+=(o,e)=>ApplyFrame();
        Activated+=(o,e)=>SetBackground(false);
        Deactivate+=(o,e)=>SetBackground(true);
        resizeTick.Tick+=(o,e)=>{if((Stopwatch.GetTimestamp()-lastDrag)*1000>=Stopwatch.Frequency*175)SettleDrag();};
        Disposed+=(o,e)=>resizeTick.Dispose();
    }
    void FrameNow(){
        if(!arranged||IsDisposed||Disposing||WindowState==FormWindowState.Minimized)return;

        Arrange();
    }
    protected override void OnResizeBegin(EventArgs e){
        base.OnResizeBegin(e);dragLoop=true;
    }
    protected override void OnResizeEnd(EventArgs e){
        dragLoop=false;
        if(!IsDisposed&&!Disposing)SettleDrag();
        base.OnResizeEnd(e);
    }
    protected override void OnResize(EventArgs e){
        base.OnResize(e);
        if(!arranged||Disposing||IsDisposed||inLayout||captureBusy)return;
        if(WindowState==FormWindowState.Minimized){SettleDrag();SetBackground(true);return;}
        if(!dragLoop||WindowState!=FormWindowState.Normal){
            if(ContainsFocus&&background)SetBackground(false);
            if(Theme.Resizing)SettleDrag();else FrameNow();
            return;
        }
        lastDrag=Stopwatch.GetTimestamp();Theme.Resizing=true;
        if(!resizeTick.Enabled)resizeTick.Start();
        if(!TryDrag())FrameNow();
        lastDrag=Stopwatch.GetTimestamp();
    }
}

