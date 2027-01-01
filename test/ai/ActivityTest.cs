using System;
using System.Text;
using UkagakaBangumi;

// Controlled samples only. No desktop, process, storage or network access.
static class ActivityTest
{
    static int count;
    static readonly DateTime Start=new DateTime(2026,6,15,11,0,0);
    static string category;
    static int duration;
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        count++;Console.WriteLine("PASS "+label);
    }
    static AiOptions Options()
    {
        return new AiOptions{QuipEnabled=true,QuipIntervalSeconds=30,
            QuipChance=100,QuipStableSeconds=5,QuipCooldownSeconds=0};
    }
    static bool Sample(AiActivity a,AiOptions o,string exe,int seconds,bool preview=false,bool eligible=true)
    {
        return a.Tick(o,exe,Start.AddSeconds(seconds),eligible,preview,out category,out duration);
    }
    static bool NoEarlyCall(AiActivity a,AiOptions o,string exe,int start,int until)
    {
        for(int t=start;t<until;t+=3)if(Sample(a,o,exe,t))return false;
        return true;
    }
    static void Rules()
    {
        Check(AiActivity.ValidRules(null) && AiActivity.ValidRules(" \r\n"),"blank application rules");
        Check(AiActivity.ValidRules("  Code.exe = 300 \r\n\r\n谷歌浏览器 = 0\napp+ (preview)-2=30\nmpv=86400\n"),"rules allow exe spaces multiline unicode and both boundaries");
        Check(!AiActivity.ValidRules("Code.exe = 300\nCODE=30"),"duplicate rule after normalization");
        Check(!AiActivity.ValidRules("code=29") && !AiActivity.ValidRules("code=86401"),"application frequency bounds");
        Check(!AiActivity.ValidRules("app=50\0") && !AiActivity.ValidRules("app=-1") && !AiActivity.ValidRules("app=0.5") && !AiActivity.ValidRules("app=40=50"),"malformed intervals");
        Check(!AiActivity.ValidRules("=30") && !AiActivity.ValidRules("name") && !AiActivity.ValidRules(".exe=0"),"nameless or incomplete rule");
        Check(!AiActivity.ValidRules(@"C:\app.exe=30") && !AiActivity.ValidRules("*.exe=0") &&
            !AiActivity.ValidRules("../secret=0") && !AiActivity.ValidRules("app.exe.exe=0"),"reject executable paths patterns and ambiguous extensions");
        Check(!AiActivity.ValidRules(new string('x',129)+"=60") && !AiActivity.ValidRules(new string(' ',8193)),"oversized rule limits");
        var sb=new StringBuilder();
        for(int i=0;i<64;i++)sb.AppendLine("app"+i+"=100");
        Check(AiActivity.ValidRules(sb.ToString()) && !AiActivity.ValidRules(sb.AppendLine("last=30").ToString()),"rule count cap");
        Check(AiActivity.ValidQuiet("") && AiActivity.ValidQuiet("08:00 - 18:00") && AiActivity.ValidQuiet("23:00-07:30"),"empty daytime and overnight quiet times");
        Check(!AiActivity.ValidQuiet("25:00-03:00") && !AiActivity.ValidQuiet("23:00-07:60") &&
            !AiActivity.ValidQuiet("12:00-12:00") && !AiActivity.ValidQuiet("bad"),"quiet hours reject malformed or ambiguous input");
    }
    static void Privacy()
    {
        var a=new AiActivity();var o=Options();
        foreach(string name in new[]{null,"","  ","LockApp.exe","Pet","EXPLORER","consent","CredentialUIBroker","SystemSettings",
            "WindowsTerminal","1Password","SnippingTool","Dashlane","企业微信","Vault.exe","Bitwarden","myBank","钱包","Zoom","QQ","WeChat","MS-Teams","TeamViewer","mstsc",@"C:\project.txt"}){
            Check(!Sample(a,o,name,0,true) && category==null && duration==0,"no facts on blocked foreground "+count);
        }
        string[] names={"Code.EXE","potplayermini64","CS2","cloudmusic","msedge","notepad","PrivateResearchTool","javaw"};
        string[] kinds={"编程开发","视频播放","游戏","音乐播放","网页浏览","文字编辑","其他应用","其他应用"};
        for(int i=0;i<names.Length;i++)Check(Sample(a,o,names[i],0,true) && category==kinds[i] &&
            category.IndexOf(names[i],StringComparison.OrdinalIgnoreCase)<0 && !a.Status.Contains(names[i]),"closed vocabulary category "+i);
        o.QuipRules="Chrome.exe=0\nKeePass=30";
        Check(!Sample(a,o,"CHROME",1,true) && !Sample(a,o,"keepass",1,true),"preview cannot override user or system blocks");
        o.QuipRules="bad entry";
        Check(!Sample(a,o,"notepad",2,true),"invalid rules fail closed");
        o.QuipRules="";o.QuipQuiet="23:00-08:00";
        Check(!Sample(a,o,"code",43200,true) && !Sample(a,o,"code",75599,true) && Sample(a,o,"code",75600,true),"quiet start inclusive and overnight end exclusive");
        o.QuipQuiet="10:59-11:01";
        Check(!Sample(a,o,"code",0,true) && Sample(a,o,"code",60,true),"daytime quiet boundary");
        o.QuipQuiet="broken";
        Check(!Sample(a,o,"code",65,true),"invalid quiet time fails closed");
        o.QuipQuiet="";o.QuipEnabled=false;
        Check(!Sample(a,o,"code",66,true),"disabled blocks preview");
        o.QuipEnabled=true;
        Check(!Sample(a,o,"code",66,true,false),"preview respects eligibility");
    }
    static void Schedule()
    {
        var a=new AiActivity();var o=Options();
        Check(NoEarlyCall(a,o,"Code",0,30) && Sample(a,o,"CODE.exe",30) && duration==30,"first eligible interval and exact foreground duration");
        Check(NoEarlyCall(a,o,"code",33,60) && Sample(a,o,"code",60) && duration==60,"spacing and same app continuity");
        Check(NoEarlyCall(a,o,"code",63,90) && !Sample(a,o,"notepad",90) && !Sample(a,o,"notepad",93)
            && Sample(a,o,"notepad",96) && duration==6,"changing foreground resets stability");
        Check(!Sample(a,o,"notepad",600) && NoEarlyCall(a,o,"notepad",603,630)
            && Sample(a,o,"notepad",630) && duration==30,"suspend does not synthesize uptime or catch-up");
        Check(!Sample(a,o,"notepad",200) && !Sample(a,o,"notepad",203) &&
            Sample(a,o,"notepad",204,true) && duration==4,"clock rollback restarts observation");
        a=new AiActivity();o=Options();o.QuipRules="Code=60\nchrome=0";o.QuipCooldownSeconds=120;
        Check(NoEarlyCall(a,o,"code",0,60) && Sample(a,o,"code",60),"per app slower setting");a.Complete(true);
        Check(NoEarlyCall(a,o,"notepad",63,90) && Sample(a,o,"notepad",90),"different app has its own cooldown");a.Complete(true);
        Check(NoEarlyCall(a,o,"code",93,180) && Sample(a,o,"code",180),"same app cooldown survives switching");
        Check(NoEarlyCall(a,o,"chrome",183,246) && !Sample(a,o,"notepad",246) &&
            Sample(a,o,"notepad",252) && duration==6,"blocked time is never counted as stable foreground");
        o.QuipIntervalSeconds=120;o.QuipRules="code=30";o.QuipCooldownSeconds=0;
        Check(NoEarlyCall(a,o,"code",255,282) && Sample(a,o,"code",282),"per app faster setting");
        a=new AiActivity();o=Options();o.QuipChance=0;
        Check(NoEarlyCall(a,o,"code",0,90) && Sample(a,o,"code",90,true),"zero probability suppresses automatic calls but not explicit preview");
        o.QuipEnabled=false;
        Check(!Sample(a,o,"code",93) && !a.Current(o,"code",Start.AddSeconds(93)),"disable revokes pending result");
        o.QuipEnabled=true;o.QuipChance=100;
        Check(NoEarlyCall(a,o,"code",96,126) && !Sample(a,o,"code",126,false,false) && Sample(a,o,"code",129),"temporary pause waits instead of sending");
    }
    static void Freshness()
    {
        var a=new AiActivity();var o=Options();
        Check(!a.Current(o,"code",Start),"no unsolicited reply");
        Check(Sample(a,o,"code",0,true) && a.Current(o,"CoDe.Exe",Start.AddSeconds(3)),"fresh matching response");
        Check(!a.Current(o,"wordpad",Start.AddSeconds(4)) && !a.Current(o,"code",Start.AddSeconds(5)),"return to prior app cannot revive discarded response");
        Check(Sample(a,o,"code",6,true) && !a.Current(o,null,Start.AddSeconds(7)),"missing foreground discards reply");
        Check(Sample(a,o,"code",9,true) && !a.Current(o,"code",Start.AddSeconds(25)),"lost sampling discards reply");
        Check(Sample(a,o,"code",26,true) && !a.Current(o,"code",Start.AddSeconds(25)),"clock rollback discards reply");
        Sample(a,o,"code",30,true);o.QuipRules="code=0";
        Check(!a.Current(o,"code",Start.AddSeconds(31)),"new app block invalidates existing request");
        o.QuipRules="";o.QuipQuiet="11:01-11:02";
        Check(Sample(a,o,"code",59,true) && !a.Current(o,"code",Start.AddSeconds(60)),"quiet hours rechecked on arrival");
        o.QuipQuiet="";bool valid=Sample(a,o,"code",121,true);
        for(int i=124;i<=211;i+=3)valid &= a.Current(o,"code",Start.AddSeconds(i));
        Check(valid && !a.Current(o,"code",Start.AddSeconds(212)),"absolute expiry despite regular observation");
    }
    static void Delivery()
    {
        var a=new AiActivity();var o=Options();
        Func<int,bool> begin=t=>a.Tick(o,"code",Start.AddSeconds(t),true,true,out category,out duration,101);
        Check(begin(0) && a.Current(o,"Code.exe",Start.AddSeconds(3),101),"original process still in foreground");
        Check(!a.Current(o,"Code.exe",Start.AddSeconds(4),202) && a.Status.Contains("同名") &&
            !a.Status.Contains("101") && !a.Status.Contains("202"),"different PID of same app cannot receive old reply");
        Check(!a.Current(o,"code",Start.AddSeconds(5),101) && a.Status.Contains("同名"),"old process cannot revive stale reply");
        Check(begin(6) && !a.Current(o,"notepad",Start.AddSeconds(7),101) && a.Status.Contains("其他应用") &&
            !a.Status.Contains("notepad"),"different app even if owner number is reused");
        Check(begin(8) && !a.Current(o,"code",Start.AddSeconds(9)) && a.Status.Contains("身份"),"missing PID cannot weaken real process match");
        Check(begin(10) && !a.Current(o,"1Password",Start.AddSeconds(11),45) && a.Status.Contains("受保护"),"protected foreground reason");
        Check(begin(12) && !a.Current(o,"LockApp",Start.AddSeconds(13),46) && a.Status.Contains("锁屏"),"locked desktop reason");
        foreach(string reason in new[]{AiActivity.Idle,AiActivity.Locked,AiActivity.Protected,AiActivity.Moving,AiActivity.Unavailable,AiActivity.OwnForeground}){
            Check(begin(14) && !a.Current(o,null,Start.AddSeconds(15),0,reason) && a.Status==reason && a.LocalHint=="",
                "recognized status gives a private explanation: "+reason);
        }
        Check(begin(16) && !a.Current(o,null,Start.AddSeconds(17),0,"my secret document") && !a.Status.Contains("secret"),
            "reject unrecognized reason text");
        Check(begin(18) && !a.Current(o,"code",Start.AddSeconds(40),101) && a.Status.Contains("中断"),"resumed after a long sampling gap");
        Check(begin(41) && !a.Current(o,"code",Start.AddSeconds(132),101) && a.Status=="回复已过期","absolute expiry reason");
        Check(begin(133) && !a.Current(o,"code",Start.AddSeconds(132),101) && a.Status.Contains("时间变化"),"clock rewind reason");
        Check(begin(134),"start before quiet");o.QuipQuiet="11:02-11:03";
        Check(!a.Current(o,"code",Start.AddSeconds(135),101) && a.Status.Contains("安静时段"),"quiet period reason");
        o.QuipQuiet="";begin(136);o.QuipRules="code=0";
        Check(!a.Current(o,"code",Start.AddSeconds(137),101) && a.Status.Contains("停用"),"new local block reason");
        o.QuipRules="";begin(138);o.QuipCategories="code=文字编辑";
        Check(!a.Current(o,"code",Start.AddSeconds(139),101) && a.Status.Contains("类别"),"changed classification reason");
        o.QuipCategories="";begin(140);o.QuipEnabled=false;
        Check(!a.Current(o,"code",Start.AddSeconds(141),101) && a.Status.Contains("关闭"),"disable reason");
        o.QuipEnabled=true;
        var stable=new AiActivity();
        bool early=false;
        for(int sec=0;sec<=30;sec+=3)
            early|=stable.Tick(o,"code",Start.AddSeconds(sec),true,false,out category,out duration,sec<30?101u:202u);
        Check(!early && stable.Tick(o,"code",Start.AddSeconds(36),true,false,out category,out duration,202) && duration==6,
            "a new PID restarts continuous foreground duration");
    }
    static void Mapping()
    {
        Check(AiActivity.ValidCategories(null) && AiActivity.ValidCategories("  \r\n"),"blank category rules");
        Check(AiActivity.ValidCategories("JavaW.exe=游戏\n custom tool = 编程开发 \r\nnotepad=文字编辑"),"category assignments share exe normalization");
        Check(!AiActivity.ValidCategories("code=编程开发\nCODE.EXE=视频播放"),"no duplicate assignments");
        Check(!AiActivity.ValidCategories("code=游戏\0") && !AiActivity.ValidCategories("code=未知分类") &&
            !AiActivity.ValidCategories("app=编程开发=300") && !AiActivity.ValidCategories("a/b=游戏"),"reject free text and malformed category assignments");
        Check(!AiActivity.ValidCategories("Bitwarden=网页浏览") && !AiActivity.ValidCategories("lockapp=视频播放"),"never reclassify protected apps");
        var o=Options();var a=new AiActivity();
        foreach(var pair in new[]{"codex","codex desktop","openai.codex","DeepSeek-Harness","Antigravity","Zed"})
            Check(Sample(a,o,pair,0,true) && category=="编程开发","recognized development alias "+pair);
        o.QuipCategories="javaw=游戏\ncode=文字编辑";
        Check(Sample(a,o,"JavaW.exe",0,true) && category=="游戏" && a.LocalHint.Contains("javaw.exe") &&
            a.LocalHint.Contains("游戏") && !a.Status.Contains("javaw"),"only local hint contains process");
        Check(Sample(a,o,"Code",1,true) && category=="文字编辑","category override of a known app");
        o.QuipCategories="code=编程开发";
        Check(!a.Current(o,"code",Start.AddSeconds(2)),"a changed classification invalidates pending context");
        o.QuipRules="code=0";
        Check(!Sample(a,o,"code",3,true) && a.LocalHint=="" && category==null,"blocklist wins over classification");
        o.QuipCategories="broken";
        Check(!Sample(a,o,"chrome",4,true) && category==null,"malformed category settings fail closed");
        o.QuipCategories="";o.QuipRules="";
        Check(!Sample(a,o,"notepad",5) && a.LocalHint.Contains("notepad.exe") && !Sample(a,o,null,8) &&
            a.LocalHint.Contains("notepad.exe"),"recent local hint survives opening the settings window");
        Check(NoEarlyCall(a,o,null,11,132) && a.LocalHint=="","expired hint disappears");
        Check(!Sample(a,o,"zoom",132) && a.LocalHint=="","never expose sensitive process");
    }
    static void Frequency()
    {
        var a=new AiActivity();var o=Options();o.QuipStableSeconds=90;o.QuipCooldownSeconds=1200;
        Check(!Sample(a,o,"code",0) && a.Status.Contains("11:01:30") && a.Status.Contains("停留"),"countdown considers longest initial constraint");
        Check(NoEarlyCall(a,o,"code",3,90) && Sample(a,o,"code",90),"stable gate cannot be shortened by a fast interval");
        a.Complete(false);
        Check(NoEarlyCall(a,o,"code",93,120) && Sample(a,o,"code",120),"silent or filtered request uses interval only");
        Check(a.Current(o,"code",Start.AddSeconds(123)),"reply after three seconds");
        a.Complete(true);
        Check(!Sample(a,o,"code",126) && a.Status.Contains("冷却") && a.Status.Contains("11:22:03"),"countdown targets actual display, not dispatch");
        Check(NoEarlyCall(a,o,"code",129,1323) && Sample(a,o,"code",1323),"ordinary mode respects cooldown even with a short interval");
        a.Complete(true);
        o.QuipStrict=true;o.QuipChance=0;
        Check(NoEarlyCall(a,o,"code",1326,1353) && Sample(a,o,"code",1353),"strict interval bypasses probability and same-app cooldown");
        a.Complete(true);
        Check(NoEarlyCall(a,o,"wordpad",1356,1446) && !Sample(a,o,"wordpad",1446,false,false) &&
            Sample(a,o,"wordpad",1449) && duration==93,"strict mode still requires stability and retries once unblocked");
        o.QuipRules="wordpad=0";Check(!Sample(a,o,"wordpad",1452,true),"strict mode cannot bypass blocked app");
        o.QuipRules="";o.QuipQuiet="11:00-12:00";
        Check(NoEarlyCall(a,o,"code",1455,1602),"strict mode respects quiet hours");
        a=new AiActivity();o=Options();o.QuipStrict=true;
        Check(NoEarlyCall(a,o,"code",0,30) && !Sample(a,o,"chrome",30) && !Sample(a,o,"wordpad",33) &&
            !Sample(a,o,"code",36) && !Sample(a,o,"code",39) && Sample(a,o,"code",42) && duration==6,
            "switching applications delays an overdue opportunity only until next continuous stable sample");
        o.QuipRules="code=60";a.Complete(false);
        Check(NoEarlyCall(a,o,"code",45,102) && Sample(a,o,"code",102),"strict mode respects explicit application interval");
        o.QuipEnabled=false;Check(!Sample(a,o,"code",105) && a.LocalHint=="","disabling clears local process hint");
    }
    static void Snapshot()
    {
        var o=Options();o.QuipEnabled=false;o.Enabled=false;
        var a=AiActivity.ForManualSnapshot();
        Check(!Sample(a,o,"code",1,true),"manual only still needs a grant");
        o.VisionMode=2;o.VisionRecipient=o.QuipProvider;
        o.QuipStableSeconds=240;o.QuipIntervalSeconds=7200;o.QuipChance=0;
        Check(!Sample(a,o,"code",3),"manual gate never fires automatically");
        Check(Sample(a,o,"code",4,true) && category=="编程开发","manual snapshot can run when both automatic quips and chat are disabled");
        Check(a.Current(o,"code",Start.AddSeconds(5)),"manual delivery checks same activity");
        o.AiPaused=true;
        Check(!a.Current(o,"code",Start.AddSeconds(6)) && !Sample(a,o,"code",7,true),"pause halts manual delivery and capture");
        o.AiPaused=false;o.QuipRules="code=0";
        Check(!Sample(a,o,"code",8,true),"manual respects blocked app");
        o.QuipRules="";o.QuipQuiet="10:00-12:00";
        Check(!Sample(a,o,"code",9,true),"manual respects quiet period");
        o.QuipQuiet="";
        Check(!Sample(a,o,"keepass",10,true),"manual never authorizes a protected app");
        Check(!Sample(new AiActivity(),o,"code",11,true),"ordinary preview does not opt into automatic mode");
        Check(!o.Enabled && !o.QuipEnabled,"no mutation of preferences");
    }
    static int Main()
    {
        try{
            Rules();Privacy();Schedule();Freshness();Mapping();Frequency();Delivery();Snapshot();
            Console.WriteLine("PASS "+count+" activity checks");return 0;
        }catch(Exception e){Console.Error.WriteLine("FAIL "+e.Message);return 1;}
    }
}
