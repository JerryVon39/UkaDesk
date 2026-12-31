using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Linq;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // Live skins are enumerated from the validated character catalog.
        int _localIdx=-1, _surfaceGeneration;
        LocalSurface _desktopMovie;
        bool _localPaused, _localFailed, _tryLocal, _previewOriginal;
        internal void OpenOriginalGallery(){
            if(_closing)return;
            if(_appearanceWindow!=null){_appearanceWindow.Activate();return;}
            _previewOriginal=true;
            try{OpenAppearance();}finally{_previewOriginal=false;}
        }
        bool HasPlayer { get { return _desktopMovie!=null && _desktopMovie.Ready; } }
        // The player and all replay paths must agree. A synthetic Idle
        // between two clips would throw away the outgoing pose and velocity.
        internal static bool UsesSmoothEntry(string role){
            return role==OriginalId;
        }
        string SpeakerName { get { return RoleName(_who); } }

        internal void OpenLocalGallery()
        {
            if(_closing)return;
            if(_appearanceWindow!=null){_appearanceWindow.Activate();return;}
            _tryLocal=true;
            try { OpenAppearance(); }
            finally { _tryLocal=false; }
        }

        static LocalSurface OpenLocalSurface(Panel holder,int idx,bool preview,Action<string> report)
        {
            try { return LocalSurface.Mount(holder,Packs.Players[idx],preview,report); }
            catch(Exception ex)
            {
                Log("Local player unavailable: "+ex.GetType().Name);
                report("error:runtime");return null;
            }
        }
        void UnloadLocalSurface()
        {
            EndLocalTrack();
            _surfaceGeneration++;
            var old=_desktopMovie;
            _desktopMovie=null;
            _localPaused=false;
            if(old!=null){old.Dispose();if(_portraitRig==null)_sprite.Opacity=1;}
            _art.Background=null;_safeInset=0;SetHeadroom();
        }
        void FollowActiveView(){
            _desktopMovie.Follow(_art,Packs.Players[_localIdx].half, () => !_dragging && !_closing && IsVisible && !_localPaused
                && !_powerSave && !ReducePetMotion && _appearanceWindow==null && _desktopMovie!=null);
            _desktopMovie.Configure(_playerFps,_followMode);
        }
        // Reframe only the same loaded, declared rig within a single owner.
        // In particular this must not cancel a typed line or a Windows voice.
        bool TryReframe(int choice)
        {
            if(choice<0 || _localIdx<0 || !HasPlayer || _localFailed || _powerSave || ReducePetMotion)return false;
            var prior=Packs.Players[_localIdx];var next=Packs.Players[choice];
            if(prior.Owner!=next.Owner || prior.Rig==null || prior.Rig!=next.Rig ||
               String.IsNullOrEmpty(next.portraitParameter) || prior.portraitParameter!=next.portraitParameter)return false;
            _localIdx=choice;
            _sprite.Opacity=0;
            _desktopMovie.Reframe(next.half,next.top,next.bottom);
            FollowActiveView();
            return true;
        }
        void SyncLocalSkin()
        {
            int choice=PlayerIndex(_homeSkin.Name);
            if(choice!=_localIdx && !TryReframe(choice))
            {
                if(_speechPrompt!=null && _localIdx>=0)StopCompanionSpeech("已更换立绘，停止朗读。");
                UnloadLocalSurface();
                _localIdx=choice;_localFailed=false;
                if(_bubbleHeading!=null && !_bubbleIsReminder)_bubbleHeading.Text=SpeakerName;
            }
            UpdateLocalSurface(!IsVisible || WindowState==WindowState.Minimized);
        }
        void UpdateLocalSurface(bool hidden)
        {
            if(_localIdx<0 || _closing)return;
            if(hidden && (_wantsLine || _speechPrompt!=null)){
                bool resume=_wantsLine && !_voiceOwnsTrack && !_bubbleIsReminder && _typer!=null && _typer.IsEnabled;
                EndLocalTrack();
                _resumeTextLip=resume;
                if(_speechPrompt!=null)StopCompanionSpeech("已隐藏，停止朗读。");
            }
            // A hidden, still-loading view has no WPF frame to reveal. Dispose it
            // so it can start cleanly when the desktop is shown again.
            if(_powerSave || ReducePetMotion || (hidden && !HasPlayer))
            {
                if(_desktopMovie!=null)UnloadLocalSurface();
                return;
            }
            if(_localFailed)return;
            if(_desktopMovie==null && !hidden)
            {
                int selected=_localIdx, generation=++_surfaceGeneration;
                _desktopMovie=OpenLocalSurface(_art,selected,false,delegate(string message)
                {
                    if(generation!=_surfaceGeneration || _localIdx<0 || _closing)return;
                    if(message=="framed"){
                        PickHeadroom();PositionBubble();
                        if(BubbleReading)ApplyHeight(true);
                    }else if(message=="ready"){
                        FollowActiveView();
                        _sprite.Opacity=0;
                        _art.Background=Brushes.Transparent;
                        _offset.Y=0;_hopT=-1;
                        if(_gestureScale.HasAnimatedProperties)_gestureScale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
                        _gestureScale.ScaleY=1;
                        PickHeadroom();PositionBubble();
                        if(BubbleReading)ApplyHeight(true);
                        ActivateLine();
                        if(!_voiceOwnsTrack && (_typer==null||!_typer.IsEnabled))EndLocalTrack();
                        Log("local player: ready");
                    } else if(message.StartsWith("error:")){
                        _localFailed=true;_sprite.Opacity=1;
                        _art.Background=null;_safeInset=0;SetHeadroom();
                        Log("local player: PNG fallback "+message);
                    }
                });
                if(_desktopMovie==null)_localFailed=true;
            }
            if(!HasPlayer)return;
            if(_localPaused!=hidden){
                _localPaused=hidden;
                _desktopMovie.Command(hidden?"pause":"resume");
                if(!hidden && _resumeTextLip){
                    _resumeTextLip=false;
                    if(!_closing && _intent!=null && _displayedRevision==_roleRevision && _displayedOwner==_who &&
                       BubbleReading && !_bubbleIsReminder && _typer!=null && _typer.IsEnabled){
                        _wantsLine=true;
                        ActivateLine(false);
                    }
                }
            }
        }
        string PlayerHit(Point spritePoint)
        {
            return _desktopMovie.Hit((spritePoint.X+_spriteBounds.X)/ScaledW,(spritePoint.Y+_spriteBounds.Y)/ScaledH);
        }
        void PlayLocal(string clip)
        {
            if(HasPlayer && !_localPaused && !_powerSave && !ReducePetMotion && _autoPoses)
                _desktopMovie.Command("play:"+clip);
        }
        void PlayMappedGesture(string trigger)
        {
            var pack=Registered(_who);string[] mapped;
            if(pack==null || !pack.motions.gestures.TryGetValue(trigger,out mapped) || mapped.Length==0)return;
            var entry=mapped[_performanceRandom.Next(mapped.Length)];
            if(HasPlayer)PlayLocal(entry);
            else if(Array.IndexOf(ShellFaces,entry)>=0 && !BubbleReading && _autoPoses)SetFace(FaceIndex(entry));
        }
        void PlayHit(string hit){PlayMappedGesture(hit);}

        // The fitting-room instance never calls dialogue, state persistence or reminders.
        sealed class LocalPreview : IDisposable
        {
            readonly PetWindow owner;
            readonly StackPanel controls;
            readonly ComboBox clips;
            readonly Button play;
            readonly TextBlock status;
            readonly Panel preview;
            LocalSurface player;
            public Action Refresh;
            readonly TextBlock meter;
            readonly AppearanceDraft draft;
            readonly ComboBox phrases;
            readonly Button perform;
            readonly DispatcherTimer expiry = new DispatcherTimer();
            ReadingClock previewClock;
            readonly Grid balloon=new Grid{Visibility=Visibility.Collapsed};
            BubbleSample sampleCard;
            int trialVersion,modelVersion;
            string editedRole;
            readonly Dictionary<string,string> editedText=new Dictionary<string,string>();
            int charIndex;
            string[] ClipIds=new string[0], ClipLabels=new string[0];
            PackView sampleSkin;
            WrapPanel clipRow,performanceRow;
            Image fallbackImage;
            ShellSkin samplePoster;
            ImageSource originalImage;
            SpeechTrack sampleVoice;
            string spoken, intentLabel;
            int[] symbols;
            static readonly string[] Samples={
                "smile","curious","wink","question","bashful","surprise",
                "tease","concern","doubt","protest","think","sleepy",
                "sheepish","moved","wistful","shock","cry","calm"
            };
            void FillSamples(PackView selected){
                if(editedRole!=null)editedText[editedRole]=phrases.Text;
                editedRole=selected.Owner.id+"@"+selected.Owner.revision;
                sampleSkin=selected;
                var b=selected.Owner.book;
                phrases.Items.Clear();
                foreach(var key in Samples){
                    string pick=null;
                    foreach(var pool in b.pools.Values){
                        var rows=AsList(pool);
                        if(rows==null)continue;
                        foreach(var item in rows){
                            var row=item as Dictionary<string,object>;
                            if(row==null || Tpl(row,"delivery")!=key)continue;
                            string text=Tpl(row,"text");
                            if(text.Contains("{")||text.Length<7||text.Length>32)continue;
                            if(pick==null || Math.Abs(text.Length-16)<Math.Abs(pick.Length-16))pick=text;
                        }
                    }
                    if(pick!=null)phrases.Items.Add(pick);
                }
                foreach(var key in new[]{"chat","random","click","greet0","invite","soft","praise","goodnight"}){
                    object values;
                    if(!b.pools.TryGetValue(key,out values))continue;
                    var rows=AsList(values);
                    if(rows==null)continue;
                    foreach(var item in rows){
                        var row=item as Dictionary<string,object>;if(row==null)continue;
                        var message=Tpl(row,"text").Replace("{nickname}",b.address).Replace("{character}",selected.Owner.name);
                        if(!message.Contains("{") && !phrases.Items.Contains(message))phrases.Items.Add(message);
                        if(phrases.Items.Count>=18)break;
                    }
                    if(phrases.Items.Count>=18)break;
                }
                if(phrases.Items.Count==0)phrases.Items.Add(b.sampleText);
                phrases.SelectedIndex=0;
                string cached;
                if(editedText.TryGetValue(editedRole,out cached) && !String.IsNullOrWhiteSpace(cached))phrases.Text=cached;
            }
            string TextChoice()
            {
                var selected=(phrases.Text??"").Trim();
                int[] cuts=System.Globalization.StringInfo.ParseCombiningCharacters(selected);
                if(cuts.Length>160)selected=selected.Substring(0,cuts[160]);
                if(selected.Length>0 && Char.IsHighSurrogate(selected[selected.Length-1]))selected=selected.Substring(0,selected.Length-1);
                return selected;
            }
            bool CanAnimate {get{return !draft.ReduceMotion && !owner._powerSave && SystemParameters.ClientAreaAnimation && player!=null && player.Ready;}}
            void TrialLine(){
                string line=TextChoice();
                if(String.IsNullOrEmpty(line)){status.Text="先选择或输入一句台词。";phrases.Focus();return;}
                ShowSentence(line,false);
            }
            void ShowSentence(string line,bool replay){
                StopTrial();
                bool saved=replay && sampleCard!=null && sampleCard.Starred;
                bool pin=replay && sampleCard!=null && sampleCard.Pinned;
                spoken=line;
                var style=SelectDelivery(sampleSkin.Owner.book,spoken,null,0,PortraitCue.Speak);
                intentLabel=style.Name;
                clips.SelectedIndex=Array.IndexOf(ClipIds,sampleSkin.HasClip(style.Clip)?style.Clip:"Idle:0");
                if(!CanAnimate && fallbackImage!=null && samplePoster!=null){
                    ActionRule rule;
                    if(sampleSkin.Owner.motions.emotions.TryGetValue(style.Key,out rule) && rule.face!=null){
                        var pose=samplePoster.Resolve(FaceIndex(rule.face));
                        if(pose!=null)fallbackImage.Source=pose.Base;
                    }else fallbackImage.Source=originalImage;
                }
                int revision=++trialVersion;
                sampleCard=new BubbleSample(balloon,sampleSkin.shell,draft.Theme,draft.TextSize,
                    owner.ClampScale(draft.Scale),spoken,
                    delegate{
                        if(revision!=trialVersion||sampleCard==null)return;
                        sampleCard.SetMarks(!sampleCard.Pinned,sampleCard.Starred);
                        SetTrialDelay();TrialStatus();
                    },
                    delegate{if(revision==trialVersion && sampleCard!=null)ShowSentence(spoken,true);},
                    delegate{
                        if(revision!=trialVersion || sampleCard==null)return;
                        sampleCard.SetMarks(sampleCard.Pinned,!sampleCard.Starred);
                        TrialStatus();
                    },
                    delegate{if(revision==trialVersion)CloseSample();});
                sampleCard.SetMarks(pin,saved);
                sampleCard.OnSkip(delegate{
                    if(revision!=trialVersion || sampleCard==null || sampleVoice==null)return;
                    sampleCard.Render(spoken.Length);FinishTrial();
                });
                double inset=CanAnimate?Math.Min(54,Math.Max(0,player.Crown*254-8)):0;
                balloon.Margin=new Thickness(0,4,0,-Math.Round(inset));
                balloon.Background=ScheduleWash;
                balloon.Visibility=Visibility.Visible;
                Panel.SetZIndex(balloon,10);
                TrialStatus();
                if(!CanAnimate){
                    sampleCard.Render(spoken.Length);SetTrialDelay();return;
                }
                if(replay && !UsesSmoothEntry(sampleSkin.Owner.id))player.Command("play:Idle:0");
                sampleVoice=new SpeechTrack(player,style,true,owner._mouthEnabled);
                symbols=System.Globalization.StringInfo.ParseCombiningCharacters(spoken);
                charIndex=0;
                if(previewClock==null)previewClock=new ReadingClock(new DispatcherTimer(),AdvanceTrial);
                double first=AdvanceTrial();
                if(first>0)previewClock.Start(first,true);
            }
            void TrialStatus(){
                if(sampleCard==null)return;
                string note=sampleCard.Starred?"星标仅供预览，不写入手账。":"试演静音，不写入手账。";
                status.Text=intentLabel+(sampleCard.Pinned?" · 已固定":"")+(CanAnimate?"":" · 静态")+" · "+note;
            }
            double AdvanceTrial(){
                if(sampleCard==null || sampleVoice==null){StopTrial();return 0;}
                if(!CanAnimate || charIndex>=symbols.Length){
                    sampleCard.Render(spoken.Length);FinishTrial();return 0;
                }
                int start=symbols[charIndex++];
                int end=charIndex<symbols.Length?symbols[charIndex]:spoken.Length;
                var glyph=spoken.Substring(start,end-start);
                sampleCard.Render(end);
                sampleVoice.Text(glyph,charIndex-1);
                return GlyphDelay(glyph);
            }
            void FinishTrial(){
                StopTrial();
                SetTrialDelay();
            }
            void SetTrialDelay(){
                expiry.Stop();
                if(sampleCard==null || sampleCard.Pinned || sampleVoice!=null || draft.BubbleTime==3 || balloon.IsMouseOver || balloon.IsKeyboardFocusWithin)return;
                int hold=draft.BubbleTime==1?15:draft.BubbleTime==2?30:6;
                expiry.Interval=TimeSpan.FromSeconds(Math.Max(hold,Math.Min(20,3+System.Globalization.StringInfo.ParseCombiningCharacters(spoken).Length/8d)));
                expiry.Start();
            }
            void StopTrial(){
                expiry.Stop();if(previewClock!=null)previewClock.Stop();
                if(sampleVoice!=null)sampleVoice.End();
                sampleVoice=null;
            }
            void CloseSample(){
                if(sampleCard!=null && CanAnimate && sampleSkin!=null && sampleSkin.Owner.motions.resetParameters.Length>0)
                    player.Command("play:Idle:0");
                StopTrial();trialVersion++;
                if(fallbackImage!=null)fallbackImage.Source=originalImage;
                sampleCard=null;
                balloon.Children.Clear();balloon.Visibility=Visibility.Collapsed;
                status.Text="可以重新试说，或换一句台词。";
            }



            public LocalPreview(PetWindow window,StackPanel wardrobe,Panel preview,TextBlock hint,AppearanceDraft draft)
            {
                this.owner=window;this.preview=preview;status=hint; this.draft=draft;
                controls=new StackPanel{Visibility=Visibility.Collapsed};
                var row=clipRow=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
                clips=AppearanceOptions("内置动作","local-clip",ClipLabels,0);
                clips.Width=176;clips.Margin=new Thickness(0,2,8,8); row.Children.Add(clips);
                play=owner.UtilityButton(row,"播放动作","local-play",delegate{
                    CloseSample();
                    if(player!=null && player.Ready && clips.SelectedIndex>=0)
                        player.Command("play:"+ClipIds[clips.SelectedIndex]);
                });
                meter=ScheduleText("",12,ScheduleMuted);
                meter.VerticalAlignment=VerticalAlignment.Center;
                AutomationProperties.SetAutomationId(meter,"local-live-fps");
                row.Children.Add(meter);
                var performance=performanceRow=new WrapPanel {VerticalAlignment=VerticalAlignment.Center};
                var rate=AppearanceOptions("目标帧率","local-rate",PlaybackRates.Select(n=>n+" FPS"),Array.IndexOf(PlaybackRates,draft.Rate));
                var follow=AppearanceOptions("跟随鼠标","local-pointer",FollowLabels,draft.Follow);
                rate.Width=88;follow.Width=76;
                performance.Children.Add(new TextBlock{ Text="目标帧率",Margin=new Thickness(0,3,8,0) });
                performance.Children.Add(rate);
                performance.Children.Add(new TextBlock{Text="跟随鼠标",Margin=new Thickness(16,3,8,0)});
                performance.Children.Add(follow);
                SelectionChangedEventHandler changed=delegate{
                    if(rate.SelectedIndex<0||follow.SelectedIndex<0)return;
                    draft.Rate=PlaybackRates[rate.SelectedIndex]; draft.Follow=follow.SelectedIndex;
                    if(player!=null)player.Configure(draft.Rate,draft.Follow);
                    meter.Text="";
                    if(Refresh!=null)Refresh();
                };
                rate.SelectionChanged+=changed;follow.SelectionChanged+=changed;
                controls.Children.Add(performance);
                controls.Children.Add(row);
                var sentenceRow=new WrapPanel();
                phrases=AppearanceOptions("试演台词，可编辑","local-sample",new string[0],-1);
                phrases.IsEditable=true;
                phrases.IsTextSearchEnabled=false;
                phrases.Width=244; phrases.Margin=new Thickness(0,2,8,6);
                phrases.ToolTip="可以输入自己的台词。只在本机预览，不保存，不朗读。";
                sentenceRow.Children.Add(phrases);
                perform=owner.UtilityButton(sentenceRow,"试说台词","local-speak",TrialLine);
                expiry.Tick+=delegate{
                    expiry.Stop();
                    if(sampleCard!=null && !sampleCard.Pinned && !balloon.IsMouseOver && !balloon.IsKeyboardFocusWithin)CloseSample();
                };
                balloon.MouseEnter+=delegate{expiry.Stop();};
                balloon.MouseLeave+=delegate{SetTrialDelay();};
                balloon.IsKeyboardFocusWithinChanged+=delegate{SetTrialDelay();};
                AutomationProperties.SetAutomationId(balloon,"trial-host");
                phrases.PreviewKeyDown+=delegate(object s,System.Windows.Input.KeyEventArgs key){
                    if(key.Key==System.Windows.Input.Key.Enter && !phrases.IsDropDownOpen && perform.IsEnabled &&
                        System.Windows.Input.InputMethod.Current.ImeState!=System.Windows.Input.InputMethodState.On){
                        TrialLine();key.Handled=true;
                    }
                };
                controls.Children.Add(sentenceRow);
                wardrobe.Children.Insert(wardrobe.Children.IndexOf(preview),controls);
                wardrobe.Children.Insert(wardrobe.Children.IndexOf(preview),balloon);
            }
            public void Show(PackView view,ShellSkin poster,Image fallback,bool reduced)
            {
                int idx=PlayerIndex(view.shell);
                samplePoster=poster;fallbackImage=fallback;originalImage=fallback.Source;
                meter.Text=""; controls.Visibility=Visibility.Visible;play.IsEnabled=false;clips.IsEnabled=false;
                int viewId=++modelVersion;
                FillSamples(view);
                clipRow.Visibility=performanceRow.Visibility=idx<0?Visibility.Collapsed:Visibility.Visible;
                clips.Items.Clear();ClipIds=ClipLabels=new string[0];
                if(idx>=0){
                    var mapped=view.Owner.motions.clips;
                    ClipIds=mapped.Keys.Where(view.HasClip).Concat(view.Rig.clips.Where(x=>!mapped.ContainsKey(x))).Concat(new[]{"Idle:0"}).Distinct().ToArray();
                    ClipLabels=ClipIds.Select(x=>mapped.ContainsKey(x)?mapped[x]:x=="Idle:0"?"回到待机":x).ToArray();
                    foreach(string label in ClipLabels)clips.Items.Add(label);
                    clips.SelectedIndex=0;
                }
                bool still=idx<0 || reduced || owner._powerSave || !SystemParameters.ClientAreaAnimation;
                perform.IsEnabled=still;phrases.IsEnabled=true;
                if(still){
                    status.Text="静态预览。点「试说台词」可以看气泡和断行。";return;
                }
                status.Text="正在载入动态立绘…";
                var holder=new Grid { Height=254,Width=195,HorizontalAlignment=HorizontalAlignment.Center,IsHitTestVisible=false };
                preview.Children.Add(holder);
                player=OpenLocalSurface(holder,idx,true,delegate(string msg){
                    if(modelVersion!=viewId)return;
                    if(msg=="ready"){
                        play.IsEnabled=true; clips.IsEnabled=true;perform.IsEnabled=true;phrases.IsEnabled=true; fallback.Opacity=0;
                        player.Follow(holder,view.half,()=>!owner._closing && !owner._powerSave && !draft.ReduceMotion);
                        player.Configure(draft.Rate,draft.Follow);
                        status.Text="点「试说台词」看气泡。这里的固定、重播和收藏只用于试演。";
                    } else if(msg.StartsWith("fps:")){
                        int value;
                        if(int.TryParse(msg.Substring(4),out value))meter.Text=String.Format("绘制 {0} FPS",value);
                    } else if(msg.StartsWith("played:")){
                        if(sampleCard!=null)return;
                        int clip=Array.IndexOf(ClipIds,msg.Substring(7));
                        status.Text=clip<0?"正在播放":"正在播放 · "+ClipLabels[clip];
                    } else if(msg.StartsWith("error:")){
                        if(sampleCard!=null){sampleCard.Render(spoken.Length);FinishTrial();}
                        perform.IsEnabled=true;phrases.IsEnabled=true;
                        fallback.Opacity=1;play.IsEnabled=false;clips.IsEnabled=false;
                        status.Text="动态立绘暂时不可用，仍可试说台词并预览气泡。";
                        Log("local preview: "+msg);
                    } else if(msg=="busy" && sampleCard==null)status.Text="这个动作正在播放。";
                    else if(msg=="clip-error")status.Text="此动作暂时不能播放，可以换一个试试。";
                });
            }
            public void Dispose()
            {
                ++modelVersion;
                CloseSample();
                samplePoster=null;fallbackImage=null;originalImage=null;
                if(player!=null){player.Dispose();player=null;}
                controls.Visibility=Visibility.Collapsed;
            }
        }
    }
}
