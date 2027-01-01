using System;
using System.Linq;
using UkagakaBangumi;

static class QuestionStateTest
{
    static readonly string S=new string('a',32),T=new string('b',32),U=new string('c',32),A=new string('d',32),B=new string('e',32);
    const long Zero=1800000000000;
    static int checks;
    static void Pass(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);checks++;}
    static AgentTracker tr;
    static bool Observe(string kind,int when,string id=null,string turn=null)
    {return tr.ObserveQuestion(kind,S,turn??T,id,Zero+when,Zero+when);}
    static void Push(string state,int when,string turn=null)
    {tr.Push(new AgentSignal{Source="codex",Session=S,Turn=turn??T,State=state,At=Zero+when});}
    static AgentNotice Row(int time){return tr.Snapshot(Zero+time).Single();}
    static int Poll(int time){return tr.Poll(Zero+time).Count;}
    static void Ask(){tr=new AgentTracker();Observe("start",0);Observe("ask",100,A);}
    static void Verify(int when){tr.ConfirmWait("codex",S,T,"waiting_input",Zero+when);}
    static void Run()
    {
        Ask();
        Pass(Row(200).State=="waiting_input" && Row(200).AsyncId==A && Row(200).StartedAt==Zero,"structured ask without initial hook");
        Pass(!Observe("ask",500,A) && Poll(10099)==0,"repeated file notification does not restart wait");
        Push("request_reported",3000);Push("resumed",5000);
        Pass(Row(10100).AsyncId==A && Poll(10100)==1,"nonblocking tool return and unrelated permission do not clear");
        tr.MarkWaitHandled(Row(10100));
        Pass(Poll(121000)==0 && Row(121000).State=="waiting_input","long active turn no repeat");
        Pass(!Observe("reply",122000,B)&&!Observe("reply",122001,A,U) && Row(122003).AsyncId==A,"unrelated reply cannot dismiss");
        Observe("reply",122020,A);
        Pass(Row(122021).State=="resumed" && Row(122021).AnsweredAsync && Poll(122022)==0,"matching answer retracts");
        Pass(!Observe("ask",122023,A) && Poll(143000)==0,"duplicated solved request never reappears");
        Push("completed",143001);
        Pass(Poll(146001)==1 && Row(146001).State=="completed","normal completion survives");
        Ask();Observe("reply",101,A);
        Pass(Poll(20000)==0 && Row(20001).AnsweredAsync,"fast reply silent");
        Observe("ask",21000,B);Pass(Poll(30999)==0 && Poll(31000)==1,"later distinct question can alert");
        Ask();Observe("ask",6000,B);Observe("reply",7000,A);
        Pass(Row(7500).AsyncId==B && Poll(10100)==0 && Poll(16000)==1,"parallel remainder uses own delay");
        tr.MarkWaitHandled(Row(16001));Observe("reply",17000,B);
        Pass(Row(17001).State=="resumed","final outstanding answer clears group");
        Ask();Observe("ask",1100,B);Pass(Poll(10100)==1,"coalesced first wait");
        tr.MarkWaitHandled(Row(10100));Observe("reply",10200,A);
        Pass(Poll(20200)==0 && Row(20200).State=="waiting_input","second open call preserved without duplicating group");
        Observe("reply",20201,B);Pass(Row(20202).State=="resumed","second call retired");
        Ask();Push("waiting_input",2200);Verify(10000);
        Pass(Poll(10100)==1 && Row(10100).AsyncId==A,"overlapping async and sync have a single delivery");
        tr.MarkWaitHandled(Row(10100));Observe("reply",10300,A);Verify(12000);
        Pass(Row(12200).AsyncId==null && Row(12200).State=="waiting_input" && Poll(12200)==0,"sync survives async reply without second bubble");
        Push("resumed",13000);Pass(Row(13000).State=="resumed","blocking tool finally returns");
        tr=new AgentTracker();Push("waiting_input",0);Verify(10000);Pass(Poll(10000)==1,"verified sync first");
        tr.MarkWaitHandled(Row(10000));Observe("ask",11000,B);Push("resumed",12000);
        Pass(Poll(24000)==0 && Row(24000).AsyncId==B,"async survives sync return without repeat");
        Ask();Pass(Poll(10100)==1,"async request entered a paused queue");
        Push("waiting_input",10200);Verify(10300);Observe("reply",10500,A);Verify(20100);
        Pass(Poll(20200)==1,"paused undelivered overlap preserves outstanding sync");
        Ask();Observe("start",8000,null,U);Pass(!tr.Snapshot(Zero+8500).Any(),"new turn without hook clears old pending");
        Ask();Observe("reply",7000,A);Observe("ask",7100,B);Push("request_reported",7200);
        Pass(Poll(17100)==1 && Row(17100).AsyncId==B,"later question is independent of an older reply");
        foreach(string terminal in new[]{"completed","cancelled","failed"})
        {Ask();Push(terminal,4000);Pass(Row(16000).State==terminal && !Observe("ask",17000,B),"no resurrection after "+terminal);}
        Ask();Observe("abort",5000);Pass(Row(11000).State=="cancelled" && Poll(11000)==0,"abort without hook");
        Ask();Observe("end",5000);Pass(Poll(13000)==0 && Row(13000).State!="waiting_input","turn end retires without false completion");
        Ask();Observe("lost",5000);Pass(Poll(14000)==0 && Row(14000).State=="unknown","archive or read gap suppresses");
        Ask();Push("started",5000,U);Pass(Row(8000).Turn==U && !Observe("ask",9000,A),"new turn replaces old");
        Ask();tr.Clear("codex");Pass(!tr.Snapshot(Zero+12000).Any() && Poll(12000)==0,"disabled or cleared");
        Ask();Pass(Poll(3600101)==0 && Row(3600101).State=="unknown","stale record fails silent");
        Console.WriteLine("PASS "+checks+" checks");
    }
    static int Main(){try{Run();return 0;}catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}}
}
