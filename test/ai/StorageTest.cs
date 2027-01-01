using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using UkagakaBangumi;

static class StorageTest
{
    static int checks;
    static string scratch;
    static DateTime day=new DateTime(2027,1,2,10,0,0);
    static string Secret="fixture-"+Guid.NewGuid().ToString("N");
    static string PathFor(string app){return Path.Combine(scratch,app);}
    static AiStorage New(string app="window a"){return new AiStorage(PathFor(app),()=>day);}
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        ++checks;
        Console.WriteLine("PASS "+label);
    }
    static void Reject(Action action,string label)
    {
        try{ action(); }
        catch(InvalidOperationException err)
        {
            Check(!err.Message.Contains(Secret) && !err.Message.Contains(scratch),label+" (safe error)");
            return;
        }
        throw new Exception("Expected refusal: "+label);
    }
    // Only write a synthetic old-format fixture to the isolated QA profile.
    static void Fixture(string dir,string purpose,object value)
    {
        if(!dir.StartsWith(Path.Combine(scratch,"isolated-ai")+"\\",StringComparison.OrdinalIgnoreCase))
            throw new Exception("Expected an isolated profile");
        var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(value));
        var entropy=Encoding.UTF8.GetBytes("UkaDesk/AI/v1/"+Path.GetFileName(dir)+"/"+purpose);
        File.WriteAllBytes(Path.Combine(dir,purpose+".bin"),ProtectedData.Protect(bytes,entropy,DataProtectionScope.CurrentUser));
    }
    static void Compatibility(string dir,AiStorage a)
    {
        Fixture(dir,"options",new { Enabled=true,Provider="openai",DeepSeekEffort="high",OpenAiEffort="xhigh",
            ChatHotkey="B",MaxOutputTokens=512,DailyRequests=5,DailyUsd=0.50m });
        var opt=a.Load();
        Check(opt.QuipUserFocus,"existing profiles pick up user focus");
        Check(!opt.AiPaused && opt.SnapshotHotkey=="","older preferences migrate to active master and no snapshot shortcut");
        Check(opt.Enabled && opt.Provider=="openai" && opt.DeepSeekEffort=="high" && opt.OpenAiEffort=="xhigh" &&
            opt.ChatHotkey=="B" && opt.MaxOutputTokens==512 && opt.DailyRequests==5 && opt.DailyUsd==0.50m &&
            opt.QuipProvider=="openai" && !opt.QuipEnabled && opt.QuipDeepSeekEffort=="none" && opt.QuipOpenAiEffort=="medium",
            "legacy preferences and safe independent quip defaults");
        string date=day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        Fixture(dir,"usage",new {Day=date,Requests=2,EstimatedRequests=0,InputTokens=470,OutputTokens=65,
            CachedTokens=40,CostUsd=0.0061m});
        string file=Path.Combine(dir,"usage.bin");
        byte[] old=File.ReadAllBytes(file);
        var m=a.Today();
        Check(m.Requests==2 && m.Legacy.SettledRequests==2 && m.Legacy.InputTokens==470 && m.Legacy.OutputTokens==65 &&
            m.Legacy.CachedTokens==40 && m.CostUsd==0.0061m && m.Projected30Usd==0.183m &&
            m.DeepSeek.Requests==0 && m.OpenAi.Requests==0,"old reported usage retained without guessing the model");
        Check(File.ReadAllBytes(file).SequenceEqual(old),"loading an old meter does not rewrite it");
        var first=a.Reserve("openai",500,200);
        opt.Provider="deepseek";a.Save(opt);
        var second=a.Reserve("deepseek",800,50);
        a.Finish(first,300,25,10);
        m=New().Today();
        decimal gpt=AiStorage.Estimate("openai",300,25,10);
        Check(m.OpenAi.SettledRequests==1 && m.OpenAi.CachedTokens==10 && m.OpenAi.CostUsd==gpt &&
            m.DeepSeek.SettledRequests==0 && m.DeepSeek.EstimatedRequests==1 && m.DeepSeek.ReservedUsd==second.Amount &&
            m.Legacy.SettledRequests==2 && m.SettledRequests==3,"settlement stays with originating provider after change");
        Check(m.ReservedUsd==second.Amount && m.SettledUsd==0.0061m+gpt && m.Projected30Usd==(0.0061m+gpt)*30m &&
            m.DeepSeek.Projected30Usd==0 && m.OpenAi.Projected30Usd==gpt*30m,"forecast excludes outstanding reservations");
        a.Finish(second,365,29,100);m=New().Today();
        Check(m.Requests==4 && m.SettledRequests==4 && m.EstimatedRequests==0 && m.ReservedUsd==0 &&
            m.CostUsd==0.0061m+gpt+AiStorage.Estimate("deepseek",365,29,100) && m.DeepSeek.InputTokens==365 &&
            m.InputTokens==1135 && m.OutputTokens==119 && m.CachedTokens==150,"combined totals include both models and legacy");
        var last=a.Reserve("deepseek",250,65);
        Reject(()=>a.Reserve("deepseek",1,1),"daily quota includes both models and old usage");
        a.Release(last);
        Check(a.Today().DeepSeek.Requests==1 && a.Today().OpenAi.Requests==1 && a.Today().Legacy.Requests==2,
            "release refunds only the selected bucket");
        Fixture(dir,"usage",new {Day=date,Requests=3,EstimatedRequests=1,InputTokens=400,OutputTokens=60,
            CachedTokens=0,CostUsd=0.4999m});
        m=a.Today();
        Check(m.Legacy.UnknownUsd==0.4999m && m.UnknownUsd==m.CostUsd && m.SettledUsd==0 && m.ReservedUsd==0 &&
            m.Projected30Usd==0 && m.EstimatedRequests==1,"mixed legacy spend remains visible and excluded from projection");
        Reject(()=>a.Reserve("deepseek",800,30),"mixed legacy spend still counts toward budget");
        var tiny=a.Reserve("deepseek",1,1);
        a.Finish(tiny,1,1,0);m=a.Today();
        Check(m.UnknownUsd==0.4999m && m.Projected30Usd==AiStorage.Estimate("deepseek",1,1,0)*30m &&
            m.Legacy.SettledRequests==2 && m.DeepSeek.SettledRequests==1,"new projection never includes unpriced old calls");
        Fixture(dir,"usage",new {Day=date,Requests=2,EstimatedRequests=2,InputTokens=0,OutputTokens=0,
            CachedTokens=0,CostUsd=0.235m});
        m=a.Today();
        Check(m.Legacy.ReservedUsd==m.CostUsd && m.ReservedUsd==0.235m && m.UnknownUsd==0 && m.Projected30Usd==0,
            "legacy reservations never counted as reported spend");
        m.Legacy.Requests++;
        Fixture(dir,"usage",m);
        Reject(()=>a.Reserve("deepseek",1,1),"inconsistent breakdown blocks further requests");
    }
    static void Quips(string dir,AiStorage a)
    {
        Fixture(dir,"options",new { Enabled=true,Provider="openai",DeepSeekEffort="max",OpenAiEffort="high",
            QuipProvider="deepseek",QuipDeepSeekEffort="low",QuipOpenAiEffort="medium",
            ChatHotkey="K",MaxOutputTokens=2048,DailyRequests=6,DailyUsd=1m });
        var old=a.Load();
        Check(old.Enabled && !old.QuipEnabled && old.QuipProvider=="deepseek" && old.QuipDeepSeekEffort=="low" &&
            old.QuipOpenAiEffort=="medium" && old.QuipDailyLimit==20 && old.ChatHotkey=="K","v0.95.1 quip preference kept without automatic opt-in");
        Fixture(dir,"usage",new {Day=day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),
            Requests=1,EstimatedRequests=0,InputTokens=160,OutputTokens=19,CostUsd=0.00204m,
            DeepSeek=new AiUsageRow(),OpenAi=new AiUsageRow{Requests=1,InputTokens=160,OutputTokens=19,CostUsd=0.00204m},Legacy=new AiUsageRow()});
        Check(a.Today().Quips.Requests==0 && a.Today().OpenAi.InputTokens==160,"v0.95.1 provider totals stay separate from quips");
        Reject(()=>a.ReserveQuip("deepseek",1,1),"chat permission cannot authorize a quip");
        foreach(var change in new Action<AiOptions>[]{
            o=>o.QuipChance=-1,o=>o.QuipChance=101,o=>o.QuipIntervalSeconds=29,o=>o.QuipIntervalSeconds=86401,
            o=>o.QuipStableSeconds=4,o=>o.QuipStableSeconds=3601,o=>o.QuipCooldownSeconds=-1,o=>o.QuipCooldownSeconds=86401,
            o=>o.QuipDailyLimit=-1,o=>o.QuipDailyLimit=1001,o=>o.QuipMinChars=3,o=>o.QuipMaxChars=121,
            o=>o.QuipMinChars=50,o=>o.QuipMaxTokens=127,o=>o.QuipMaxTokens=4097,
            o=>o.QuipRules="editor=30\neditor.exe=0",o=>o.QuipRules="browser=29",o=>o.QuipQuiet="25:00-08:00"
        }){
            var draft=a.Load();change(draft);
            Reject(()=>a.Save(draft),"invalid quip preference blocked before save");
        }
        old.Enabled=false;old.QuipEnabled=true;old.QuipChance=100;old.QuipIntervalSeconds=30;
        old.QuipStableSeconds=5;old.QuipCooldownSeconds=0;old.QuipDailyLimit=2;
        old.QuipMinChars=4;old.QuipMaxChars=120;old.QuipMaxTokens=4096;
        old.QuipQuiet="23:00-08:00";old.QuipRules="chrome=0\r\ncode.exe=300";
        a.Save(old);var q=New().Load();
        Check(q.QuipEnabled && q.QuipStableSeconds==5 && q.QuipIntervalSeconds==30 && q.QuipCooldownSeconds==0 &&
            q.QuipChance==100 && q.QuipDailyLimit==2 && q.QuipMinChars==4 && q.QuipMaxChars==120 && q.QuipMaxTokens==4096 &&
            q.QuipRules==old.QuipRules && q.QuipQuiet==old.QuipQuiet,"independent quip settings and app rules round trip");
        Reject(()=>a.Reserve("openai",10,1),"quip permission cannot authorize chat");
        Reject(()=>a.ReserveQuip("openai",10,1),"changed quip provider");
        Reject(()=>a.ReserveQuip("deepseek",10,4097),"quip token limit");
        var first=a.ReserveQuip("deepseek",800,3000);
        var refund=a.ReserveQuip("deepseek",800,80);
        Reject(()=>a.ReserveQuip("deepseek",800,80),"daily quip limit enforced for in-flight calls");
        var m=New().Today();
        Check(m.Quips.EstimatedRequests==2 && m.Quips.ReservedUsd==first.Amount+refund.Amount &&
            m.Quips.SettledUsd==0 && m.DeepSeek.Requests==2 && m.Requests==3 &&
            m.ReservedUsd==m.Quips.ReservedUsd,"pending quips counted once across provider and total");
        a.Release(refund);a.Release(refund);
        Check(a.Today().Requests==2 && a.Today().Quips.Requests==1 && a.Today().Quips.EstimatedRequests==1,
            "refund only unsent quip once");
        q.Enabled=true;q.QuipProvider="openai";a.Save(q);
        var chat=a.Reserve("openai",500,100);
        var second=a.ReserveQuip("openai",800,150);
        a.Finish(chat,320,30,100);
        a.Finish(first,640,80,512);a.Finish(first,1,1,0);
        a.Finish(second,440,40,160);m=New().Today();
        decimal total=AiStorage.Estimate("deepseek",640,80,512)+AiStorage.Estimate("openai",440,40,160);
        Check(m.Quips.Requests==2 && m.Quips.InputTokens==1080 && m.Quips.CachedTokens==672 &&
            m.Quips.OutputTokens==120 && m.Quips.SettledUsd==total && m.Quips.ReservedUsd==0 &&
            m.OpenAi.Requests==3 && m.DeepSeek.Requests==1 && m.Requests==4 &&
            m.CostUsd==total+0.00204m+AiStorage.Estimate("openai",320,30,100),"cross-provider quips are a subset, never counted twice");
        Reject(()=>a.ReserveQuip("openai",2,1),"daily quip limit survives provider change");
        var extra=a.Reserve("openai",2,1);a.Release(extra);
        q.DailyRequests=4;q.QuipDailyLimit=20;a.Save(q);
        Reject(()=>a.ReserveQuip("openai",2,1),"quips respect aggregate request cap");
        q.DailyRequests=10;q.DailyUsd=0;a.Save(q);
        Reject(()=>a.ReserveQuip("openai",2,1),"quips respect aggregate cost cap");
        q.DailyUsd=1m;q.QuipDailyLimit=0;a.Save(q);
        Reject(()=>a.ReserveQuip("openai",2,1),"zero quip limit");
        q.QuipDailyLimit=3;a.Save(q);
        int counted=0;
        Parallel.For(0,10,i=>{try{New().ReserveQuip("openai",10,1);Interlocked.Increment(ref counted);}catch(InvalidOperationException){}});
        Check(counted==1 && a.Today().Quips.EstimatedRequests==1,"competing quips cannot evade the daily limit");
        day=day.AddDays(1);
        Check(a.Today().Quips.Requests==0 && a.Today().Quips.CostUsd==0,"new local day resets quip counters");
        var unknown=a.ReserveQuip("openai",10,1);a.Finish(unknown,-1,-1,0);a.Release(unknown);
        m=a.Today();
        Check(m.Quips.EstimatedRequests==1 && m.Quips.ReservedUsd==unknown.Amount && m.Quips.SettledUsd==0,
            "unknown quip usage remains reserved");
        m.Quips.EstimatedRequests++;m.Quips.Requests++;Fixture(dir,"usage",m);
        Reject(()=>a.ReserveQuip("openai",10,1),"impossible quip subset blocks calls");
    }
    static void PauseAndSnapshots()
    {
        // Dedicated synthetic install, never the running application.
        const string app="manual capture";
        var a=New(app);
        var b=New(app);
        var o=a.Load();
        Check(!o.AiPaused && o.SnapshotHotkey=="","fresh install starts unpaused without global shortcut");
        a.SetPaused(true);
        Check(b.Load().AiPaused && !b.Load().Enabled && !b.Load().QuipEnabled,"pause persists before first setup");
        b.SetPaused(false);
        Check(!a.Load().AiPaused && !a.Load().Enabled && !a.Load().QuipEnabled,"resuming never opts in to chat or timers");
        o.ChatHotkey="J";
        foreach(string bad in new[]{null,"x","F2","1"," ","J","Ａ"}){
            o.SnapshotHotkey=bad;
            Reject(()=>a.Save(o),"invalid or overlapping snapshot shortcut");
        }
        o.SnapshotHotkey="P";o.QuipProvider="openai";o.QuipMaxTokens=350;
        o.QuipIntervalSeconds=300;o.QuipDailyLimit=5;o.QuipReadSeconds=20;
        o.QuipRules="chrome=0";o.CropLeft=10;o.QuipUserFocus=false;
        a.Save(o);
        Reject(()=>a.ReserveSnapshot("openai",200,30),"off means no snapshots");
        o.VisionMode=1;a.Save(o);
        Reject(()=>b.ReserveSnapshot("openai",200,30),"local preview is not transmission permission");
        o.VisionMode=2;o.VisionRecipient="openai";o.VisionApps="notepad.exe";a.Save(o);
        Check(b.Load().SnapshotHotkey=="P" && b.Load().ChatHotkey=="J","independent shortcut round trip");
        Reject(()=>a.ReserveSnapshot("deepseek",200,30),"unapproved provider cannot take over a manual request");
        Reject(()=>a.ReserveSnapshot("openai",200,351),"manual output limit enforced");
        Reject(()=>a.ReserveQuip("openai",200,30),"manual image consent does not authorize automatic quips");
        Check(a.Today().Requests==0,"denied snapshots do not reserve budget");
        var manual=a.ReserveSnapshot("openai",200,30);
        Check(manual.IsQuip && b.Today().Quips.EstimatedRequests==1,"manual request independent of scheduled quips and chat");
        a.Finish(manual,160,20,120);
        o.Enabled=true;o.QuipEnabled=true;a.Save(o);
        a.SetKey("deepseek",Secret);a.SetKey("openai",Secret+"-alt");
        var keys=Directory.GetFiles(scratch,"key-*.bin",SearchOption.AllDirectories);
        var encrypted=keys.Select(File.ReadAllBytes).ToArray();
        var chat=a.Reserve("deepseek",200,20);
        var pending=a.ReserveQuip("openai",100,10);
        var snap=a.ReserveSnapshot("openai",500,30);
        string before=new JavaScriptSerializer().Serialize(a.Load());
        var stale=b.Load();
        b.SetPaused(true);a.SetPaused(true);
        Check(a.Load().AiPaused && !New().Load().AiPaused,"pause survives reload and stays installation scoped");
        Reject(()=>a.Reserve("deepseek",200,30),"paused chat blocked");
        Reject(()=>a.ReserveQuip("openai",200,30),"paused automatic quip blocked");
        Reject(()=>a.ReserveSnapshot("openai",200,30),"paused manual snapshot blocked");
        Check(b.Today().Requests==4 && b.Today().EstimatedRequests==3,"blocked attempts add no reservations");
        a.Finish(chat,130,12,0);a.Finish(snap,220,5,0);a.Release(pending);
        var m=b.Today();
        Check(m.Requests==3 && m.OpenAi.Requests==2 && m.DeepSeek.Requests==1 && m.Quips.Requests==2 &&
            m.Quips.InputTokens==380 && m.Quips.OutputTokens==25 && m.Quips.CachedTokens==120 &&
            m.EstimatedRequests==0 && m.Quips.ReservedUsd==0 &&
            m.CostUsd==m.Quips.CostUsd+AiStorage.Estimate("deepseek",130,12,0),
            "in-flight settlement and refund still work while paused");
        b.SetPaused(false);a.SetPaused(false);
        Check(before==new JavaScriptSerializer().Serialize(a.Load()),"pause and resume preserve every other setting");
        Check(keys.Length>0 && keys.Select((p,i)=>File.ReadAllBytes(p).SequenceEqual(encrypted[i])).All(x=>x) &&
            b.GetKey("deepseek")==Secret && b.GetKey("openai")==Secret+"-alt","pause never rewrites encrypted keys");
        stale.QuipReadSeconds=51;
        Parallel.Invoke(()=>a.SetPaused(true),()=>b.Save(stale));
        var saved=a.Load();
        Check(saved.AiPaused && saved.QuipReadSeconds==51,"concurrent pause and preferences save preserve both changes");
        b.Save(o);
        Check(a.Load().AiPaused,"old settings draft cannot resume AI");
        a.SetPaused(false);b.Save(saved);
        Check(!a.Load().AiPaused,"old settings draft cannot pause AI");
        var resumed=b.ReserveSnapshot("openai",200,30);b.Release(resumed);
        Check(a.Today().Requests==3,"resumed manual calls obey the original meter");
        o=a.Load();o.DailyRequests=3;a.Save(o);
        Reject(()=>a.ReserveSnapshot("openai",200,30),"manual shares overall count");
        o.DailyRequests=10;o.DailyUsd=0;a.Save(o);
        Reject(()=>a.ReserveSnapshot("openai",200,30),"manual shares overall cost cap");
        o.DailyUsd=1m;o.QuipDailyLimit=2;a.Save(o);
        Reject(()=>a.ReserveSnapshot("openai",200,30),"manual respects exhausted quip count");
        o.QuipDailyLimit=3;a.Save(o);
        int count=0;
        Parallel.For(0,10,i=>{
            try{
                if(i%2==0)New(app).ReserveQuip("openai",1,1);
                else New(app).ReserveSnapshot("openai",1,1);
                Interlocked.Increment(ref count);
            }catch(InvalidOperationException){}
        });
        Check(count==1 && a.Today().Quips.Requests==3 && a.Today().Requests==4,
            "manual and scheduled requests compete for the last slot atomically");
    }

    static void Test()
    {
        Environment.SetEnvironmentVariable("QA_OUT","not-absolute");
        Reject(()=>New(),"malformed test path never falls through to user data");
        Environment.SetEnvironmentVariable("QA_OUT",scratch);
        var a=New();
        var b=New("window b");
        var options=a.Load();
        Check(!options.Enabled && options.Provider=="deepseek" && options.DeepSeekEffort=="low" &&
            options.OpenAiEffort=="medium" && options.ChatHotkey=="" && options.MaxOutputTokens==2048 &&
            options.DailyRequests==50 && options.DailyUsd==1m,"safe defaults");
        Check(!options.QuipEnabled && options.QuipProvider=="openai" && options.QuipDeepSeekEffort=="none" && options.QuipOpenAiEffort=="medium",
            "automatic speech requires opt-in and defaults to GPT medium");
        Check(options.QuipIntervalSeconds==600 && options.QuipStableSeconds==90 && options.QuipChance==70 &&
            options.QuipCooldownSeconds==1200 && options.QuipDailyLimit==20 && options.QuipMinChars==15 &&
            options.QuipMaxChars==45 && options.QuipMaxTokens==512 && options.QuipQuiet=="" && options.QuipRules=="",
            "default cadence and prompt limits");
        Check(!a.HasKey("deepseek") && a.GetKey("deepseek")==null,"starts empty");
        Check(a.Today().Requests==0 && !Directory.Exists(Path.Combine(scratch,"isolated-ai")),"read-only first boot leaves the vault absent");
        Check(!options.QuipStrict && options.VisionMode==0 && !options.VisionAnyApp && !options.VisionDisplay &&
            options.CropTop==15 && options.QuipCategories=="","new and prior settings never opt into images");
        Check(options.QuipUserFocus,"new profiles default to reader-oriented remarks");
        Check(options.QuipContinuity,"default short task hints only affect enabled vision quips");
        Check(options.QuipReadSeconds==18,"extended reading time by default");
        Reject(()=>AiStorage.ValidateQuip(new AiOptions{QuipReadSeconds=4}),"reject too short reading time");
        Reject(()=>AiStorage.ValidateQuip(new AiOptions{QuipReadSeconds=121}),"reject too long reading time");
        var vs=new AiOptions{VisionMode=2,VisionApps="notepad",QuipStrict=true,QuipCategories="studio=编程开发"};
        Reject(()=>b.Save(vs),"explicit recipient required");
        vs.VisionRecipient="openai";vs.VisionApps="";
        Reject(()=>b.Save(vs),"empty allowlist insufficient");
        vs.VisionAnyApp=true;vs.VisionDisplay=true;
        b.Save(vs);
        var back=b.Load();
        Check(back.QuipStrict && back.VisionDisplay && back.VisionMode==2 && back.VisionAnyApp && back.VisionRecipient=="openai","explicit image configuration round trip");
        back.QuipProvider="deepseek"; Reject(()=>b.Save(back),"cannot silently change image recipient");
        back.QuipProvider="openai";back.CropBottom=66; Reject(()=>b.Save(back),"excessive cropping");
        back.CropBottom=0;back.QuipCategories="editor=not-permitted";Reject(()=>b.Save(back),"reject arbitrary category");
        b.Save(new AiOptions());
        Reject(()=>a.SetKey("../other",Secret),"invalid provider");
        Reject(()=>a.SetKey("openai",Secret+"\nX"),"no header injection");
        a.SetKey("deepseek",Secret);
        a.SetKey("openai",Secret+"-alt");
        a.SetKey("deepseek","  ");
        Check(a.HasKey("deepseek") && a.GetKey("deepseek")==Secret && a.GetKey("openai")==Secret+"-alt","two keys and blank preservation");
        Check(New().GetKey("deepseek")==Secret && New("Window A").GetKey("deepseek")==Secret,"DPAPI round trip and case-insensitive app path");
        Check(!b.HasKey("deepseek"),"different portable app isolated");
        Check(!Directory.Exists(PathFor("window a")),"no installation folder writes");
        var keys=Directory.GetFiles(scratch,"key-*.bin",SearchOption.AllDirectories);
        Check(keys.Length==2,"two independent protected files");
        foreach(string file in Directory.GetFiles(scratch,"*",SearchOption.AllDirectories))
        {
            var bytes=File.ReadAllBytes(file);
            Check(!Encoding.ASCII.GetString(bytes).Contains(Secret)&&!Encoding.Unicode.GetString(bytes).Contains(Secret),"storage has no plaintext secret");
        }
        string first=keys.First(k=>k.EndsWith("deepseek.bin"));
        string second=keys.First(k=>k.EndsWith("openai.bin"));
        string owner=Path.GetDirectoryName(first);
        File.Copy(first,second,true);
        Reject(()=>a.GetKey("openai"),"encrypted keys cannot be swapped");
        b.Save(new AiOptions());
        var profileB=Directory.GetDirectories(Path.GetDirectoryName(owner)).Single(p=>p!=owner);
        File.Copy(first,Path.Combine(profileB,Path.GetFileName(first)));
        Reject(()=>b.GetKey("deepseek"),"another app path cannot decrypt copied key");
        a.ClearKey("openai");a.ClearKey("openai");
        Check(!a.HasKey("openai") && a.GetKey("deepseek")==Secret,"forget one corrupted key independently");
        a.ClearKey("deepseek");
        Check(!File.Exists(first) && a.GetKey("deepseek")==null,"forget removes protected value");
        Reject(()=>a.Reserve("deepseek",10,10),"AI disabled");
        options.Enabled=true;
        options.DeepSeekEffort="medium";Reject(()=>a.Save(options),"unsupported per-provider effort");
        options.DeepSeekEffort="none";options.OpenAiEffort="xhigh";options.ChatHotkey="K";
        options.QuipProvider="other";Reject(()=>a.Save(options),"unsupported quip service");
        options.QuipProvider="openai";options.QuipDeepSeekEffort="medium";Reject(()=>a.Save(options),"invalid Flash quip effort");
        options.QuipDeepSeekEffort="max";options.QuipOpenAiEffort="none";Reject(()=>a.Save(options),"invalid Astra quip effort");
        options.QuipOpenAiEffort="high";
        options.DailyRequests=2;options.DailyUsd=0.1m;options.MaxOutputTokens=8192;
        a.Save(options);
        var reloaded=New().Load();
        Check(reloaded.ChatHotkey=="K" && reloaded.OpenAiEffort=="xhigh" && reloaded.DeepSeekEffort=="none"
            && reloaded.Enabled && reloaded.DailyUsd==0.1m && reloaded.MaxOutputTokens==8192,"all settings round trip");
        Check(reloaded.Provider=="deepseek" && reloaded.QuipProvider=="openai" &&
            reloaded.QuipDeepSeekEffort=="max" && reloaded.QuipOpenAiEffort=="high",
            "quip provider and effort retained separately from chat");
        Check(!b.Load().Enabled,"another portable version starts disabled");
        options.ChatHotkey="Alt+K";Reject(()=>a.Save(options),"invalid shortcut");
        options.ChatHotkey="";options.MaxOutputTokens=8193;Reject(()=>a.Save(options),"output above limit");
        options.MaxOutputTokens=256;options.DailyRequests=-1;Reject(()=>a.Save(options),"negative request budget");
        options.DailyRequests=2;options.DailyUsd=-0.5m;Reject(()=>a.Save(options),"negative USD budget");
        options.DailyUsd=0.05m;a.Save(options);
        Reject(()=>a.Reserve("openai",1,1),"provider changed before send");
        Reject(()=>a.Reserve("deepseek",1,2048),"output larger than saved cutoff");
        Check(AiStorage.Estimate("deepseek",1000,1000,500)==0.001353m,"DeepSeek peak cached pricing");
        Check(AiStorage.Estimate("openai",1000,1000,500)==0.0442m,"Astra standard cached pricing");
        Check(AiStorage.Estimate("openai",272000,0,0)==2.176m &&
            AiStorage.Estimate("openai",272001,100,1)==4.3580008m,"Astra long input boundary");
        Reject(()=>AiStorage.Estimate("openai",1,2,2),"invalid usage");
        Reject(()=>a.Reserve("deepseek",200000,256),"cash cap before send");
        Check(a.Today().Requests==0,"blocked actions consume no quota");
        var r=a.Reserve("deepseek",2000,256);
        var t=a.Reserve("deepseek",2000,256);
        var u=New().Today();
        Check(u.Requests==2 && u.EstimatedRequests==2 && u.CostUsd==0.0018144m,"reservation survives fresh storage object");
        Reject(()=>New().Reserve("deepseek",1,1),"count cap before send");
        Reject(()=>b.Release(r),"cross-account cancellation");
        a.Release(t);a.Release(t);a.Finish(t,1,1,0);
        Check(a.Today().Requests==1 && a.Today().EstimatedRequests==1,"pre-send cancellation idempotent");
        a.Finish(r,1000,200,400);a.Release(r);a.Finish(r,1,1,0);
        u=New().Today();
        Check(u.Requests==1 && u.EstimatedRequests==0 && u.InputTokens==1000 && u.OutputTokens==200 && u.CachedTokens==400 &&
            u.CostUsd==AiStorage.Estimate("deepseek",1000,200,400),"actual charge replaces upper bound once");
        var q=a.Reserve("deepseek",1234,240);u=a.Today();
        a.Finish(q,-1,-1,0);a.Release(q);
        Check(New().Today().CostUsd==u.CostUsd && New().Today().EstimatedRequests==1,"unknown usage cannot be refunded");
        u=a.Today();
        Check(u.DeepSeek.EstimatedRequests==1 && u.DeepSeek.ReservedUsd==q.Amount &&
            u.Projected30Usd==AiStorage.Estimate("deepseek",1000,200,400)*30m,"unreported calls never inflate forecast");
        day=day.AddDays(1);
        Check(a.Today().Requests==0 && a.Today().CostUsd==0m && a.Today().DeepSeek.Requests==0 &&
            a.Today().Projected30Usd==0,"local midnight starts new budget");
        options.Provider="openai";options.DailyRequests=20;options.DailyUsd=AiStorage.Estimate("openai",250,256,0);a.Save(options);
        var v=a.Reserve("openai",250,256);
        Reject(()=>a.Reserve("openai",1,1),"reserve exactly budget then block");
        a.Finish(v,50,10,0);
        var midnight=a.Reserve("openai",10,1);
        day=day.AddDays(1);
        var current=a.Reserve("openai",10,1);a.Finish(midnight,10,1,0);
        Check(a.Today().Requests==1 && a.Today().EstimatedRequests==1,"late result never offsets a different day");
        a.Release(current);
        options.DailyUsd=0;a.Save(options);
        Reject(()=>a.Reserve("openai",1,1),"zero price cap disables calls");
        options.DailyUsd=1;options.DailyRequests=0;a.Save(options);
        Reject(()=>a.Reserve("openai",1,1),"zero count cap disables calls");
        options.DailyRequests=7;a.Save(options);
        int counted=0;
        Parallel.For(0,25,i=>{
            try{var token=New().Reserve("openai",100,256);if(token!=null)Interlocked.Increment(ref counted);}
            catch(InvalidOperationException){}
        });
        Check(counted==7 && New().Today().Requests==7,"parallel reservation limit across multiple windows");
        Check(a.Today().OpenAi.EstimatedRequests==7 && a.Today().SettledUsd==0,"parallel budgets preserve provider totals");
        Compatibility(owner,a);
        Quips(owner,a);
        PauseAndSnapshots();
        string usage=Path.Combine(owner,"usage.bin");
        File.WriteAllBytes(usage,new byte[]{1,2,3});
        Reject(()=>a.Reserve("openai",1,1),"damaged budget stops calls");
        File.WriteAllBytes(Path.Combine(owner,"options.bin"),new byte[]{1,2,3});
        Reject(()=>a.Load(),"damaged options do not auto-enable");
        Reject(()=>a.Save(new AiOptions()),"damaged options not overwritten when saving");
        Reject(()=>a.SetPaused(false),"damaged options not overwritten on resume");
        Check(File.ReadAllBytes(Path.Combine(owner,"options.bin")).SequenceEqual(new byte[]{1,2,3}),"damaged preferences remain intact");
        Check(Directory.GetFiles(scratch,"*.tmp",SearchOption.AllDirectories).Length==0,"atomic writes leave no scratch files");
        Console.WriteLine("PASS "+checks+" storage checks");
    }
    static int Main()
    {
        try
        {
            scratch=Path.Combine(Path.GetTempPath(),"store-"+Guid.NewGuid().ToString("N").Substring(0,12));
            Directory.CreateDirectory(scratch);Test();return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
}
