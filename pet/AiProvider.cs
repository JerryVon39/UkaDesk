using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using JsonMap=System.Collections.Generic.Dictionary<string,object>;

namespace UkagakaBangumi
{
    internal sealed class AiMessage
    {
        internal readonly string Role,Text;
        internal AiMessage(string role,string text) {Role=role;Text=text;}
    }

    internal sealed class AiReply
    {
        internal string Text;
        internal int InputTokens,OutputTokens,CachedTokens;
        internal bool HasUsage;
    }

    // Only these local messages are suitable for presentation. Never forward
    // exception details, provider error bodies, headers or the user's API key.
    internal sealed class AiProviderException : Exception
    {
        internal AiProviderException(string message) : base(message) {}
    }

    internal static class AiProvider
    {
        internal const string DeepSeek="deepseek-flash";
        internal const string Astra="gpt-6.3-astra";
        const int MaxInput=64000,MaxVisible=16384,MaxEvent=256*1024,MaxWire=4*1024*1024;
        const string FakeKey="sk-offline-ukadesk-fixture";
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        // The offline fixture receives only the URL and synthetic JSON. It
        // cannot change the production endpoint or intercept a real key.
        internal static Func<string,string,Stream> TestStream=null;

        internal static string[] Efforts(string model)
        {
            if(model==DeepSeek)return new[]{"none","low","high","max"};
            if(model==Astra)return new[]{"low","medium","high","xhigh","max"};
            throw new AiProviderException("请选择受支持的聊天模型。");
        }

        static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer {MaxJsonLength=MaxWire,RecursionLimit=32};
        }

        static string Endpoint(string model,bool chat)
        {
            if(model==DeepSeek)return chat?"https://api.deepseek.com/chat/completions":"https://api.deepseek.com/models";
            if(model==Astra)return chat?"https://api.openai.com/v1/responses":"https://api.openai.com/v1/models";
            throw new AiProviderException("请选择受支持的聊天模型。");
        }

        // Only internal, downscaled, baseline JPEGs. A single common reservation
        // covers DeepSeek's documented per-image ceiling and Astra low-detail
        // patch estimates. It is not a charge: final usage comes from the API.
        internal static int ImageTokenBound(string model,int width,int height)
        {
            if(model!=DeepSeek && model!=Astra)throw new AiProviderException("当前模型未支持图像吐槽。");
            if(width<1 || height<1 || width>768 || height>768)
                throw new AiProviderException("图像尺寸超出缩略图范围。");
            return 1024;
        }

        static int Word(byte[] bytes,int offset){return (bytes[offset]<<8)+bytes[offset+1];}
        static bool IsThumbnail(string model,byte[] b)
        {
            // Restrict the sender to the shape produced by the local encoder.
            // No arbitrary file, EXIF/comment, embedded thumbnail or extra scan.
            if(b.Length<32 || b.Length>512*1024 || Word(b,0)!=0xffd8 || Word(b,b.Length-2)!=0xffd9)return false;
            int at=2,end=b.Length-2;
            bool frame=false;
            while(at+4<=end){
                int marker=Word(b,at),len=Word(b,at+2);
                at+=2;
                if(len<2 || at+len>end)return false;
                switch(marker){
                    case 0xffe0:
                        if(at!=4 || len!=16 || b[at+2]!='J' || b[at+3]!='F' || b[at+4]!='I' ||
                           b[at+5]!='F' || b[at+6]!=0 || Word(b,at+14)!=0)return false;
                        break;
                    case 0xffdb:case 0xffc4:case 0xffdd:break;
                    case 0xffc0:
                        if(frame || len<11 || b[at+2]!=8 || len!=8+3*b[at+7])return false;
                        ImageTokenBound(model,Word(b,at+5),Word(b,at+3));
                        frame=true;break;
                    case 0xffda:
                        if(!frame || len<8 || len!=6+2*b[at+2] || at+len>=end)return false;
                        for(int i=at+len;i<end;i++)if(b[i]==0xff){
                            if(++i>=end || (b[i]!=0 && (b[i]<0xd0 || b[i]>0xd7)))return false;
                        }
                        return true;
                    default:return false;
                }
                at+=len;
            }
            return false;
        }

