using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
        Check(!a.HasKey("deepseek") && a.GetKey("deepseek")==null,"starts empty");
        Check(a.Today().Requests==0 && !Directory.Exists(Path.Combine(scratch,"isolated-ai")),"read-only first boot leaves the vault absent");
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
        options.DailyRequests=2;options.DailyUsd=0.1m;options.MaxOutputTokens=8192;
        a.Save(options);
        var reloaded=New().Load();
        Check(reloaded.ChatHotkey=="K" && reloaded.OpenAiEffort=="xhigh" && reloaded.DeepSeekEffort=="none"
            && reloaded.Enabled && reloaded.DailyUsd==0.1m && reloaded.MaxOutputTokens==8192,"all settings round trip");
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
        day=day.AddDays(1);
        Check(a.Today().Requests==0 && a.Today().CostUsd==0m,"local midnight starts new budget");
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
        string usage=Path.Combine(owner,"usage.bin");
        File.WriteAllBytes(usage,new byte[]{1,2,3});
        Reject(()=>a.Reserve("openai",1,1),"damaged budget stops calls");
        File.WriteAllBytes(Path.Combine(owner,"options.bin"),new byte[]{1,2,3});
        Reject(()=>a.Load(),"damaged options do not auto-enable");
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
