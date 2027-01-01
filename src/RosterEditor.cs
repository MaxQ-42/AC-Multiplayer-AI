using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

// Header bar and smooth scrollable single-page list for all AI opponents (up to 20).
internal sealed class OpponentHeader:Control {
    public string Number="车手",Model="车型",PaintTitle="涂装",Level="强度 / 进攻";
    public OpponentHeader(){
        DoubleBuffered=true;ResizeRedraw=true;TabStop=false;BackColor=Theme.Card;
        SetStyle(ControlStyles.Opaque,true);
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(Theme.Card);
        if(Width<10||Height<10)return;
        using(var pen=new Pen(Theme.CardEdge))g.DrawLine(pen,0,Height-1,Width,Height-1);
        int w=Width-12;
        int a=w*14/100,bx=w*46/100,c=w*80/100;
        Theme.Draw(g,Number,Font,Theme.Muted,9,0,a-9,Height);
        Theme.Draw(g,Model,Font,Theme.Muted,a,0,bx-a-5,Height);
        Theme.Draw(g,PaintTitle,Font,Theme.Muted,bx,0,c-bx-4,Height);
        Theme.Draw(g,Level,Font,Theme.Muted,c,0,w-c-4,Height,true);
    }
}

internal sealed class OpponentList:Control {
    internal struct Item {
        public string Number,Model,PaintTitle,Level,Tip;
        public bool Locked,Conflict,Override;
    }
    Item[] items=new Item[0];
    int selectedIndex=-1,hoverIndex=-1,scrollY;
    bool thumbHover,dragging;
    int dragStartY,dragStartScroll;
    ToolTip tip;
    string lastTip;
    public event Action<int> SelectedChanged;
    public int SelectedIndex{
        get{return selectedIndex;}
        set{
            int next=items.Length==0?-1:Math.Max(0,Math.Min(items.Length-1,value));
            if(selectedIndex!=next){selectedIndex=next;Invalidate();}
            if(selectedIndex>=0)EnsureVisible(selectedIndex);
        }
    }
    public bool CanScroll{get{return MaxScroll>0;}}
    public int ScrollOffset{get{return scrollY;}}
    int RowHeight{get{return Math.Max(26,(int)Math.Round(Height/10.0));}}
    int MaxScroll{get{return Math.Max(0,items.Length*RowHeight-Height);}}
    public OpponentList(ToolTip tooltip){
        tip=tooltip;
        DoubleBuffered=true;ResizeRedraw=true;BackColor=Theme.Card;Cursor=Cursors.Hand;TabStop=true;
        SetStyle(ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint,true);
    }
    public void SetItems(Item[] next,int selected){
        items=next??new Item[0];
        selectedIndex=items.Length==0?-1:Math.Max(0,Math.Min(items.Length-1,selected));
        scrollY=Math.Max(0,Math.Min(MaxScroll,scrollY));
        if(hoverIndex>=items.Length)hoverIndex=-1;
        Invalidate();
    }
    public void UpdateLevels(Func<int,string> levelOf,Func<int,bool> overrideOf){
        for(int i=0;i<items.Length;i++){
            items[i].Level=levelOf(i);
            items[i].Override=overrideOf(i);
        }
        Invalidate();
    }
    public void EnsureVisible(int index){
        if(index<0||index>=items.Length||Height<=0)return;
        int rh=RowHeight,top=index*rh,bot=top+rh;
        int next=scrollY;
        if(top<next)next=top;
        else if(bot>next+Height)next=bot-Height;
        next=Math.Max(0,Math.Min(MaxScroll,next));
        if(next!=scrollY){scrollY=next;Invalidate();}
    }
    public void ScrollLines(int lines){
        if(lines==0||MaxScroll<=0)return;
        int step=Math.Max(18,RowHeight);
        int next=Math.Max(0,Math.Min(MaxScroll,scrollY-lines*step));
        if(next!=scrollY){scrollY=next;UpdateHover(PointToClient(Cursor.Position));Invalidate();}
    }
    RectangleF ThumbRect(){
        int max=MaxScroll;
        if(max<=0||Height<20)return RectangleF.Empty;
        int total=items.Length*RowHeight;
        float trackH=Height-6;
        float thumbH=Math.Max(28f,trackH*Height/total);
        float thumbY=3f+(trackH-thumbH)*scrollY/max;
        return new RectangleF(Width-8,thumbY,5,thumbH);
    }
    int RowAt(Point pt){
        if(pt.X<0||pt.X>=Width-(CanScroll?12:0)||pt.Y<0||pt.Y>=Height)return -1;
        int idx=(pt.Y+scrollY)/RowHeight;
        return idx>=0&&idx<items.Length?idx:-1;
    }
    void UpdateHover(Point pt){
        bool onBar=CanScroll&&pt.X>=Width-12&&pt.X<=Width&&pt.Y>=0&&pt.Y<=Height;
        int nextRow=onBar?-1:RowAt(pt);
        if(onBar!=thumbHover||nextRow!=hoverIndex){
            thumbHover=onBar;hoverIndex=nextRow;
            Cursor=onBar?Cursors.Default:(nextRow>=0?Cursors.Hand:Cursors.Default);
            if(tip!=null){
                string text=nextRow>=0?items[nextRow].Tip:"";
                if(text!=lastTip){lastTip=text;tip.SetToolTip(this,text);}
            }
            Invalidate();
        }
    }
    protected override void OnSizeChanged(EventArgs e){
        base.OnSizeChanged(e);
        int clamped=Math.Max(0,Math.Min(MaxScroll,scrollY));
        if(clamped!=scrollY)scrollY=clamped;
    }
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);
        if(dragging){
            int max=MaxScroll;
            if(max>0){
                var thumb=ThumbRect();
                float span=Math.Max(1f,(Height-6)-thumb.Height);
                int next=dragStartScroll+(int)Math.Round((e.Y-dragStartY)*max/span);
                next=Math.Max(0,Math.Min(max,next));
                if(next!=scrollY){scrollY=next;Invalidate();}
            }
            return;
        }
        UpdateHover(e.Location);
    }
    protected override void OnMouseLeave(EventArgs e){
        base.OnMouseLeave(e);
        if(!dragging&&(hoverIndex!=-1||thumbHover)){hoverIndex=-1;thumbHover=false;Invalidate();}
    }
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);
        if(e.Button!=MouseButtons.Left)return;
        Focus();
        if(CanScroll&&e.X>=Width-12){
            var thumb=ThumbRect();
            if(e.Y>=thumb.Top-2&&e.Y<=thumb.Bottom+2){
                dragging=true;Capture=true;dragStartY=e.Y;dragStartScroll=scrollY;Invalidate();
            }else{
                float span=Math.Max(1f,(Height-6)-thumb.Height);
                float ratio=Math.Max(0f,Math.Min(1f,(e.Y-3f-thumb.Height/2f)/span));
                scrollY=(int)Math.Round(ratio*MaxScroll);
                Invalidate();
            }
            return;
        }
        int row=RowAt(e.Location);
        if(row>=0&&row!=selectedIndex){
            selectedIndex=row;EnsureVisible(row);Invalidate();
            if(SelectedChanged!=null)SelectedChanged(row);
        }else if(row>=0&&SelectedChanged!=null){
            EnsureVisible(row);
        }
    }
    protected override void OnMouseUp(MouseEventArgs e){
        base.OnMouseUp(e);
        if(dragging){dragging=false;Capture=false;UpdateHover(e.Location);Invalidate();}
    }
    protected override void OnMouseCaptureChanged(EventArgs e){
        base.OnMouseCaptureChanged(e);
        if(dragging){dragging=false;Invalidate();}
    }
    protected override bool IsInputKey(Keys keyData){
        return keyData==Keys.Up||keyData==Keys.Down||keyData==Keys.PageUp||keyData==Keys.PageDown||keyData==Keys.Home||keyData==Keys.End||base.IsInputKey(keyData);
    }
    protected override void OnKeyDown(KeyEventArgs e){
        if(items.Length==0){base.OnKeyDown(e);return;}
        int next=selectedIndex;
        if(e.KeyCode==Keys.Up)next--;
        else if(e.KeyCode==Keys.Down)next++;
        else if(e.KeyCode==Keys.PageUp)next-=8;
        else if(e.KeyCode==Keys.PageDown)next+=8;
        else if(e.KeyCode==Keys.Home)next=0;
        else if(e.KeyCode==Keys.End)next=items.Length-1;
        else{base.OnKeyDown(e);return;}
        e.SuppressKeyPress=true;
        next=Math.Max(0,Math.Min(items.Length-1,next));
        if(next!=selectedIndex){
            selectedIndex=next;EnsureVisible(next);Invalidate();
            if(SelectedChanged!=null)SelectedChanged(next);
        }else EnsureVisible(next);
    }
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(Theme.Card);
        if(Width<20||Height<20||items.Length==0)return;
        int rh=RowHeight;
        int w=Width-12;
        int a=w*14/100,bx=w*46/100,c=w*80/100;
        int first=Math.Max(0,scrollY/rh);
        int last=Math.Min(items.Length-1,(scrollY+Height)/rh+1);
        for(int i=first;i<=last;i++){
            int y=i*rh-scrollY;
            if(y+rh<=0||y>=Height)continue;
            var it=items[i];
            bool sel=i==selectedIndex,hov=i==hoverIndex;
            if(sel||hov){
                Theme.Surface(g,new RectangleF(0.5f,y+0.5f,w-1.5f,rh-2f),sel?Color.FromArgb(65,30,37):Color.FromArgb(37,40,47),Color.Transparent,4);
                if(sel)using(var b=new SolidBrush(Theme.Accent))g.FillRectangle(b,0,y+4,3,rh-9);
            }
            Theme.Draw(g,it.Number,Font,sel?Theme.Hot:Theme.Text,9,y,a-9,rh-1);
            Theme.Draw(g,it.Model,Font,Theme.Text,a,y,bx-a-5,rh-1);
            Theme.Draw(g,it.PaintTitle,Font,it.Conflict?Color.FromArgb(255,195,119):it.Locked?Theme.Text:Theme.Dim,bx,y,c-bx-4,rh-1);
            Theme.Draw(g,it.Level,Font,it.Override?Theme.Hot:Theme.Dim,c,y,w-c-4,rh-1,true);
            if(it.Locked)using(var b=new SolidBrush(Theme.Hot))g.FillEllipse(b,a-10,y+(rh-1)/2-2,4,4);
        }
        if(CanScroll){
            var thumb=ThumbRect();
            Theme.Surface(g,new RectangleF(Width-8,3,5,Height-6),Color.FromArgb(20,22,27),Color.Transparent,2.5f);
            Theme.Surface(g,thumb,dragging?Theme.Hot:thumbHover?Color.FromArgb(124,132,148):Color.FromArgb(72,78,90),Color.Transparent,2.5f);
        }
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(0,0,w,Height),Theme.Dim,Theme.Card);
    }
}

