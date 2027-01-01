using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal class SmoothPanel:Panel {
    public SmoothPanel(){DoubleBuffered=true;SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
}
internal sealed class Viewport:SmoothPanel {
    public Viewport(){AutoScroll=true;DarkScroll.Panel(this);}
    protected override Point ScrollToControl(Control c){
        // Moving focus between tabs must not reposition the settings surface.
        return DisplayRectangle.Location;
    }
}
// Only the viewport or list beneath the pointer can consume wheel movement.
// Focus in a numeric editor or a collapsed drop-down never means "change the value".
internal sealed class WheelRouter:IMessageFilter{
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp);
#if QA
    public static IntPtr TestHit;
#endif
    IntPtr last;int carry;bool horizontal;
    int Lines(IntPtr h,int delta,bool horiz){
        if(last!=h||horizontal!=horiz){last=h;horizontal=horiz;carry=0;}
        int lines=SystemInformation.MouseWheelScrollLines;
        carry+=delta*(lines<0?8:lines);
        int n=carry/120;carry-=120*n;return n;
    }
    public bool PreFilterMessage(ref Message m){
        if(m.Msg!=0x20a&&m.Msg!=0x20e)return false;
        Control target=Control.FromChildHandle(m.HWnd);
        if(target==null||target.FindForm()==null)return false;
        int delta=unchecked((short)(m.WParam.ToInt64()>>16));
        bool horiz=m.Msg==0x20e;
        long raw=m.LParam.ToInt64();
        var hit=WindowFromPoint(new Point(unchecked((short)raw),unchecked((short)(raw>>16))));
#if QA
        if(TestHit!=IntPtr.Zero)hit=TestHit;
#endif
        for(Control c=target;c!=null;c=c.Parent){
            ComboBox drop=c as ComboBox;
            if(drop!=null&&drop.DroppedDown){
                if(!horiz&&hit!=IntPtr.Zero&&hit==ComboParts.Popup(drop)){
                    int n=Lines(hit,delta,false);
                    for(int i=0;i<Math.Min(48,Math.Abs(n));i++)
                        SendMessage(hit,0x115,(IntPtr)(n>0?0:1),IntPtr.Zero);
                }
                return true;
            }
        }
        var under=Control.FromChildHandle(hit);
        if(under==null||under.FindForm()!=target.FindForm())return true;
        for(var c=under;c!=null;c=c.Parent){
            var opp=c as OpponentList;
            if(opp!=null&&opp.CanScroll){
                if(!horiz)opp.ScrollLines(Lines(opp.Handle,delta,false));
                return true;
            }
            var rail=c as CourseRail;
            if(rail!=null){
                if(!horiz)rail.Scroll(-Lines(rail.List.Handle,delta,false));
                return true;
            }
            var list=c as ListBox;
            if(list!=null){
                if(!horiz&&list.Items.Count>0)list.TopIndex=Math.Max(0,Math.Min(list.Items.Count-1,list.TopIndex-Lines(list.Handle,delta,false)));
                return true;
            }
            if(c is TextBoxBase&&((TextBoxBase)c).Multiline||c is ListView||c is DataGridView){
                if(!horiz)SendMessage(c.Handle,m.Msg,m.WParam,m.LParam);
                return true;
            }
            var scope=c as ScrollableControl;
            if(scope==null||!scope.AutoScroll)continue;
            bool x=horiz||(Control.ModifierKeys&Keys.Shift)!=0;
            if(!(x?scope.HorizontalScroll.Visible:scope.VerticalScroll.Visible))continue;
            Point p=scope.AutoScrollPosition;
            int step=Lines(scope.Handle,horiz?-delta:delta,x)*18;
            scope.AutoScrollPosition=new Point(Math.Max(0,-p.X-(x?step:0)),Math.Max(0,-p.Y-(x?0:step)));
            return true;
        }
        return true;
    }
}




