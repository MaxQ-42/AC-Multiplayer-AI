using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

internal sealed class RollPlan {
    internal int Mode,Entry,Cruise,Pack,Line,Signal;
    internal static readonly string[] Keys={"RollEntry","Pace","RollPack","RollLine","RollSignal"};
    internal static bool Daytona(RaceSettings r){return r.trackKey=="rt_daytona-layout_imsa_2026";}
    internal static bool Banking(RaceSettings r){return r["Straight"]==2&&r.aiCount>0&&Daytona(r);}
    internal static bool Different(RaceSettings a,RaceSettings b){
        return a["RollMode"]!=b["RollMode"]||a["RollCustom"]!=b["RollCustom"]||Keys.Any(k=>a[k]!=b[k]);
    }
    internal static int ModeOf(RaceSettings r,int requested){
        if(requested!=0)return requested;
        return Daytona(r)||r.hostModel!=null&&r.hostModel.StartsWith("yzd_oreca_07_")?1:2;
    }
    internal static int[] Defaults(RaceSettings r,int mode){
        if(mode==3)return new[]{110,Math.Min(160,r["Pace"]),80,165,0};
        return mode==1?new[]{140,185,110,190,180}:new[]{125,165,95,165,125};
    }
    internal static RollPlan Get(RaceSettings r){
        int m=ModeOf(r,r["RollMode"]);
        var v=r["RollCustom"]==1&&m!=3?Keys.Select(k=>r[k]).ToArray():Defaults(r,m);
        return new RollPlan{Mode=m,Entry=v[0],Cruise=v[1],Pack=v[2],Line=Math.Max(v[2],v[3]),Signal=v[4]};
    }
    internal string Name {get{return Mode==1?"IMSA":Mode==2?"WEC":"旧版";}}
    internal string Short {
        get{return Mode==3?Cruise+" → "+Math.Min(80,Cruise)+" km/h  ·  过线放行":
            Entry+" → "+Cruise+" → "+Pack+" → "+Line+" km/h";}
    }
}
partial class Dashboard {
    Label rollTitle,rollValue;
    DarkCheck inLapSwitch;
    void BuildRollCard(Panel cardPanel,Label title){
        rollTitle=title;title.Width=181;
        inLapSwitch=Put(cardPanel,new DarkCheck{Text="赛后回场",Font=Face(9.3f,true),ForeColor=text,Cursor=Cursors.Hand},202,4,112,25);
        inLapSwitch.CheckedChanged+=(o,e)=>{
            if(busy||settings==null||settings.inLap==inLapSwitch.Checked)return;
            settings.inLap=inLapSwitch.Checked;Edited();
        };
        tooltip.SetToolTip(inLapSwitch,"回场圈与暖胎圈独立。AI 按各自完赛时间减速，沿可用进站路线返回车位。使用房主 CSP 的回场限速和时限。缺路线时尝试直接回位，真人自行驾驶。下次开房生效。");
        rollValue=Theme.LabelAt(cardPanel,"",18,28,294,38,10.2f,true,Theme.Text);
        var button=Theme.Btn(cardPanel,"分段设置",324,16,128,44,()=>{
            using(var dialog=new RollSetup(settings)){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                dialog.Apply(settings);Edited();
            }
        },false);
        button.BringToFront();
        tooltip.SetToolTip(button,"可改驶出、巡航、收队、冲线速度和绿旗位置。需开启左侧暖胎圈后重新开房。");
    }
    void UpdateRollCaption(){
        if(rollValue==null||settings==null)return;
        var p=RollPlan.Get(settings);
        inLapSwitch.Checked=settings.inLap;
        inLapSwitch.Enabled=!settings.Course.Special;
        rollTitle.Text=(settings["Rolling"]>=2?"短暖胎":"暖胎分段")+" · "+p.Name+(settings["RollCustom"]==1?" 自定":"");
        rollValue.Text=p.Short;
        rollValue.ForeColor=settings["Rolling"]!=0?Theme.Text:Theme.Dim;
    }
    internal sealed class RollSetup:Form {
        readonly RaceSettings r;
        readonly ComboBox mode;
        readonly Label hint,summary,flags;
        readonly Meter[] sliders=new Meter[5];
        readonly NumericUpDown[] inputs=new NumericUpDown[5];
        readonly string[] names={"驶出与内场","高速巡航","收拢编队","加速过线","绿旗距线"};
        bool updating,custom;
        public RollSetup(RaceSettings cfg){
            r=cfg;SuspendLayout();
            LocalAppearance.Window(this,"暖胎圈分段设置",new Size(724,542));
            AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;
            Theme.Add(this,new Panel{BackColor=Theme.Accent},24,21,4,24);
            Theme.LabelAt(this,"暖胎圈分段设置",37,12,270,40,15,true,Theme.Text);
            var origin=Theme.LabelAt(this,"房主控制   /   重新开房生效",310,15,390,32,9.6f,false,Theme.Dim);
            origin.TextAlign=ContentAlignment.MiddleRight;
            if(r["Rolling"]>=2){
                origin.Text="正在读取当前赛道计时门…";
                Shown+=async (sender,args)=>{
                    var course=r.Course;int option=r["Rolling"];
                    try{
                        var gate=await System.Threading.Tasks.Task.Run(()=>TrackGrid.StartSector(course,option));
                        if(!IsDisposed)origin.Text=gate.Description;
                    }catch(Exception ex){
                        if(!IsDisposed){origin.ForeColor=Theme.Accent;origin.Text="无法从这里发车 · "+ex.Message;}
                    }
                };
            }
            mode=Theme.Drop(this,new[]{"自动选择  ·  "+(RollPlan.ModeOf(r,0)==1?"IMSA":"WEC"),"IMSA  ·  戴通纳 LMP2","WEC  ·  LMGT3","旧版  ·  过线放行"},24,64,267);
            hint=Theme.LabelAt(this,"",304,60,396,39,9.4f,false,Theme.Dim);
            var panel=Theme.PanelAt(this,24,110,676,265);
            for(int i=0;i<inputs.Length;i++){
                int index=i,y=7+i*51;
                var f=RaceSettings.schema.First(o=>o.key==RollPlan.Keys[index]);
                Theme.LabelAt(panel,(i+1).ToString("00"),15,y,32,43,9,true,Theme.Hot);
                Theme.LabelAt(panel,names[i],51,y,116,43,10,true,Theme.Text);
                var b=sliders[i]=Theme.Add(panel,new Meter{Minimum=f.min,Maximum=f.max,BackColor=Theme.Card,AccessibleName=names[i]},166,y+5,335,34);
                var n=inputs[i]=Num(panel,512,y+8,83,f.min,f.max);
                n.AccessibleName=names[i];
                Theme.LabelAt(panel,f.unit,606,y,60,43,9,false,Theme.Dim);
                b.ValueChanged+=(o,e)=>{if(!updating)n.Value=b.Value;};
                n.ValueChanged+=(o,e)=>{
                    if(updating)return;
                    updating=true;
                    b.Value=(int)n.Value;
                    if(index==2&&inputs[3].Value<n.Value){inputs[3].Value=n.Value;sliders[3].Value=(int)n.Value;}
                    if(index==3&&inputs[2].Value>n.Value){inputs[2].Value=n.Value;sliders[2].Value=(int)n.Value;}
                    custom=true;updating=false;RefreshPlan();
                };
                if(i!=4)Theme.Line(panel,18,y+47,640);
            }
            summary=Theme.LabelAt(this,"",25,380,675,31,11,true,Theme.Text);
            flags=Theme.LabelAt(this,"",25,411,676,48,9.4f,false,Theme.Dim);
            Theme.Line(this,24,466,676);
            Theme.Btn(this,"恢复推荐值",24,482,126,40,()=>LoadPlan(false),false);
            CancelButton=Theme.Btn(this,"取消",406,482,116,40,()=>{DialogResult=DialogResult.Cancel;},false);
            AcceptButton=Theme.Btn(this,"应用设置",534,482,166,40,()=>{ValidateChildren();DialogResult=DialogResult.OK;},true);
            mode.SelectedIndex=r["RollMode"];
            mode.SelectedIndexChanged+=(o,e)=>LoadPlan(false);
            LoadPlan(r["RollCustom"]==1);
            ResumeLayout(false);
        }
        internal void LoadPlan(bool saved){
            updating=true;
            int m=RollPlan.ModeOf(r,mode.SelectedIndex);
            int[] vals=saved?RollPlan.Keys.Select(k=>r[k]).ToArray():RollPlan.Defaults(r,m);
            if(m==3){
                vals[1]=Math.Min(160,vals[1]);vals[0]=vals[1];vals[2]=Math.Min(vals[1],80);vals[4]=0;
            }
            for(int i=0;i<5;i++){
                bool enable=m!=3||i==1;
                inputs[i].Enabled=sliders[i].Enabled=enable;
                if(i==1){inputs[i].Maximum=sliders[i].Maximum=m==3?160:210;}
                inputs[i].Value=sliders[i].Value=vals[i];
            }
            custom=saved;updating=false;RefreshPlan();
        }
        int V(int index){return (int)inputs[index].Value;}
        void RefreshPlan(){
            int m=RollPlan.ModeOf(r,mode.SelectedIndex);
            int meters=m==3?0:Math.Min(V(4),(int)(r.Course.Meters*.055));
            double run=Math.Min(215,Math.Max(0,Math.Min(420,r.Course.Meters*.095)-meters));
            int approach=(int)Math.Round(Math.Min(Math.Min(V(3),V(2)+40),Math.Sqrt(V(2)*V(2)+2*1.95*12.96*run)));
            hint.Text=m==1?"IMSA · 绿旗前逐步提速至约 "+approach+" km/h，过线目标 "+V(3)+"。":m==2?"WEC · 编队保持 "+V(2)+" km/h，亮绿灯后加速。":"沿用单段巡航，起点线放行。";
            summary.Text=m==3?"巡航 "+V(1)+" km/h   →   编队 "+Math.Min(80,V(1))+" km/h   →   过线放行":
                (custom?"自定义":"推荐")+"    "+V(0)+"  →  "+V(1)+"  →  "+V(2)+"  →  "+V(3)+" km/h       "+(meters>0?"距起点线 "+meters+" 米亮绿灯":"过线放行");
            flags.Text=(RollPlan.Daytona(r)&&m!=3?"戴通纳内场和减速弯会自动收速。":"速度为目标值，AI 仍按弯道与车距减速。")+
                "绿旗后保持顺位，过线再超车。\n"+(r["Rolling"]==0?"当前为静止发车。请在比赛流程左侧开启暖胎圈。":
                r["Rolling"]>=2?"同列 14 米，左右错开 7 米。短暖胎不加圈，定位失败改为静止发车。":m==3||meters==0?"过线后解除速度限制。":"发车区随短赛道缩短。暖胎圈额外 1 圈，房主按 Ctrl + Shift + F8 可提前放行。");
        }
        internal void Apply(RaceSettings dest){
            dest["RollMode"]=mode.SelectedIndex;dest["RollCustom"]=custom?1:0;
            for(int i=0;i<5;i++)dest[RollPlan.Keys[i]]=V(i);
        }
    }
}