partial class Dashboard {
    readonly string[] fleetModes={"同组混跑","跟随房主","跟随真人车型"};
    Panel aiTable,aiEditor;
    OpponentList opponentList;
    ComboBox autoFleet,botModel,botSkin;
    CarImage botPhoto;
    DarkCheck botOwnLevel;
    StepInput botSkill,botAgg;
    Label botPaintUse,botHint;
    Button autoBot,autoAll,shufflePaint;
    int botIndex;
    string lastRosterId;
    string[] botSkins=new string[0];
    Garage.Roster botPlan;
    bool editingBot;
    bool skipBotEvents{get{return busy||editingBot||settings==null||botIndex>=settings.aiCount;}}
    string PaintName(string model,string skin){
        if(model=="ferrari_sf26")return "#"+skin;
        string title;
        return swatches.TryGetValue(model+"|"+skin,out title)?title:ModCatalog.SkinLabel(model,skin);
    }
    static string RowName(string model){
        if(model.StartsWith("yzd_oreca_07_"))return "Oreca 07  "+model.Substring("yzd_oreca_07_".Length).ToUpperInvariant();
        return Garage.DisplayName(model).Replace("Mercedes-Benz ","").Replace("Chevrolet ","").Replace(" (2021)","")
            .Replace("Alfa Romeo Giulietta Veloce","Giulietta Veloce").Replace(" Competicion","").Replace(" TCR","");
    }
    void DriverPanel(Panel p){
        emptyAI=L(p,"",40,141,876,108,13,true,sub);
        emptyAI.TextAlign=ContentAlignment.MiddleCenter;
        var list=aiTable=Theme.PanelAt(p,0,0,521,414);
        L(list,"自动选车",13,11,78,31,10,true);
        autoFleet=Drop(list,fleetModes,91,11,165);autoFleet.AccessibleName="AI 自动选车方式";
        tooltip.SetToolTip(autoFleet,"只影响未指定车型的 AI。跟随真人车型时，轮流使用真人选择的车型。");
        shufflePaint=B(list,"换批涂装",267,9,114,34,RotatePaint);((DarkButton)shufflePaint).Subtle=true;
        tooltip.SetToolTip(shufflePaint,"只轮换自动涂装。手动选定的涂装保持不变。");
        autoAll=B(list,"全部自动",387,9,122,34,()=>{
            if(!Ask("恢复同组混跑并清除所有 AI 的指定车型与涂装？包括暂未出场的 AI，保留驾驶水平。"))return;
            settings.ResetAICars();BotChanged();
        });((DarkButton)autoAll).Subtle=true;
        autoFleet.SelectedIndexChanged+=(o,e)=>{
            if(skipBotEvents||autoFleet.SelectedIndex<0)return;
            settings.aiFleet=autoFleet.SelectedIndex;BotChanged();
        };
        Put(list,new OpponentHeader{Font=Face(9)},8,49,507,28);
        opponentList=Put(list,new OpponentList(tooltip){Font=Face(9.6f),AccessibleName="AI 车手列表"},8,79,507,327);
        opponentList.SelectedChanged+=SelectBot;

        var detail=aiEditor=Theme.PanelAt(p,535,0,421,414);
        botPhoto=Put(detail,new CarImage{GarageView=true,Cursor=Cursors.Hand},0,0,421,166);
        tooltip.SetToolTip(botPhoto,"点击切换并锁定下一套涂装。");
        botPhoto.Click+=(o,e)=>{
            if(!skipBotEvents&&botSkins.Length>0){
                int k=Array.IndexOf(botSkins,botPlan.Skins[settings.humanCount+botIndex]);
                botSkin.SelectedIndex=(k+1)%botSkins.Length+1;
            }
        };
        L(detail,"AI 车型",14,170,130,28,9.5f,true,Theme.Dim);
        var findBot=B(detail,"搜索",226,170,66,28,()=>{
            if(skipBotEvents||Id=="silverstone"||ids==null||ids.Length==0)return;
            string cur=botPlan!=null?botPlan.Models[settings.humanCount+botIndex]:ids[0];
            using(var dlg=new CarPickerDialog(ids,cur,"为 AI "+(botIndex+1).ToString("00")+" 选择车型")){
                if(dlg.ShowDialog(this)!=DialogResult.OK||string.IsNullOrEmpty(dlg.Selected))return;
                settings.aiModels[botIndex]=dlg.Selected;
                settings.aiSkins[botIndex]=null;BotChanged();
            }
        });
        ((DarkButton)findBot).Subtle=true;findBot.Font=Face(9f);
        tooltip.SetToolTip(findBot,"按关键词搜索车型（支持本机全部官方车与 Mod 车）");
        autoBot=B(detail,"本车自动",299,170,108,28,()=>{
            settings.aiModels[botIndex]=settings.aiSkins[botIndex]=null;BotChanged();
        });
        ((DarkButton)autoBot).Subtle=true;
        autoBot.Font=Face(9f);tooltip.SetToolTip(autoBot,"清除本车的指定车型和涂装，保留驾驶水平。");
        botModel=Drop(detail,new string[0],14,202,393);botModel.DropDownWidth=430;botModel.AccessibleName="AI 车型";
        L(detail,"车辆涂装",14,240,108,24,9.2f,true,Theme.Dim);
        botPaintUse=L(detail,"",125,240,282,24,8.8f,false,Theme.Muted);botPaintUse.TextAlign=ContentAlignment.MiddleRight;
        botSkin=Drop(detail,new string[0],14,266,393);botSkin.DropDownWidth=535;botSkin.AccessibleName="AI 涂装";
        botModel.SelectedIndexChanged+=(o,e)=>{
            if(skipBotEvents||botModel.SelectedIndex<0)return;
            settings.aiModels[botIndex]=botModel.SelectedIndex==0?null:ids[botModel.SelectedIndex-1];
            settings.aiSkins[botIndex]=null;BotChanged();
        };
        botSkin.SelectedIndexChanged+=(o,e)=>{
            if(skipBotEvents||botSkin.SelectedIndex<0)return;
            int selected=botSkin.SelectedIndex;
            if(selected>0)settings.aiModels[botIndex]=botPlan.Models[settings.humanCount+botIndex];
            settings.aiSkins[botIndex]=selected==0?null:botSkins[selected-1];BotChanged();
        };
        Theme.Line(detail,14,308,393);
        botOwnLevel=Put(detail,new DarkCheck{Text="单独调校",Font=Face(9.8f,true),ForeColor=text,Cursor=Cursors.Hand},14,335,128,36);
        tooltip.SetToolTip(botOwnLevel,"开启后本车可以单独设置驾驶强度及进攻性。关闭后恢复全局水平。");
        L(detail,"强度 %",155,314,116,20,8.8f,false,Theme.Muted);
        L(detail,"进攻 %",287,314,116,20,8.8f,false,Theme.Muted);
        botSkill=Put(detail,new Stepper(0,100,"AI 强度"),153,337,120,35).Number;
        botAgg=Put(detail,new Stepper(0,100,"AI 进攻性"),286,337,120,35).Number;
        botHint=L(detail,"",14,381,393,24,8.8f,false,Theme.Muted);
        botOwnLevel.CheckedChanged+=(o,e)=>ChangeBotLevel();
        botSkill.ValueChanged+=(o,e)=>ChangeBotLevel();botAgg.ValueChanged+=(o,e)=>ChangeBotLevel();
    }

