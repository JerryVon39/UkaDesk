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
        Check(NoEarlyCall(a,o,"code",0,60) && Sample(a,o,"code",60),"per app slower setting");
        Check(NoEarlyCall(a,o,"notepad",63,90) && Sample(a,o,"notepad",90),"different app has its own cooldown");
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
    static int Main()
    {
        try{
            Rules();Privacy();Schedule();Freshness();
            Console.WriteLine("PASS "+count+" activity checks");return 0;
        }catch(Exception e){Console.Error.WriteLine("FAIL "+e.Message);return 1;}
    }
}
