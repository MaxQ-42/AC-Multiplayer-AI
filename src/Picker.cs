using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.Text.RegularExpressions;

// Tiny pre-race exchange. Both ends bind ONLY to their own loopback address.
// The only permitted writes are catalog model, skin and unoccupied slot.
partial class Race {
    const int PickPort=18622;
    bool expectPick;
    volatile string submit="",accepted="";
    string shownOffer="";
    int testingPicks;
    ComboBox myCar,myPosition,mySkin;
    string[] pickSkins;
    string[] currentOffer;
    static readonly string[] street32=RaceSettings.Supercars;
    static bool Allowed32(string venue,string model){
        if(string.IsNullOrEmpty(model))return false;
        if(venue=="silverstone")return model=="ferrari_sf26";
        if(venue=="tcr")return RaceSettings.Touring.Contains(model);
        if(venue=="lmp2")return RaceSettings.Prototypes.Contains(model);
        if(venue=="nls")return street32.Contains(model);
        if(venue=="spa"||venue=="nlsgt")return labels.ContainsKey(model)&&model!="ferrari_sf26"&&!RaceSettings.Prototypes.Contains(model)&&!model.StartsWith("tcr_",StringComparison.OrdinalIgnoreCase);
        return Garage.All.ContainsKey(model)||labels.ContainsKey(model);
    }
    internal static string CarTitle(string id){
        if(string.IsNullOrEmpty(id))return "";
        string[] row;
        if(labels.TryGetValue(id,out row)&&row.Length>=2)return row[1];
        return Garage.DisplayName(id);
    }
    internal static string CarShift(string id){
        if(string.IsNullOrEmpty(id))return "";
        string[] row;
        if(labels.TryGetValue(id,out row)&&row.Length>=3)return row[2];
        Garage g;
        return Garage.All.TryGetValue(id,out g)?g.shift:"赛车";
    }
    internal static bool ValidLmpSkin(string model,string skin){
        return RaceSettings.Prototypes.Contains(model)&&!string.IsNullOrEmpty(skin)&&Paint32.Valid(model,skin);
    }
    static class Paint32{
        internal static readonly string[][] rows=Load();
        static string[][] Load(){
            using(var stream=typeof(Race).Assembly.GetManifestResourceStream("colors")){
                if(stream==null)return new string[0][];
                using(var reader=new StreamReader(stream,Encoding.UTF8,true))
                    return reader.ReadToEnd().Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries)
                        .Select(z=>z.Trim().Split('|')).Where(x=>x.Length==3&&AutoEntry.SafeSkin(x[1])).ToArray();
            }
        }
        internal static bool Valid(string id,string paint){
            if(string.IsNullOrEmpty(paint))return true;
            if(rows.Any(z=>z[0]==id&&z[1]==paint))return true;
            return AutoEntry.SafeSkin(paint)&&Garage.SkinsFor(id).Contains(paint);
        }
        internal static string Name(string id,string paint){
            var row=rows.FirstOrDefault(z=>z[0]==id&&(string.IsNullOrEmpty(paint)||z[1]==paint));
            if(row!=null)return row[2];
            return ModCatalog.SkinLabel(id,paint);
        }
    }
    Label hostChoice;
    Button confirmChoice;
    static string Receive(NetworkStream s){
        s.ReadTimeout=2200;
        var buf=new System.Collections.Generic.List<byte>(256);
        var clock=Stopwatch.StartNew();
        while(buf.Count<8192 && clock.ElapsedMilliseconds<2500){
            int c=s.ReadByte();
            if(c<0)break;
            if(c==10)return Encoding.UTF8.GetString(buf.ToArray()).TrimEnd('\r');
            if(c<32&&c!=13)break;
            buf.Add((byte)c);
        }
        throw new IOException("选车响应中断");
    }
    static void Send(NetworkStream s,string text){
        s.WriteTimeout=1400;
        byte[] data=Encoding.UTF8.GetBytes(text+"\n");
        s.Write(data,0,data.Length);
    }
    void WaitSelection(RaceSettings r){
        if(selected=="silverstone"||r["Order"]!=0||r["Reverse"]!=0)
            throw new Exception("分头选车请使用纽北或斯帕、手动发车位和常规循环。");
        string ticket=Guid.NewGuid().ToString("N");
        bool dynamicRoom=GroupStore.IsDynamic(selected)||r.Course.LocalMod||!Garage.IsBuiltIn(r.hostModel)||!Garage.IsBuiltIn(r.guestModel);
        bool require5=dynamicRoom||selected=="tcr"||selected=="lmp2"||r.aiCount!=15||r.trackKey!=TrackData.Default(selected);
        if(!Allowed32(selected,r.hostModel)||!Allowed32(selected,r.guestModel))
            throw new InvalidDataException("预选车辆与当前组别不符，请重新选择。");
        if(!Paint32.Valid(r.hostModel,r.hostSkin)||!Paint32.Valid(r.guestModel,r.guestSkin))
            throw new InvalidDataException("预选涂装与车库不符，请重新选择。");
        string oldGuest=r.guestModel==r.hostModel?street32.First(k=>k!=r.hostModel):r.guestModel;
        string offer=string.Join("|",new object[]{"NJ3",ticket,selected,r.hostModel,r.hostSlot,oldGuest,r.guestSlot,r["Laps"]});
        string offer32=string.Join("|",new object[]{"NJ32",ticket,selected,r.hostModel,r.hostSlot,r.guestModel,r.guestSlot,r["Laps"],
            Paint32.Valid(r.hostModel,r.hostSkin)?r.hostSkin:"",Paint32.Valid(r.guestModel,r.guestSkin)?r.guestSkin:""});
        // The first ten fields stay in their v3.2 order. Only NJ5/NJ7 adds grid size & dynamic pool.
        string offer5="NJ5"+offer32.Substring(4)+"|"+r.Total.ToString(System.Globalization.CultureInfo.InvariantCulture)+"|"+r.trackKey;
        if(dynamicRoom){
            string poolSpec="*";
            var grp=GroupStore.Find(selected);
            if(grp!=null&&grp.cars!=null&&grp.cars.Length>0){
                string[] choices=Garage.PlayerPool(grp);
                if(choices.Length>0&&choices.Length<=80)poolSpec=string.Join(",",choices);
            }
            offer5="NJ7"+offer32.Substring(4)+"|"+r.Total.ToString(System.Globalization.CultureInfo.InvariantCulture)+"|"+r.trackKey+"|"+poolSpec;
        }
        var listener=new TcpListener(IPAddress.Loopback,PickPort);
        listener.ExclusiveAddressUse=true;
        listener.Start(4);
        using(var state=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\NJRaceV3Pick_"+Process.GetCurrentProcess().Id)){
            try{
                Save("等朋友选车    "+r.hostModel+"   P"+r.hostSlot);
                Post(delegate{
                    ui.title.Text=r.Course.FullName+"    /    P"+r.hostSlot+"   "+Garage.Short(r.hostModel);
                    ui.info.Text="2 位车手    /    "+r.aiCount+" 辆 AI    /    "+r["Laps"]+" 圈";
                    ui.UpdateCar();
                    ui.serverLine.Text="等待朋友选择车辆、涂装和发车位";
                    ui.network.Text="选车大厅已开放";ui.network.ForeColor=green;
                    ui.detail.Text=selected=="lmp2"?"请朋友点「加入朋友」并安装相同的 ORECA 07 四车包。":require5?"请让朋友点「加入朋友」，确认选择后自动开房。":"朋友确认后会自动开房。";
                    ui.note.Text="改选车型或顺位后，点击「换配置重开」重新邀请。";
                });
                var sw=Stopwatch.StartNew();
                while(!stopping){
                    EnsureNetwork();
                    if(test&&sw.Elapsed.TotalSeconds>75)throw new Exception("选车超时");
                    if(!listener.Server.Poll(150000,SelectMode.SelectRead)||stopping)continue;
                    try{
                        using(var client=listener.AcceptTcpClient())
                        using(var s=client.GetStream()){
                            client.NoDelay=true;
                            string command=Receive(s);
                            if(command=="NJ5?"){Send(s,offer5);continue;}
                            if(require5&&(command=="NJ32?"||command=="NJ3?")){
                                Send(s,"UPGRADE5");
                                Post(delegate{ui.detail.Text="请给朋友发送同一份双端安装包。";});
                                continue;
                            }
                            if(command=="NJ32?"){Send(s,offer32);continue;}
                            if(command=="NJ3?"){
                                Send(s,offer);
                                if(selected=="nls")Post(delegate{ui.note.Text="朋友是旧版，请选 GT-R 组的新车型，请使用新版车手端。";});
                                continue;
                            }
                            var x=command.Split('|');int pos;
                            bool v5=x.Length==5&&x[0]=="PICK5";
                            bool v32=v5||x.Length==5&&x[0]=="PICK32";
                            if((require5&&!v5)||(!v32&&(x.Length!=4||x[0]!="PICK"))||x[1]!=ticket||!Garage.All.ContainsKey(x[2])||!Allowed32(selected,x[2])||!RaceSettings.Allowed(selected,x[2])||
                               !int.TryParse(x[3],out pos)||pos<1||pos>r.Total||pos==r.hostSlot||
                               (v5&&string.IsNullOrEmpty(x[4]))||
                               (v32&&(!Paint32.Valid(x[2],x[4])||(x[4]!=""&&!Garage.SkinsFor(x[2]).Contains(x[4]))))){
                                Send(s,"NO");
                                if(!v32&&selected=="nls")Post(delegate{ui.detail.Text="朋友选车无效，请选择 GT-R 组的新车型，请使用新版车手端。";});
                                continue;
                            }
                            r.guestSkin=v32?x[4]:(x[2]==r.guestModel?r.guestSkin:"");
                            r.guestModel=x[2];r.guestSlot=pos;
                            try{Send(s,"OK|"+ticket);}catch(IOException){}
                            Post(delegate{ui.network.Text="朋友已确认   ·   P"+pos+"  "+Garage.Short(r.guestModel);ui.note.Text="选车完成，正在开房…";});
                            return;
                        }
                    }catch(IOException){}catch(SocketException){}
                }
                throw new OperationCanceledException();
            }finally{listener.Stop();}
        }
    }
    string Exchange(string command){
        using(var c=new TcpClient()){
            c.NoDelay=true;
            if(!c.ConnectAsync(IPAddress.Parse(ip),PickPort).Wait(1100))return "";
            using(var s=c.GetStream()){Send(s,command);return Receive(s);}
        }
    }
    bool GetOffer(out string message){
        message="";if(host||stopping)return false;
        try{
            string ask=submit;
            if(ask!=""){
                string result=Exchange(ask);
                if(result=="OK|"+ask.Split('|')[1]){
                    accepted=ask.Split('|')[1];submit="";
                    Post(delegate{ui.HideSelection();ui.note.Text="已确认，正在等待自动入场。";});
                    message="已确认，等房主启动比赛";return true;
                }
                submit="";
                if(!test)Post(delegate{ui.confirmChoice.Enabled=true;ui.note.Text="该选项不可用。请重新选车、颜色与发车位。";});
            }
            string reply=Exchange("NJ5?");
            if(reply=="LOBBY6")return ReadSeats(out message);
            humans=2;
            if(reply=="NO")reply=Exchange("NJ32?");
            if(reply=="NO")reply=Exchange("NJ3?");
            if(string.IsNullOrEmpty(reply)||reply=="NO"||reply=="UPGRADE5")return false;
            string[] x=reply.Split('|');
            bool v7=x.Length==13&&x[0]=="NJ7";
            bool v5=v7||(x.Length==12&&x[0]=="NJ5");
            bool v32=v5||(x.Length==10&&x[0]=="NJ32");
            if(!v32&&(x.Length!=8||x[0]!="NJ3"))return false;
            int p1,p2,l,total=17;
            bool validGroup=v7?Regex.IsMatch(x[2],@"^[a-z0-9_]{2,36}$"):Array.IndexOf(RaceSettings.ids,x[2])>=0;
            if((v5&&TrackData.Find(x[11])==null)||!Regex.IsMatch(x[1],"^[a-f0-9]{32}$")||
                (v5&&(!int.TryParse(x[10],out total)||total<2||total>RaceSettings.MaxAI+2))||
                !validGroup||x[2]=="silverstone"||(!v5&&(x[2]=="tcr"||x[2]=="lmp2"))||
                (!v7&&(!Allowed32(x[2],x[3])||!Allowed32(x[2],x[5])))||
                (v7&&(!Garage.All.ContainsKey(x[3])||!Garage.All.ContainsKey(x[5])))||(!v32&&x[3]==x[5])||
                (v32&&(!Paint32.Valid(x[3],x[8])||!Paint32.Valid(x[5],x[9])))||
                !int.TryParse(x[4],out p1)||!int.TryParse(x[6],out p2)||p1<1||p2<1||p1>total||p2>total||p1==p2||
                !int.TryParse(x[7],out l)||l<1||l>150)return false;
            track=v5?x[11]:TrackData.Default(x[2]);currentAI=total-2;laps=l;
            if(x[2]=="tcr")VerifyTcr(x[1]);
            if(x[2]=="lmp2"){
                if(!ValidLmpSkin(x[3],x[8])||!ValidLmpSkin(x[5],x[9]))return false;
                VerifyLmp(x[1]);
            }
            if(test){
                string action=(v5?"PICK5|":v32?"PICK32|":"PICK|")+x[1]+"|";
                string paint=v32?"|"+x[9]:"";
                if(testingPicks==0){
                    foreach(string pick in new[]{x[5]+"|"+p1+paint,x[5]+"|"+(total+1)+paint,"outside_car|"+p2+paint})
                        if(Exchange(action+pick)!="NO")throw new Exception("错误选车应被拒绝");
                    if(v32){
                        if(Exchange(action+x[3]+"|"+p2+"|bad_skin_x")!="NO")throw new Exception("错误涂装应被拒绝");
                        string wrong=x[2]=="tcr"?street32[0]:RaceSettings.Touring[0];
                        var wrongColor=Paint32.rows.First(z=>z[0]==wrong)[1];
                        if(Exchange(action+wrong+"|"+p2+"|"+wrongColor)!="NO")throw new Exception("跨组车辆应被拒绝");
                    }
                    ++testingPicks;
                }
                if(v32){
                    string model=x[3];
                    string color=model=="ks_nissan_gtr"?"solid_red":Paint32.rows.Where(z=>z[0]==model&&z[1]!=x[8]).Select(z=>z[1]).FirstOrDefault()??x[8];
                    submit=action+model+"|"+p2+"|"+color;
                }else submit=action+x[5]+"|"+p2;
            }else Post(delegate{ui.ShowSelection(x);});
            message="已连接选车大厅，请确认自己的车型和发车位";return true;
        }catch(SocketException){}catch(IOException){}catch(AggregateException){}
        if(submit!=""&&!test){submit="";Post(delegate{ui.confirmChoice.Enabled=true;ui.note.Text="未收到确认，连接恢复后请重试。";});}
        return false;
    }
    CarImage preview;
    void MakeSelection(){
        choice=Theme.PanelAt(this,475,0,369,414);choice.Visible=false;choice.BringToFront();
        hostChoice=Theme.LabelAt(choice,"",17,7,335,44,9.5f,true,white);
        preview=Theme.Add(choice,new CarImage(),17,54,335,165);
        myCar=Theme.Drop(choice,new string[0],17,233,335);
        myPosition=Theme.Drop(choice,new string[0],247,278,105);
        mySkin=Theme.Drop(choice,new string[0],17,278,220);mySkin.DropDownWidth=332;myCar.DropDownWidth=365;
        myCar.SelectedIndexChanged+=(o,e)=>LoadPaint32();
        mySkin.SelectedIndexChanged+=(o,e)=>{
            if(myCar.SelectedIndex>=0&&mySkin.SelectedIndex>=0&&pickSkins!=null&&mySkin.SelectedIndex<pickSkins.Length)
                preview.ShowCar(options[myCar.SelectedIndex],pickSkins[mySkin.SelectedIndex]);
        };
        confirmChoice=Theme.Btn(choice,"确认选择并进入比赛",17,350,335,44,delegate{
            if(shownOffer==""||myCar.SelectedIndex<0||myPosition.SelectedIndex<0)return;
            bool v5=currentOffer[0]=="NJ5"||currentOffer[0]=="NJ7",v32=v5||currentOffer[0]=="NJ32";
            string paint=v32&&mySkin.SelectedIndex>=0?pickSkins[mySkin.SelectedIndex]:"";
            submit=(v5?"PICK5|":v32?"PICK32|":"PICK|")+shownOffer+"|"+options[myCar.SelectedIndex]+"|"+positions[myPosition.SelectedIndex]+(v32?"|"+paint:"");
            confirmChoice.Enabled=false;note.Text="正在提交选择…";
        },true);
    }
    void LoadPaint32(){
        mySkin.BeginUpdate();try{mySkin.Items.Clear();
        if(currentOffer==null||myCar.SelectedIndex<0)return;
        if(currentOffer[0]=="NJ3"){
            pickSkins=new[]{""};mySkin.Items.Add("旧版房主指定涂装");mySkin.SelectedIndex=0;mySkin.Enabled=false;
            pickSkins=new[]{""};return;
        }
        string model=options[myCar.SelectedIndex];
        var paints=Paint32.rows.Where(z=>z[0]==model).ToArray();
        if(paints.Length>0){
            pickSkins=paints.Select(z=>z[1]).ToArray();
            foreach(var z in paints)mySkin.Items.Add(z[2]);
        }else{
            var localSkins=Garage.SkinsFor(model);
            if(localSkins.Length==0){
                mySkin.Items.Add("车身颜色   ·   原厂默认");mySkin.SelectedIndex=0;mySkin.Enabled=false;
                pickSkins=new[]{""};return;
            }
            pickSkins=localSkins;
            foreach(var sk in localSkins)mySkin.Items.Add(ModCatalog.SkinLabel(model,sk));
        }
        int idx=Array.IndexOf(pickSkins,currentOffer[9]);
        if(idx<0)idx=0;
        int hostPaint=Math.Max(0,Array.IndexOf(pickSkins,currentOffer[8]));
        if(model==currentOffer[3]&&idx==hostPaint&&pickSkins.Length>1)
            idx=(idx+1)%pickSkins.Length;
        mySkin.SelectedIndex=idx;mySkin.Enabled=true;
        }finally{mySkin.EndUpdate();}
    }
    string[] options;
    int[] positions;
    void ShowSelection(string[] x){
        if(shownOffer==x[1]||accepted==x[1])return;
        if(seatPanel!=null)seatPanel.Visible=false;
        shownOffer=x[1];eventId=x[2];submit="";
        int skip=int.Parse(x[4]);
        bool v7=x[0]=="NJ7",v5=v7||x[0]=="NJ5",v32=v5||x[0]=="NJ32";currentOffer=x;
        int total=v5?int.Parse(x[10]):17;
        currentAI=total-2;
        if(v7){
            string spec=x.Length>12?x[12]:"*";
            if(spec=="*")options=Garage.All.Keys.OrderBy(CarTitle,StringComparer.OrdinalIgnoreCase).ToArray();
            else options=spec.Split(',').Where(k=>Garage.All.ContainsKey(k)).OrderBy(CarTitle,StringComparer.OrdinalIgnoreCase).ToArray();
            if(options.Length==0)options=new[]{x[3],x[5]}.Distinct().Where(k=>Garage.All.ContainsKey(k)).ToArray();
        }else options=labels.Keys.Where(k=>Allowed32(x[2],k)&&(v32||k!=x[3])).OrderBy(CarTitle).ToArray();
        RequiredModels=x[2]=="lmp2"?RaceSettings.Prototypes:x[2]=="tcr"?RaceSettings.Touring:x[2]=="nls"?RaceSettings.Supercars:new[]{x[3],x[5]};
        positions=Enumerable.Range(1,total).Where(k=>k!=skip).ToArray();
        myCar.BeginUpdate();myPosition.BeginUpdate();try{
        myCar.Items.Clear();myPosition.Items.Clear();
        foreach(string id in options)myCar.Items.Add(CarTitle(id)+"   ·   "+CarShift(id));
        foreach(int p in positions)myPosition.Items.Add("发车  P"+p);
        myCar.SelectedIndex=Math.Max(0,Array.IndexOf(options,x[5]));myPosition.SelectedIndex=Math.Max(0,Array.IndexOf(positions,int.Parse(x[6])));
        }finally{myPosition.EndUpdate();myCar.EndUpdate();}
        hostChoice.Text="房主 P"+skip+"   "+CarTitle(x[3])+(v32?"  ·  "+Paint32.Name(x[3],x[8]).Split('·')[0]:"");
        note.Text=v32?"可选同款车。共 "+total+" 个发车位，已排除房主车位。确认后自动进入。":"旧版房主不支持同款和自选颜色，请选另一款车。";
        overview.Visible=false;choice.Visible=confirmChoice.Enabled=true;choice.BringToFront();
    }
    void HideSelection(){
        if(hostChoice==null)return;
        if(shownOffer==""&&Visible)return;
        shownOffer="";
        if(seatPanel!=null)seatPanel.Visible=false;
        seatRequest=seatListKey="";
        choice.Visible=false;overview.Visible=true;
    }
}












