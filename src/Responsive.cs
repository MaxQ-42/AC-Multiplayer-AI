using System;
using System.IO;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.Runtime.InteropServices;

partial class Dashboard {
    // Records always refer to the original design surface. Never re-scale a previous result.
    sealed class Design {
        public Rectangle Box; public Font Font; public int Row; public bool Rounded;
        public string Text,Symbol;public int Page=-1;public double FontScale=1;
        public Design(Control c){
            Box=c.Bounds;Font=c.Font;Rounded=c.Region!=null;Text=c.Text;
            var b=c as DarkButton;if(b!=null)Symbol=b.Symbol;
            var combo=c as ComboBox;if(combo!=null)Row=combo.ItemHeight;
        }
    }
    readonly Dictionary<Control,Design> design=new Dictionary<Control,Design>();
    Viewport workPane;
    SmoothPanel actions;
    DarkButton maximize;
    bool arranged,inLayout,smallTabs;
    Size savedSize;
    int savedZoom;
    string WindowFile{get{return Path.Combine(AppFiles.Root,"window-53.txt");}}
    const int Frame=5;
    const int WS_THICKFRAME=0x40000,WS_MAXIMIZEBOX=0x10000;
    protected override CreateParams CreateParams {
        get {var p=base.CreateParams; p.Style|=WS_THICKFRAME|WS_MAXIMIZEBOX;return p;}
    }
    [StructLayout(LayoutKind.Sequential)]struct Limits {
        public Point reserved,maxSize,maxPosition,minTrack,maxTrack;
    }
    bool FrameMessage(ref Message m){
        if(HandleChrome(ref m))return true;
        if(m.Msg==0x83){m.Result=IntPtr.Zero;return true;} // entire window is client area
        if(m.Msg==0x24&&m.LParam!=IntPtr.Zero){
            base.WndProc(ref m);
            var monitor=Screen.FromHandle(m.HWnd);
            var a=monitor.WorkingArea;
            var v=(Limits)Marshal.PtrToStructure(m.LParam,typeof(Limits));
            v.maxSize=new Point(a.Width,a.Height);
            v.maxPosition=new Point(a.Left-monitor.Bounds.Left,a.Top-monitor.Bounds.Top);
            v.minTrack=new Point(Math.Min(a.Width,full?890:790),Math.Min(a.Height,full?540:485));
            v.maxTrack=new Point(Math.Max(a.Width,v.maxTrack.X),Math.Max(a.Height,v.maxTrack.Y));
            Marshal.StructureToPtr(v,m.LParam,false);return true;
        }
        if(m.Msg==0x84){
            long xy=m.LParam.ToInt64();
            Point pt=PointToClient(new Point(unchecked((short)xy),unchecked((short)(xy>>16))));
            bool l=pt.X<Frame,r=pt.X>=ClientSize.Width-Frame,t=pt.Y<Frame,b=pt.Y>=ClientSize.Height-Frame;
            if(WindowState==FormWindowState.Normal&&(l||r||t||b)){
                if(t||b){l=pt.X<16;r=pt.X>=ClientSize.Width-16;}
                else{t=pt.Y<16;b=pt.Y>=ClientSize.Height-16;}
                m.Result=(IntPtr)(t?(l?13:r?14:12):b?(l?16:r?17:15):l?10:11);
            }else m.Result=(IntPtr)1;
            return true;
        }
        if(m.Msg==0xA3&&m.WParam.ToInt32()==2&&arranged){ToggleZoom();return true;}
        return false;
    }
    void ToggleZoom(){
        WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;
        Arrange();
    }
    void Record(Control c){
        if(design.ContainsKey(c))return;
        design[c]=new Design(c);
        if(c is Stepper||!(c is Panel||c is Race))return;
        foreach(Control child in c.Controls)Record(child);
    }
    void Mount(Race r){
        Put(panels[7],r,0,0,844,414);
        r.BackgroundMode=background;
        Record(r);r.BringToFront();pageStamp[7]=-1;Arrange();
        r.Disposed+=(o,e)=>{foreach(var k in design.Keys.Where(c=>c.IsDisposed||c==r).ToArray())design.Remove(k);};
    }
    void InitializeSurface(Size area){
        workPane=new Viewport{BackColor=ink};actions=new SmoothPanel{BackColor=ink};
        foreach(var c in Controls.Cast<Control>().Reverse().ToArray()){
            if(c==titleBar)continue;
            Record(c);design[c].Page=Array.IndexOf(panels,c);
            if(c!=rail)c.Parent=c.Top>=(full?690:506)?(Panel)actions:workPane;
        }
        Controls.Add(workPane);Controls.Add(actions);actions.BringToFront();
        StartPosition=FormStartPosition.Manual;
        var wanted=full?new Size(1202,788):new Size(888,600);
        if(!preview){
            ProfileSync.SyncWindowFile(WindowFile);
            try{
                var fields=File.ReadAllText(WindowFile).Split(',');
                int w=int.Parse(fields[0]),h=int.Parse(fields[1]);
                if(w>=(full?890:790)&&h>=(full?540:485)){wanted=new Size(w,h);savedZoom=fields[2]=="1"?1:0;}
            }catch{}
            FormClosed+=(o,e)=>{
                try{
                    if(savedSize.Width>0){
                        File.WriteAllText(WindowFile,savedSize.Width+","+savedSize.Height+","+savedZoom);
                        ProfileSync.MirrorWindowFile(WindowFile);
                    }
                }catch{}
            };
        }
        arranged=true;
        FitArea(new Size(Math.Min(area.Width,wanted.Width),Math.Min(area.Height,wanted.Height)));
        Load+=(o,e)=>{Size=desiredSize;Arrange();};
        if(savedZoom==1&&!preview)Shown+=(o,e)=>{WindowState=FormWindowState.Maximized;};
    }
    Size desiredSize;
    void FitArea(Size area){desiredSize=area;Size=area;Arrange();}
    static int ScaleAt(int x,double factor){return (int)Math.Round(x*factor);}
    void RenderBox(Control c,Rectangle r,double sx,double sy,double sf){
        Design orig=design[c];
        if(c is Stepper){c.Bounds=r;return;}
        bool nested=c is Panel||c is Race;
        if(nested)c.SuspendLayout();
        try{
            if(orig.FontScale!=sf&&(c is Label||c is ComboBox||c is Button||c is CheckBox||c is NumericUpDown||c is OpponentList||c is OpponentHeader)){
                orig.FontScale=sf;
                float sz=orig.Font.Size* (float)sf;
                Font face=sf==1?orig.Font:orig.Font.Name=="Bahnschrift"?Theme.Display(sz,orig.Font.Bold):orig.Font.Name=="Segoe MDL2 Assets"?Theme.Icons(sz):Theme.Face(sz,orig.Font.Bold);
                if(c.Font!=face)c.Font=face;
            }
            var box=c as ComboBox;
            if(box!=null){
                int item=ScaleAt(orig.Row,sf);
                if(item!=box.ItemHeight)box.ItemHeight=item;
            }
            if(box!=null||c is NumericUpDown){r.Y+=Math.Max(0,(r.Height-c.Height)/2);r.Height=c.Height;}
            bool reshape=c.Size!=r.Size&&orig.Rounded;
            if(c.Bounds!=r)c.Bounds=r;
            if(reshape){
                var old=c.Region;
                using(var path=Theme.Round(new Rectangle(0,0,c.Width,c.Height),8))c.Region=new Region(path);
                if(old!=null)old.Dispose();
            }
            if(!nested)return;
            foreach(Control child in c.Controls){
                if(child is Race){
                    double rx=c.Width/844.0,ry=c.Height/414.0;
                    RenderBox(child,c.ClientRectangle,rx,ry,sf);continue;
                }
                if(!design.ContainsKey(child))Record(child);
                var d=design[child].Box;
                RenderBox(child,Map(d,sx,sy,0,0),sx,sy,sf);
            }
        }finally{if(nested)c.ResumeLayout(false);}
    }
    static Rectangle Map(Rectangle d,double sx,double sy,int x,int y){
        int l=ScaleAt(d.X,sx),t=ScaleAt(d.Y,sy);
        return new Rectangle(x+l,y+t,Math.Max(1,ScaleAt(d.Right,sx)-l),d.Height==1?1:Math.Max(1,ScaleAt(d.Bottom,sy)-t));
    }
    static int RailWidth(int width){
        // Keep the same targets even on the smallest supported display.
        return width<1010?98:width<1140?136:width<1370?172:width<1950?186:220;
    }
    void ArrangeRail(int w,int top,int height,bool tabs,int sideWidth){
        rail.SuspendLayout();
        try{
            rail.Bounds=railBounds;
            bool narrow=sideWidth<151,flat=height<636;
            int pad=narrow?4:10;
            int row=Math.Min(55,(height-(flat?22:159))/10);
            foreach(Control c in rail.Controls)if(!(c is Button)){
                var d=design[c].Box;
                if(c==hotkey){
                    c.Visible=!flat&&!narrow;
                    c.SetBounds(1,height-35,sideWidth-2,22);continue;
                }
                if(d.Height==1){
                    c.Visible=!flat;
                    c.SetBounds(pad+7,d.Top<350?43+4*row:84+7*row,sideWidth-14-2*pad,1);continue;
                }
                c.Visible=!flat;
                c.Font=Face(narrow?8.5f:9,false);
                int y=d.Y<200?7:d.Y<400?52+4*row:93+7*row;
                c.SetBounds(pad+8,y,sideWidth-pad-8,25);
            }
            int i=0;
            foreach(int j in new[]{6,3,0,1,2,4,5,7,8}){
                var btn=(DarkButton)nav[j];
                btn.Nav=true;
                btn.Symbol=design[btn].Symbol;
                btn.Font=Face(sideWidth<110?9f:narrow?9.6f:sideWidth>=210?11.2f:10.2f,btn.Selected);
                btn.Text=narrow?shortTitles[j]:heads[j];
                int start=flat?9:i<4?36:i<7?77:118;
                btn.SetBounds(pad,start+i*row,sideWidth-2*pad,row-3);
                i++;
            }
            var retry=(DarkButton)restart;
            retry.Font=Face(narrow?8.8f:9.5f,true);retry.Symbol=narrow?"":design[retry].Symbol;
            retry.SetBounds(pad,height-(flat||narrow?row+5:row+32),sideWidth-pad*2,Math.Min(42,row-3));
            smallTabs=false;
        }finally{rail.ResumeLayout(false);}
    }
    static readonly string[] shortTitles={"AI 对手","逐车设置","天气时间","比赛流程","赛道损耗","驾驶辅助","车辆顺位","联机状态","设置分享"};
    readonly int[] pageStamp=new int[9];
    int revision;
    double lastSX,lastSY,lastSF;
    Rectangle pageBox;
    void PositionPage(int index){
        if(!arranged||revision==0||panels[index]==null)return;
        var p=panels[index];
        Rectangle r=pageBox;
        r.Offset(0,workPane.AutoScrollPosition.Y);
        if(pageStamp[index]==revision){
            if(p.Bounds!=r)p.Bounds=r;
            return;
        }
        RenderBox(p,r,lastSX,lastSY,lastSF);
        pageStamp[index]=revision;
    }
    Rectangle railBounds;
    void Arrange(){
        if(!arranged||inLayout||WindowState==FormWindowState.Minimized||ClientSize.Width<200||ClientSize.Height<200)return;
        inLayout=true;SuspendLayout();workPane.SuspendLayout();actions.SuspendLayout();
        try{
            if(WindowState==FormWindowState.Normal){savedSize=Size;if(Visible)savedZoom=0;}
            else if(WindowState==FormWindowState.Maximized)savedZoom=1;
            bool zoom=WindowState==FormWindowState.Maximized;
            maximize.Text=zoom?"\uE923":"\uE922";maximize.AccessibleName=zoom?"还原":"最大化";
            int w=ClientSize.Width-2*Frame,h=ClientSize.Height-2*Frame;
            bool tabs=false,shorter=h<(full?768:580);
            titleBar.SetBounds(Frame,Frame,w,shorter?50:56);
            foreach(Control c in titleBar.Controls){
                if(c.Height==1){c.Width=w;c.Top=titleBar.Height-1;}
                else if(c is PictureBox||c is LogoMark)c.Top=(titleBar.Height-c.Height)/2;
            }
            int top=titleBar.Bottom;
            int left=full?RailWidth(w):0;
            int span=Math.Min(w,(full?2380:1810)+left);
            int gutter=(w-span)/2;
            if(full){
                var rb=new Rectangle(Frame+gutter,top,tabs?span:left,tabs?44:h-titleBar.Height);
                if(railBounds!=rb||smallTabs!=tabs){
                    railBounds=rb;ArrangeRail(span,top,h-titleBar.Height,tabs,left);
                }
            }

            int foot=full?(shorter?74:86):92;
            int available=h+Frame-top-foot;
            int used=span-left;
            workPane.SetBounds(Frame+gutter+left,top,used,available);
            actions.SetBounds(Frame+gutter+left,top+available,used,foot);
            int contentHeight=full?(shorter?594:622):434;
            int pad=full?(w<1140?10:18):14;
            int scrollbar=available<contentHeight?SystemInformation.VerticalScrollBarWidth:0;
            int original=full?956:844;
            int inner=Math.Max(1,Math.Min(used-2*pad-scrollbar,ScaleAt(original,full?2.45:2.1)));
            int mid=(used-inner-scrollbar)/2;
            double sx=inner/(double)original;
            double sy=Math.Max(1,Math.Min(Math.Min(1.8,sx+.16),available/(double)contentHeight));
            double sf=sx<.89?.92:Math.Max(1,Math.Min(1.35,Math.Floor(Math.Min(sx,sy)*10+.001)/10));
            int off=full?221:22;
            int topGap=Math.Max(0,(available-ScaleAt(contentHeight,sy))/2);
            Point scroll=workPane.AutoScrollPosition;
            int scrollY=Math.Min(-scroll.Y,Math.Max(0,contentHeight-available));
            foreach(Control c in workPane.Controls){
                var originalDesign=design[c];
                int page=originalDesign.Page;
                if(page>=0&&page!=(full?pg:7))continue;
                var d=originalDesign.Box;
                d.X-=off;
                if(!full)d.Y-=73;
                else if(shorter){
                    if(d.Y>=658){d.Y=568;d.Height=22;}
                    else if(d.Y>=236)d.Y-=86;
                    else if(d.Y>=186){d.Y-=78;if(c==head)d.Height=36;}
                    else d.Y-=70;
                }else d.Y-=66;
                if(page>=0){
                    var next=Map(d,sx,sy,mid,topGap);
                    if(next!=pageBox||sx!=lastSX||sy!=lastSY||sf!=lastSF){
                        pageBox=next;lastSX=sx;lastSY=sy;lastSF=sf;revision++;
                    }
                    PositionPage(page);
                }else RenderBox(c,Map(d,sx,sy,mid,topGap+scroll.Y),sx,sy,sf);
            }
            var min=new Size(0,ScaleAt(contentHeight,sy));
            if(workPane.AutoScrollMinSize!=min)workPane.AutoScrollMinSize=min;
            foreach(Control c in actions.Controls){
                var d=design[c].Box;d.X-=off;
                if(full){
                    if(c==live){d.Y=shorter?48:58;d.Height=24;}
                    else if(d.Height==1)d.Y=0;
                    else if(shorter){d.Y=6;d.Height=38;}
                    else d.Y-=690;
                }else d.Y-=506;
                RenderBox(c,Map(d,sx,1,mid,0),sx,1,Math.Min(sf,1.15));
            }
            workPane.ResumeLayout(true);
            if(-workPane.AutoScrollPosition.Y!=scrollY)workPane.AutoScrollPosition=new Point(0,scrollY);
        }finally{workPane.ResumeLayout(false);actions.ResumeLayout(false);ResumeLayout(false);inLayout=false;}
    }
}




