// Compile this file with pet/AiProvider.cs as a separate console program.
// The entire fixture runs offline, only from a disposable project test directory.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using UkagakaBangumi;
using Map=System.Collections.Generic.Dictionary<string,object>;

static class ProviderTest
{
    const string Key="sk-offline-ukadesk-fixture";
    const string Secret="synthetic-private-text";
    const string D=AiProvider.DeepSeek,A=AiProvider.Astra;
    static int n;
    static string endpoint,sent;
    static JavaScriptSerializer json=new JavaScriptSerializer();
    static readonly AiMessage[] turns={new AiMessage("user","你好"),new AiMessage("assistant","邻座。"),new AiMessage("user","Next")};
    static void Pass(bool ok,string name)
    {
        if(!ok)throw new InvalidOperationException(name);
        Console.WriteLine("PASS "+name);n++;
    }
    static void Refuse(Action action,string name)
    {
        try{action();}
        catch(AiProviderException ex){
            Pass(!ex.Message.Contains(Key) && !ex.Message.Contains(Secret) && ex.InnerException==null,name);
            return;
        }
        throw new InvalidOperationException(name+" should fail");
    }
    sealed class Pieces:MemoryStream
    {
        internal Pieces(string value):base(Encoding.UTF8.GetBytes(value)){}
        public override int Read(byte[] buf,int offset,int count)
        {return base.Read(buf,offset,Math.Min(count,3));}
    }
    static void Mock(string data)
    {
        AiProvider.TestStream=(url,payload)=>{sent=payload;endpoint=url;return new Pieces(data);};
    }
    static AiReply Chat(string model,string level,Action<string> sink=null,int cap=2048)
    {
        return AiProvider.ChatAsync(model,Key,level,"Persona",turns,sink,CancellationToken.None,cap).GetAwaiter().GetResult();
    }
    static string Sse(object item){return "data: "+json.Serialize(item)+"\r\n\r\n";}
    static string Fire(string text)
    {return Sse(new {choices=new[]{new {delta=new {content=text}}}});}
    static string AstraText(string text)
    {return Sse(new{type="response.output_text.delta",delta=text});}
    static void Run()
    {
        var root=Environment.GetEnvironmentVariable("CODEX_PROJECT_TEMP");
        var dir=AppDomain.CurrentDomain.BaseDirectory;
        if(String.IsNullOrEmpty(root)||!dir.StartsWith(Path.Combine(root,"tmp","ukadesk-"),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Use a scratch subdirectory in the project temp root.");
        Environment.SetEnvironmentVariable("QA_OUT",dir);
        Mock("{\"data\":[{\"id\":\"deepseek-flash\"},{\"id\":\"deepseek-flash\"},{\"id\":\"invalid name\\n\"}]}");
        Pass(AiProvider.TestAsync(D,Key,CancellationToken.None).GetAwaiter().GetResult() &&
             endpoint=="https://api.deepseek.com/models" && sent==null,"DeepSeek read-only connectivity");
        Pass(AiProvider.ListModelsAsync(D,Key,CancellationToken.None).GetAwaiter().GetResult().Length==1,"filtered model identifiers");
        Pass(!AiProvider.TestAsync(A,Key,CancellationToken.None).GetAwaiter().GetResult() &&
             endpoint=="https://api.openai.com/v1/models" && sent==null,"Astra absent from visible models");
        Mock("{\"data\":[{\"id\":\"gpt-6.3-astra\"}]}");
        Pass(AiProvider.TestAsync(A,Key,CancellationToken.None).GetAwaiter().GetResult(),"Astra read-only connectivity");
        Mock("{}");
        Refuse(()=>AiProvider.ListModelsAsync(A,Key,CancellationToken.None).GetAwaiter().GetResult(),"invalid model list");
        Refuse(()=>AiProvider.Efforts("https://example.invalid/"),"custom targets refused");
        Refuse(()=>Chat(D,"medium"),"unmapped DeepSeek effort");
        Refuse(()=>Chat(A,"none"),"Astra no-thinking effort refused");
        Refuse(()=>Chat(A,"max",null,8193),"reject unbounded token limit");
        Refuse(()=>AiProvider.ChatAsync(D,Key,"low","",new[]{new AiMessage("tool",Secret)},null,CancellationToken.None),"tools not accepted");
        Refuse(()=>AiProvider.ChatAsync(A,Key,"low","",new[]{new AiMessage("user",new string('a',64001))},null,CancellationToken.None),"input cap");
        Refuse(()=>AiProvider.TestAsync(A,"foo\r\n"+Secret,CancellationToken.None).GetAwaiter().GetResult(),"header control character");
        string finish=Sse(new {choices=new[]{new {delta=new {},finish_reason="stop"}},usage=new {prompt_tokens=35,completion_tokens=18,prompt_cache_hit_tokens=12}});
        string terminal="data: [DONE]\n\n";
        string ds=": keepalive\r\n\r\n"+Sse(new {choices=new[]{new {delta=new {reasoning_content=Secret}}}})+Fire("邻座，")+Fire("在吗？")+finish+terminal;
        foreach(string level in new[]{"none","low","high","max"}){
            Mock(ds);var text=new StringBuilder();
            var answer=Chat(D,level,delta=>text.Append(delta));
            var req=(Map)json.DeserializeObject(sent);
            var messages=(IList)req["messages"];
            Pass(endpoint=="https://api.deepseek.com/chat/completions" && (string)req["model"]==D &&
                (bool)req["stream"] && (int)req["max_tokens"]==2048 &&
                (string)((Map)messages[0])["role"]=="system" && messages.Count==4 &&
                !req.ContainsKey("tools") && !sent.Contains(Key),"DeepSeek body "+level);
            Pass((string)((Map)req["thinking"])["type"]==(level=="none"?"disabled":"enabled") &&
                (level=="none"?!req.ContainsKey("reasoning_effort"):(string)req["reasoning_effort"]==level),
                "DeepSeek thinking "+level);
            Pass(answer.Text=="邻座，在吗？" && text.ToString()==answer.Text,"DeepSeek split UTF-8 and reasoning exclusion "+level);
            Pass(answer.HasUsage && answer.InputTokens==35 && answer.CachedTokens==12 && answer.OutputTokens==18,"DeepSeek usage "+level);
        }
        string oaEnd=Sse(new {type="response.completed",response=new {status="completed",usage=new {input_tokens=50,output_tokens=25,input_tokens_details=new {cached_tokens=31}}}});
        string oa="event: response.created\n"+Sse(new{type="response.created"})+Sse(new{type="response.reasoning_summary_text.delta",delta=Secret})+
            AstraText("你好")+AstraText("！")+Sse(new{type="response.output_text.done",text="你好！"})+oaEnd;
        foreach(string level in new[]{"low","medium","high","xhigh","max"}){
            Mock(oa);var text=new StringBuilder();
            var answer=Chat(A,level,delta=>text.Append(delta),8192);
            var req=(Map)json.DeserializeObject(sent);
            Pass(endpoint=="https://api.openai.com/v1/responses" && (string)req["model"]==A &&
                (bool)req["stream"] && (int)req["max_output_tokens"]==8192 && !(bool)req["store"] &&
                (string)req["service_tier"]=="default" && (string)req["instructions"]=="Persona" &&
                (string)((Map)req["reasoning"])["effort"]==level && ((IList)req["input"]).Count==3 &&
                !req.ContainsKey("tools") && !sent.Contains(Key),"Astra fixed effort "+level);
            Pass(answer.Text=="你好！" && answer.Text==text.ToString(),"Astra final answer only once "+level);
            Pass(answer.HasUsage && answer.InputTokens==50 && answer.CachedTokens==31 && answer.OutputTokens==25,"Astra usage "+level);
        }
        Mock(Fire("ok")+Sse(new{choices=new[]{new{finish_reason="stop"}}})+terminal);
        Pass(!Chat(D,"low").HasUsage,"unknown usage never reported as confirmed zero");
        Mock(Fire("ok")+terminal);Refuse(()=>Chat(D,"low"),"missing finish_reason");
        Mock(Fire("ok")+finish);Refuse(()=>Chat(D,"low"),"missing stream terminator");
        Mock(Fire("ok")+Sse(new{choices=new[]{new{finish_reason="length"}}})+terminal);
        Refuse(()=>Chat(D,"low"),"truncated output rejected");
        Mock(AstraText("partial"));Refuse(()=>Chat(A,"medium"),"interrupted response rejected");
        Mock(Sse(new{type="response.incomplete"}));Refuse(()=>Chat(A,"medium"),"incomplete response rejected");
        Mock(Sse(new{type="response.failed",error=new{message=Secret}}));Refuse(()=>Chat(A,"low"),"remote error details not propagated");
        Mock(Sse(new{choices=new[]{new{delta=new{tool_calls=new[]{"bad"}}}}})+finish+terminal);
        Refuse(()=>Chat(D,"low"),"tool output rejected");
        Mock("data: "+new string('x',270000)+"\n\n");Refuse(()=>Chat(D,"low"),"oversized SSE event rejected");
        Mock(AstraText(new string('t',18000))+oaEnd);Refuse(()=>Chat(A,"low"),"oversized visible reply rejected");
        Mock(oa);
        using(var cancel=new CancellationTokenSource()){
            int chunks=0;
            try{
                AiProvider.ChatAsync(A,Key,"high","",turns,d=>{chunks++;cancel.Cancel();},cancel.Token).GetAwaiter().GetResult();
                throw new Exception("cancel ignored");
            }catch(OperationCanceledException){Pass(chunks==1,"cancel stops remaining deltas");}
        }
        foreach(int code in new[]{302,400,401,402,403,429,503}){
            var status=typeof(AiProvider).GetMethod("Status",BindingFlags.Static|BindingFlags.NonPublic);
            var error=(AiProviderException)status.Invoke(null,new object[]{code});
            Pass(error.Message.Length>0 && error.InnerException==null,"local error for HTTP "+code);
        }
        int count=0;
        AiProvider.TestStream=(url,body)=>{count++;throw new IOException(Secret);};
        Refuse(()=>Chat(D,"low"),"transport details redacted");
        Refuse(()=>AiProvider.TestAsync(A,Secret,CancellationToken.None).GetAwaiter().GetResult(),"fixture cannot receive normal keys");
        Environment.SetEnvironmentVariable("QA_OUT",null);
        Refuse(()=>Chat(A,"low"),"fixture restricted to QA");
        Pass(count==1,"no hidden retries or unauthorized fixture calls");
        AiProvider.TestStream=null;
        Refuse(()=>Chat(A,"low"),"test key cannot be sent to an actual endpoint");
        Console.WriteLine("PASS "+n+" provider checks");
    }
    static int Main()
    {
        try{Run();return 0;}
        catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
    }
}