        static object VisualContent(string model,string text,byte[] jpeg)
        {
            if(!IsThumbnail(model,jpeg))throw new AiProviderException("缩略图无效，已停止发送。");
            string inline="data:image/jpeg;base64,"+Convert.ToBase64String(jpeg);
            if(model==DeepSeek)return new object[]{
                new {type="text",text=text},
                new {type="image_url",image_url=new {url=inline,detail="low"}}
            };
            return new object[]{
                new {type="input_text",text=text},
                new {type="input_image",image_url=inline,detail="low"}
            };
        }

        static string Payload(string model,string effort,string system,IList<AiMessage> messages,int limit,byte[] jpeg=null)
        {
            if(Array.IndexOf(Efforts(model),effort)<0)
                throw new AiProviderException("所选模型不支持这个思考档位。");
            if(limit<128 || limit>8192)throw new AiProviderException("输出上限应在 128 至 8192 个 Token 之间。");
            if(messages==null || messages.Count==0 || messages.Count>64)
                throw new AiProviderException("请检查消息数量或清空上下文后重试。");
            system=system??"";
            int remaining=MaxInput-system.Length;
            var input=new List<object>();
            if(model==DeepSeek && system.Length!=0)input.Add(new {role="system",content=system});
            foreach(AiMessage m in messages)
            {
                if(m==null || (m.Role!="user" && m.Role!="assistant") || String.IsNullOrWhiteSpace(m.Text))
                    throw new AiProviderException("请检查聊天消息。");
                if(m.Text.Length>remaining)throw new AiProviderException("对话过长，请缩短内容或清空上下文。");
                remaining-=m.Text.Length;
                object content=jpeg==null?(object)m.Text:VisualContent(model,m.Text,jpeg);
                input.Add(new {role=m.Role,content=content});
            }
            if(messages[messages.Count-1].Role!="user")throw new AiProviderException("需要你先发一条消息。");
            var body=new JsonMap {{"model",model},{"stream",true}};
            if(model==DeepSeek)
            {
                body["messages"]=input;
                body["thinking"]=new {type=effort=="none"?"disabled":"enabled"};
                if(effort!="none")body["reasoning_effort"]=effort;
                body["max_tokens"]=limit;
                body["stream_options"]=new {include_usage=true};
            }
            else
            {
                body["input"]=input;
                if(system.Length!=0)body["instructions"]=system;
                body["reasoning"]=new {effort=effort};
                body["max_output_tokens"]=limit;
                body["store"]=false;
                body["service_tier"]="default";
            }
            return Json().Serialize(body);
        }

        internal static Task<AiReply> ChatAsync(string model,string key,string effort,string system,
            IList<AiMessage> messages,Action<string> onDelta,CancellationToken cancel,int maxOutputTokens=2048)
        {
            cancel.ThrowIfCancellationRequested();
            string body=Payload(model,effort,system,messages,maxOutputTokens);
            return Send(model,key,body,cancel,(stream,ct)=>ReadChat(stream,model,onDelta,ct));
        }

        // A quip cannot include chat history, other turns, file IDs or URLs.
        // Never retry an image failure via another model or transport.
        internal static Task<AiReply> QuipAsync(string model,string key,string effort,string system,
            IList<AiMessage> messages,byte[] jpeg,CancellationToken cancel,int maxOutputTokens)
        {
            cancel.ThrowIfCancellationRequested();
            if(messages==null || messages.Count!=1 || messages[0]==null || messages[0].Role!="user")
                throw new AiProviderException("吐槽只能附带当前活动。");
            if(jpeg==null)return ChatAsync(model,key,effort,system,messages,null,cancel,maxOutputTokens);
            string body=Payload(model,effort,system,messages,maxOutputTokens,jpeg);
            return Send(model,key,body,cancel,(stream,ct)=>ReadChat(stream,model,null,ct));
        }

