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
        Func<string> _quipForeground=AiActivity.Foreground;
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
            if(_previewAt!=default(DateTime))return "请切到目标应用，6 秒后尝试一次。";
            if(_quipRequest!=null)return "正在生成，切换应用将放弃本条气泡。";
            string current=!String.IsNullOrEmpty(_quipHold)?_quipHold:_activity==null?null:_activity.Status;
            if(_quipOptions==null || !_quipOptions.QuipEnabled)return _quipNote??"主动吐槽已关闭。";
            if(DateTime.Now<_quipRetry)return _quipNote+" · "+_quipRetry.ToString("HH:mm:ss")+" 后重试";
            return String.IsNullOrEmpty(current)?(_quipNote??"等待前台活动。"):
                String.IsNullOrEmpty(_quipNote)?current:current+"  ·  "+_quipNote;
        }

        void StopQuips()
        {
            ClearScene();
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
                if(!options.QuipEnabled)return;
                if(!AiVault.HasKey(options.QuipProvider)){_quipNote="请先在 AI 设置中填写吐槽模型的密钥。";return;}
                _quipOptions=options;_activity=new AiActivity();
                if(_quipTimer==null){
                    _quipTimer=new DispatcherTimer(DispatcherPriority.Background);
                    _quipTimer.Interval=TimeSpan.FromSeconds(3);
                    _quipTimer.Tick+=delegate{TickQuips();};
                }
                _quipTimer.Start();
            }catch{StopQuips();_quipNote="无法读取 AI 设置，已暂停吐槽。";}
        }
        void PreviewQuip()
        {
            if(_quipOptions==null || _quipRequest!=null || _previewAt!=default(DateTime))return;
            _previewAt=DateTime.Now.AddSeconds(6);
            _quipTimer.Stop();_quipTimer.Start();
        }
        void InvalidateQuip()
        {
            ClearScene();
            _quipInvalid=true;
            _previewAt=default(DateTime);
        }
        void PauseForChat()
        {
            InvalidateQuip();
            _quipAfterChat=DateTime.Now.AddMinutes(2);
        }

        // Foreground observations and the chat transcript are separate. Never
        // wake a hidden pet, interrupt a reader or take an Agent notification's slot.
        bool QuipAvailable(bool preview)
        {
            return !_localVisionBusy && !_closing && !_selfTest && IsVisible && !_userHidden && !_autoHidden &&
                WindowState!=WindowState.Minimized && _screenBlock==null && !AmbientDialogueQuiet &&
                !_dragging && !IsHeld && !DeskMenuOpen && !PanelOpen && !CompanionReading &&
                !BubbleReading && _seq==null && _speechPrompt==null && !_agentLineVisible &&
                _pendingAgentAlerts.Count==0 && _pendingReminders.Count==0 &&
                (_aiChat==null || !_aiChat.Occupied) &&
                (preview || DateTime.Now>=_quipAfterChat);
        }
        string QuipBlocked()
        {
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
            if(o==null || _activity==null || _closing)return;
            try{
                var now=DateTime.Now;
                if(_sceneWindow!=IntPtr.Zero && (_sceneWindow!=GetForegroundWindow() || AmbientQuiet ||
                   _userHidden || _autoHidden || _screenBlock!=null || _localVisionBusy))ClearScene();
                if(_quipRequest!=null){
                    if(!_quipInvalid && !_activity.Current(o,_quipForeground(),now))_quipInvalid=true;
                    return;
                }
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
                string exe=_screenBlock==null && !_userHidden && !_autoHidden && !AmbientQuiet ? _quipForeground():null;
                if(_sceneWindow!=IntPtr.Zero && !AiWindowCapture.Allowed(exe,o.VisionApps,o.VisionAnyApp))ClearScene();
                if(!_activity.Tick(o,exe,now,ready,preview,out category,out seconds)){
                    if(preview){_quipNote="本次未请求。"+_activity.Status;RefreshQuipStatus();}
                    return;
                }
                GenerateQuip(o,category,seconds,preview,exe);
            }catch{_quipNote="当前活动暂不可用，本轮跳过。";}
        }

        void RefreshQuipStatus()
        {
            try{if(!_closing && _refreshAiUsage!=null)_refreshAiUsage();}catch{}
        }
        async void GenerateQuip(AiOptions o,string category,int seconds,bool preview,string exe)
        {
            var cts=_quipRequest=new CancellationTokenSource();
            cts.CancelAfter(60000);_quipInvalid=false;
            var revision=_roleRevision;
            string provider=o.QuipProvider;
            var scheduler=_activity;
            AiWindowCapture capture=null;
            bool visual=o.VisionMode==2 && AiWindowCapture.Allowed(exe,o.VisionApps,o.VisionAnyApp);
            string outcome="未发送",visible=null,usage=null;
            AiReply reply=null;AiReservation ticket=null;bool sent=false;
            var clock=Stopwatch.StartNew();
            try{
                string persona=AiPersonaKey();
                string prompt=AiQuipText.Prompt(AiPersonaPrompt(),o.QuipMinChars,o.QuipMaxChars,visual,_recentQuips);
                var messages=new List<AiMessage>{new AiMessage("user",AiQuipText.Facts(category,seconds))};
                string key=AiVault.GetKey(provider);
                if(String.IsNullOrEmpty(key))throw new InvalidOperationException("请为吐槽模型填写密钥。");
                if(AiConversation.ContainsSecret(prompt)||prompt.Contains(key))throw new InvalidOperationException("请检查人格中的敏感内容。");
                if(!_activity.Current(o,_quipForeground(),DateTime.Now)){outcome="前台已切换，未发送";return;}
                int bound=AiConversation.Bound(prompt,messages);
                if(visual)bound+=AiProvider.ImageTokenBound(AiModel(provider),768,768)+200;
                ticket=AiVault.ReserveQuip(provider,bound,o.QuipMaxTokens);
                if(visual){
                    if(provider!=o.VisionRecipient){outcome="传图授权已变化，未发送";return;}
                    capture=await AiWindowCapture.CaptureAsync(exe,o.VisionApps,o.CropTop,o.CropBottom,o.CropLeft,o.CropRight,
                        cts.Token,o.VisionDisplay,o.VisionAnyApp);
                    if(_quipInvalid || o!=_quipOptions || _closing || revision!=_roleRevision ||
                        !scheduler.Current(o,_quipForeground(),DateTime.Now) || !QuipAvailable(preview) ||
                        AiPersonaKey()!=persona || !capture.Current()){
                        outcome="场景已变，未发送截图";return;
                    }
                    string change=SceneHint(capture);
                    if(!String.IsNullOrEmpty(change))messages[0]=new AiMessage("user",messages[0].Text+" "+change);
                    if(!capture.Current()){ClearScene();outcome="场景已变，未发送截图";return;}
                }
                string effort=provider=="openai"?o.QuipOpenAiEffort:o.QuipDeepSeekEffort;
                var pending=AiProvider.QuipAsync(AiModel(provider),key,effort,prompt,messages,
                    capture==null?null:capture.Jpeg,cts.Token,o.QuipMaxTokens);
                sent=true;
                reply=await pending;
                if(_quipInvalid || o!=_quipOptions || _closing || cts.IsCancellationRequested ||
                   revision!=_roleRevision || !_activity.Current(o,_quipForeground(),DateTime.Now) ||
                   !QuipAvailable(preview) || AiPersonaKey()!=persona || (capture!=null && !capture.Current())){
                    outcome="场景已变，未显示";return;
                }
                _quipErrors=0;_quipRetry=DateTime.MinValue;
                string text,mood;
                if(reply.Text.Trim()=="[SKIP]"){outcome="角色选择安静";return;}
                string reason="疑似敏感内容";
                if(reply.Text.Contains(key)|| !AiQuipText.Select(reply.Text,category,seconds,o.QuipMinChars,o.QuipMaxChars,_recentQuips,out text,out mood,out reason,visual)){
                    outcome=reason=="角色选择安静"?reason:reason+"，已过滤";return;
                }
                _speakingChatter=true;_showingQuip=true;_showingVisualQuip=visual;
                try{
                    if(!SayAi(text,mood)){outcome="气泡正忙，未显示";return;}
                }finally{_speakingChatter=false;_showingQuip=false;_showingVisualQuip=false;}
                visible=text;outcome="已显示";
                _lastIdleSay=DateTime.Now;ScheduleIdleTalk();
                _recentQuips.Add(text);
                if(_recentQuips.Count>12)_recentQuips.RemoveAt(0);
            }
            catch(OperationCanceledException){outcome="已取消或超时";}
            catch(AiProviderException ex){outcome=ex.Message;}
            catch(InvalidOperationException ex){outcome=ticket==null?ex.Message:visual && !sent?"无法安全截图，未发送":"服务暂不可用";}
            catch{outcome="生成失败";}
            finally{
                if(capture!=null)capture.Dispose();
                if(visual && (reply==null || _quipInvalid))ClearScene();
                if(scheduler==_activity)scheduler.Complete(visible!=null);
                if(ticket!=null){
                    try{
                        if(!sent)AiVault.Release(ticket);
                        else if(reply!=null && reply.HasUsage){
                            AiVault.Finish(ticket,reply.InputTokens,reply.OutputTokens,reply.CachedTokens);
                            usage="输入 "+reply.InputTokens+" / 输出 "+reply.OutputTokens+" Token  ·  约 "+
                                AiPrice(AiStorage.Estimate(provider,reply.InputTokens,reply.OutputTokens,reply.CachedTokens));
                        }else{AiVault.Finish(ticket,-1,-1,0);usage="用量未确认，保留预估额度";}
                    }catch{usage="用量核对失败，请查看预算";}
                }
                _quipRequest=null;cts.Dispose();
                if(!_closing && o==_quipOptions){
                    if(reply==null && (ticket==null || sent)){
                        _quipErrors++;
                        _quipRetry=DateTime.Now.AddMinutes(Math.Min(60,5*_quipErrors));
                    }
                    _quipNote=DateTime.Now.ToString("HH:mm:ss")+" "+outcome;
                    if(sent){
                        _quipReviews.Insert(0,_quipNote+"  ·  "+(preview?"试吐槽":"自动")+"  ·  "+(visual?(o.VisionDisplay?"整屏":"窗口"):"文字")+"  ·  "+category+
                            "\n"+AiTitle(provider)+"  ·  "+clock.Elapsed.TotalSeconds.ToString("0.0")+" 秒"+
                            (visible==null?"":"\n"+visible)+(usage==null?"":"\n"+usage));
                        if(_quipReviews.Count>30)_quipReviews.RemoveAt(30);
                        CountQuip(outcome,visible!=null);
                    }
                    RefreshQuipStatus();
                }
            }
        }

        // No rejected text or activity log on disk. Session counts are
        // independent of the bounded list of recent receipts.
        int _sessionShown,_sessionFiltered,_sessionSilent,_sessionOther;
        readonly Dictionary<string,int> _filterCounts=new Dictionary<string,int>();
        void CountQuip(string outcome,bool shown)
        {
            if(shown){_sessionShown++;return;}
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
                "   ·   其他未显示 "+_sessionOther+(reasons.Count==0?"":"\n"+String.Join("   /   ",reasons));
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
