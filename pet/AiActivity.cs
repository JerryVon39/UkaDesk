using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace UkagakaBangumi
{
    // Active only while opted in. Basenames and cooldowns never leave this
    // in-memory scheduler. The model sees one fixed category and elapsed time.
    internal sealed class AiActivity
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [StructLayout(LayoutKind.Sequential)] struct LastInput {internal uint Size,Tick;}

        const int IdleSeconds=300, SampleGapSeconds=12, ExpirySeconds=90;
        static readonly Regex BaseName=new Regex(@"\A[\p{L}\p{N}_.+()（） -]{1,128}\z",RegexOptions.CultureInvariant);
        static readonly Regex Hours=new Regex(@"\A([01][0-9]|2[0-3]):([0-5][0-9])[ \t]*-[ \t]*([01][0-9]|2[0-3]):([0-5][0-9])\z",RegexOptions.CultureInvariant);

        // Some browsers, IDEs and games have arbitrary process names. Only
        // explicitly known names get a specific label. Never infer page content.
        static readonly Dictionary<string,string> Categories=MakeCategories();
        static Dictionary<string,string> MakeCategories()
        {
            var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            Action<string,string> add=delegate(string category,string names){
                foreach(string name in names.Split('|'))map.Add(name,category);
            };
            add(null,"pet|system|idle|dwm|explorer|lockapp|logonui|winlogon|consent|credentialuibroker|credentialui|"+
                "authhost|runtimebroker|securityhealthsystray|sechealthui|taskmgr|systemsettings|applicationframehost|"+
                "shellexperiencehost|startmenuexperiencehost|searchhost|searchapp|textinputhost|sihost|screensaver|"+
                "msedgewebview2|windowsinternal.composableshell.experiences.textinput.inputapp|"+
                "mstsc|msrdc|anydesk|teamviewer|todesk|sunloginclient|parsec|rustdesk|quickassist|snippingtool|screenclippinghost|"+
                "wechat|wechatappex|weixin|weixinappex|qq|qqnt|tim|telegram|signal|whatsapp|discord|slack|line|wecom|"+
                "dingtalk|feishu|lark|wxwork|zoom|teams|ms-teams|wemeetapp|voovmeeting|skype|outlook|olk|thunderbird|"+
                "cmd|conhost|powershell|powershell_ise|pwsh|windowsterminal|wsl|bash|putty|mobaxterm|securecrt|alacritty|wezterm-gui");
            add("编程开发","code|code - insiders|vscodium|cursor|devenv|codex|deepseek harness|dsh|windsurf|"+
                "idea64|pycharm64|rider64|webstorm64|clion64|goland64|studio64|eclipse|sublime_text|sublime_merge");
            add("视频播放","potplayermini64|potplayermini|vlc|mpv|mpvnet|mpc-hc|mpc-hc64|mpc-be64|"+
                "bilibili|哔哩哔哩|iqiyi|youku|qqlive|zunevideo");
            add("游戏","minecraft.windows|genshinimpact|yuanshen|starrail|zenlesszonezero|"+
                "league of legends|cs2|dota2|valorant-win64-shipping|eldenring|terraria|stardew valley|hades|balatro");
            add("音乐播放","spotify|cloudmusic|qqmusic|foobar2000|musicbee|applemusic|aimp|lyricify|kugou");
            add("网页浏览","chrome|msedge|firefox|brave|opera|vivaldi|chromium|waterfox|arc|zen");
            add("文字编辑","notepad|notepad++|winword|wps|typora|obsidian|wordpad|notion|onenote");
            return map;
        }
        static string Normalize(string value)
        {
            if(String.IsNullOrWhiteSpace(value))return null;
            string name=value.Trim();
            if(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-4);
            if(!BaseName.IsMatch(name) || name.EndsWith(".",StringComparison.Ordinal) || name!=name.Trim() ||
               name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
            return name.ToLowerInvariant();
        }
        static string Category(string name)
        {
            if(name==null)return null;
            string category;
            if(Categories.TryGetValue(name,out category))return category;
            foreach(string token in Sensitive)
                if(name.IndexOf(token,StringComparison.Ordinal)>=0)return null;
            return "其他应用";
        }
        static readonly string[] Sensitive={
            "pass","bitwarden","keeper","dashlane","keeweb","roboform","credential","authenticat","authy","vault","bank","wallet","alipay",
            "payment","paypal","keychain","protonmail","remotedesktop","meeting","密码","口令","银行","支付","钱包","会议","微信","飞书","钉钉","邮箱"
        };

        // Do not query window text, process paths, tools in the background or
        // input contents. Fail closed on privilege or foreground transitions.
        internal static string Foreground()
        {
            try{
                IntPtr hwnd=GetForegroundWindow();
                if(hwnd==IntPtr.Zero || IsIconic(hwnd) || !IsWindowVisible(hwnd))return null;
                var idle=new LastInput{Size=(uint)Marshal.SizeOf(typeof(LastInput))};
                if(!GetLastInputInfo(ref idle) || unchecked((uint)Environment.TickCount-idle.Tick)>=IdleSeconds*1000)return null;
                uint pid;
                if(GetWindowThreadProcessId(hwnd,out pid)==0 || pid==0 || pid==GetCurrentProcessId())return null;
                string name;
                using(var process=Process.GetProcessById((int)pid))name=Normalize(process.ProcessName);
                uint check;
                if(hwnd!=GetForegroundWindow() || GetWindowThreadProcessId(hwnd,out check)==0 || pid!=check)return null;
                return Category(name)==null?null:name;
            }catch{return null;}
        }

        static Dictionary<string,int> Rules(string rules)
        {
            var result=new Dictionary<string,int>(StringComparer.Ordinal);
            if(rules==null)return result;
            if(rules.Length>8192)return null;
            foreach(string line in rules.Split('\n')){
                if(String.IsNullOrWhiteSpace(line))continue;
                int eq=line.IndexOf('='),seconds;
                if(eq<1 || result.Count>=64 || line.IndexOf('\0')>=0)return null;
                string name=Normalize(line.Substring(0,eq));
                if(name==null || result.ContainsKey(name) ||
                   !int.TryParse(line.Substring(eq+1).Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out seconds) ||
                   (seconds!=0 && (seconds<30 || seconds>86400)))return null;
                result.Add(name,seconds);
            }
            return result;
        }
        internal static bool ValidRules(string rules){return Rules(rules)!=null;}
        static bool ParseQuiet(string text,out int start,out int end)
        {
            start=end=-1;
            if(String.IsNullOrWhiteSpace(text))return true;
            if(text.Length>64)return false;
            var m=Hours.Match(text.Trim());
            if(!m.Success)return false;
            start=int.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture)*60+int.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture);
            end=int.Parse(m.Groups[3].Value,CultureInfo.InvariantCulture)*60+int.Parse(m.Groups[4].Value,CultureInfo.InvariantCulture);
            return start!=end;
        }
        internal static bool ValidQuiet(string text)
        {
            int start,end;
            return ParseQuiet(text,out start,out end);
        }
        static bool Quiet(string text,DateTime now)
        {
            int start,end;
            if(!ParseQuiet(text,out start,out end))return true;
            if(start<0)return false;
            int time=now.Hour*60+now.Minute;
            return start<end ? time>=start && time<end : time>=start || time<end;
        }

        readonly Random random=new Random();
        readonly Dictionary<string,DateTime> recent=new Dictionary<string,DateTime>(StringComparer.Ordinal);
        string active,waiting;
        DateTime observed,since,attempt,requested;
        internal string Status {get;private set;}

        int Interval(AiOptions o,string name,DateTime now)
        {
            if(o==null || !o.QuipEnabled){Status="自动吐槽已关闭";return 0;}
            if(Quiet(o.QuipQuiet,now)){Status="当前为吐槽静默时段";return 0;}
            if(Category(name)==null){Status="前台不可用、受保护或已离开电脑";return 0;}
            int seconds;
            var map=Rules(o.QuipRules);
            if(map==null){Status="请检查应用规则";return 0;}
            if(!map.TryGetValue(name,out seconds))seconds=o.QuipIntervalSeconds;
            if(seconds==0){Status="已为当前应用停用";return 0;}
            if(seconds<30 || seconds>86400 || o.QuipChance<0 || o.QuipChance>100 ||
                o.QuipStableSeconds<5 || o.QuipStableSeconds>3600 || o.QuipCooldownSeconds<0 ||
                o.QuipCooldownSeconds>86400){Status="请检查吐槽频率";return 0;}
            return seconds;
        }
        bool Gap(DateTime now)
        {
            return observed==default(DateTime) || now<observed || (now-observed).TotalSeconds>SampleGapSeconds;
        }

        // Call about every three seconds while opted in, on the UI thread.
        // A failed probability roll consumes an opportunity, not a request.
        // Per-app rules replace the global interval, not the cooldown.
        internal bool Tick(AiOptions options,string exe,DateTime now,bool eligible,bool preview,
            out string category,out int seconds)
        {
            category=null;seconds=0;
            waiting=null;
            if(options==null || !options.QuipEnabled){
                active=null;observed=default(DateTime);recent.Clear();
                Status="自动吐槽已关闭";return false;
            }
            if(Gap(now)){
                if(now<observed)recent.Clear();
                active=null;attempt=now;
            }
            observed=now;
            string name=Normalize(exe);
            int interval=Interval(options,name,now);
            if(interval==0){active=null;return false;}
            if(active!=name){active=name;since=now;}
            if(!eligible){Status="暂缓，等待适合说话的时机";return false;}
            int elapsed=(int)Math.Min(int.MaxValue,(now-since).TotalSeconds);
            if(!preview){
                if(options.QuipChance==0){Status="触发概率为零";return false;}
                if(elapsed<options.QuipStableSeconds){Status="等待前台应用保持稳定";return false;}
                if((now-attempt).TotalSeconds<interval){Status="等待下一次检查";return false;}
                DateTime previous;
                if(recent.TryGetValue(name,out previous) && (now-previous).TotalSeconds<options.QuipCooldownSeconds){
                    Status="同一应用仍在冷却";return false;
                }
                attempt=now;
                if(random.Next(100)>=options.QuipChance){Status="本轮按概率跳过";return false;}
            }
            var expired=new List<string>();
            foreach(var entry in recent)
                if((now-entry.Value).TotalSeconds>=options.QuipCooldownSeconds)expired.Add(entry.Key);
            foreach(string key in expired)recent.Remove(key);
            if(options.QuipCooldownSeconds>0)recent[name]=now;
            waiting=name;requested=attempt=now;
            category=Category(name);seconds=elapsed;
            Status="正在生成吐槽";return true;
        }

        // A stale reply is permanently disqualified even if foreground returns
        // to the same app later. Poll this in place of Tick while generating.
        internal bool Current(AiOptions options,string exe,DateTime now)
        {
            string name=Normalize(exe);
            if(waiting==null || name!=waiting || Gap(now) || (now-requested).TotalSeconds>ExpirySeconds ||
                Interval(options,name,now)==0){
                active=waiting=null;Status="前台变化或请求过期，本轮已跳过";return false;
            }
            observed=now;
            return true;
        }
    }
}