        internal static Task<string[]> ListModelsAsync(string model,string key,CancellationToken cancel)
        {
            return Send(model,key,null,cancel,ReadModels);
        }

        // GET /models checks credentials and model visibility without a billable
        // completion. A successful list cannot prove remaining quota.
        internal static async Task<bool> TestAsync(string model,string key,CancellationToken cancel)
        {
            var models=await ListModelsAsync(model,key,cancel).ConfigureAwait(false);
            return Array.IndexOf(models,model)>=0;
        }

        static bool InFixture()
        {
            string qa=Environment.GetEnvironmentVariable("QA_OUT");
            string cache=Environment.GetEnvironmentVariable("CODEX_PROJECT_TEMP");
            if(String.IsNullOrEmpty(qa)||String.IsNullOrEmpty(cache))return false;
            var root=Path.GetFullPath(qa).TrimEnd('\\')+"\\";
            return root.StartsWith(Path.Combine(Path.GetFullPath(cache),"tmp","ukadesk-"),StringComparison.OrdinalIgnoreCase) &&
                Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).StartsWith(root,StringComparison.OrdinalIgnoreCase);
        }

        static AiProviderException Status(int code)
        {
            if(code>=300 && code<400)return new AiProviderException("接口返回了重定向，已停止请求。");
            switch(code)
            {
                case 400:case 422:return new AiProviderException("接口不接受本次参数，请检查模型与思考档位。");
                case 401:return new AiProviderException("API Key 无效或已过期，请重新填写。");
                case 402:return new AiProviderException("服务商账户余额不足。");
                case 403:case 404:return new AiProviderException("当前密钥无权访问此接口或所选模型。");
                case 408:case 504:return TimeoutError();
                case 413:return new AiProviderException("对话内容过长，请减少历史消息。");
                case 429:return new AiProviderException("请求过于频繁或额度已用完，请检查服务商账户。");
                default:return new AiProviderException("模型服务暂时不可用，请稍后再试。");
            }
        }
        static AiProviderException TimeoutError(){return new AiProviderException("模型请求超时，请稍后再试。");}
        static AiProviderException BadResponse(){return new AiProviderException("接口回复格式异常或流式连接提前结束。");}

        static Task<T> Send<T>(string model,string key,string body,CancellationToken cancel,Func<Stream,CancellationToken,T> read)
        {
            string url=Endpoint(model,body!=null);
            if(String.IsNullOrWhiteSpace(key) || key.Length>4096 || key.Any(c=>c<33 || c>126))
                throw new AiProviderException("请输入有效的 API Key，不要包含空格或换行。");
            return Task.Run(delegate
            {
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    bool chat=body!=null;
                    deadline.CancelAfter(chat?180000:20000);
                    var token=deadline.Token;
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        if(key==FakeKey || TestStream!=null)
                        {
                            var fixture=TestStream;
                            if(key!=FakeKey || fixture==null || !InFixture())throw new AiProviderException("离线测试配置无效。");
                            using(var stream=fixture(url,body))return read(stream,token);
                        }
                        // The legacy csc target can default to SSL 3/TLS 1.0.
                        // Enable TLS 1.2 only for this client, not process-wide.
                        using(var handler=new HttpClientHandler{
                            SslProtocols=SslProtocols.Tls12, AllowAutoRedirect=false,
                            UseCookies=false,UseDefaultCredentials=false,MaxResponseHeadersLength=64})
                        using(var client=new HttpClient(handler))
                        using(var req=new HttpRequestMessage(chat?HttpMethod.Post:HttpMethod.Get,url))
                        {
                            client.Timeout=Timeout.InfiniteTimeSpan;
                            string accept=chat?"text/event-stream":"application/json";
                            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
                            req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
                            req.Headers.CacheControl=new CacheControlHeaderValue{NoStore=true};
                            if(chat)req.Content=new StringContent(body,Utf8,"application/json");
                            using(var reply=client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token)
                                                        .GetAwaiter().GetResult())
                            {
                                token.ThrowIfCancellationRequested();
                                if(reply.StatusCode!=HttpStatusCode.OK)throw Status((int)reply.StatusCode);
                                if(reply.Content==null || reply.Content.Headers.ContentType==null ||
                                   !String.Equals(reply.Content.Headers.ContentType.MediaType,accept,StringComparison.OrdinalIgnoreCase) ||
                                   reply.Content.Headers.ContentLength>MaxWire)throw BadResponse();
                                using(var stream=reply.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                                using(token.Register(()=>{try{stream.Dispose();}catch{}}))
                                    return read(stream,token);
                            }
                        }
                    }
                    catch(Exception ex)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if(token.IsCancellationRequested || ex is OperationCanceledException)throw TimeoutError();
                        if(ex is AiProviderException)throw;
                        if(ex is HttpRequestException || ex is WebException || ex is IOException)
                            throw new AiProviderException("连接模型服务失败，请检查网络和代理设置。");
                        throw BadResponse();
                    }
                }
            },cancel);
        }

        static object Field(JsonMap obj,string key)
        {
            object value;
            return obj!=null && obj.TryGetValue(key,out value)?value:null;
        }
        static string Str(JsonMap obj,string key){return Field(obj,key) as string;}
        static int Tokens(JsonMap obj,string key)
        {
            object n=Field(obj,key);
            return n is int && (int)n>=0 && (int)n<=4000000?(int)n:-1;
        }
        static void Usage(AiReply result,JsonMap usage,bool astra)
        {
            if(usage==null)return;
            int incoming=Tokens(usage,astra?"input_tokens":"prompt_tokens");
            int outgoing=Tokens(usage,astra?"output_tokens":"completion_tokens");
            if(incoming<0 || outgoing<0)return;
            int cached=Tokens(Field(usage,astra?"input_tokens_details":"prompt_tokens_details") as JsonMap,"cached_tokens");
            if(cached<0 && !astra)cached=Tokens(usage,"prompt_cache_hit_tokens");
            result.InputTokens=incoming;
            result.OutputTokens=outgoing;
            result.CachedTokens=cached>=0 && cached<=incoming?cached:0;
            result.HasUsage=true;
        }

        static string[] ReadModels(Stream stream,CancellationToken token)
        {
            var bytes=new byte[8192];
            using(var raw=new MemoryStream())
            {
                int count;
                while((count=stream.Read(bytes,0,bytes.Length))>0)
                {
                    token.ThrowIfCancellationRequested();
                    if(raw.Length+count>MaxWire)throw BadResponse();
                    raw.Write(bytes,0,count);
                }
                var doc=Json().DeserializeObject(Utf8.GetString(raw.GetBuffer(),0,(int)raw.Length)) as JsonMap;
                var list=Field(doc,"data") as IList;
                if(list==null || list.Count>10000)throw BadResponse();
                var ids=new HashSet<string>(StringComparer.Ordinal);
                foreach(object entry in list)
                {
                    string id=Str(entry as JsonMap,"id");
                    if(id!=null && Regex.IsMatch(id,@"\A[A-Za-z0-9_.:/-]{1,160}\z"))ids.Add(id);
                }
                return ids.OrderBy(k=>k,StringComparer.Ordinal).ToArray();
            }
        }

        // SSE data may span several lines or arrive split across UTF-8 bytes.
        // Bound the wire and line before allocating or decoding a whole event.
        static IEnumerable<string> Events(Stream stream,CancellationToken token)
        {
            var bytes=new byte[4096];
            var data=new StringBuilder();
            int total=0,count=0;
            bool cr=false;
            using(var line=new MemoryStream())
            {
                for(;;)
                {
                    int n=stream.Read(bytes,0,bytes.Length);
                    token.ThrowIfCancellationRequested();
                    total+=n;
                    if(total>MaxWire)throw BadResponse();
                    for(int i=0;i<n;i++)
                    {
                        byte b=bytes[i];
                        if(b==10 && cr){cr=false;continue;}
                        cr=b==13;
                        if(!cr && b!=10)
                        {
                            if(line.Length>=MaxEvent)throw BadResponse();
                            line.WriteByte(b);
                            continue;
                        }
                        token.ThrowIfCancellationRequested();
                        string text=Utf8.GetString(line.GetBuffer(),0,(int)line.Length);
                        line.SetLength(0);
                        if(text.Length==0 && data.Length!=0)
                        {
                            if(++count>16384)throw BadResponse();
                            yield return data.ToString();
                            data.Clear();
                        }
                        else if(text.StartsWith("data:",StringComparison.Ordinal))
                        {
                            if(data.Length!=0)data.Append('\n');
                            data.Append(text.Substring(5).TrimStart(' '));
                            if(data.Length>MaxEvent)throw BadResponse();
                        }
                    }
                    if(n==0)yield break;
                }
            }
        }

        static AiReply ReadChat(Stream stream,string model,Action<string> onDelta,CancellationToken token)
        {
            bool astra=model==Astra,done=false,stop=false;
            var result=new AiReply();
            var output=new StringBuilder();
            var json=Json();
            foreach(string data in Events(stream,token))
            {
                token.ThrowIfCancellationRequested();
                if(data=="[DONE]"){done=!astra && stop;break;}
                var msg=json.DeserializeObject(data) as JsonMap;
                if(msg==null)throw BadResponse();
                string kind=Str(msg,"type");
                if(Field(msg,"error")!=null || kind=="error" || kind=="response.failed")throw Status(500);
                string delta=null;
                if(astra)
                {
                    if(kind=="response.completed")
                    {
                        var response=Field(msg,"response") as JsonMap;
                        if(Str(response,"status")!="completed" || Field(response,"error")!=null)throw BadResponse();
                        Usage(result,Field(response,"usage") as JsonMap,true);
                        done=true;
                        break;
                    }
                    if(kind=="response.incomplete")throw new AiProviderException("回复不完整，请降低思考强度或调高输出上限。");
                    if(kind=="response.output_text.delta")delta=Str(msg,"delta");
                }
                else
                {
                    Usage(result,Field(msg,"usage") as JsonMap,false);
                    var choices=Field(msg,"choices") as IList;
                    if(choices==null || choices.Count>1)throw BadResponse();
                    if(choices.Count==0)continue;
                    var choice=choices[0] as JsonMap;
                    if(choice==null || stop)throw BadResponse();
                    string reason=Str(choice,"finish_reason");
                    if(reason=="length")throw new AiProviderException("回复超出长度限制，请降低思考强度或缩短对话。");
                    if(reason!=null && reason!="stop")throw new AiProviderException("本次没有可显示的完整回复。");
                    stop=reason=="stop";
                    var part=Field(choice,"delta") as JsonMap;
                    if(Field(part,"tool_calls")!=null || Field(part,"function_call")!=null)throw BadResponse();
                    delta=Str(part,"content");
                }
                if(String.IsNullOrEmpty(delta))continue;
                if(output.Length+delta.Length>MaxVisible)throw new AiProviderException("回复过长，已停止接收。");
                output.Append(delta);
                if(onDelta!=null)onDelta(delta);
            }
            token.ThrowIfCancellationRequested();
            if(!done)throw BadResponse();
            if(String.IsNullOrWhiteSpace(output.ToString()))throw new AiProviderException("未收到正文，请尝试降低思考强度。");
            result.Text=output.ToString();
            return result;
        }
    }
}
