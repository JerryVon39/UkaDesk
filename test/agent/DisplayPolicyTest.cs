using System;
using UkagakaBangumi;

static class DisplayPolicyTest
{
    static int checks;
    static void Check(bool ok,string text)
    {
        if(!ok)throw new Exception(text);
        checks++; Console.WriteLine("PASS "+text);
    }

    static void Main()
    {
        foreach(int state in new[]{1,3,4,6,7,0,8,-1})
            Check(!String.IsNullOrEmpty(AgentDisplayPolicy.ShellPause(state)),"block shell state "+state);
        foreach(int state in new[]{2,5})
        {
            Check(AgentDisplayPolicy.ShellPause(state)==null,"check window geometry for shell state "+state);
            Check(!AgentDisplayPolicy.IsFullscreen(false,false,false),"ordinary window "+state);
            Check(!AgentDisplayPolicy.IsFullscreen(true,true,false),"framed maximized "+state);
            Check(AgentDisplayPolicy.IsFullscreen(true,true,true),"full client area "+state);
            Check(AgentDisplayPolicy.IsFullscreen(true,false,false),"borderless full screen "+state);
        }
        foreach(string mode in new[]{"assistant","companion","immersive"})
        foreach(bool wait in new[]{true,false})
        foreach(bool allowWait in new[]{true,false})
        foreach(bool allowEnd in new[]{true,false})
        {
            string key=mode+" waiting="+wait+" waitPreference="+allowWait+" endPreference="+allowEnd;
            bool permit=mode=="assistant" && (wait?allowWait:allowEnd);
            Check(AgentDisplayPolicy.ModePause(false,mode,wait,allowWait,allowEnd)==null,"normal "+key);
            Check((AgentDisplayPolicy.ModePause(true,mode,wait,allowWait,allowEnd)==null)==permit,"fullscreen "+key);
        }
        Check(AgentDisplayPolicy.CoversScreen(-1920,0,0,1080,-1920,0,0,1080),"negative monitor coordinates");
        Check(AgentDisplayPolicy.CoversScreen(2,2,2558,1438,0,0,2560,1440),"two pixel tolerance");
        Check(!AgentDisplayPolicy.CoversScreen(0,0,2560,1400,0,0,2560,1440),"taskbar remains visible");
        Check(!AgentDisplayPolicy.CoversScreen(0,0,0,0,0,0,0,0),"invalid monitor");
        Check(AgentDisplayPolicy.RetainMs==600000,"10 minute queued reminder lifetime");
        Check(AgentDisplayPolicy.Expiry("演示模式").Contains("演示模式"),"expiry keeps reason");
        Console.WriteLine("PASS "+checks+" checks");
    }
}
