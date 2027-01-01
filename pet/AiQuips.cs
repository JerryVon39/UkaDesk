using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // Only this opt-in timer samples the foreground for AI. The single
        // outstanding task owns its reservation until the provider settles it.
        AiOptions _quipOptions;
        AiActivity _activity;
        DispatcherTimer _quipTimer;
        Func<string> _quipForeground=null;
        CancellationTokenSource _quipRequest;
        DateTime _previewAt, _quipRetry, _quipAfterChat;
        string _quipNote;
        int _quipErrors;
        readonly AiSceneChange _scene=new AiSceneChange();
        IntPtr _sceneWindow,_sceneDisplay;
        System.Drawing.Rectangle _sceneRegion;
        void ClearScene()
        {
            _scene.Clear();_sceneWindow=_sceneDisplay=IntPtr.Zero;
            _sceneRegion=System.Drawing.Rectangle.Empty;
        }
        string SceneHint(AiWindowCapture frame)
        {
            if(_sceneDisplay!=frame.DisplayHandle || _sceneRegion!=frame.SourceRegion)ClearScene();
            _sceneWindow=frame.WindowHandle;_sceneDisplay=frame.DisplayHandle;_sceneRegion=frame.SourceRegion;
            return _scene.Observe(frame.Jpeg,frame.WindowHandle,frame.OwnerPid,DateTime.Now);
        }
        bool _quipInvalid, _showingQuip, _showingVisualQuip;
        string _quipHold;
        internal bool VisionActive {get{return _quipOptions!=null && _quipOptions.VisionMode==2;}}
        void DisableVision()
        {
            var o=AiVault.Load();
            o.VisionMode=0;o.VisionRecipient="";
            AiVault.Save(o);ResetQuips();
            if(_discardVisionDraft!=null)_discardVisionDraft();
        }
        Action _discardVisionDraft;
        bool DeferIdleLine {get{return _quipRequest!=null || (_quipOptions!=null && _quipOptions.MuteLocalIdle);}}
        readonly List<string> _recentQuips=new List<string>();
        readonly List<string> _quipReviews=new List<string>();
        Window _quipReview;

        string QuipStatus()
        {
            if(AiPaused)return "AI 已暂停。恢复后沿用原设置。";
            if(_snapshotStarting)return "正在确认截图目标…";
            if(_previewAt!=default(DateTime))return "请切到目标应用，6 秒后尝试一次。";
            if(_flight!=null && _flight.Hold!=null)return _flight.Hold+"，最多等候 15 秒，不会重复请求。";
            if(_quipRequest!=null)return "正在生成，切换到其他应用时会放弃本条气泡。";
            string current=!String.IsNullOrEmpty(_quipHold)?_quipHold:_activity==null?null:_activity.Status;
            if(_quipOptions==null || !_quipOptions.QuipEnabled)return _quipNote??"主动吐槽已关闭。";
            if(DateTime.Now<_quipRetry)return _quipNote+" · "+_quipRetry.ToString("HH:mm:ss")+" 后重试";
            return String.IsNullOrEmpty(current)?(_quipNote??"等待前台活动。"):
                String.IsNullOrEmpty(_quipNote)?current:current+"  ·  "+_quipNote;
        }

        void StopQuips()
        {
            ClearScene();_topics.Clear();
            _snapshotVersion++;_snapshotStarting=false;_snapshotPermitted=false;
            _recentTarget=_requestedTarget=new SnapshotTarget();
            CloseSnapshotPicker();
            if(_flight!=null)_flight.Invalid="设置已更改或吐槽已关闭";
            if(_quipTimer!=null)_quipTimer.Stop();
            _previewAt=default(DateTime);
            _activity=null;_quipOptions=null;_quipHold=null;
            _quipInvalid=true;
            if(_quipRequest!=null)_quipRequest.Cancel();
        }
        void ResetQuips()
        {
            StopQuips();
            _quipRetry=DateTime.MinValue;_quipErrors=0;_quipNote=null;
            if(_closing || _selfTest)return;
            try{
                var options=AiVault.Load();
                AiPaused=_pauseSaveFailed || options.AiPaused;
                if(AiPaused)return;
                _snapshotPermitted=options.VisionMode==2 && options.VisionRecipient==options.QuipProvider;
                if(!options.QuipEnabled)return;
                if(!AiVault.HasKey(options.QuipProvider)){_quipNote="请先在 AI 设置中填写吐槽模型的密钥。";return;}
                _quipOptions=options;_activity=new AiActivity();
                StartQuipTick();
            }catch{StopQuips();AiPaused=true;_quipNote="无法读取 AI 设置，已暂停吐槽。";}
        }
        void StartQuipTick()
        {
            if(_quipTimer==null){
                _quipTimer=new DispatcherTimer(DispatcherPriority.Background);
                _quipTimer.Interval=TimeSpan.FromSeconds(3);
                _quipTimer.Tick+=delegate{TickQuips();};
            }
            _quipTimer.Start();
        }
        void PreviewQuip()
        {
            if(AiPaused || _snapshotStarting || _quipOptions==null || _quipRequest!=null || _previewAt!=default(DateTime))return;
            _previewAt=DateTime.Now.AddSeconds(6);
            _quipTimer.Stop();_quipTimer.Start();
        }
        void InvalidateQuip(string reason="正在使用本机预览")
        {
            ClearScene();
            if(_flight!=null)_flight.Invalid=reason;
            _quipInvalid=true;
            _previewAt=default(DateTime);
        }
        void PauseForChat()
        {
            InvalidateQuip("正在手动聊天");
            _quipAfterChat=DateTime.Now.AddMinutes(2);
        }

        // Foreground observations and the chat transcript are separate. Never
        // wake a hidden pet, interrupt a reader or take an Agent notification's slot.
        bool QuipAvailable(bool preview)
        {
            return _snapshotPicker==null && !AiPaused && !_localVisionBusy && !_closing && !_selfTest && IsVisible && !_userHidden && !_autoHidden &&
                WindowState!=WindowState.Minimized && _screenBlock==null && !AmbientDialogueQuiet &&
                !_dragging && !IsHeld && !DeskMenuOpen && !PanelOpen && !CompanionReading &&
                !BubbleReading && _seq==null && _speechPrompt==null && !_agentLineVisible &&
                _pendingAgentAlerts.Count==0 && _pendingReminders.Count==0 &&
                (_aiChat==null || !_aiChat.Occupied) &&
                (preview || DateTime.Now>=_quipAfterChat);
        }
        string QuipBlocked()
        {
            if(_snapshotPicker!=null)return "正在选择截图目标";
            if(_localVisionBusy)return "正在本机预览，自动调用暂停";
            if(_userHidden || _autoHidden || !IsVisible || WindowState==WindowState.Minimized)return "立绘隐藏中";
            if(FocusActive)return "正在专注";
            if(_quietUntil>UnixNow() || AmbientDialogueQuiet)return "全屏或安静时段，暂缓";
            if(_screenBlock!=null)return _screenBlock;
            if(_agentLineVisible || _pendingAgentAlerts.Count!=0 || _pendingReminders.Count!=0)return "提醒优先";
            if(BubbleReading || IsHeld)return "上一个气泡尚未结束";
            if(_aiChat!=null && _aiChat.Occupied)return "聊天中，暂缓";
            if(DateTime.Now<_quipAfterChat)return "聊天后稍停至 "+_quipAfterChat.ToString("HH:mm:ss");
            return "正在交互，稍后再试";
        }
        void TickQuips()
        {
            var o=_quipOptions;
            if(AiPaused || _closing || _snapshotStarting || _snapshotPicker!=null)return;
            try{
                var now=DateTime.Now;_topics.Expire(now);
                if(_sceneWindow!=IntPtr.Zero && (_sceneWindow!=GetForegroundWindow() || AmbientQuiet ||
                   _userHidden || _autoHidden || _screenBlock!=null || _localVisionBusy))ClearScene();
                if(_quipRequest!=null){
                    string wait;
                    if(_flight!=null && _flight.Sent && _flight.Invalid==null && !VerifyQuip(_flight,false,out wait))_quipInvalid=true;
                    return;
                }
                if(o==null || _activity==null)return;
                bool preview=_previewAt!=default(DateTime);
                if(preview){
                    if(now<_previewAt)return;
                    bool late=(now-_previewAt).TotalSeconds>6;
                    _previewAt=default(DateTime);
                    if(late){_quipNote="预览过期，请重新尝试。";RefreshQuipStatus();return;}
                }else if(now<_quipRetry)return;
                string category;int seconds;
                bool ready=QuipAvailable(preview);
                _quipHold=ready?null:QuipBlocked();
                uint pid=0;string cause=null;
                string exe=_screenBlock==null && !_userHidden && !_autoHidden && !AmbientQuiet ? SampleQuipApp(out pid,out cause):null;
                if(cause==AiActivity.Locked)_topics.Clear();
                if(ready && cause!=null)_quipHold=cause;
                if(_sceneWindow!=IntPtr.Zero && !AiWindowCapture.Allowed(exe,o.VisionApps,o.VisionAnyApp))ClearScene();
                if(!_activity.Tick(o,exe,now,ready,preview,out category,out seconds,pid)){
                    if(preview){_quipNote="本次未请求。"+_activity.Status;RefreshQuipStatus();}
                    return;
                }
                GenerateQuip(o,category,seconds,preview,exe,pid);
            }catch{_quipNote="当前活动暂不可用，本轮跳过。";}
        }

        void RefreshQuipStatus()
        {
            try{if(!_closing && _refreshAiUsage!=null)_refreshAiUsage();}catch{}
        }
        // Hold at most one reply. A foreground identity change is terminal.
        // Opening our own menu may obscure the app briefly; never send or
        // deliver until the intended foreground has actually been verified.
        sealed class QuipFlight
        {
            internal AiOptions Options;
            internal AiActivity Scheduler;
            internal string App,Persona,Invalid,Hold;
            internal uint Pid;
            internal int Revision;
            internal bool Preview,Sent;
            internal IntPtr RequestedWindow;
            internal bool Manual {get{return RequestedWindow!=IntPtr.Zero;}}
            internal AiWindowCapture Frame;
        }
        QuipFlight _flight;
        readonly AiQuipMemory _topics=new AiQuipMemory();

        string SampleQuipApp(out uint pid,out string cause)
        {
            if(_quipForeground==null)return AiActivity.Foreground(out pid,out cause);
            // A deterministic source for the isolated offline interaction tests.
            pid=0;cause=null;return _quipForeground();
        }
        void ResetQuipTopic(string reason)
        {
            _topics.Clear();_recentQuips.Clear();InvalidateQuip(reason);
        }
        bool VerifyQuip(QuipFlight f,bool beforeSending,out string wait)
        {
            wait=null;
            if(!String.IsNullOrEmpty(f.Invalid))return false;
            if(_closing)f.Invalid="桌宠已退出";
            else if(f.Revision!=_roleRevision)f.Invalid="角色已切换";
            else if(AiPaused)f.Invalid="AI 已暂停";
            else if(!f.Manual && (_quipOptions!=f.Options || _activity!=f.Scheduler))f.Invalid="设置已更改";
            else if(f.Manual && beforeSending && GetForegroundWindow()!=f.RequestedWindow)f.Invalid="截图目标已切换";
            else if(_quipInvalid)f.Invalid="已改为手动交互";
            else if(_autoHidden || _userHidden || !IsVisible || WindowState==WindowState.Minimized)f.Invalid="立绘已隐藏";
            else if(AmbientQuiet || AmbientDialogueQuiet)f.Invalid=QuipBlocked();
            if(f.Invalid!=null)return false;

            string cause;uint pid;
            string current=SampleQuipApp(out pid,out cause);
            if(cause==AiActivity.Locked)_topics.Clear();
            bool atPet=current==null && cause==AiActivity.OwnForeground;
            if(atPet && !beforeSending && f.Sent){
                // Maintain the expiry clock only; this branch is never ready.
                if(!f.Scheduler.Current(f.Options,f.App,DateTime.Now,f.Pid)){
                    f.Invalid=f.Scheduler.Status;return false;
                }
                wait="正在操作桌宠";return true;
            }
            if(!f.Scheduler.Current(f.Options,current,DateTime.Now,pid,cause)){
                f.Invalid=f.Scheduler.Status??"前台无法确认";return false;
            }
            if(_screenBlock!=null){f.Invalid=_screenBlock;return false;}
            if(f.Frame!=null){
                if(beforeSending){
                    if(!f.Frame.Current()){f.Invalid="发送前窗口已变化";return false;}
                }else if(!f.Frame.DeliveryCurrent(out cause)){
                    f.Invalid=cause??"窗口已受保护";return false;
                }
            }
            if(!QuipAvailable(f.Preview))wait=QuipBlocked();
            return true;
        }
        static string SettleQuip(AiStorage store,AiReservation ticket,bool sent,string provider,AiReply reply)
        {
            if(ticket==null)return null;
            try{
                if(!sent){store.Release(ticket);return null;}
                if(reply!=null && reply.HasUsage){
                    store.Finish(ticket,reply.InputTokens,reply.OutputTokens,reply.CachedTokens);
                    return "输入 "+reply.InputTokens+" / 输出 "+reply.OutputTokens+" Token  ·  约 "+
                        AiPrice(AiStorage.Estimate(provider,reply.InputTokens,reply.OutputTokens,reply.CachedTokens));
                }
                store.Finish(ticket,-1,-1,0);return "用量未确认，保留预估额度";
            }catch{return "用量核对失败，请查看预算";}
        }
        const int DeliveryWaitMs=15000;
        // Short polling is limited to the wait after generation, and no
        // request, screenshot, or further budget reservation occurs here.
        async Task<string> DeliverQuip(QuipFlight f,string text,string mood,bool visual,CancellationToken token)
        {
            var waited=Stopwatch.StartNew();
            for(;;){
                if(token.IsCancellationRequested || f.Invalid!=null)return f.Invalid??"已取消";
                if(f.Hold!=null && waited.ElapsedMilliseconds>=DeliveryWaitMs)return f.Hold+"，等候 15 秒后放弃";
                string hold;
                if(!VerifyQuip(f,false,out hold))return f.Invalid;
                if(hold==null){
                    if(AiPersonaKey()!=f.Persona)return "人格已切换";
                    _speakingChatter=true;_showingQuip=true;_showingVisualQuip=visual;
                    try{if(SayAi(text,mood))return null;}
                    finally{_speakingChatter=false;_showingQuip=false;_showingVisualQuip=false;}
                    hold="气泡暂不可用";
                }
                f.Hold=hold;
                await Task.Delay(300,token);
            }
        }
        async void GenerateQuip(AiOptions o,string category,int seconds,bool preview,string exe,uint pid,IntPtr requestedWindow=default(IntPtr),AiActivity manualScheduler=null)
        {
            if(AiPaused || o.AiPaused || _closing || _quipRequest!=null)return;
            var cts=_quipRequest=new CancellationTokenSource();
            cts.CancelAfter(60000);_quipInvalid=false;
            string provider=o.QuipProvider;
            var f=_flight=new QuipFlight{App=exe,Pid=pid,Revision=_roleRevision,Options=o,Scheduler=manualScheduler??_activity,Preview=preview,RequestedWindow=requestedWindow};
            if(f.Manual && _activity==null)StartQuipTick();
            bool visual=o.VisionMode==2 && AiWindowCapture.Allowed(exe,o.VisionApps,o.VisionAnyApp);
            bool continuity=visual && o.QuipContinuity;
            string outcome="未发送",visible=null,usage=null,tag="",hint="",details="";
            AiReply reply=null;AiReservation ticket=null;
            var clock=Stopwatch.StartNew();
            try{
                if(f.Manual && !visual){outcome="当前应用未获截图授权，未发送";return;}
                f.Persona=AiPersonaKey();
                string prompt=AiQuipText.Prompt(AiPersonaPrompt(),o.QuipMinChars,o.QuipMaxChars,visual,_recentQuips,o.QuipUserFocus);
                if(f.Manual)prompt+="\n这次用户主动请你看图。画面足够清楚且安全时直接回应一个具体细节，保持原有隐私和安全规则。";
                if(continuity)prompt+="\n"+AiQuipMemory.Instructions;
                var messages=new List<AiMessage>{new AiMessage("user",AiQuipText.Facts(category,seconds))};
                string key=AiVault.GetKey(provider);
                if(String.IsNullOrEmpty(key))throw new InvalidOperationException("请为吐槽模型填写密钥。");
                if(AiConversation.ContainsSecret(prompt)||prompt.Contains(key))throw new InvalidOperationException("请检查人格中的敏感内容。");
                string delay;
                if(!VerifyQuip(f,true,out delay) || delay!=null){outcome=(f.Invalid??delay)+"，未发送";return;}
                int bound=AiConversation.Bound(prompt,messages);
                if(visual)bound+=AiProvider.ImageTokenBound(AiModel(provider),768,768)+200+(continuity?384:0);
                ticket=f.Manual?AiVault.ReserveSnapshot(provider,bound,o.QuipMaxTokens):
                    AiVault.ReserveQuip(provider,bound,o.QuipMaxTokens);
                if(visual){
                    if(provider!=o.VisionRecipient){outcome="传图授权已变化，未发送";return;}
                    f.Frame=await AiWindowCapture.CaptureAsync(exe,o.VisionApps,o.CropTop,o.CropBottom,o.CropLeft,o.CropRight,
                        cts.Token,o.VisionDisplay,o.VisionAnyApp,f.RequestedWindow,f.Pid);
                    if(!VerifyQuip(f,true,out delay) || delay!=null || f.Frame.OwnerPid!=pid || (f.Manual && f.Frame.WindowHandle!=f.RequestedWindow) || AiPersonaKey()!=f.Persona){
                        outcome=(f.Invalid??delay??"截图目标已变")+"，未发送";return;
                    }
                    string change=SceneHint(f.Frame);
                    if(continuity)hint=_topics.Hint(exe,pid,category,DateTime.Now);
                    string facts=messages[0].Text+" "+change+" "+hint;
                    if(facts.Contains(key) || AiConversation.Bound(prompt,new[]{new AiMessage("user",facts)})+
                        AiProvider.ImageTokenBound(AiModel(provider),768,768)>bound){outcome="上下文校验失败，未发送";return;}
                    messages[0]=new AiMessage("user",facts);
                    if(!f.Frame.Current()){ClearScene();outcome="发送前窗口已变，未发送截图";return;}
                }
                string effort=provider=="openai"?o.QuipOpenAiEffort:o.QuipDeepSeekEffort;
                var pending=AiProvider.QuipAsync(AiModel(provider),key,effort,prompt,messages,
                    f.Frame==null?null:f.Frame.Jpeg,cts.Token,o.QuipMaxTokens);
                f.Sent=true;
                if(f.Frame!=null)f.Frame.Dispose();
                reply=await pending;
                clock.Stop();
                // Settle at provider completion, before queuing any presentation.
                usage=SettleQuip(AiVault,ticket,true,provider,reply);ticket=null;
                if(f.Invalid!=null || _closing || cts.IsCancellationRequested){outcome=(f.Invalid??"请求已取消")+"，未显示";return;}
                if(!VerifyQuip(f,false,out delay)){outcome=f.Invalid+"，未显示";return;}
                cts.CancelAfter(Timeout.Infinite);
                _quipErrors=0;_quipRetry=DateTime.MinValue;
                if(reply.Text.Contains(key) || AiConversation.ContainsSecret(reply.Text)){
                    outcome="疑似敏感内容，已过滤";return;
                }
                string raw=continuity?AiQuipMemory.Extract(reply.Text,out tag):reply.Text;
                if(raw.Trim()=="[SKIP]"){outcome="角色选择安静";return;}
                string text,mood,reason;
                if(!AiQuipText.Select(raw,category,seconds,o.QuipMinChars,o.QuipMaxChars,_recentQuips,out text,out mood,out reason,visual,o.QuipUserFocus)){
                    outcome=reason=="角色选择安静"?reason:reason+"，已过滤";return;
                }
                var blocked=await DeliverQuip(f,text,mood,visual,cts.Token);
                if(blocked!=null){outcome=blocked+"，未显示";return;}
                visible=text;outcome=f.Hold==null?"已显示":"已补发（"+f.Hold+"）";
                if(continuity)_topics.Remember(exe,pid,category,tag,visible,DateTime.Now);
                _lastIdleSay=DateTime.Now;ScheduleIdleTalk();
                _recentQuips.Add(text);
                if(_recentQuips.Count>12)_recentQuips.RemoveAt(0);
            }
            catch(OperationCanceledException){outcome=f.Invalid??"请求已取消或超时";}
            catch(AiProviderException ex){outcome=ex.Message;}
            catch(InvalidOperationException ex){outcome=(!f.Sent && ticket==null)?ex.Message:visual && !f.Sent?"无法安全截图，未发送":"服务暂不可用";}
            catch{outcome="生成失败";}
            finally{
                clock.Stop();
                if(f.Frame!=null)f.Frame.Dispose();
                if(visual && (reply==null || f.Invalid!=null || _quipInvalid))ClearScene();
                if(f.Scheduler!=null)f.Scheduler.Complete(visible!=null);
                if(_activity==null && _quipTimer!=null){_quipTimer.Stop();ClearScene();_topics.Clear();}
                if(ticket!=null)usage=SettleQuip(AiVault,ticket,f.Sent,provider,reply);
                _quipRequest=null;_flight=null;cts.Dispose();
                if(!_closing){
                    if(o==_quipOptions && !f.Manual){
                        if(reply==null && (ticket==null || f.Sent) && f.Invalid==null){
                            _quipErrors++;
                            _quipRetry=DateTime.Now.AddMinutes(Math.Min(60,5*_quipErrors));
                        }
                        _quipNote=DateTime.Now.ToString("HH:mm:ss")+" "+outcome;
                    }
                    if(f.Manual && !AiPaused)_quipNote="手动截图 · "+outcome;
                    if(f.Sent){
                        if(visible!=null && !String.IsNullOrEmpty(tag))details+="  ·  本轮推测："+AiQuipMemory.Label(tag);
                        if(!String.IsNullOrEmpty(hint))details+="  ·  已提供上轮线索";
                        _quipReviews.Insert(0,DateTime.Now.ToString("HH:mm:ss")+" "+outcome+"  ·  "+(f.Manual?"手动截图":preview?"试吐槽":"自动")+"  ·  "+
                            (visual?(o.VisionDisplay?"整屏":"窗口"):"文字")+"  ·  "+category+details+
                            "\n"+AiTitle(provider)+"  ·  "+clock.Elapsed.TotalSeconds.ToString("0.0")+" 秒"+
                            (visible==null?"":"\n"+visible)+(usage==null?"":"\n"+usage));
                        if(_quipReviews.Count>30)_quipReviews.RemoveAt(30);
                        CountQuip(outcome,visible!=null);
                    }
                    if(f.Manual && !AiPaused && visible==null && f.Invalid==null)
                        SnapshotNote(outcome=="角色选择安静"?"这次没找到适合吐槽的细节。":outcome);
                    RefreshQuipStatus();
                }
            }
        }
        // No rejected text or activity log on disk. Session counts are
        // independent of the bounded list of recent receipts.
        int _sessionShown,_sessionFiltered,_sessionSilent,_sessionOther,_sessionDeferred;
        readonly Dictionary<string,int> _filterCounts=new Dictionary<string,int>();
        void CountQuip(string outcome,bool shown)
        {
            if(shown){_sessionShown++;if(outcome.StartsWith("已补发",StringComparison.Ordinal))_sessionDeferred++;return;}
            if(outcome=="角色选择安静"){_sessionSilent++;return;}
            const string end="，已过滤";
            if(!outcome.EndsWith(end,StringComparison.Ordinal)){_sessionOther++;return;}
            _sessionFiltered++;
            string reason=outcome.Substring(0,outcome.Length-end.Length);
            int n;_filterCounts.TryGetValue(reason,out n);_filterCounts[reason]=n+1;
        }
        string QuipCounts()
        {
            var reasons=new List<string>();
            foreach(var pair in _filterCounts)reasons.Add(pair.Key+" "+pair.Value);
            return "已显示 "+_sessionShown+"   ·   已过滤 "+_sessionFiltered+"   ·   主动沉默 "+_sessionSilent+
                "   ·   其他未显示 "+_sessionOther+"\n已显示的吐槽中，延迟补发 "+_sessionDeferred+" 条"+(reasons.Count==0?"":"\n"+String.Join("   /   ",reasons));
        }
        void OpenQuipReview()
        {
            if(_quipReview!=null){BringUtilityForward(_quipReview);return;}
            StackPanel list;
            var win=_quipReview=UtilityWindow("UkaDesk · 本次吐槽记录",out list);
            AiId(win,"quip-history");win.Width=570;
            AiText(list,"本次吐槽记录","quip-history-title",19,true);
            var summary=AiText(list,QuipCounts(),"quip-totals",13,true);
            AiText(list,"统计本次启动后的调用，下面列出最近 30 次。退出后清空，不保留被过滤的正文。",null,12);
            Action refresh=delegate{
                summary.Text=QuipCounts();
                while(list.Children.Count>4)list.Children.RemoveAt(4);
                if(_quipReviews.Count==0)AiText(list,"本次启动后还没有调用。",null);
                foreach(string item in _quipReviews){
                    var p=new StackPanel();
                    AiText(p,item,null,13);
                    var box=ToolCard(p,10);box.Margin=new Thickness(0,5,0,3);
                    list.Children.Add(box);
                }
                BindPreferenceBrushes(list);
            };
            var buttons=new WrapPanel();list.Children.Add(buttons);
            UtilityButton(buttons,"刷新","ai-quip-refresh",refresh);
            UtilityButton(buttons,"关闭","ai-quip-close",win.Close);
            BindAgentPanel(win,list);
            win.Closed+=delegate{_quipReview=null;};
            win.Activated+=delegate{refresh();};
            refresh();win.Show();
        }
    }
}
