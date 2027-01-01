#if QA
using System;
using System.Linq;
using System.IO;
partial class Race{
    public static void TestReservations(){
        var opt=RaceSettings.Load("tcr");opt.ResizeHumans(20);opt.ResizeGrid(4);opt.ForRoom("tcr");
        long id=76561197960265729L;
        var book=new SeatBook("tcr",opt,id);var challenge=book.Reply("SEATS6|"+(id+1)).Split('|')[1];
        for(int i=1;i<20;i++){
            var cmd="TAKE6|"+(id+i)+"|"+challenge+"|"+opt.HumanSlot(i);
            if(book.Reply(cmd)!="OK|"+challenge||book.Reply(cmd)!="OK|"+challenge||
               book.Reply("TAKE6|"+(id+99)+"|"+challenge+"|"+opt.HumanSlot(i))!="NO"||
               book.Reply("TAKE6|"+(id+i)+"|"+challenge+"|"+opt.hostSlot)!="NO")
                throw new Exception("Seat claim "+i);
        }
        if(book.Count!=20||book.Freeze().Distinct().Count()!=20||book.Reply("MINE6|"+(id+99))!="NO")throw new Exception("Invalid seats");
        for(int i=1;i<20;i++)if(book.Reply("MINE6|"+(id+i))!="P|"+opt.HumanSlot(i))throw new Exception("reconnect");
        var samples=new PathSamples();
        samples.Observe("a",true,20,0);samples.Observe("a",true,21,2000);
        if(!samples.Stable(true,2000)||samples.Stable(false,2000))throw new Exception("direct");
        samples.Observe("b",true,45,4000);
        if(samples.Stable(true,4000))throw new Exception("route switch");
        samples.Observe("b",true,46,6500);samples.Observe("b",true,44,13000);
        if(!samples.Stable(false,13000))throw new Exception("relay");
        samples.Observe("b",false,86,15000);
        if(samples.Stable(false,15000))throw new Exception("loss");
    }
    public void DemoSeats(){
        var rows=new[]{new Seat{Pos=2,Model="tcr_cupra_leon_competicion",Paint="25_CupraCompetitionteam"},new Seat{Pos=4,Model="tcr_audi_rs3_lms_2021",Paint="16_audi_SGP"}};
        humans=4;currentAI=15;
        ShowSeats("demo",Account(false,true),Guid.NewGuid().ToString("N"),rows,0,2);
        title.Text="赛前准备   /   选择你的车辆与发车位";info.Text=FieldText;
        serverLine.Text="已确认 2 / 4 位车手    ·    请选择席位";
        detail.Text="每位车手选择一辆预设车辆，全部确认后开赛。";network.Text="多人选座大厅";
    }
}
#endif

