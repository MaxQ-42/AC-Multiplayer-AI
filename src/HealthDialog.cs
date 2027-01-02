using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Collections.Generic;

internal sealed class HealthDialog:Form {
    readonly bool welcome,active;
    readonly string id,key;
    readonly string[] models;
    readonly Label title,summary,section,state;
    readonly Panel list,info;
    readonly Label copy;
    readonly Button action,refresh,go;
    readonly List<Button> rows=new List<Button>();
    List<Health.Item> result;
    int focus=-1;
    public bool Join,Scanned;
    static Color Tone(int n){return n==0?Theme.Online:n==2?Theme.Hot:Color.FromArgb(243,188,112);}
    internal HealthDialog(bool first,bool linked,string group,string track,string[] cars){
        welcome=first;active=linked;id=group;key=track;models=cars;
        LocalAppearance.Window(this,first?"安装完成":"联机检查",new Size(825,573));
        AutoScaleMode=AutoScaleMode.None;BackColor=Theme.Bg;
        Theme.Logo(this,22,18,46);
        title=Theme.LabelAt(this,welcome?"安装完成":"联机检查",83,9,688,40,16,true,Theme.Text);
        summary=Theme.LabelAt(this,"正在检查游戏、配对网络及模组，请稍候…",85,48,716,27,10,false,Theme.Dim);
        list=Theme.PanelAt(this,22,90,402,395);list.AutoScroll=true;DarkScroll.Panel(list);
        info=Theme.PanelAt(this,437,90,366,395);
        section=Theme.LabelAt(info,"本机环境",18,12,331,38,13,true,Theme.Text);
        state=Theme.LabelAt(info,"正在读取本机文件",18,52,330,31,10,true,Theme.Dim);
        Theme.Line(info,18,93,329);
        var body=Theme.Add(info,new Panel{AutoScroll=true,BackColor=Theme.Card},16,107,333,205);
        DarkScroll.Panel(body);
        copy=Theme.LabelAt(body,"",0,0,306,202,10.2f,false,Theme.Dim);
        copy.TextAlign=ContentAlignment.TopLeft;copy.AutoEllipsis=false;
        action=Theme.Btn(info,"",18,333,330,41,DoAction,false);action.Visible=false;
        Theme.Line(this,22,501,782);
        refresh=Theme.Btn(this,"重新检测",22,516,126,40,Scan,false);
        var open=Theme.Btn(this,"连接设置",157,516,122,40,()=>NetworkDialog.Open(this),false);
        if(welcome){
            Theme.Btn(this,"配置开房",488,516,137,40,Close,false);
            go=Theme.Btn(this,"加入朋友",637,514,166,44,()=>{Join=true;Close();},true);
        }else{
            go=Theme.Btn(this,"完成",648,514,155,44,Close,true);
        }
        open.AccessibleDescription="更改默认加入方式和联机线路";
        Shown+=(o,e)=>Scan();
        KeyPreview=true;KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Escape)Close();};
    }
    async void RepairNetwork(){
        if(active||!refresh.Enabled)return;
        action.Enabled=refresh.Enabled=go.Enabled=false;
        try{
            var status=new Progress<string>(msg=>{if(!IsDisposed&&!Disposing)summary.Text=msg;});
            await Task.Run(()=>{
                NetworkRuntime.Ensure(AppFiles.Root,msg=>((IProgress<string>)status).Report(msg));
                NetworkRuntime.Probe(AppFiles.Root);
            });
        }catch(Exception ex){
            if(!IsDisposed&&!Disposing)MessageBox.Show(this,ex.Message,"联机组件修复",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }finally{
            if(!IsDisposed&&!Disposing){refresh.Enabled=true;Scan();}
        }
    }
    void DoAction(){
        if(focus<0||result==null)return;
        string target=result[focus].Action;
        if(target=="repair-net"){RepairNetwork();return;}
        if(target=="game"||target=="cars"||target=="tracks"){
            string basePath=Visibility.GameDir();
            if(string.IsNullOrEmpty(basePath))throw new IOException("未找到游戏文件夹。请通过 Steam 打开游戏的安装目录。");
            target=target=="game"?basePath:Path.Combine(basePath,"content",target);
            if(!Directory.Exists(target))throw new IOException("游戏目录不完整，请先在 Steam 检查游戏。");
        }
        if(!string.IsNullOrEmpty(target))Process.Start(new ProcessStartInfo(target){UseShellExecute=true});
    }
    void Details(int index){
        if(result==null||index<0||index>=result.Count)return;
        foreach(var b in rows){((StatusRow)b).Selected=false;b.Invalidate();}
        ((StatusRow)rows[index]).Selected=true;rows[index].Invalidate();
        focus=index;var item=result[index];section.Text=item.Name;state.ForeColor=Tone(item.State);state.Text=item.Summary;
        ((Panel)copy.Parent).AutoScrollPosition=Point.Empty;
        copy.Text=item.Detail;
        copy.Height=Math.Max(196,TextRenderer.MeasureText(item.Detail,copy.Font,new Size(copy.Width-5,9999),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+16);
        action.Text=item.Button;action.Visible=item.Action!="";
    }
    internal async void Scan(){
        if(!refresh.Enabled)return;
        Scanned=false;refresh.Enabled=false;go.Enabled=!welcome;action.Enabled=false;
        summary.Text="正在校验安装文件和所需模组…";
        var old=focus>=0&&result!=null?result[focus].Name:null;
        List<Health.Item> next;
        try{next=await Task.Run(()=>Health.Inspect(id,key,models,active));}
        catch(Exception e){next=new List<Health.Item>{new Health.Item("联机文件",2,"检查没有完成",e.Message+"\r\n请确认游戏目录可读取，关闭正在写入车辆的安装器后重新检测。联机组件损坏时可再次双击同一安装包。")};}
        if(IsDisposed||Disposing)return;
        result=next;refresh.Enabled=action.Enabled=go.Enabled=true;
        int errors=next.Count(v=>v.State==2),optional=next.Count(v=>v.State==1);
        summary.Text=errors>0?errors+" 项需要处理。请点左侧红色项目，按右侧建议修复后重新检测。":
            optional>0?"有 "+optional+" 项提示。缺少的可选车包只影响对应赛事。":
            "本机检查已通过。双方使用同一份安装包，由一人开房，其他人加入。";
        title.Text=welcome?"安装完成    /    "+Setup.VersionText:errors>0?"联机检查    /    需要处理":"联机检查";
        list.SuspendLayout();
        try{
            list.AutoScrollPosition=Point.Empty;
            foreach(var r in rows)r.Dispose();rows.Clear();
            for(int j=0;j<next.Count;j++){
                var item=next[j];int k=j;
                var row=Theme.Add(list,new StatusRow(item),6,6+j*32,370,31);
                row.Click+=(o,e)=>Details(k);rows.Add(row);
            }
        }finally{list.ResumeLayout(true);}
        int target=next.FindIndex(x=>x.State==2);
        if(target<0)target=next.FindIndex(x=>x.State==1);
        if(target<0)target=next.FindIndex(x=>x.Name==(old??"联机网络"));
        if(target<0)target=0;
        Details(target);list.ScrollControlIntoView(rows[target]);Scanned=true;
    }
    sealed class StatusRow:Button {
        internal bool Selected;
        readonly Health.Item item;
        public StatusRow(Health.Item view){
            item=view;AccessibleName=view.Name+" "+view.Summary;Cursor=Cursors.Hand;
            Font=Theme.Face(9.6f);FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.Clear(Theme.Card);
            if(Selected||ClientRectangle.Contains(PointToClient(MousePosition)))Theme.Surface(g,new RectangleF(0,0,Width,Height),Selected?Color.FromArgb(66,31,40):Color.FromArgb(43,46,52),Color.Transparent,4);
            Color c=Tone(item.State);
            using(var b=new SolidBrush(c))g.FillEllipse(b,10,Height/2-3,7,7);
            Theme.Draw(g,item.Name,Theme.Face(9.8f,true),Theme.Text,27,0,140,Height);
            Theme.Draw(g,item.Summary,Font,item.State==0?Theme.Dim:c,176,0,Width-182,Height);
        }
    }
}

internal static class NetworkDialog {
    internal static void Open(IWin32Window owner){
        using(var w=new Form()){
            LocalAppearance.Window(w,"连接与启动",new Size(565,438));
            w.AutoScaleMode=AutoScaleMode.None;
            Theme.LabelAt(w,"连接与启动",23,12,430,42,15,true,Theme.Text);
            var box=Theme.PanelAt(w,23,64,518,134);
            var mode=Theme.Drop(box,new[]{"自动选择    ·    优先直连","仅使用中转    ·    排查直连问题"},16,13,486);
            mode.SelectedIndex=UserChoices.Relay?1:0;
            Theme.LabelAt(box,"程序自动完成配对和端口配置。直连不稳定时，双方可改为仅中转后重开房间。中转依赖可用节点，可能增加延迟。",16,57,482,67,10,false,Theme.Dim);
            var toggle=Theme.Add(w,new DarkCheck{Text="启动后直接加入朋友",Checked=UserChoices.Join,Font=Theme.Face(11,true),ForeColor=Theme.Text,Cursor=Cursors.Hand},25,212,500,35);
            Theme.LabelAt(w,"关闭时默认打开车库。开启后随时可断开连接，自己开房。\r\n设置从下次连接或启动时生效，当前比赛不受影响。",24,250,508,55,9.6f,false,Theme.Dim);
            var view=Theme.Add(w,new DarkCheck{Text="联机时优化远车平滑、烟雾、对手座舱与内存，结束后恢复",Checked=UserChoices.View,Font=Theme.Face(10,true),ForeColor=Theme.Text,Cursor=Cursors.Hand},25,311,512,35);
            Theme.Btn(w,"取消",270,377,116,40,w.Close,false);
            Theme.Btn(w,"保存设置",397,376,144,42,()=>{UserChoices.Set(toggle.Checked,mode.SelectedIndex==1,view.Checked);w.Close();},true);
            w.ShowDialog(owner);
        }
    }
}

internal static class HelpProblem {
    internal static string Advice(string message){
        string s=message??"";
        if(s.Contains("AC_START_"))return "这个布局缺少 AI 正赛所需的连续发车位。请换一个比赛布局，或暂时把 AI 数量调至 0。";
        if(s.Contains("GRAPHICS_OFFSET"))return "请核对双方车包版本，或先换一辆车。仅修改天气、网络设置或重新安装 DLC 无法修复这条参数。";
        if(s.Contains("Packet.dll"))return "点「联机检查」里的「修复联机组件」重试。请勿从其他网站下载 DLL，也无需修改系统目录。";
        if(s.Contains("端口")||s.Contains("另一个")||s.Contains("旧版"))return "先在旧窗口关闭房间或断开联机，等端口释放后重试。无需手动做路由器映射。";
        if(s.Contains("Steam"))return "从 Steam 登录自己的账号并启动一次原版游戏。进入多人选座后保持该账号登录。";
        if(s.Contains("涂装")||s.Contains("车辆")||s.Contains("LMP2")||s.Contains("TCR")||s.Contains("车包")||s.Contains("赛道"))return "点「联机检查」查看具体组别。通过 Steam 安装所需 DLC，或用 CM 安装与房主相同版本的车辆和赛道。也可以换到双方都有的赛事。";
        if(s.Contains("CM")||s.Contains("Content Manager")||s.Contains("CSP"))return "以普通权限打开 CM，确认已关联 acmanager 链接，检查 CSP 并处理首次启动弹窗。再点「进入比赛」。";
        if(s.Contains("开服")||s.Contains("组件")||s.Contains("配对"))return "两人应使用同一份私发安装包。退出联机程序后重新双击安装包可以修复组件。开房日志位于联机数据内的 engine\\logs。";
        if(s.Contains("组网")||s.Contains("重连")||s.Contains("房间")||s.Contains("网络"))return "请确认一人开房，另一人点「加入朋友」。检查两边网络是否在线。可在「连接设置」选仅中转后重新连接，网络恢复后可改回自动。";
        return "检查当前选择和本机环境，处理提示后再尝试。若反复出现，请保留这条提示和联机日志。";
    }
    internal static void Show(Form owner,string reason,Action check){
        using(var w=new Form()){
            LocalAppearance.Window(w,"联机提示",new Size(584,369));w.AutoScaleMode=AutoScaleMode.None;
            Theme.LabelAt(w,"需要处理一项问题",23,11,521,40,15,true,Theme.Text);
            var content=Theme.PanelAt(w,23,65,537,104);content.AutoScroll=true;DarkScroll.Panel(content);
            var err=Theme.LabelAt(content,reason,12,9,490,80,10,true,Theme.Hot);err.AutoEllipsis=false;err.TextAlign=ContentAlignment.TopLeft;
            err.Height=Math.Max(78,TextRenderer.MeasureText(reason,err.Font,new Size(483,9999),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+8);
            Theme.LabelAt(w,"建议处理方式",24,180,510,30,10,true,Theme.Text);
            Theme.LabelAt(w,Advice(reason),24,207,535,77,10,false,Theme.Dim);
            Theme.Btn(w,"连接设置",23,306,127,41,()=>NetworkDialog.Open(w),false);
            Theme.Btn(w,"联机检查",269,306,135,41,()=>{w.DialogResult=DialogResult.Retry;w.Close();},false);
            Theme.Btn(w,"知道了",415,305,145,43,w.Close,true);
            if(w.ShowDialog(owner)==DialogResult.Retry&&check!=null)check();
        }
    }
}



