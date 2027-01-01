using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        const string AgentPipeName = "UkaDesk.AgentEvents.v1";
        readonly AgentTracker _agents = new AgentTracker();
        readonly List<AgentNotice> _pendingAgentAlerts = new List<AgentNotice>();
        readonly Dictionary<string,long> _agentLastSeen = new Dictionary<string,long>();
        readonly Dictionary<string,int> _agentModes = new Dictionary<string,int> { {"codex",0}, {"dsh",0} };
        static readonly string[] AgentOptions = {"后台提醒","前后台都提醒","仅记录","停用"};
        bool _agentLongOnly = true, _asyncQuestionsEnabled=true;
        AgentEventPipe _agentPipe;
        long _agentNextBanner, _agentLastRegularNotice;
        bool _agentDirty;
        string _agentDelivery = "";
        int _queuedAgentSignals;
        static long AgentNow() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
        static string AgentName(string key) { return key == "codex" ? "Codex" : "DeepSeek Harness"; }
        static bool RequiresHuman(string state) { return state=="waiting_input" || state=="waiting_approval"; }

        void LoadAgentOptions(Dictionary<string,object> saved)
        {
            object value;
            foreach (string id in new[]{"codex","dsh"})
                if (saved.TryGetValue("agent_"+id+"_mode",out value) && value is int && (int)value>=0 && (int)value<=3)
                    _agentModes[id]=(int)value;
            if(saved.TryGetValue("agent_codex_async",out value) && value is bool)_asyncQuestionsEnabled=(bool)value;
            if(saved.TryGetValue("agent_long_only",out value) && value is bool)_agentLongOnly=(bool)value;
        }

        void StartAgentPipe()
        {
            if (_selfTest || _closing || _agentPipe!=null || _agentModes.Values.All(x=>x==3)) return;
            try
            {
                string name = AgentPipeName;
                // The test build is the shipping binary. Test processes never
                // bind to the normal desktop's channel.
                string qa=Environment.GetEnvironmentVariable("QA_OUT");
                if(!String.IsNullOrEmpty(qa))
                    name += ".qa."+Process.GetCurrentProcess().Id;
                var pipe=new AgentEventPipe(name, message=>
                {
                    if(System.Threading.Interlocked.Increment(ref _queuedAgentSignals)>128 || Dispatcher.HasShutdownStarted)
                    {
                        System.Threading.Interlocked.Decrement(ref _queuedAgentSignals);return;
                    }
                    Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate
                    {
                        System.Threading.Interlocked.Decrement(ref _queuedAgentSignals);
                        if (!_closing && _agentPipe!=null && _agentModes[message.Source]!=3)
                            AcceptAgentSignal(message);
                    }));
                });
                _agentPipe=pipe;
                pipe.Start();
                EnsureAsyncReader();
            }
            catch(Exception ex)
            {
                StopAgentPipe();
                Log("agent listener unavailable: "+ex.GetType().Name);
            }
        }

        void StopAgentPipe()
        {
            StopAsyncReader();
            var pipe=_agentPipe; _agentPipe=null;
            if(pipe!=null)pipe.Dispose();
        }

        void AcceptAgentSignal(AgentSignal message)
        {
            bool firstDsh = message.Source=="dsh" && !_agentLastSeen.ContainsKey("dsh");
            _agentLastSeen[message.Source]=AgentNow();
            _agents.Push(message);
            NoteAgentArrival(message);
            if(firstDsh) WritePetPresence();
            _agentDirty=true;
        }

        // Windows returns a notification state without exposing the foreground
        // document, window title, clipboard or the contents of a notification.
        [DllImport("shell32.dll")]
        static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint processId);
        [DllImport("user32.dll")]
        static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")]
        static extern bool ShowWindowAsync(IntPtr hwnd,int command);

        [DllImport("user32.dll", EntryPoint="GetClientRect")]
        static extern bool AgentClientBounds(IntPtr hwnd,out RECT bounds);

        string AgentPauseReason()
        {
            if(_closing)return "桌宠正在退出";
            if(_autoHidden)return "全屏时已自动隐藏立绘";
            if(FocusActive)return "专注计时中";
            if(_quietUntil>UnixNow())return "已开启临时安静";
            if(ReminderQuiet(ReadReminderSettings(),UnixNow()))return "当前为安静时段";
            if(!FullscreenRemindersPaused && _pendingReminders.Any(r=>r.FireAt<=UnixNow()))return "追番提醒排队中";
            if(_dragging)return "正在拖动立绘";
            if(DeskMenuOpen || PanelOpen)return "桌宠菜单已打开";
            if(_appearanceWindow!=null || _packEditor!=null)return "正在编辑立绘或角色包";
            if(_editingNote)return "正在编辑便条";
            if(_speechPrompt!=null)return "正在选择对话";
            if(_agentSetup!=null && _agentSetup.IsActive)return "正在管理接入";
            if(_agentCenter!=null && _agentCenter.IsActive)return "正在查看 Agent 动态";
            return _screenBlock;
        }

        static bool IsAgentApp(Process app,string source)
        {
            try
            {
                string name=app.ProcessName;
                if (source=="dsh") return String.Equals(name,"DeepSeek Harness",StringComparison.OrdinalIgnoreCase);
                if (String.Equals(name,"Codex",StringComparison.OrdinalIgnoreCase))return true;
                return String.Equals(name,"ChatGPT",StringComparison.OrdinalIgnoreCase) &&
                    app.MainModule.FileName.IndexOf(@"\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)>=0;
            }
            catch { return false; }
        }

        static bool IsAgentForeground(string source)
        {
            try
            {
                uint id;
                GetWindowThreadProcessId(GetForegroundWindow(),out id);
                using(var p=Process.GetProcessById((int)id))return IsAgentApp(p,source);
            }
            catch { return false; }
        }

        static bool ActivateAgentApp(string source)
        {
            // Only a user click can bring an existing app forward. Never
            // execute a command, URL or path sent on the event channel.
            string[] names=source=="codex"?new[]{"ChatGPT","Codex"}:new[]{"DeepSeek Harness"};
            foreach (string name in names)
            {
                IntPtr chosen=IntPtr.Zero;
                foreach (var app in Process.GetProcessesByName(name))
                    using(app)
                    {
                        try
                        {
                            if(app.MainWindowHandle!=IntPtr.Zero && IsAgentApp(app,source))
                                chosen=app.MainWindowHandle;
                        }
                        catch { }
                    }
                if(chosen==IntPtr.Zero)continue;
                if(IsIconic(chosen))ShowWindowAsync(chosen,9);
                return SetForegroundWindow(chosen);
            }
            return false;
        }

        static bool SameAgentEvent(AgentNotice a,AgentNotice b)
        {
            return a.Source==b.Source && a.Session==b.Session && a.Turn==b.Turn && a.State==b.State && a.At==b.At && a.AsyncId==b.AsyncId;
        }

        void AgentTick()
        {
            if(_closing || _selfTest)return;
            long now=AgentNow();
            var live=_agents.Snapshot(now);
            PollAsyncReader(now);
            VerifyAgentInputs(live.Any(x=>x.AsyncId!=null)?_agents.SyncRows(now):live,now);
            var incoming=_agents.Poll(now);
            if(_agentRaised && now>=_agentLiftUntil)ReleaseAgentLayer();
            if(_agentLineVisible && ((!_agentPreview && _agentOnScreen.Any(old=>!live.Any(n=>SameAgentEvent(n,old)))) ||
                !IsVisible || _autoHidden || WindowState==WindowState.Minimized))
            {
                RetireAgentLine();
                _agentNextBanner=0;
            }
            _pendingAgentAlerts.RemoveAll(n=>_agentModes[n.Source]>=2 || !live.Any(s=>SameCandidate(s,n)));
            foreach(var n in incoming)
            {
                if(_agentModes[n.Source]>=2){_agents.MarkWaitHandled(n);DescribeAgent(n,"仅记录模式，未显示气泡");}
                else if(n.State=="completed" && _agentLongOnly && n.StartedAt>0 && n.At-n.StartedAt<60000)
                    DescribeAgent(n,"不足 1 分钟的回复，仅记录");
                else if(!_pendingAgentAlerts.Any(other=>SameCandidate(n,other)))_pendingAgentAlerts.Add(n);
                _agentDirty=true;
            }
            if(_pendingAgentAlerts.Count>0)
            {
                string pause=AgentPauseReason();
                var available=new List<AgentNotice>();
                foreach(var n in _pendingAgentAlerts.ToArray())
                {
                    var receipt=Verdict(n);
                    if(!RequiresHuman(n.State) && now-n.At>=AgentDisplayPolicy.RetainMs)
                    {
                        DescribeAgent(n,AgentDisplayPolicy.Expiry(receipt.LastHold));
                        _pendingAgentAlerts.Remove(n);
                        continue;
                    }
                    if(_userHidden)
                    {
                        _agents.MarkWaitHandled(n);
                        DescribeAgent(n,"立绘隐藏，仅记录");
                        _pendingAgentAlerts.Remove(n);
                        continue;
                    }
                    string reason=null;
                    string policy=FullscreenAgentPause(n);
                    if(n.AsyncId!=null && !_settlingQuestions && AsyncFresh(n,now))continue;
                    if(n.AsyncId!=null && !AsyncFresh(n,now))reason="正在复核异步问题";
                    else if(IsInputCheck(n) && (!live.Any(x=>SameAgentEvent(x,n)) || now-receipt.Confirmed>=4400))
                        reason="正在复核等待";
                    else if(_agentModes[n.Source]==0 && IsAgentForeground(n.Source))
                        reason="来源在前台";
                    else if(pause!=null)reason=pause;
                    else if(policy!=null)reason=policy;
                    else if(now<_agentNextBanner || now-_agentLastRegularNotice<12000)
                        reason="刚有其他提醒";
                    else if(!AgentBubbleFree() && !(_aiLine && !IsHeld))reason="已有气泡或对话占用";
                    if(reason==null)available.Add(n);
                    else
                    {
                        receipt.LastHold=reason;
                        DescribeAgent(n,reason+(RequiresHuman(n.State)?"，稍后复核":"，暂缓至多 10 分钟"));
                    }
                }
                var batch=available.OrderByDescending(n=>RequiresHuman(n.State)).ThenByDescending(n=>n.At).ToArray();
                if(batch.Length!=0 && _aiLine && !IsHeld)DismissBubble();
                if(batch.Length!=0 && ShowAgentLine(batch))
                {
                    _agentNextBanner=now+12000;
                    foreach(var n in batch)
                    {
                        _pendingAgentAlerts.Remove(n);
                        var receipt=Verdict(n);
                        _agents.MarkWaitHandled(n);
                        receipt.DisplayedAt=now;
                        string kind=RequiresHuman(n.State)?"等待":n.State=="failed"?"出错":"回复";
                        var text=AtTime(now)+" "+kind+"气泡已显示";
                        if(!String.IsNullOrEmpty(receipt.LastHold))text+=" · 此前"+receipt.LastHold;
                        if(RequiresHuman(n.State))receipt.WaitResult=text;
                        DescribeAgent(n,text);
                    }
                }
            }
            if(_agentCenter!=null)RefreshAgentCenter(now,live);
        }
    }
}