    void RotatePaint(){
        int start=settings.aiPaintOffset,choice=start,score=0,flex=0;
        for(int i=0;i<settings.aiCount;i++)if(string.IsNullOrEmpty(settings.aiSkins[i]))flex++;
        // Prefer an offset that changes every automatic paint, even with reserved colours at the front.
        try{
            for(int attempt=1;attempt<=24&&score<flex;attempt++){
                settings.aiPaintOffset=(start+attempt)%1000001;
                var other=Garage.Resolve(Id,settings);int changed=0;
                for(int j=settings.humanCount;j<settings.Total;j++)if(other.Skins[j]!=botPlan.Skins[j])changed++;
                if(changed>score){score=changed;choice=settings.aiPaintOffset;}
            }
        }finally{settings.aiPaintOffset=start;}
        if(score==0){Notify("没有可替换的自动涂装。可调整车型或释放手动指定的涂装。");return;}
        settings.aiPaintOffset=choice;BotChanged();
    }
    void BotChanged(){
        dirty=true;RefreshForm();
    }
    void SelectBot(int i){
        if(settings.aiCount==0)return;
        botIndex=Math.Max(0,Math.Min(settings.aiCount-1,i));
        ShowDrivers();
        opponentList.EnsureVisible(botIndex);
    }
    static void SetOptions(ComboBox combo,string[] labels,int selected){
        combo.BeginUpdate();
        try{
            if(combo.Items.Count!=labels.Length){combo.Items.Clear();combo.Items.AddRange(labels);}
            else for(int i=0;i<labels.Length;i++)if((string)combo.Items[i]!=labels[i])combo.Items[i]=labels[i];
            combo.SelectedIndex=selected;
        }finally{combo.EndUpdate();}
    }
    void ChangeBotLevel(){
        if(skipBotEvents)return;
        int i=botIndex;
        settings.strength[i]=botOwnLevel.Checked?(int)botSkill.Value:-1;
        settings.aggression[i]=botOwnLevel.Checked?(int)botAgg.Value:-1;
        RefreshLevels();Edited();
    }
    bool Personal(int i){return settings.strength[i]>=0||settings.aggression[i]>=0;}
    int SkillAt(int i){return settings.strength[i]<0?settings["Skill"]:settings.strength[i];}
    int AggAt(int i){return settings.aggression[i]<0?settings["Aggression"]:settings.aggression[i];}
    void RefreshLevels(){
        if(pg!=1||settings.aiCount==0||botIndex>=settings.aiCount)return;
        bool previous=editingBot;editingBot=true;
        try{
            opponentList.UpdateLevels(i=>SkillAt(i)+" / "+AggAt(i),Personal);
            bool custom=Personal(botIndex);
            botOwnLevel.Checked=custom;
            botSkill.Parent.Enabled=botAgg.Parent.Enabled=custom;
            botSkill.Value=SkillAt(botIndex);botAgg.Value=AggAt(botIndex);
            botHint.Text=custom?"本车使用单独水平，关闭左侧开关可跟随全局。":"跟随全局水平，开启开关可单独调整本车。";
        }finally{editingBot=previous;}
    }
    string DriverMessage(){
        if(settings.aiCount==0)return "顶部调整 AI 数量后即可选择车型和涂装。";
        string note=botPlan!=null&&botPlan.Duplicate.Any(x=>x)?"橙色表示同款同涂装。":"同款优先分配不同涂装。";
        string end=serving?"车阵变动需重开房间。":settings.guestChooses?"朋友确认选车后，自动项会重新分配。":"滚轮可上下浏览全部 AI，手动选涂装会同时固定车型。";
        return note+"  "+end;
    }
    void ShowDrivers(){
        if(pg!=1)return;
        bool any=settings.aiCount>0;
        if(lastRosterId!=Id){lastRosterId=Id;botIndex=0;}
        nextDrivers.Visible=false;
        emptyAI.Visible=!any;aiTable.Visible=aiEditor.Visible=any;
        if(!any){botPlan=null;opponentList.SetItems(new OpponentList.Item[0],-1);tip.Text=DriverMessage();return;}
        botIndex=Math.Max(0,Math.Min(botIndex,settings.aiCount-1));
        bool previous=editingBot;editingBot=true;
        try{
            var plan=botPlan=Garage.Resolve(Id,settings);
            autoFleet.SelectedIndex=settings.aiFleet;
            autoFleet.Enabled=Id!="silverstone";
            autoAll.Enabled=settings.aiFleet!=0||settings.aiPaintOffset!=0||settings.aiModels.Any(x=>!string.IsNullOrEmpty(x));
            shufflePaint.Enabled=settings.aiSkins.Take(settings.aiCount).Any(string.IsNullOrEmpty);
            var rows=new OpponentList.Item[settings.aiCount];
            for(int i=0;i<settings.aiCount;i++){
                int k=settings.humanCount+i;
                string num="AI "+(i+1).ToString("00");
                string paint=PaintName(plan.Models[k],plan.Skins[k]);
                bool locked=!string.IsNullOrEmpty(settings.aiModels[i]);
                rows[i]=new OpponentList.Item{
                    Number=num,
                    Model=RowName(plan.Models[k]),
                    PaintTitle=paint,
                    Level=SkillAt(i)+" / "+AggAt(i),
                    Locked=locked,
                    Conflict=plan.Duplicate[k],
                    Override=Personal(i),
                    Tip=num+"  "+Garage.DisplayName(plan.Models[k])+"  "+paint+"    "+(locked?"手动指定":"自动分配")
                };
            }
            opponentList.SetItems(rows,botIndex);
            int entry=settings.humanCount+botIndex;
            string model=plan.Models[entry],skin=plan.Skins[entry];
            bool lockedNow=!string.IsNullOrEmpty(settings.aiModels[botIndex]),painted=!string.IsNullOrEmpty(settings.aiSkins[botIndex]);
            botPhoto.Driver="AI "+(botIndex+1).ToString("00")+"    "+(painted?"指定车型与涂装":lockedNow?"指定车型":"自动分配");
            botPhoto.Position=settings["Order"]==0?"P"+plan.Slots[entry].ToString("00"):"";
            botPhoto.ShowCar(model,skin);botPhoto.Invalidate();
            autoBot.Enabled=lockedNow;
            string modelAuto=lockedNow?"自动选车":"自动  ·  "+Garage.DisplayName(model);
            SetOptions(botModel,new[]{modelAuto}.Concat(ids.Select(Garage.DisplayName)).ToArray(),lockedNow?Array.IndexOf(ids,model)+1:0);
            botSkins=Garage.SkinsFor(model);
            var colors=botSkins.Select(v=>PaintName(model,v)+(plan.Uses(model,v,entry)>0?"    ·  已用":"")).ToArray();
            string paintAuto=painted?"自动分配涂装":"自动  ·  "+PaintName(model,skin);
            SetOptions(botSkin,new[]{paintAuto}.Concat(colors).ToArray(),painted?Array.IndexOf(botSkins,skin)+1:0);
            int used=botSkins.Count(v=>plan.Uses(model,v,entry)>0);
            botPaintUse.ForeColor=plan.Duplicate[entry]?Color.FromArgb(255,195,119):sub;
            botPaintUse.Text=plan.Duplicate[entry]?(used==botSkins.Length?"本车型涂装已用完":"与其他车手重复"):("可选 "+botSkins.Length+" 款    ·    其他车手使用 "+used+" 款");
            tooltip.SetToolTip(botSkin,PaintName(model,skin));
            tooltip.SetToolTip(botModel,Garage.DisplayName(model));
            RefreshLevels();tip.Text=DriverMessage();
        }finally{editingBot=previous;}
    }
}
