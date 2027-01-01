using System;
using System.Reflection;
using System.Text;
using UkagakaBangumi;

static class QuipMemoryTest
{
    static int count;
    static readonly DateTime Start=new DateTime(2026,3,1,9,0,0);
    const string App="SyntheticEditor";
    const string Category="编程开发";
    const uint Pid=123456;
    const string PrivateLine="折腾半天究竟省了多少成本？PRIVATE_NEVER_LEAVE_THIS_PROCESS";
    static void Check(bool value,string name)
    {
        if(!value)throw new Exception(name);
        Console.WriteLine("PASS "+name);count++;
    }
    static void Labels()
    {
        string tag;
        const string two="[tease]候选甲\n[calm]候选乙";
        Check(AiQuipMemory.Extract(two,out tag)==two && tag=="","legacy output preserved");
        Check(AiQuipMemory.Extract("[SKIP]",out tag)=="[SKIP]" && tag=="","legacy silence preserved");
        Check(AiQuipMemory.Extract(" \n[task:test]\r\n"+two+"\n",out tag)==two && tag=="test","strict separate metadata line");
        Check(AiQuipMemory.Extract("[task:debug]\n[SKIP]",out tag)=="[SKIP]" && tag=="","silence no metadata");
        foreach(string code in new[]{"debug","test","pass","code","pick","watch","card","route","play","forum","reply","read","compare","write","edit","draw","design"}){
            string label=AiQuipMemory.Label(code);
            Check(AiQuipMemory.Extract("[task:"+code+"]\n"+two,out tag)==two &&
                tag==code && label!="" && AiQuipMemory.Instructions.Contains(code+"="+label),"documented tag "+code);
        }
        Check(AiQuipMemory.Label("bad")==""
            && AiQuipMemory.Label("debug\n")==""
            && AiQuipMemory.Label(null)=="","untrusted label not displayed");
        foreach(string bad in new[]{null,"","[task:debug]","[task:]\n短评","[task:reply]同一行",
            "[task:debug]\n[task:pass]\n短评","[task:debug]suffix\n短评",
            "[task:x]\n短评","[task:debug|secret]\n短评","[task:debug]\n[task:echo]",
            "短评\n[task:debug]","[TASK:PASS]\n短评","[task:"+new string('a',2000)+"]\n短评"}){
            Check(AiQuipMemory.Extract(bad,out tag)=="" && tag=="","unknown or malformed tag fails closed");
        }
    }
    static void Put(AiQuipMemory m,string code,int elapsed)
    {
        m.Remember(App,Pid,Category,code,PrivateLine,Start.AddSeconds(elapsed));
    }
    static string Hint(AiQuipMemory m,int elapsed)
    {
        return m.Hint(App,Pid,Category,Start.AddSeconds(elapsed));
    }
    static void Continuity()
    {
        var m=new AiQuipMemory();
        Check(m.Count==0 && Hint(m,0)=="","fresh session no history");
        Put(m,"debug",0);
        Check(m.Count==1 && Hint(m,1)=="" && Hint(m,14)=="","no instant re-use");
        string text=Hint(m,300);
        Check(text.Contains("排错") && text.Contains("假设") && text.Contains("无关"),"first recall five minutes later is tentative");
        Check(text.Contains("成本") && !text.Contains(PrivateLine) && !text.Contains("PRIVATE") && !text.Contains("Synthetic") &&
            !text.Contains("123456") && !text.Contains(Category),"only fixed task and angle leave the component");
        Check(Hint(m,301)=="","rapid retry cannot duplicate cue");
        Put(m,"test",305);
        text=Hint(m,600);
        Check(text.Contains("排错") && text.Contains("测试") && !text.Contains("通过"),"debug to retest without assuming success");
        Put(m,"pass",605);
        text=Hint(m,900);
        Check(text.Contains("测试通过") && !text.Contains("排错") && text.Contains("可能"),"bounded retest to pass");
        Put(m,"forum",905);
        text=Hint(m,1200);
        Check(text.Contains("读帖") && !text.Contains("测试"),"unrelated task drops previous chain immediately");
        Put(m,"reply",1205);
        text=Hint(m,1500);
        Check(text.Contains("讨论回帖") && text.Contains("读帖"),"forum to reply");
        Put(m,"pick",1505);Put(m,"watch",1535);
        text=Hint(m,1565);
        Check(text.Contains("选片") && text.Contains("观看") && !text.Contains("讨论"),"selection to watching");
        Put(m,"card",1570);Put(m,"route",1600);
        text=Hint(m,1630);
        Check(text.Contains("选牌") && text.Contains("路线") && !text.Contains("观看"),"game decisions");
        Put(m,"route",1635);
        Check(Hint(m,1665).Contains("持续"),"same topic avoids false transition");
        Put(m,"",1670);
        Check(m.Count==0 && Hint(m,1710)=="","successful unclassified line ends continuity");
    }
    static void Isolation()
    {
        var m=new AiQuipMemory();
        Put(m,"code",0);
        Check(m.Hint("Different",42,"音乐播放",Start.AddMinutes(1))=="","no hint while away");
        m.Remember("Different",42,"音乐播放","read","无关的短评",Start.AddMinutes(1));
        Check(m.Count==2 && Hint(m,120).Contains("编写代码"),"short switch and return");
        Check(m.Hint(App,85,Category,Start.AddMinutes(3))=="","same app different PID");
        Check(m.Hint("syntheticeditor.EXE",Pid,Category,Start.AddMinutes(4)).Contains("编写代码"),"normalized app name");
        Check(m.Hint("Different",Pid,Category,Start.AddMinutes(5))=="" && Hint(m,330)=="","PID reuse invalidates stale thread");
        Put(m,"test",340);
        Check(m.Hint(App,Pid,"网页浏览",Start.AddMinutes(6))=="" && Hint(m,390)=="","category reassignment clears thread");
        m.Clear();
        Put(m,"debug",0);Put(m,"test",900);
        string stage=Hint(m,1200);
        Check(stage.Contains("测试") && !stage.Contains("排错"),"stale first stage not carried forward by later work");
        m.Clear();m.Clear();
        Check(m.Count==0 && Hint(m,480)=="","disable or role change clears all slots");
        Put(m,"debug",500);
        m.Expire(Start.AddSeconds(1699));
        Check(m.Count==1,"not expired early");
        m.Expire(Start.AddSeconds(1700));
        Check(m.Count==0 && Hint(m,1701)=="","expired despite intervening hint checks");
        Put(m,"debug",1750);
        Check(Hint(m,1749)=="" && m.Count==0,"clock rollback invalidates current history");
        m.Clear();
        for(uint id=1;id<=4;id++)m.Remember("same",id,"其他应用","design","布局随想",Start.AddSeconds(id));
        Check(m.Count==3 && m.Hint("same",1,"其他应用",Start.AddMinutes(2))=="","bounded slots evict oldest");
        Check(m.Hint("same",2,"其他应用",Start.AddMinutes(3)).Contains("设计"),"other slots survive eviction");
        m.Clear();
        m.Remember(App,0,Category,"pass",PrivateLine,Start);
        m.Remember("bad/name",Pid,Category,"pass",PrivateLine,Start);
        m.Remember(App,Pid,"untrusted","pass",PrivateLine,Start);
        m.Remember(App,Pid,Category,"debug\nSECRET",PrivateLine,Start);
        m.Remember(App,Pid,Category,"pass","",Start);
        Check(m.Count==0,"missing identity, injected tag or blank line ignored");
        Put(m,"reply",1);
        m.Remember(App,Pid,Category,"debug\nSECRET","Some random text",Start.AddSeconds(4));
        Check(m.Count==0,"invalid metadata never extends prior topic");
    }
    static void Safety()
    {
        var contextual=new AiQuipMemory();
        contextual.Remember(App,Pid,Category,"forum","PRIVATE 办公室的排版规范比业绩更紧急。",Start);
        string echo=Hint(contextual,310);
        Check(echo.Contains("形式与实效") && !echo.Contains("PRIVATE") && !echo.Contains("办公室"),"carry over an abstract motif without copying any of the remark");
        var storage=typeof(AiQuipMemory).GetNestedType("Entry",BindingFlags.NonPublic);
        foreach(var field in storage.GetFields(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)){
            Check(field.FieldType!=typeof(string) && !field.FieldType.IsArray && !field.FieldType.IsPointer,
                "no raw strings or buffers in memory entry "+field.Name);
        }
        string[] examples={"成本","返工","明天","像","？","PRIVATE"};
        foreach(var example in examples){
            var m=new AiQuipMemory();
            m.Remember(App,Pid,"其他应用","debug","PRIVATE"+" 非常敏感"+example,Start);
            m.Remember(App,Pid,"其他应用","pass","PRIVATE"+" 非常敏感"+example,Start.AddSeconds(20));
            string cue=m.Hint(App,Pid,"其他应用",Start.AddSeconds(40));
            Check(cue.Length>0 && !cue.Contains("PRIVATE") && !cue.Contains("敏感") &&
                Encoding.UTF8.GetByteCount(cue)<=320,"bounded fixed vocabulary");
        }
    }
    static int Main()
    {
        try{
            Labels();Continuity();Isolation();Safety();
            Console.WriteLine("PASS "+count+" quip memory checks");return 0;
        }catch(Exception ex){Console.WriteLine("FAIL "+ex.Message);return 1;}
    }
}
