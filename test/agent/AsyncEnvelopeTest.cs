using System;
using System.Text;
using UkagakaBangumi;

// Pure fixtures, with no dependency on the user's profile or a running client.
static class AsyncEnvelopeTest
{
    const string Session="01234567-0000-7000-8000-abcdefabcdef";
    const string Turn="01234567-0000-7000-8000-abcdefabcdea";
    const string Call="call_1aB-234_5";
    const string Stamp="2027-01-01T00:00:00.123Z";
    const long Epoch=1798761600123L;
    static int count;
    static string Quote(string s)
    {
        return "\""+s.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\n","\\n").Replace("\r","\\r")+"\"";
    }
    static string Event(string payload)
    {
        return "{\"timestamp\":\""+Stamp+"\",\"ordinal\":9069,\"type\":\"event_msg\",\"payload\":"+payload+"}";
    }
    static string Item(string item)
    {
        return Event("{\"type\":\"item_completed\",\"thread_id\":"+Quote(Session)+",\"turn_id\":"+Quote(Turn)+
            ",\"item\":"+item+",\"started_at_ms\":1798761600122,\"completed_at_ms\":1798761600123}");
    }
    static string Ask(string qs)
    {
        return Item("{\"type\":\"AgentMessage\",\"id\":"+Quote(Call)+",\"content\":[{\"type\":\"Text\",\"text\":"+
            Quote("请选择？\n- 收到\n- 继续")+"}],\"phase\":\"final_answer\",\"delivery\":\"async\",\"questions\":"+qs+"}");
    }
    static string User(string text)
    {
        return Item("{\"type\":\"UserMessage\",\"id\":\"abc\",\"client_id\":\"123\",\"content\":[{\"type\":\"text\",\"text\":"+
            Quote(text)+",\"text_elements\":[]}]}");
    }
    static string ReplyRow(string key,int index)
    {
        return "{\"questionItemId\":"+Quote("[\"request_user_input_async\",\""+key+"\","+index+"]")+
            ",\"question\":"+Quote("它包含 \"引号\" 和 [符号]")+",\"answer\":"+Quote("A\n\\和 }\"]") + "}";
    }
    static string Wrapped(string row)
    {
        return "<send_user_message_question_reply>\n["+row+"]\n</send_user_message_question_reply>\n";
    }
    static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception(name);
        count++;Console.WriteLine("PASS "+name);
    }
    static CodexAsyncEnvelope Parse(string row)
    {
        byte[] b=Encoding.UTF8.GetBytes("head\n"+row+"\nsuffix");
        return CodexAsyncEnvelope.Parse(b,5,b.Length-7);
    }
    static void Positive(string row,string kind,string name)
    {
        var evt=Parse(row);
        bool full=kind=="ask" || kind=="reply";
        Check(evt!=null && evt.Kind==kind && evt.Turn==Turn && evt.Session==(full?Session:null) &&
            evt.Call==(full?Call:null) && evt.At==Epoch,name);
    }
    static void Negative(string row,string name)
    {
        Check(Parse(row)==null,name);
    }
    static void Run()
    {
        string row=ReplyRow(Call,0),reply=User(Wrapped(row));
        string qs="[{\"title\":"+Quote("中文问题 }\n\"title\"")+ ",\"options\":[\"A\",\"B\"]}]";
        string ask=Ask(qs);
        Positive(ask,"ask","structured async question with options");
        Positive(ask+"\r","ask","raw CR suffix");
        Positive(ask.Replace(Stamp,"2027-01-01T08:00:00.123+08:00"),"ask","timestamp offset to UTC");
        Positive(ask.Replace("\"ordinal\":9069,",""),"ask","optional ordinal");
        Positive(Ask("[{\"title\":\"x\"},{\"title\":\"y\"}]"),"ask","free input questions without options");
        Positive(reply,"reply","nested escaped call tuple");
        Positive(User(Wrapped(row+","+ReplyRow(Call,1))),"reply","batch reply for one call");
        Positive(User(Wrapped(row).Replace("\n","\r\n")),"reply","CRLF in reply text");
        Positive(ask.Replace("\"async\"","\"\\u0061sync\""),"ask","JSON escaped mode");
        foreach(string v in new[]{"task_started","task_complete","turn_aborted"})
            Positive(Event("{\"type\":"+Quote(v)+",\"turn_id\":"+Quote(Turn)+"}"),
                v=="task_started"?"start":v=="task_complete"?"end":"abort","lifecycle "+v);
        Negative(ask.Replace("event_msg","response_item"),"wrong outer type");
        Negative(ask.Replace("item_completed","item_started"),"unfinished item");
        Negative(ask.Replace("AgentMessage","OtherMessage"),"wrong item");
        Negative(ask.Replace("\"async\"","\"sync\""),"synchronous delivery");
        Negative(ask.Replace("\"delivery\":\"async\"","\"nested\":{\"delivery\":\"async\"}"),"nested delivery does not count");
        Negative(ask.Replace("\"delivery\":\"async\"","\"delivery\":\"sync\",\"delivery\":\"async\""),"duplicate delivery");
        Negative(Ask("[]"),"empty questions");
        Negative(Ask("[false]"),"invalid question item");
        Negative(Ask("[{\"title\":\"\"}]"),"empty title");
        Negative(Ask(Quote(qs)),"stringified questions");
        Negative(ask.Replace(Quote(Call),"\"call_\""),"empty call suffix");
        Negative(ask.Replace(Quote(Call),"\"other_1\""),"wrong id kind");
        Negative(ask.Replace(Quote(Call),Quote("call_"+new string('a',124))),"oversized id");
        Negative(ask.Replace(Turn,""),"missing turn");
        Negative(ask.Replace(Session,""),"missing session");
        Negative(ask.Replace(Stamp,"2027-02-30T00:00:00.123Z"),"invalid stamp");
        Negative(ask.Replace(Stamp,"2027-01-01T00:00:00.123"),"timezone absent");
        Negative(reply.Replace("request_user_input_async","request_user_input"),"not an async reply");
        Negative(User("quoted "+Wrapped(row)),"quoted question reply");
        Negative(User(Wrapped(row)+"example"),"trailing text");
        Negative(User(Wrapped(row).Replace("</send_user_message_question_reply>","")),"truncated wrapper");
        Negative(User(Wrapped(row+","+ReplyRow("call_different",1))),"mixed call ids");
        Negative(User(Wrapped(row.Replace("questionItemId","unknown"))),"fake key");
        Negative(User(Wrapped(ReplyRow(Call,-1))),"negative question index");
        Negative(User(Wrapped(row.Replace("\"answer\":","\"note\":"))),"no answer field");
        Negative(User(ask),"quoted event in ordinary user text");
        Negative(User(Wrapped(row)).Replace("\"type\":\"text\"","\"type\":\"image\""),"text in nontext block");
        Negative(ask.Replace("9069","9069\n"),"crosses a physical line");
        Negative(ask+reply,"concatenated JSON");
        Negative(ask.Substring(0,ask.Length-1),"incomplete record");
        Negative(ask.Replace("9069","00"),"malformed number");
        Negative(ask.Replace("9069",new string('[',40)+new string(']',40)),"excessive nesting");
        Negative(Ask("[{\"title\":"+Quote(new string('a',128*1024))+"}]"),"128 KiB limit");
        Check(CodexAsyncEnvelope.Parse(null,0,1)==null && CodexAsyncEnvelope.Parse(new byte[2],1,3)==null &&
              CodexAsyncEnvelope.Parse(new byte[2],-1,0)==null,"invalid buffer ranges");
        var raw=Encoding.UTF8.GetBytes(reply);
        for(int i=0;i<raw.Length;i++)if(CodexAsyncEnvelope.Parse(raw,0,i)!=null)throw new Exception("partial record");
        Check(true,"all partial prefixes are ignored");
    }
    static int Main()
    {
        try{Run();Console.WriteLine("PASS "+count+" envelope checks");return 0;}
        catch(Exception ex){Console.Error.WriteLine("FAIL "+ex.Message);return 1;}
    }
}
