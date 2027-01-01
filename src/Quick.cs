using System;
using System.Drawing;
using System.Windows.Forms;

partial class Dashboard{
    DarkButton summary,timeLabel,weather,presetMenu;
    ToolStripDropDown quickPanel;
    Control lastPopupAnchor;
    int lastPopupClosedTick;
    bool closedOnAnchor;
    void CloseQuick(){
        var p=quickPanel;quickPanel=null;
        if(p!=null&&!p.IsDisposed){p.Close();p.Dispose();}
    }
    void Popup(Control anchor,int width,int height,Action<Panel> build,bool above=false){
        CommitInputs();
        if(quickPanel!=null&&lastPopupAnchor==anchor){CloseQuick();lastPopupAnchor=null;closedOnAnchor=false;return;}
        if(!preview&&closedOnAnchor&&lastPopupAnchor==anchor&&unchecked(Environment.TickCount-lastPopupClosedTick)<1200){
            lastPopupAnchor=null;closedOnAnchor=false;return;
        }
        CloseQuick();
        lastPopupAnchor=anchor;closedOnAnchor=false;
        var pop=quickPanel=new ToolStripDropDown{AutoClose=true,AutoSize=false,DropShadowEnabled=true,
            Padding=Padding.Empty,Margin=Padding.Empty,BackColor=Theme.Edge,Size=new Size(width+2,height+2)};
        var box=new SmoothPanel{BackColor=card,Size=new Size(width,height)};
        var part=new ToolStripControlHost(box){AutoSize=false,Margin=new Padding(1),Padding=Padding.Empty,Size=box.Size};
        pop.Renderer=new ToolStripProfessionalRenderer(new MenuStyle()){RoundedEdges=false};pop.Items.Add(part);build(box);
        pop.Closed+=(o,e)=>{
            lastPopupClosedTick=Environment.TickCount;
            try{closedOnAnchor=anchor!=null&&!anchor.IsDisposed&&anchor.RectangleToScreen(anchor.ClientRectangle).Contains(Cursor.Position);}
            catch{closedOnAnchor=false;}
            if(quickPanel==pop)quickPanel=null;
            if(!IsDisposed&&IsHandleCreated)BeginInvoke((Action)(()=>{if(!pop.IsDisposed)pop.Dispose();}));
        };
        Point p=anchor.PointToScreen(new Point(0,above?-height-5:anchor.Height+4));
        var area=Screen.FromControl(anchor).WorkingArea;
        p.X=Math.Max(area.Left,Math.Min(p.X,area.Right-pop.Width-2));
        p.Y=Math.Max(area.Top,Math.Min(p.Y,area.Bottom-pop.Height-2));
#if QA
        if(preview&&Left<-4000)return;
#endif
        pop.Show(p);
    }
    void HideQuick(){
        if(quickPanel!=null)quickPanel.Close();
    }
    void QuickLevels(bool ai,bool session=false){
        if(ai&&settings.aiCount==0){ShowPage(0);return;}
        Popup(session?sessionLength:ai?summary:timeLabel,342,213,p=>{
            L(p,session?"赛前安排":ai?"AI 对手":"发车时间",16,8,298,28,12,true);
            var inputs=new StepInput[2];var keys=session?new[]{"Practice","Qualify"}:ai?new[]{"Skill","Aggression"}:new[]{"Hour","Minute"};
            for(int i=0;i<2;i++){
                int j=i;string key=keys[i];int max=session?120:ai?100:i==0?23:59;
                int y=40+42*i;
                var name=session?(i==0?"练习":"排位"):ai?(i==0?"强度 %":"进攻 %"):(i==0?"小时":"分钟");
                L(p,name,16,y,59,34,9.5f,false,sub);
                var meter=Put(p,new Meter{Minimum=0,Maximum=max,Value=settings[key],AccessibleName=name,BackColor=card},72,y,134,34);
                var edit=inputs[i]=Put(p,new Stepper(0,max,name),215,y,110,34).Number;
                edit.Value=settings[key];edit.ValueChanged+=(o,e)=>meter.Value=(int)edit.Value;
                meter.ValueChanged+=(o,e)=>inputs[j].Value=meter.Value;
            }
            L(p,session?"单位为分钟，设为 0 即跳过该节。":ai?"逐车设置仍优先，可在 AI 对手页统一水平。":"按赛道当地时间发车，时间流速保持不变。",16,125,317,27,9,false,sub);
            B(p,"详细设置",15,163,116,35,()=>{HideQuick();ShowPage(session?3:ai?0:2);});
            B(p,"确定",204,163,121,35,()=>{
                inputs[0].Commit();inputs[1].Commit();
                int a=(int)inputs[0].Value,b=(int)inputs[1].Value;
                HideQuick();boxes[keys[0]].Value=a;boxes[keys[1]].Value=b;
            },true);
        },session);
    }
    void QuickWeather(){
        var select=combos["Weather"];
        Popup(weather,330,343,p=>{
            L(p,"选择天气",14,7,175,29,11.5f,true);
            for(int i=0;i<select.Items.Count;i++){
                int j=i;
                var btn=(DarkButton)B(p,select.Items[i].ToString(),12+154*(i%2),42+36*(i/2),150,34,()=>{
                    HideQuick();select.SelectedIndex=j;
                });
                btn.Flat=true;btn.Selected=i==select.SelectedIndex;btn.Font=Face(9.5f,btn.Selected);
            }
            var more=(DarkButton)B(p,"完整天气与风速设置",12,299,306,33,()=>{HideQuick();ShowPage(2);});
            more.Subtle=true;
        });
    }
    void QuickPresets(){
        Popup(presetMenu,245,249,p=>{
            L(p,GroupName,16,5,206,31,10.2f,true,Theme.Dim);
            Action[] commands={SaveHere,SaveCurrentAsGroup,LoadFromFile,Export,()=>ShowPage(8)};
            string[] names={"保存当前设置    Ctrl + S","另存为新比赛组别…","导入比赛预设…","导出当前预设…","设置与分享"};
            for(int i=0;i<commands.Length;i++){
                int n=i;
                var button=(DarkButton)B(p,names[i],9,40+i*40,226,37,()=>{HideQuick();Try(commands[n]);});
                button.Flat=true;button.Font=Face(9.8f,i==1);
            }
        },true);
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys k){
        if(!blocked&&k==Keys.F1){Try(OpenGuide);return true;}
        if(full&&!blocked&&k==(Keys.Control|Keys.S)){Try(SaveHere);return true;}
        return base.ProcessCmdKey(ref msg,k);
    }
}

