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
        if(quipReply!=null)return new Feed("data: {\"type\":\"response.output_text.delta\",\"delta\":\""+quipReply+"\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\",\"usage\":{\"input_tokens\":42,\"output_tokens\":8}}}\n\n");
        if(broken)return new Feed("data: NOT_JSON\n\n");
        if(!deep)return new Feed("data: {\"type\":\"response.output_text.delta\",\"delta\":\"[calm]星星还亮着。\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\",\"usage\":{\"input_tokens\":42,\"output_tokens\":8}}}\n\n");
        return new Feed("data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"PRIVATE_THINKING\",\"content\":\"[smile]邻座，\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"今天的放映结束啦。\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":55,\"completion_tokens\":11}}\n\ndata: [DONE]\n\n");
    }
    static void Write(string value){Get<TextBox>(Chat,"ai-input").Text=value;}
    static string quipReply,activeApp="code";
    static bool HasStar {get{return ((FrameworkElement)P("_sourceTag")).Visibility==Visibility.Visible;}}
    static double ReadSeconds(int mode,bool reminder,bool quip,int configured,int len)
    {
        return (double)typeof(PetWindow).GetMethod("BubbleReadSeconds",BindingFlags.Static|BindingFlags.NonPublic)
            .Invoke(null,new object[]{mode,reminder,quip,configured,len});
    }
    static bool Quipping{get{return P("_quipRequest")!=null;}}
    static void Due()
    {
        var schedule=P("_activity");
        Call("TickQuips");
        foreach(string field in new[]{"attempt","since"})
            schedule.GetType().GetField(field,F).SetValue(schedule,DateTime.Now.AddMinutes(-2));
        Call("TickQuips");
    }
    static async Task QuipChecks()
    {
        int prior=calls;
        Check(ReadSeconds(0,false,true,18,28)==18 && ReadSeconds(0,false,true,18,45)>18,"reading time grows with text length");
        Check(ReadSeconds(0,false,true,38,18)==38 && ReadSeconds(0,false,false,38,18)==6,"local dialogue timing independent from quips");
        Check(Double.IsPositiveInfinity(ReadSeconds(3,false,true,18,40)) && ReadSeconds(2,false,true,18,40)>=30,"honor longer and permanent global settings");
        Check(ReadSeconds(0,true,true,45,20)==15 && ReadSeconds(0,false,true,120,96)==120,"reminder timing and upper bound");
        Tap(Chat,"ai-settings-open");
        Tap(Options,"ai-go-quip");await Task.Delay(150);
        Check(!Get<CheckBox>(Options,"ai-quip-enable").IsChecked.Value && P("_activity")==null,"no sampling before opt in");
        Check(Get<TextBox>(Options,"ai-quip-interval").Text=="600" && Get<TextBox>(Options,"ai-quip-daily").Text=="20","fresh frequency defaults");
        Check(Get<TextBox>(Options,"ai-quip-reading").Text=="18","new reading default");
        Shot(Options,"defaults");
        Get<TextBox>(Options,"ai-quip-reading").Text="22";
        Check(Get<ComboBox>(Options,"ai-vision-mode").SelectedIndex==0 && !Get<CheckBox>(Options,"ai-vision-any").IsChecked.Value,"no image sharing on fresh installs");
        Get<CheckBox>(Options,"ai-quip-strict").IsChecked=true;
        Check(!Get<TextBox>(Options,"ai-quip-cooldown").IsEnabled && !Get<TextBox>(Options,"ai-quip-chance").IsEnabled,"fixed scheduling ignores chance and application cooldown");
        Get<CheckBox>(Options,"ai-quip-strict").IsChecked=false;
        Tap(Options,"ai-go-vision");await Task.Delay(130);
        Get<ComboBox>(Options,"ai-vision-mode").SelectedIndex=2;
        Get<ComboBox>(Options,"ai-vision-surface").SelectedIndex=1;
        Get<CheckBox>(Options,"ai-vision-any").IsChecked=true;
        Check(Get<TextBox>(Options,"ai-crop-top").Text=="0","screen mode can take full foreground display");
        Tap(Options,"ai-save");Check(Options!=null && calls==prior,"automatic image sending requires explicit consent");
        Get<CheckBox>(Options,"ai-confirm-images").IsChecked=true;
        Get<TextBox>(Options,"ai-crop-left").Text="3";
        Check(!Get<CheckBox>(Options,"ai-confirm-images").IsChecked.Value,"editing crop resets consent");
        Get<CheckBox>(Options,"ai-confirm-images").IsChecked=true;
        Get<ComboBox>(Options,"ai-quip-model").SelectedIndex=0;
        Check(!Get<CheckBox>(Options,"ai-confirm-images").IsChecked.Value,"changing destination resets consent");
        Get<ComboBox>(Options,"ai-quip-model").SelectedIndex=1;
        Shot(Options,"vision");
        Get<ComboBox>(Options,"ai-vision-mode").SelectedIndex=0;Get<CheckBox>(Options,"ai-vision-any").IsChecked=false;
        Tap(Options,"ai-go-quip");
        Get<CheckBox>(Options,"ai-quip-enable").IsChecked=true;
        Get<TextBox>(Options,"ai-quip-interval").Text="30";
        Get<TextBox>(Options,"ai-quip-cooldown").Text="0";
        Get<TextBox>(Options,"ai-quip-stable").Text="5";
        Get<TextBox>(Options,"ai-quip-chance").Text="100";
        Get<TextBox>(Options,"ai-quip-rules").Text="chrome=0";
        Get<TextBox>(Options,"ai-quip-daily").Text="7";
        Check(Get<CheckBox>(Options,"ai-quip-user-focus").IsChecked==true,"personal quips selected initially");
        Check(Get<CheckBox>(Options,"ai-quip-continuity").IsChecked==true,"continuity is independently controllable");
        Get<CheckBox>(Options,"ai-quip-user-focus").IsChecked=false;
        Tap(Options,"ai-save");
        Tap(Chat,"ai-settings-open");Tap(Options,"ai-go-quip");await Task.Delay(120);
        Check(Get<CheckBox>(Options,"ai-quip-user-focus").IsChecked==false && Get<CheckBox>(Options,"ai-quip-continuity").IsChecked==true,"target switch independent and persistent");
        Get<CheckBox>(Options,"ai-quip-user-focus").IsChecked=true;
        Get<CheckBox>(Options,"ai-quip-continuity").IsChecked=false;
        Get<ComboBox>(Options,"ai-quip-effort").SelectedIndex=1;
        Tap(Options,"ai-save");
        Check(Options==null && P("_activity")!=null && calls==prior,"saving enabled starts schedule without request");
        Tap(Chat,"ai-settings-open");Tap(Options,"ai-go-quip");await Task.Delay(120);
        Check(Get<TextBox>(Options,"ai-quip-reading").Text=="22","reading preference survives restart of settings");
        Check(Get<CheckBox>(Options,"ai-quip-user-focus").IsChecked==true,"personal quips re-enabled");
        Check(Get<CheckBox>(Options,"ai-quip-continuity").IsChecked==false,"continuity opt out persisted");
        Shot(Options,"quips");
        Check(Get<Button>(Options,"ai-quip-preview").IsEnabled,"test button only ready for saved preferences");
        Tap(Options,"ai-cancel");Chat.Close();Call("DismissBubble");
        ((DispatcherTimer)P("_quipTimer")).Stop();
        Set("_quipForeground",new Func<string>(()=>activeApp));
        Set("_quipAfterChat",DateTime.MinValue);
        activeApp="chrome";Due();Check(calls==prior && !Quipping,"app rule suppresses IO");
        activeApp="code";Set("_userHidden",true);Due();Check(calls==prior && !Quipping,"hidden portrait prevents requests");
        Set("_userHidden",false);Set("_quietUntil",(long)(DateTime.UtcNow-new DateTime(1970,1,1)).TotalSeconds+90);
        Due();Check(calls==prior && !Quipping,"temporary quiet suppresses IO");Set("_quietUntil",0L);
        quipReply="编译器倒是准时下班，测试只好值夜班。\\n[tease]你把写代码的活交给了助手，写需求倒成了全职。";
        Due();Check(Quipping,"schedule reached provider: "+Call("QuipStatus"));
        Call("TickQuips");
        await Wait(()=>!Quipping,"quip settles");
        Check(calls==prior+1 && body.Contains("编程开发") && body.Contains("medium") && !body.Contains("再见。") && !body.Contains("放映结束") && !body.Contains(Fake),"only safe facts and voice, one request at a time");
        Console.WriteLine("Quip disposition: "+Call("QuipStatus"));
        Check((bool)P("_aiLine") && (bool)P("_bubbleIsChatter") && HasStar && (bool)P("_quipReading") && body.Contains("桌前的人") && ((string)P("_full")).Contains("你把写代码"),"one request selected task-related line with a star");
        await Wait(()=>P("_typer")==null || !((DispatcherTimer)P("_typer")).IsEnabled,"quip completes in balloon");
        Check(((TextBlock)P("_bubbleHeading")).Text.IndexOf("AI",StringComparison.Ordinal)<0,"role name only");
        var hide=(DispatcherTimer)P("_hideTimer");
        Check(hide!=null && hide.IsEnabled && hide.Interval.TotalSeconds>=22,"timer armed after typing with chosen seconds");
        Call("ToggleBubblePin");Check(!hide.IsEnabled,"pinned line stays up");
        Call("ToggleBubblePin");Check(hide.IsEnabled && hide.Interval.TotalSeconds>=22,"unpin grants new reading time");
        Shot(pet,"quip-bubble");
        Set("_showingVisualQuip",true);Set("_showingQuip",true);Call("SetLineSource",false);
        Check(HasStar && (bool)P("_quipReading"),"vision uses same star and reading time");
        Shot(pet,"visual-bubble");
        Set("_showingVisualQuip",false);Set("_showingQuip",false);Set("_aiLine",false);Call("SetLineSource",false);
        Check(!HasStar && !(bool)P("_quipReading"),"local output has no source badge");
        Shot(pet,"local-bubble");Call("DismissBubble");
        quipReply="[tease]你把写代码的活交给了助手，写需求倒成了全职。";
        Due();await Wait(()=>!Quipping,"same reply settles");
        Check(calls==prior+2 && !(bool)P("_aiLine") && ((string)Call("QuipStatus")).Contains("过滤"),"repeated line suppressed");
        quipReply="[SKIP]";Due();await Wait(()=>!Quipping,"silent response settles");
        Check(calls==prior+3 && !(bool)P("_aiLine") && ((string)Call("QuipStatus")).Contains("安静"),"model may abstain");
        quipReply="[think]等桌上的茶凉了，记得给自己留个空位。";
        Due();activeApp="notepad";Call("TickQuips");activeApp="code";
        await Wait(()=>!Quipping,"changed activity settles");
        Check(calls==prior+4 && !(bool)P("_aiLine") && ((string)Call("QuipStatus")).Contains("场景"),"no stale bubble even when original foreground returns");
        quipReply="[tease]说是自动验收，怎么还得替测试结果写鉴定书。";
        Due();Check(Quipping,"pending quip before temporary block");
        Set("_dragging",true);
        await Wait(()=>((string)Call("QuipStatus")).Contains("15 秒"),"temporary occupancy waits for room");
        Check(!(bool)P("_aiLine") && calls==prior+5,"busy surface neither interrupts nor retries");
        Call("TickQuips");Set("_dragging",false);
        await Wait(()=>!Quipping,"delivery resumes in same app");
        Check((bool)P("_aiLine") && calls==prior+5 && ((string)Call("QuipStatus")).Contains("已补发"),"one reservation and one delayed message");
        Call("DismissBubble");
        quipReply="[tease]调试要是按工龄论资排辈，故障早该升主管了。";
        Due();Set("_dragging",true);
        await Wait(()=>((string)Call("QuipStatus")).Contains("15 秒"),"second queued quip");
        activeApp="notepad";
        await Wait(()=>!Quipping,"other foreground invalidates queued reply");
        Check(!(bool)P("_aiLine") && ((string)Call("QuipStatus")).Contains("其他应用"),"specific reason survives discard");
        Set("_dragging",false);activeApp="code";
        Due();Set("_dragging",true);
        await Wait(()=>((string)Call("QuipStatus")).Contains("15 秒"),"begin full timeout");
        await Wait(()=>!Quipping,"full 15 second queue expiry",18000);
        Set("_dragging",false);
        Check(!(bool)P("_aiLine") && ((string)Call("QuipStatus")).Contains("放弃"),"no forced replacement even after timeout");
        Due();Check(calls==prior+7 && !Quipping && ((string)Call("QuipStatus")).Contains("上限"),"independent cap before IO");
        Call("OpenAiSettings");Tap(Options,"ai-go-usage");await Task.Delay(120);
        Check(Get<TextBlock>(Options,"ai-usage-quips").Text.Contains("294"),"silent filtered and stale usage counted exactly once");
        Shot(Options,"usage");Tap(Options,"ai-go-quip");await Task.Delay(110);Tap(Options,"ai-quip-review");
        var review=(Window)P("_quipReview");
        var summary=Get<TextBlock>(review,"ai-quip-totals").Text;
        Check(summary.Contains("已显示 2") && summary.Contains("补发 1") && summary.Contains("已过滤 1") && summary.Contains("主动沉默 1") && summary.Contains("其他未显示 3"),"session disposition counts");
        Shot(review,"review");review.Close();
        Check(((IList)P("_quipReviews")).Count==7 && !((IEnumerable)P("_recentLines")).Cast<string>().Any(v=>v.Contains("写需求倒成了全职")),"in-memory results only");
        Tap(Options,"ai-quip-defaults");
        Check(Get<TextBox>(Options,"ai-quip-interval").Text=="600" && Get<TextBox>(Options,"ai-quip-stable").Text=="90" &&
              Get<TextBox>(Options,"ai-quip-daily").Text=="20" && Get<TextBox>(Options,"ai-quip-chance").Text=="70" &&
              Get<TextBox>(Options,"ai-quip-cooldown").Text=="1200" && Get<TextBox>(Options,"ai-quip-rules").Text=="chrome=0",
              "default frequency preserves app rules");
        Get<CheckBox>(Options,"ai-quip-enable").IsChecked=false;
        Tap(Options,"ai-save");Check(P("_activity")==null && !((DispatcherTimer)P("_quipTimer")).IsEnabled,"disabling stops sampler");
        Call("OpenAiChat");quipReply=null;
    }
    static bool Paused {get{return (bool)pet.GetType().GetProperty("AiPaused",F).GetValue(pet,null);}}
    static void MenuChecks()
    {
        int prior=calls;
        Call("OpenDeskMenu",true);
        var tray=(Window)P("_deskMenu");
        Shot(tray,"tray");
        Check(Get<Button>(tray,"tray-ai-snapshot").IsEnabled && !Paused,"tray offers an immediate snapshot");
        Tap(tray,"tray-ai-pause");
        Check(Paused && !Get<Button>(tray,"tray-ai-snapshot").IsEnabled &&
              AutomationProperties.GetItemStatus(Get<Button>(tray,"tray-ai-pause")).Contains("已暂停"),"tray pause locks snapshot in place");
        Shot(tray,"tray-paused");
        Call("CloseDeskMenu");Call("OpenDeskMenu",false);
        var home=(Window)P("_deskMenu");
        Check(!Get<Button>(home,"pet-ai-snapshot").IsEnabled,"portrait and tray share pause");
        Tap(home,"pet-ai-pause");Check(!Paused && Get<Button>(home,"pet-ai-snapshot").IsEnabled,"portrait resumes");
        Tap(home,"pet-ai-snapshot");
        Check(Options!=null && calls==prior && !Quipping,"no image opt-in routes to settings without billing");
        Tap(Options,"ai-cancel");
    }
    static async Task PauseChecks()
    {
        int prior=calls;
        Tap(Chat,"ai-settings-open");
        Check(Get<ComboBox>(Options,"ai-shot-hotkey").SelectedIndex==0,"no global image shortcut by default");
        var hot=Get<ComboBox>(Options,"ai-hotkey");var shot=Get<ComboBox>(Options,"ai-shot-hotkey");
        hot.SelectedIndex=shot.SelectedIndex=14;Tap(Options,"ai-save");
        Check(Options!=null && Get<TextBlock>(Options,"ai-feedback").Text.Contains("同一个"),"prevent shortcut collision");
        hot.SelectedIndex=shot.SelectedIndex=0;
        Tap(Options,"ai-power");Write("unsent");
        Check(Paused && !Get<Button>(Chat,"ai-send").IsEnabled && !Get<Button>(Options,"ai-test").IsEnabled &&
            !Get<Button>(Options,"ai-models").IsEnabled && !Get<Button>(Options,"ai-local-preview").IsEnabled,
            "power blocks chat, probe and image controls");
        Call("RequestSnapshotQuip");Call("PreviewQuip");Call("TickQuips");
        Tap(Options,"ai-save");Check(Paused && Options==null && calls==prior,"ordinary save preserves pause");
        Call("ToggleAiPaused");
        Check(!Paused && Get<TextBox>(Chat,"ai-input").Text=="unsent" && P("_activity")==null && calls==prior,"resume keeps draft and automatic quips off");
        Write("");Tap(Chat,"ai-settings-open");
        var enable=Get<CheckBox>(Options,"ai-quip-enable");enable.IsChecked=true;Tap(Options,"ai-save");
        Call("PreviewQuip");Check(P("_activity")!=null && ((DateTime)P("_previewAt"))>DateTime.Now,"preview waiting");
        Call("ToggleAiPaused");Check(Paused && P("_activity")==null && (DateTime)P("_previewAt")==DateTime.MinValue &&
            !((DispatcherTimer)P("_quipTimer")).IsEnabled,"pause cancels timer and preview");
        Call("ToggleAiPaused");Check(P("_activity")!=null && calls==prior && (DateTime)P("_previewAt")==DateTime.MinValue,"no replay on resume");
        Tap(Chat,"ai-settings-open");Get<CheckBox>(Options,"ai-quip-enable").IsChecked=false;
        Tap(Options,"ai-save");
        slow=true;Write("paused in flight");Tap(Chat,"ai-send");await Wait(()=>Busy && calls==prior+1,"chat in flight");
        Call("ToggleAiPaused");await Task.Delay(540);slow=false;
        Check(Paused && !Busy && History.Count==0 && !(bool)P("_aiLine"),"late answer cannot appear after pausing");
        Check(Get<TextBox>(Chat,"ai-input").Text=="paused in flight","interrupted chat stays editable without replay");
        Call("ToggleAiPaused");Write("");
    }
    static async Task Test()
    {
        await Task.Delay(750);
        Call("DismissBubble");
        MenuChecks();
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
        Check(quip.SelectedIndex==1 && qe.SelectedIndex==1,"fresh GPT Medium quip preference");quip.SelectedIndex=0;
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
        Check(HasStar && !(bool)P("_quipReading"),"chat star without quip delay");
        Shot(Chat,"chat");Shot(pet,"bubble");
        Write("还会回来吗？");Tap(Chat,"ai-send");await Wait(()=>!Busy,"second reply");
        Check(History.Count==4 && body.Contains("放映结束"),"multi turn context");
        Tap(Chat,"ai-retry");await Wait(()=>!Busy,"regenerate");
        Check(History.Count==4,"regeneration replaces last response");
        slow=true;Write("cancel");Tap(Chat,"ai-send");await Task.Delay(120);
        Tap(Chat,"ai-stop");await Wait(()=>!Busy,"stopped");slow=false;
        Check(History.Count==4,"cancelled turn excluded");
        broken=true;Write("error");Tap(Chat,"ai-send");await Wait(()=>!Busy,"bad stream settles");broken=false;
        Check((bool)P("_aiLine") && !HasStar && !(bool)P("_quipReading"),"local fallback never shows a star");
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
        await QuipChecks();
        await PauseChecks();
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
    static async Task SnapshotChecks()
    {
        // Only a named synthetic process. Never take a display screenshot.
        await Task.Delay(600);
        Call("DismissBubble");Call("OpenAiSettings");
        Tap(Options,"ai-key-openai");Get<PasswordBox>(Options,"ai-key").Password=Fake;
        Get<ComboBox>(Options,"ai-vision-mode").SelectedIndex=2;
        Get<ComboBox>(Options,"ai-vision-surface").SelectedIndex=0;
        Get<TextBox>(Options,"ai-vision-apps").Text="UkaStillFixture.exe";
        Get<CheckBox>(Options,"ai-confirm-images").IsChecked=true;
        Check(!Get<CheckBox>(Options,"ai-quip-enable").IsChecked.Value && !Get<CheckBox>(Options,"ai-enable").IsChecked.Value &&
              !Get<CheckBox>(Options,"ai-vision-any").IsChecked.Value,"both automatic quips and chat off, only a single synthetic app authorized");
        Tap(Options,"ai-save");
        Check(Options==null && P("_activity")==null && (bool)P("_snapshotPermitted") && calls==0,"manual mode without automatic sampler");
        var proc=new ProcessStartInfo(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"UkaStillFixture.exe")){UseShellExecute=false};
        using(var fixture=Process.Start(proc)){
            try{
                var activity=typeof(PetWindow).Assembly.GetType("UkagakaBangumi.AiActivity");
                var fg=activity.GetMethod("Foreground",BindingFlags.Static|BindingFlags.NonPublic,null,Type.EmptyTypes,null);
                Func<bool> ready=()=>!fixture.HasExited && (string)fg.Invoke(null,null)=="ukastillfixture";
                await Wait(ready,"authorized foreground available",31000);
                await Task.Delay(250);Call("DismissBubble");
                await Wait(ready,"foreground stable before opening menu",12000);
                var vault=P("_aiStorage");
                var saved=vault.GetType().GetMethod("Load",F).Invoke(vault,null);
                Check((string)saved.GetType().GetProperty("VisionApps").GetValue(saved,null)=="UkaStillFixture.exe","one approved process persisted");
                fixture.Refresh();IntPtr target=fixture.MainWindowHandle;
                Check(target!=IntPtr.Zero,"fixture has a window");
                Call("TrackQuipTarget",target);Call("TrackQuipTarget",IntPtr.Zero);
                Check((uint)Field(P("_recentTarget"),"Pid")==(uint)fixture.Id,"transient NULL does not overwrite last external identity");
                Call("TrackQuipTarget",new System.Windows.Interop.WindowInteropHelper(pet).Handle);
                Check((uint)Field(P("_recentTarget"),"Pid")==(uint)fixture.Id,"pet handoff retains the previous application");
                var watch=Stopwatch.StartNew();
                quipReply="[tease]你把编译交给机器，给它监工倒成了全职。";
                Call("OpenDeskMenu",false);var home=(Window)P("_deskMenu");
                Check((uint)Field(P("_menuTarget"),"Pid")==(uint)fixture.Id,"menu pinned synthetic process");
                Tap(home,"pet-ai-pause");Tap(home,"pet-ai-pause");
                Check(!Paused && (uint)Field(P("_menuTarget"),"Pid")==(uint)fixture.Id,"portrait target survives pause and resume within one menu");
                Tap(home,"pet-ai-snapshot");
                Check(P("_deskMenu")==null && (IntPtr)Field(P("_menuTarget"),"Handle")==IntPtr.Zero,"closing discards menu identity");
                await Wait(()=>!Quipping && !(bool)P("_snapshotStarting"),"finished immediate quip",6800);
                Console.WriteLine("Focus restored="+ready());Console.WriteLine("Snapshot: "+Call("QuipStatus")+" in "+watch.ElapsedMilliseconds+"ms");
                Check(calls==1 && body!=null && body.Contains("input_image") && body.Contains("data:image/jpeg;base64,") &&
                    !body.Contains("UkaStillFixture") && !body.Contains(Fake) && watch.ElapsedMilliseconds<5500,"single authorized JPEG request without preview countdown");
                Check(HasStar && ((string)P("_full")).Contains("监工") && ((IList)P("_quipReviews"))[0].ToString().Contains("手动截图"),"one-shot reply used normal starred balloon");
                Check(P("_activity")==null && !((DispatcherTimer)P("_quipTimer")).IsEnabled,"no recurring requests after manual use");
                Call("DismissBubble");await Task.Delay(900);
                Check(ready(),"target restored after menu");
                Call("ToggleAiPaused");
                Check(Paused,"start tray test with paused state");
                Call("OpenDeskMenu",true);var tray=(Window)P("_deskMenu");
                Tap(tray,"tray-ai-pause");
                Check(!Paused && (uint)Field(P("_menuTarget"),"Pid")==(uint)fixture.Id,"tray can resume and send in same menu");
                quipReply="[think]你给每个测试盖章，谁来验收你这位验收员？";
                Tap(tray,"tray-ai-snapshot");
                await Wait(()=>!Quipping && !(bool)P("_snapshotStarting"),"tray snapshot finishes");
                Check(calls==2 && HasStar && P("_activity")==null,"tray also works with auto disabled");
                Call("DismissBubble");await Task.Delay(890);
                Call("SnapshotKeyPressed");Call("SnapshotKeyPressed");Call("ToggleAiPaused");
                await Task.Delay(540);
                Check(calls==2 && Paused && !Quipping,"pause while menu settles aborts queued shot");
                Call("ToggleAiPaused");await Task.Delay(870);
                Check(ready(),"hotkey target still belongs to the controlled window");
                quipReply="[tease]等测试放你下班，先看看谁给测试放假。";
                Call("SnapshotKeyPressed");Call("SnapshotKeyPressed");
                await Wait(()=>!Quipping && !(bool)P("_snapshotStarting"),"hotkey completes");
                Check(calls==3 && HasStar,"hotkey consumes one call even if repeated");
                Call("DismissBubble");await Task.Delay(900);
                Call("OpenDeskMenu",true);tray=(Window)P("_deskMenu");
                var empty=Activator.CreateInstance(P("_menuTarget").GetType());
                Set("_menuTarget",empty);Call("MenuTookFocus",target);
                Check((uint)Field(P("_menuTarget"),"Pid")==(uint)fixture.Id,"activation message recovers target without old sample");
                var expired=P("_menuTarget");
                expired.GetType().GetField("At",F).SetValue(expired,DateTime.UtcNow.AddMinutes(-3));
                Set("_menuTarget",expired);Tap(tray,"tray-ai-snapshot");
                await Wait(()=>P("_snapshotPicker")!=null,"explicit selection for expired target");
                var picker=(Window)P("_snapshotPicker");
                Check(calls==3 && !Quipping,"no automatic fallback");
                Tap(picker,"ai-cancel-target");
                Check(P("_snapshotPicker")==null && calls==3,"cancelling selection makes no request");
                await Task.Delay(850);Call("RequestSnapshotQuip");
                await Wait(()=>P("_snapshotPicker")!=null,"picker offered without an original target");
                picker=(Window)P("_snapshotPicker");
                Check(calls==3 && !Quipping,"missing target never captures a random next app");
                Call("ToggleAiPaused");Check(P("_snapshotPicker")==null && calls==3,"pause stops pending selection");
                Call("ToggleAiPaused");await Task.Delay(880);
                Call("RequestSnapshotQuip");picker=(Window)P("_snapshotPicker");
                await Wait(ready,"fixture active again for explicit selection",16500);
                await Wait(()=>Get<Button>(picker,"ai-confirm-target").IsEnabled,"selection requires stable allowed window");
                Shot(picker,"target-picker");
                Check(calls==3 && !Quipping,"still no charge until explicitly confirmed");
                quipReply="[tease]你把报错修成绿勾，剩下的悬念归验收。";
                Tap(picker,"ai-confirm-target");
                await Wait(()=>!Quipping && !(bool)P("_snapshotStarting"),"explicit retry settled");
                Check(calls==4 && HasStar && P("_snapshotPicker")==null,"exactly one capture after re-selection");
                Call("DismissBubble");Call("OpenAiSettings");
                Check(Get<TextBlock>(Options,"ai-usage-quips").Text.Contains("168"),"manual calls charged to quip meter");
                Tap(Options,"ai-cancel");
            }finally{if(!fixture.HasExited)fixture.CloseMainWindow();}
        }
    }
    static async void Run(){
        try{if(Environment.GetEnvironmentVariable("QA_WINDOW_TEST")=="1")await SnapshotChecks();else await Test();Console.WriteLine("Total "+checks);rc=0;}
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
