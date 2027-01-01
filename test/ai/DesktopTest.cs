using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Diagnostics;
using UkagakaBangumi;
class DesktopTest
{
    const BindingFlags F=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    const string Fake="sk-offline-ukadesk-fixture";
    static PetWindow pet;
    static string folder,root,body,url;
    static int rc=1,checks,calls;
    static volatile bool slow,broken;
    static object Field(object obj,string n){return obj.GetType().GetField(n,F).GetValue(obj);}
    static object P(string n){return Field(pet,n);}
    static object Call(string n,params object[] args){return typeof(PetWindow).GetMethod(n,F).Invoke(pet,args);}
    static void Set(string n,object v){typeof(PetWindow).GetField(n,F).SetValue(pet,v);}
    static Window Chat {get{return (Window)Field(P("_aiChat"),"Window");}}
    static Window Options {get{return (Window)P("_aiSetupWindow");}}
    static Window Cards {get{return (Window)P("_aiPersonaWindow");}}
    static bool Busy {get{return Field(P("_aiChat"),"active")!=null;}}
    static IList History {get{return (IList)Field(Field(P("_aiChat"),"session"),"History");}}
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);checks++;Console.WriteLine("PASS "+msg);}
    static IEnumerable<T> Items<T>(DependencyObject parent) where T:FrameworkElement
    {
        if(parent is T)yield return (T)parent;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            foreach(var sub in Items<T>(VisualTreeHelper.GetChild(parent,i)))yield return sub;
    }
    static T Get<T>(Window w,string id)where T:FrameworkElement
    {
        w.UpdateLayout();
        var el=Items<T>(w).FirstOrDefault(x=>AutomationProperties.GetAutomationId(x)==id);
        if(el==null)throw new Exception("missing control "+id);
        return el;
    }
    static void Tap(Window w,string id)
    {
        var b=Get<Button>(w,id);if(!b.IsEnabled || !b.IsVisible)throw new Exception("disabled control "+id);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static async Task Wait(Func<bool> ready,string name,int ms=4000)
    {
        var t=Stopwatch.StartNew();while(!ready()&&t.ElapsedMilliseconds<ms)await Task.Delay(30);
        Check(ready(),name);
    }
    static void Shot(Window win,string name)
    {
        win.UpdateLayout();var el=(FrameworkElement)win.Content;
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling((el.ActualWidth+el.Margin.Left+el.Margin.Right)*1.25),(int)Math.Ceiling((el.ActualHeight+el.Margin.Top+el.Margin.Bottom)*1.25),120,120,PixelFormats.Pbgra32);
        bitmap.Render(el);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var f=File.Create(Path.Combine(folder,name+".png")))png.Save(f);
    }
    sealed class Feed:MemoryStream
    {
        public Feed(string s):base(Encoding.UTF8.GetBytes(s)){}
        public override int Read(byte[] data,int offset,int count){
            Thread.Sleep(slow?160:32);
            return base.Read(data,offset,Math.Min(count,27));
        }
    }
    static Stream StreamFor(string address,string payload)
    {
        Interlocked.Increment(ref calls);
        bool deep=address.StartsWith("https://api.deepseek.com/");
        body=payload;url=address;
        if(payload==null)return new Feed("{\"data\":[{\"id\":\""+(deep?"deepseek-flash":"gpt-6.3-astra")+"\"}]}");
        if(broken)return new Feed("data: NOT_JSON\n\n");
        if(!deep)return new Feed("data: {\"type\":\"response.output_text.delta\",\"delta\":\"[calm]星星还亮着。\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\",\"usage\":{\"input_tokens\":42,\"output_tokens\":8}}}\n\n");
        return new Feed("data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"PRIVATE_THINKING\",\"content\":\"[smile]邻座，\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"今天的放映结束啦。\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":55,\"completion_tokens\":11}}\n\ndata: [DONE]\n\n");
    }
    static void Write(string value){Get<TextBox>(Chat,"ai-input").Text=value;}
    static async Task Test()
    {
        await Task.Delay(750);
        Call("DismissBubble");
        Call("OpenDeskMenu",false);
        var menu=(Window)P("_deskMenu");
        Shot(menu,"menu");Tap(menu,"pet-ai-chat");
        await Wait(()=>P("_aiChat")!=null,"manual entry opens chat");
        Check(calls==0 && History.Count==0,"no startup network or history");
        Write("unauthorized");Tap(Chat,"ai-send");Check(calls==0 && !Busy,"disabled by default");
        Tap(Chat,"ai-settings-open");
        Check(!Get<CheckBox>(Options,"ai-enable").IsChecked.Value,"settings start off");
        var provider=Get<ComboBox>(Options,"ai-model");var strength=Get<ComboBox>(Options,"ai-effort");
        Check(strength.Items.Count==4,"four DeepSeek levels");
        strength.SelectedIndex=0;provider.SelectedIndex=1;
        Check(strength.Items.Count==5 && strength.SelectedIndex==1,"Astra default medium");
        strength.SelectedIndex=4;provider.SelectedIndex=0;
        Check(strength.SelectedIndex==0,"independent model controls");
        Get<CheckBox>(Options,"ai-enable").IsChecked=true;Tap(Options,"ai-save");
        Check(Options!=null && calls==0,"empty key rejected");
        var quip=Get<ComboBox>(Options,"ai-quip-model");var qe=Get<ComboBox>(Options,"ai-quip-effort");
        Check(quip.SelectedIndex==0 && qe.SelectedIndex==0,"quips off with nonthinking Flash preference");
        qe.SelectedIndex=2;quip.SelectedIndex=1;qe.SelectedIndex=3;
        Check(provider.SelectedIndex==0 && strength.SelectedIndex==0 && calls==0,"independent quip preference never sends");
        quip.SelectedIndex=0;Check(qe.SelectedIndex==2,"each quip provider remembers effort");
        quip.SelectedIndex=1;
        Get<PasswordBox>(Options,"ai-key").Password=Fake;
        provider.SelectedIndex=1;
        Check(Get<PasswordBox>(Options,"ai-key").Password.Length==0,"different provider cannot see key draft");
        provider.SelectedIndex=0;Check(Get<PasswordBox>(Options,"ai-key").Password==Fake,"key draft survives round trip");
        Tap(Options,"ai-key-openai");
        Check(provider.SelectedIndex==0 && Get<PasswordBox>(Options,"ai-key").Password.Length==0,"tabs isolate keys without changing chat");
        Tap(Options,"ai-key-deepseek");
        Tap(Options,"ai-test");
        await Wait(()=>Get<TextBlock>(Options,"ai-feedback").Text.Contains("已找到"),"model catalog test");
        Check(body==null && calls==1,"validation did not send a chat");
        Tap(Options,"ai-models");await Wait(()=>Get<TextBlock>(Options,"ai-feedback").Text.Contains("deepseek-flash"),"model discovery");
        Shot(Options,"settings");Tap(Options,"ai-save");Check(Options==null,"settings persisted");
        Call("DismissBubble");Write("电影散场后会去哪里？");Tap(Chat,"ai-send");
        await Wait(()=>Busy && Get<TextBlock>(Chat,"ai-stream").Text.Contains("邻座"),"real delta visible before stream finishes");
        await Wait(()=>!Busy,"stream complete");
        Console.WriteLine("Chat notice: "+Get<TextBlock>(Chat,"ai-chat-status").Text);
        string receipt=Get<TextBlock>(Chat,"ai-chat-status").Text;
        Check(receipt.Contains("输入 55") && receipt.Contains("输出 11") && receipt.Contains("秒"),"per-turn input output and latency");
        Call("RefreshAiChat");Check(Get<TextBlock>(Chat,"ai-chat-status").Text==receipt,"receipt survives refresh");
        Check(body.Contains("语言习惯") && body.Contains("示例对话") && body.Contains("回复长度") && !body.Contains("相处语气"),"authored role tone and samples without affinity by default");
        Check(History.Count==2 && (bool)P("_aiLine") && ((string)P("_full")).Contains("放映结束"),"assistant native bubble");
        Check(!((string)P("_full")).Contains("THINKING") && !((string)P("_full")).Contains("[smile]"),"hidden reasoning and cue");
        Check(!((IEnumerable)P("_recentLines")).Cast<string>().Any(x=>x.Contains("放映结束")),"no AI diary entries");
        Check(url.EndsWith("chat/completions") && body.Contains("disabled") && !body.Contains(Fake),"DeepSeek protocol");
        await Wait(()=>P("_typer")==null || !((DispatcherTimer)P("_typer")).IsEnabled,"character finishes speaking");
        Shot(Chat,"chat");Shot(pet,"bubble");
        Write("还会回来吗？");Tap(Chat,"ai-send");await Wait(()=>!Busy,"second reply");
        Check(History.Count==4 && body.Contains("放映结束"),"multi turn context");
        Tap(Chat,"ai-retry");await Wait(()=>!Busy,"regenerate");
        Check(History.Count==4,"regeneration replaces last response");
        slow=true;Write("cancel");Tap(Chat,"ai-send");await Task.Delay(120);
        Tap(Chat,"ai-stop");await Wait(()=>!Busy,"stopped");slow=false;
        Check(History.Count==4,"cancelled turn excluded");
        broken=true;Write("error");Tap(Chat,"ai-send");await Wait(()=>!Busy,"bad stream settles");broken=false;
        Check((bool)P("_aiLine") && ((TextBlock)P("_bubbleHeading")).Text.Contains("本地"),"provider failure uses labeled local fallback");
        Check(History.Count==4 && Get<TextBlock>(Chat,"ai-chat-status").Text.Contains("未自动重试"),"failure leaves context and no silent retry");
        Tap(Chat,"ai-clear");Check(History.Count==0 && !(bool)P("_aiLine") && (string)P("_full")=="","clear erases transcript and AI bubble");
        Tap(Chat,"ai-personas-open");
        Check(Cards!=null,"persona editor opens");Shot(Cards,"personas");
        Check(Get<ComboBox>(Cards,"ai-persona-length").SelectedIndex==1 && Get<TextBox>(Cards,"ai-persona-habits").Text.Length>0,"default length and habits in editor");
        Check(Get<CheckBox>(Cards,"ai-persona-affinity").IsChecked==false && !Get<TextBlock>(Chat,"ai-chat-status").Text.Contains("Token"),"no implicit affinity and no stale usage after clear");
        Get<ComboBox>(Cards,"ai-persona-pick").SelectedIndex=2;
        Tap(Cards,"ai-persona-try");Check(Cards==null && ((string)Call("AiPersonaName")).Contains("冷面"),"select and try a card");
        Write("给我一句晚安。");Tap(Chat,"ai-send");await Wait(()=>!Busy,"personality test chat");
        Check(History.Count==2 && !body.Contains("放映结束") && body.Contains("冷幽默") && !body.Contains("冷面损友"),"new persona changes prompt and isolates context");
        Tap(Chat,"ai-personas-open");Tap(Cards,"ai-persona-copy");Get<TextBox>(Cards,"ai-persona-name").Text="安静的放映员";
        Get<ComboBox>(Cards,"ai-persona-length").SelectedIndex=0;
        Get<CheckBox>(Cards,"ai-persona-affinity").IsChecked=true;
        Get<Slider>(Cards,"ai-persona-teasing").Value=0;
        Get<Slider>(Cards,"ai-persona-emotion").Value=90;
        Get<TextBox>(Cards,"ai-persona-habits").Text="偶尔用雨声作比喻";
        Tap(Cards,"ai-persona-save");Check(History.Count==0 && File.Exists(Path.Combine(root,"data","ai","personas.json")),"copy saves new card and clears prior context");
        Tap(Cards,"ai-persona-close");
        Tap(Chat,"ai-personas-open");
        Check(Get<CheckBox>(Cards,"ai-persona-affinity").IsChecked==true && Get<ComboBox>(Cards,"ai-persona-length").SelectedIndex==0,"affinity opt in and length saved");
        Check(Get<Slider>(Cards,"ai-persona-emotion").Value==90 && Get<Slider>(Cards,"ai-persona-teasing").Value==0,"teasing and emotion persist independently");
        Tap(Cards,"ai-persona-close");
        Tap(Chat,"ai-settings-open");
        Check(Get<ComboBox>(Options,"ai-quip-model").SelectedIndex==1 && Get<ComboBox>(Options,"ai-quip-effort").SelectedIndex==3,"quip model and effort survived reload");
        provider=Get<ComboBox>(Options,"ai-model");provider.SelectedIndex=1;
        Check(Get<ComboBox>(Options,"ai-effort").SelectedIndex==4,"Astra max survived reload");
        Get<PasswordBox>(Options,"ai-key").Password=Fake;
        Tap(Options,"ai-save");Write("再见。");Tap(Chat,"ai-send");await Wait(()=>!Busy,"Astra stream");
        Check(url.EndsWith("/v1/responses") && body.Contains("\"max\"") && body.Contains("\"store\":false") && History.Count==2,"Astra fixed max and no server response storage request");
        Check(body.Contains("雨声作比喻") && body.Contains("相处语气") && body.Contains("不调侃") && body.Contains("简短"),"edited traits affinity and length reach model");
        Tap(Chat,"ai-settings-open");Tap(Options,"ai-go-usage");await Task.Delay(140);
        Check(Get<TextBlock>(Options,"ai-usage-openai").Text.Contains("输入 42") && Get<TextBlock>(Options,"ai-usage-deepseek").Text.Contains("输入 220"),"per-provider usage in settings");
        Check(Get<TextBlock>(Options,"ai-usage-forecast").Text.Contains("30") && Get<TextBlock>(Options,"ai-usage-reserved").Text.Contains("预留"),"30-day estimate and reserved costs visible");
        Shot(Options,"usage");Tap(Options,"ai-cancel");
        slow=true;Write("old-persona");Tap(Chat,"ai-send");await Task.Delay(110);
        Tap(Chat,"ai-clear");await Task.Delay(450);slow=false;
        Check(!Busy && History.Count==0 && !(bool)P("_aiLine"),"clearing during streaming suppresses late completion");
        Tap(Chat,"ai-settings-open");Get<TextBox>(Options,"ai-limit-count").Text="0";Tap(Options,"ai-save");
        int before=calls;Write("limit");Tap(Chat,"ai-send");
        Check(calls==before && !Busy && Get<TextBlock>(Chat,"ai-chat-status").Text.Contains("上限"),"quota stops sends before IO");
        Tap(Chat,"ai-settings-open");Tap(Options,"ai-forget");Tap(Options,"ai-forget");
        Check(!Get<Button>(Options,"ai-forget").IsEnabled,"forget key");
        Check(Get<PasswordBox>(Options,"ai-key").Password.Length==0,"key not echoed");
        Tap(Options,"ai-cancel");Chat.Close();
        Check(P("_aiChat")==null && !(bool)P("_aiLine"),"closing erases active view");
        string state=File.ReadAllText(Path.Combine(root,"data","state.json"));
        Check(!state.Contains("放映结束") && !state.Contains("PRIVATE_THINKING") && !state.Contains(Fake),"no response, reasoning or key in state");
    }
    static async void Run(){
        try{await Test();Console.WriteLine("Total "+checks);rc=0;}
        catch(Exception e){Console.WriteLine("FAIL "+e);if(Options!=null)Shot(Options,"failure");else if(Cards!=null)Shot(Cards,"failure");else if(P("_aiChat")!=null)Shot(Chat,"failure");}
        finally{if(rc==0)pet.Close();Application.Current.Shutdown();}
    }
    [STAThread]public static int Main(string[] args)
    {
        Console.OutputEncoding=new UTF8Encoding(false);
        folder=Environment.GetEnvironmentVariable("QA_OUT");
        root=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,".."));
        if(String.IsNullOrEmpty(folder)||!folder.StartsWith(Path.Combine(Environment.GetEnvironmentVariable("CODEX_PROJECT_TEMP"),"tmp","ukadesk-"),StringComparison.OrdinalIgnoreCase)||
           !root.StartsWith(folder+"\\",StringComparison.OrdinalIgnoreCase)||File.Exists(Path.Combine(root,"data","state.json")))return 2;
        typeof(PetWindow).Assembly.GetType("UkagakaBangumi.AiProvider").GetField("TestStream",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,new Func<string,string,Stream>(StreamFor));
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,new RoutedEventHandler((s,e)=>((Window)s).Opacity=0));
        pet=new PetWindow{Opacity=0,ShowActivated=false};
        Set("_idleChatter",false);Set("_hourlyChatter",false);
        pet.Loaded+=delegate{pet.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(Run));};
        app.Run(pet);return rc;
    }
}
