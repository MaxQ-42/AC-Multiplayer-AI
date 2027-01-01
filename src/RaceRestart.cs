using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
internal static class RaceRestart {
    public static T Exclusive<T>(Func<T> action){
        using(var token=new Mutex(false,@"Local\NJControl31HostCommand")){
            bool owned=false;
            try{
                try{owned=token.WaitOne(0);}catch(AbandonedMutexException){owned=true;}
                if(!owned)throw new IOException("房主端正在处理另一条指令，请稍候。");
                return action();
            }finally{if(owned)token.ReleaseMutex();}
        }
    }
    public static Task<string> Now(Func<bool> isActive){
        return Task.Run(()=> {
            try{return Exclusive(()=>Send(isActive));}
            catch(Exception e){return "重赛未确认。"+e.Message;}
        });
    }
    static string Send(Func<bool> isActive){
        if(!isActive())return "请在当前开房的电脑上操作，等待全体真人车手进入正赛。";
        string dir=Path.Combine(AppFiles.Root,"engine");
        string nonce=Guid.NewGuid().ToString("N");
        string req=Path.Combine(dir,"nj-live.req"),res=Path.Combine(dir,"nj-live.res"),tmp=req+"."+nonce+".tmp";
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var b=Encoding.ASCII.GetBytes(nonce+"|RESTART");f.Write(b,0,b.Length);f.Flush(true);
            }
            if(!isActive())return "房间已变化，本次未发送。";
            if(File.Exists(req))File.Replace(tmp,req,null);else File.Move(tmp,req);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
        for(int i=0;i<60;i++){
            Thread.Sleep(100);
            string raw;
            try{raw=File.ReadAllText(res,Encoding.ASCII);}catch(IOException){continue;}
            var fields=raw.Split('|');
            if(fields.Length<3||fields[0]!=nonce)continue;
            if(fields[1]=="OK"&&fields[2]=="restart"&&fields.Length==5)
                return "已重新发车   ·   "+fields[3]+" 圈    "+fields[4]+" 秒倒计时    请保持连接";
            if(fields[1]=="WAIT")return "已请求，正在等待所有真人车手加载完成。";
            switch(fields[2]){
                case "not racing":return "等待区、练习或排位中。所有真人车手发车后可重赛。";
                case "not ready":return "需要所有真人车手都在正赛且加载完成，当前比赛未改。";
                case "countdown":return "已在发车倒计时，或刚请求过重赛。请勿连点。";
                case "not confirmed":return "未确认重赛状态，请看赛道上的倒计时。";
                default:return "服务器未确认重赛，请检查房主端版本和房间状态。";
            }
        }
        return "未收到重赛回执，请检查游戏内的倒计时，避免重复提交。";
    }
}
