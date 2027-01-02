using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Globalization;
using System.Windows.Forms;
using System.Drawing;
using System.Text.RegularExpressions;
using Microsoft.Win32;
partial class Race {
    volatile int humans=2;
    public int HumanCount{get{return humans;}}
    static long Account(bool testHost,bool isTest){
        if(isTest)return 76561197960265728L+(testHost?1:2);
        object v=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess","ActiveUser",0);
        if(!(v is int)||(int)v==0)throw new InvalidOperationException("多人对号入座需要先登录自己的 Steam 账号。");
        return 76561197960265728L+unchecked((uint)(int)v);
    }
    sealed class Seat{
        public int Pos;
        public string Model,Paint;
        public long Owner,Last;
        public override string ToString(){return "P"+Pos.ToString("00")+"   ·   "+CarTitle(Model);}
    }
    sealed class SeatBook{
        readonly string ticket=Guid.NewGuid().ToString("N");
        readonly string header,meta;
        readonly Seat[] seats;
        readonly Stopwatch timer=Stopwatch.StartNew();
        bool complete;
        internal SeatBook(string venue,RaceSettings cfg,long owner){
            seats=new Seat[cfg.humanCount];
            for(int i=0;i<seats.Length;i++)seats[i]=new Seat{Pos=cfg.HumanSlot(i),Model=cfg.HumanModel(i),Paint=cfg.HumanSkin(i),Owner=i==0?owner:0};
            header=string.Join("|",new object[]{"NJ6",ticket,venue,cfg.trackKey,seats.Length,cfg.aiCount,cfg["Laps"]});
            var models=Garage.Models(venue,cfg).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var hashes=ModCatalog.HashRoster(models);
            meta="META7|"+cfg.trackKey+"|"+string.Join(",",models.Select((m,i)=>m+":"+hashes[i]));
        }
        public int Count{get{return seats.Count(z=>z.Owner!=0);}}
        public long[] Freeze(){complete=true;return seats.Select(x=>x.Owner).ToArray();}
        public void Age(){
            if(complete)return;
            for(int i=1;i<seats.Length;i++)if(timer.ElapsedMilliseconds-seats[i].Last>30000)seats[i].Owner=0;
        }
        public string Reply(string line){
            if(line=="NJ5?")return "LOBBY6";
            if(line=="META7?")return meta;
            string[] a=line.Split('|');long id;
            if(a.Length<2||!long.TryParse(a[1],NumberStyles.None,CultureInfo.InvariantCulture,out id)||id<=76561197960265728L||id>76561202255233023L||id==seats[0].Owner)return "NO";
            long now=timer.ElapsedMilliseconds;
            var mine=seats.FirstOrDefault(z=>z.Owner==id);
            if(a.Length==2&&a[0]=="SEATS6"){
                if(mine!=null)mine.Last=now;
                return header+"|"+(mine==null?0:mine.Pos)+"|"+string.Join("|",seats.Skip(1).Select(z=>z.Pos+","+z.Model+","+z.Paint+","+(z.Owner==0?"1":"0")));
            }
            if(a.Length==2&&a[0]=="MINE6")return mine==null?"NO":"P|"+mine.Pos;
            if(a.Length==4&&a[0]=="TAKE6"&&a[2]==ticket){
                int pos;
                if(!int.TryParse(a[3],out pos))return "NO";
                var row=seats.Skip(1).FirstOrDefault(z=>z.Pos==pos);
                if(row==null||row.Owner!=0&&row.Owner!=id||mine!=null&&mine!=row||complete&&row.Owner!=id)return "NO";
                row.Owner=id;row.Last=now;return "OK|"+ticket;
            }
            return "NO";
        }
    }
    volatile TcpListener seatListener;
    System.Threading.Tasks.Task reserveWorker;
    void ServeSeat(TcpListener server,SeatBook book){
        try{
            using(var c=server.AcceptTcpClient())
            using(var s=c.GetStream()){
                c.NoDelay=true;
                var cmd=Receive(s);Send(s,book.Reply(cmd));
            }
        }catch(IOException){}catch(SocketException){}catch(ObjectDisposedException){}catch(InvalidOperationException){if(!stopping)throw;}
    }
    long[] WaitMany(RaceSettings opt){
        var reserve=new SeatBook(selected,opt,Account(true,test));
        var listen=seatListener=new TcpListener(IPAddress.Loopback,PickPort);
        listen.ExclusiveAddressUse=true;listen.Start(40);
        Picking=true;int was=-1;
        var watch=Stopwatch.StartNew();
        try{
            while(!stopping){
                EnsureNetwork();
                if(test&&watch.Elapsed.TotalSeconds>100)throw new IOException("多人席位确认超时");
                reserve.Age();int n=reserve.Count;
                if(was!=n){
                    was=n;previousHumans=n;
                    Save("赛前确认    "+n+" / "+humans);
                    Post(delegate{
                        ui.title.Text=opt.Course.FullName+"  /  多人选座";
                        ui.info.Text=FieldText+"    /    "+opt["Laps"]+" 圈";
                        ui.network.Text="已确认   "+n+" / "+humans;
                        ui.network.ForeColor=green;ui.UpdateCar();
                        ui.serverLine.Text="等待 "+(humans-n)+" 位车手确认席位";
                        ui.detail.Text="请每位朋友点「加入朋友」，选择不同的发车位。全部确认后自动开房。";
                        ui.note.Text="真人数包含你。人数有变化时，请先关闭房间再修改人数。";
                    });
                }
                if(n==humans){
                    var ids=reserve.Freeze();
                    reserveWorker=System.Threading.Tasks.Task.Factory.StartNew(delegate{
                        // After lock-in there are no expiring leases. Block in accept until
                        // a reconnect arrives or EndSeats closes the listener.
                        while(!stopping)ServeSeat(listen,reserve);
                    },System.Threading.CancellationToken.None,System.Threading.Tasks.TaskCreationOptions.LongRunning,System.Threading.Tasks.TaskScheduler.Default);
                    previousHumans=0;return ids;
                }
                if(listen.Server.Poll(180000,SelectMode.SelectRead)&&!stopping){
                    reserve.Age();
                    ServeSeat(listen,reserve);
                }
            }
            throw new OperationCanceledException();
        }finally{Picking=false;}
    }
    void EndSeats(){
        if(seatListener!=null)seatListener.Stop();
        try{if(reserveWorker!=null)reserveWorker.Wait(2800);}catch{}
    }
    string seatGeneration="";
    int reserved=-1;
    int Mine(string nonce){
        if(nonce!=seatGeneration){
            string a=Exchange("MINE6|"+Account(false,test));
            if(a=="NO")throw new InvalidOperationException("本局已锁定车手名单。请确认登录选座时的 Steam 账号，或请房主重新开房。");
            if(!a.StartsWith("P|"))throw new IOException("等待房主返回席位信息");
            int s;if(!int.TryParse(a.Substring(2),out s))return -1;
            seatGeneration=nonce;reserved=s-1;
        }
        return reserved;
    }
    Panel seatPanel;
    ComboBox available;
    CarImage seatPreview;
    Label seatInfo,seatProgress;
    Button reserveButton;
    volatile string seatRequest="";
    string seatListKey="";
    bool ReadSeats(out string message){
        message="";long account=Account(false,test);
        string request=seatRequest;
        if(request!=""){
            var status=Exchange(request);
            seatRequest="";
            if(status=="NO")Post(()=>{ui.seatListKey="";ui.note.Text="此位已被选走，请再选一个。";});
        }
        string text=Exchange("SEATS6|"+account);var x=text.Split('|');
        int h,ai,rounds,mine;
        if(x.Length<10||x[0]!="NJ6"||!Regex.IsMatch(x[1],"^[a-f0-9]{32}$")||(!RaceSettings.ids.Contains(x[2])&&!Regex.IsMatch(x[2],@"^[a-z0-9_]{2,36}$"))||TrackData.Find(x[3])==null||
            !int.TryParse(x[4],out h)||h<3||h>20||x.Length!=h+7||!int.TryParse(x[5],out ai)||ai<0||ai>20||
            h+ai>TrackData.Get(x[3]).Boxes||!int.TryParse(x[6],out rounds)||rounds<1||rounds>150||
            !int.TryParse(x[7],out mine)||mine<0||mine>h+ai)return false;
        var slots=new Seat[h-1];
        for(int i=0;i<slots.Length;i++){
            var a=x[i+8].Split(',');int p;
            if(a.Length!=4||!int.TryParse(a[0],out p)||p<1||p>h+ai||!Allowed32(x[2],a[1])||
                (x[2]=="lmp2"?!ValidLmpSkin(a[1],a[2]):!AutoEntry.SafeSkin(a[2]))||a[3]!="0"&&a[3]!="1")return false;
            slots[i]=new Seat{Pos=p,Model=a[1],Paint=a[2],Owner=a[3]=="1"?0:1};
        }
        if(slots.Select(z=>z.Pos).Distinct().Count()!=slots.Length||mine>0&&!slots.Any(z=>z.Pos==mine&&z.Owner==1))return false;
        if(x[2]=="tcr")VerifyTcr(x[1]);
        if(x[2]=="lmp2")VerifyLmp(x[1]);
        humans=h;currentAI=ai;eventId=x[2];track=x[3];laps=rounds;
        RequiredModels=slots.Select(z=>z.Model).Distinct().ToArray();
        int taken=h-slots.Count(z=>z.Owner==0);
        message="已确认 "+taken+" / "+h+" 位车手"+(mine==0?"    ·    请选择席位":"    ·    你的车位 P"+mine);
        if(test){
            var open=slots.FirstOrDefault(z=>z.Owner==0);
            if(mine==0&&open!=null)seatRequest="TAKE6|"+account+"|"+x[1]+"|"+open.Pos;
        }else Post(()=>ShowSeats(text,account,x[1],slots,mine,taken));
        return true;
    }
    void ShowSeats(string key,long account,string ticket,Seat[] seats,int mine,int taken){
        if(seatPanel==null){
            seatPanel=Theme.PanelAt(this,475,0,369,414);
            seatProgress=Theme.LabelAt(seatPanel,"",17,9,335,36,11,true,white);
            seatPreview=Theme.Add(seatPanel,new CarImage(),17,50,335,171);
            available=Theme.Drop(seatPanel,new string[0],17,235,335);
            available.DropDownWidth=399;
            seatInfo=Theme.LabelAt(seatPanel,"",17,274,335,55,10,false,off);
            available.SelectedIndexChanged+=(o,e)=>{
                var z=available.SelectedItem as Seat;if(z==null)return;
                seatPreview.ShowCar(z.Model,z.Paint);
                seatInfo.Text="发车位 P"+z.Pos+"   ·   "+Paint32.Name(z.Model,z.Paint);
            };
            reserveButton=Theme.Btn(seatPanel,"确认席位",17,345,335,48,()=>{
                var z=available.SelectedItem as Seat;
                if(z==null||seatRequest!=""||!seatPanel.Visible)return;
                seatRequest="TAKE6|"+account+"|"+shownOffer+"|"+z.Pos;reserveButton.Enabled=false;
                note.Text="正在向房主确认席位…";
            },true);
        }
        if(seatListKey==key&&seatPanel.Visible)return;
        var old=available.SelectedItem as Seat;
        seatListKey=key;shownOffer=ticket;
        overview.Visible=choice.Visible=false;seatPanel.Visible=true;seatPanel.BringToFront();
        seatProgress.Text=mine==0?"选择车位    /    剩余 "+(humans-taken)+" 个":"已锁定 P"+mine+"    /    等待其他车手";
        var rows=seats.Where(z=>mine==0?z.Owner==0:z.Pos==mine).OrderBy(z=>z.Pos).ToArray();
        available.BeginUpdate();
        try{
            available.Items.Clear();available.Items.AddRange(rows);
            if(rows.Length>0)available.SelectedIndex=Math.Max(0,Array.FindIndex(rows,z=>old!=null&&z.Pos==old.Pos));
        }finally{available.EndUpdate();}
        reserveButton.Text=mine==0?"确认席位并等待开赛":"席位已确认";
        available.Enabled=reserveButton.Enabled=mine==0&&rows.Length>0&&seatRequest=="";
        note.Text=mine==0?"选择房主预设的车型与顺位，确认后将按本机 Steam 账号预留车位。":"请保留窗口。全部车手确认后自动进入比赛。";
    }
}



