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
                "codex-desktop|codex desktop|codexdesktop|codex-app|codex app|openaicodex|openai codex|openai.codex|deepseek-harness|deepseekharness|"+
                "idea64|pycharm64|rider64|webstorm64|clion64|goland64|studio64|eclipse|sublime_text|sublime_merge|datagrip64|rustrover64|"+
                "antigravity|trae|trae cn|androidstudio|zed|rstudio|code-oss|unity|unrealeditor|godot");
            add("视频播放","potplayermini64|potplayermini|vlc|mpv|mpvnet|mpc-hc|mpc-hc64|mpc-be64|"+
                "bilibili|哔哩哔哩|iqiyi|youku|qqlive|zunevideo|potplayer|potplayer64|mpc-be|wmplayer|kodi|mpv.net");
            add("游戏","minecraft.windows|genshinimpact|yuanshen|starrail|zenlesszonezero|"+
                "league of legends|cs2|dota2|valorant-win64-shipping|eldenring|terraria|stardew valley|hades|balatro|minecraft|ffxiv_dx11|ffxiv|bg3|bg3_dx11|overwatch|rimworldwin64|stellaris|factorio");
            add("音乐播放","spotify|cloudmusic|qqmusic|foobar2000|musicbee|applemusic|aimp|lyricify|kugou|music.ui|zunemusic|musicbeeportable|aimp3|kuwomusic");
            add("网页浏览","chrome|msedge|firefox|brave|opera|vivaldi|chromium|waterfox|arc|zen|brave-browser|floorp|thorium|librewolf|opera_gx|360chrome|360se|qqbrowser|sidekick|yandex");
            add("文字编辑","notepad|notepad++|winword|wps|typora|obsidian|wordpad|notion|onenote|siyuan|write|marktext|notepad3|notepad2|logseq");
            return map;
        }
        internal static string Normalize(string value)
        {
            if(String.IsNullOrWhiteSpace(value))return null;
            string name=value.Trim();
            if(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-4);
            if(!BaseName.IsMatch(name) || name.EndsWith(".",StringComparison.Ordinal) || name!=name.Trim() ||
               name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
            return name.ToLowerInvariant();
        }
        internal static string Category(string name)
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
        static readonly string[] AllowedCategories={"编程开发","视频播放","游戏","音乐播放","网页浏览","文字编辑","其他应用"};
        // A category rule cannot make protected software eligible, and the
        // model can receive only a predefined label, never user-defined text.
        static Dictionary<string,string> Mappings(string rules)
        {
            var map=new Dictionary<string,string>(StringComparer.Ordinal);
            if(rules==null)return map;
            if(rules.Length>8192)return null;
            foreach(string line in rules.Split('\n')){
                if(String.IsNullOrWhiteSpace(line))continue;
                int eq=line.IndexOf('=');
                if(eq<1 || map.Count>=64 || line.IndexOf('\0')>=0)return null;
                string name=Normalize(line.Substring(0,eq));
                string kind=line.Substring(eq+1).Trim();
                if(Category(name)==null || map.ContainsKey(name) || Array.IndexOf(AllowedCategories,kind)<0)return null;
                map.Add(name,kind);
            }
            return map;
        }
        internal static bool ValidCategories(string rules){return Mappings(rules)!=null;}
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
        string active,waiting,waitingKind;
        DateTime observed,since,attempt,requested;
        bool probabilityMiss;
        internal string Status {get;private set;}

        // These values are only for the settings view. Opening our own window
        // makes the foreground probe return null; retain the previous safe
        // sample briefly so a user can actually see which process to configure.
        DateTime hintAt;
        string hint;
        internal string LocalHint
        {
            get{return hint!=null && observed>=hintAt && (observed-hintAt).TotalSeconds<=120?hint:"";}
        }
        void Describe(string name,string kind,DateTime now)
        {
            hintAt=now;
            hint="最近识别 "+now.ToString("HH:mm:ss")+"  ·  "+name+".exe  ·  "+kind+"  ·  "+Status;
        }

        int Interval(AiOptions o,string name,DateTime now,out string kind)
        {
            kind=null;
            if(o==null || !o.QuipEnabled){Status="主动吐槽已关闭";return 0;}
            if(Quiet(o.QuipQuiet,now)){Status="安静时段 "+o.QuipQuiet+"，本轮暂停";return 0;}
            string builtin=Category(name);
            if(builtin==null){Status="未识别到可用前台，可能为桌宠、受保护应用或电脑空闲";return 0;}
            int seconds;
            var map=Rules(o.QuipRules);
            if(map==null){Status="请检查应用规则";return 0;}
            if(!map.TryGetValue(name,out seconds))seconds=o.QuipIntervalSeconds;
            if(seconds==0){Status="已为当前应用停用";return 0;}
            if(seconds<30 || seconds>86400 || o.QuipChance<0 || o.QuipChance>100 ||
                o.QuipStableSeconds<5 || o.QuipStableSeconds>3600 || o.QuipCooldownSeconds<0 ||
                o.QuipCooldownSeconds>86400){Status="请检查吐槽频率";return 0;}
            var aliases=Mappings(o.QuipCategories);
            if(aliases==null){Status="请检查应用类别";return 0;}
            if(!aliases.TryGetValue(name,out kind))kind=builtin;
            return seconds;
        }
        bool Gap(DateTime now)
        {
            return observed==default(DateTime) || now<observed || (now-observed).TotalSeconds>SampleGapSeconds;
        }
        static int Left(DateTime now,DateTime start,int seconds)
        {
            return (int)Math.Max(0,Math.Ceiling(seconds-(now-start).TotalSeconds));
        }
        static string Duration(int seconds)
        {
            return seconds<60?seconds+" 秒":seconds/60+" 分"+(seconds%60==0?"":" "+seconds%60+" 秒");
        }
        static string Deadline(DateTime now,int seconds)
        {
            return "还需 "+Duration(seconds)+"，最早 "+now.AddSeconds(seconds).ToString("HH:mm:ss")+" 检查";
        }

        // The app switch resets the uninterrupted foreground time, never the
        // already elapsed global interval. Once due, a blocked evaluation is
        // retried at the next safe sample without rolling another full interval.
        bool Due(AiOptions o,string name,DateTime now,int interval,bool eligible)
        {
            bool fixedRate=o.QuipStrict;
            if(!fixedRate && o.QuipChance==0){Status="触发概率为零，已暂停自动请求";return false;}
            int next=Left(now,attempt,interval);
            int stable=Left(now,since,o.QuipStableSeconds);
            DateTime last;
            int cool=!fixedRate && recent.TryGetValue(name,out last)?Left(now,last,o.QuipCooldownSeconds):0;
            int left=Math.Max(Math.Max(next,stable),cool);
            if(left>0){
                string cause=cool==left?"同一应用冷却中":stable==left?"等待前台持续停留 "+Duration(o.QuipStableSeconds):
                    probabilityMiss && !fixedRate?"上轮按概率跳过":"等待 "+Duration(interval)+" 间隔";
                Status=cause+"，"+Deadline(now,left);
                return false;
            }
            if(!eligible){Status="已到检查时间，等气泡或免打扰限制解除后重试";return false;}
            probabilityMiss=!fixedRate && random.Next(100)>=o.QuipChance;
            if(probabilityMiss){attempt=now;Status="本轮按概率跳过，"+Deadline(now,interval);return false;}
            return true;
        }

        // Call about every three seconds while opted in, on the UI thread.
        // A preview also consumes an opportunity but never bypasses hard blocks.
        internal bool Tick(AiOptions options,string exe,DateTime now,bool eligible,bool preview,
            out string category,out int seconds)
        {
            category=null;seconds=0;waiting=waitingKind=null;
            if(options==null || !options.QuipEnabled){
                active=hint=null;observed=default(DateTime);recent.Clear();
                Status="主动吐槽已关闭";return false;
            }
            if(Gap(now)){
                if(now<observed)recent.Clear();
                active=hint=null;attempt=now;probabilityMiss=false;
            }
            observed=now;
            string name=Normalize(exe),kind;
            int interval=Interval(options,name,now,out kind);
            if(interval==0){
                active=null;
                if(name!=null || Quiet(options.QuipQuiet,now))hint=null;
                return false;
            }
            if(active!=name){active=name;since=now;}
            if(!preview && !Due(options,name,now,interval,eligible)){Describe(name,kind,now);return false;}
            if(preview && !eligible){Status="当前不适合显示气泡，未请求";Describe(name,kind,now);return false;}
            var expired=new List<string>();
            foreach(var entry in recent)
                if((now-entry.Value).TotalSeconds>=options.QuipCooldownSeconds)expired.Add(entry.Key);
            foreach(string key in expired)recent.Remove(key);
            waiting=name;waitingKind=kind;requested=attempt=now;probabilityMiss=false;
            category=kind;seconds=(int)Math.Min(int.MaxValue,(now-since).TotalSeconds);
            Status="正在生成吐槽";Describe(name,kind,now);return true;
        }

        // Cooldown concerns visible lines, not requests. A rejected line or
        // [SKIP] still respects the trigger interval and the API budget.
        internal void Complete(bool shown)
        {
            if(waiting==null)return;
            if(shown)recent[waiting]=observed;
            Status=shown?"吐槽已显示":"本轮未显示，未计入应用冷却";
            Describe(waiting,waitingKind,observed);
            waiting=waitingKind=null;
        }

        // A stale reply is permanently disqualified even if foreground returns
        // to the same app later. Poll this in place of Tick while generating.
        internal bool Current(AiOptions options,string exe,DateTime now)
        {
            string name=Normalize(exe),kind;
            if(waiting==null)return false;
            if(name!=waiting || Gap(now) || (now-requested).TotalSeconds>ExpirySeconds ||
                Interval(options,name,now,out kind)==0 || kind!=waitingKind){
                active=waiting=waitingKind=hint=null;
                Status="前台变化或请求过期，本轮已跳过";return false;
            }
            observed=now;
            return true;
        }
    }
}
