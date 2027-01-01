using System;
using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Speech.Synthesis;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        bool _mouthEnabled=true, _autoVoice=false, _speechIsBubble;
        SpeechTrack _localTrack;
        Delivery _intent;
        long _intentAt;
        bool _wantsLine, _voiceOwnsTrack, _resumeTextLip;
        int _utterance, _wordIndex;
        bool LiveRole {get {return _localIdx>=0;}}
        void ReadVoiceOptions(JavaScriptSerializer j,Dictionary<string,object> d)
        {
            if(d.ContainsKey("live_mouth"))_mouthEnabled=StateValue<bool>(j,d,"live_mouth");
            if(d.ContainsKey("auto_local_voice"))_autoVoice=StateValue<bool>(j,d,"auto_local_voice");
        }
        // Older appearance exports do not include playback or speech preferences.
        // Apply only validated values that the migration preview actually selected.
        void ApplyImportedPlayback(Dictionary<string,object> fields)
        {
            object v;
            if(fields.TryGetValue("playback_fps",out v) && v is int && Array.IndexOf(PlaybackRates,(int)v)>=0)_playerFps=(int)v;
            if(fields.TryGetValue("pointer_follow",out v) && v is int && (int)v>=0 && (int)v<=2)_followMode=(int)v;
            if(fields.TryGetValue("live_mouth",out v) && v is bool)_mouthEnabled=(bool)v;
            if(fields.TryGetValue("speech_rate",out v) && v is int && (int)v>=-2 && (int)v<=2)_speechRate=(int)v;
            if(fields.TryGetValue("speech_muted",out v) && v is bool)_speechMuted=(bool)v;
            if(fields.TryGetValue("auto_local_voice",out v) && v is bool)_autoVoice=(bool)v;
            if(_speechPrompt!=null && (_speechMuted || (_speechIsBubble && !_autoVoice)))StopCompanionSpeech("朗读设置已更新。");
            if(!_mouthEnabled)EndLocalTrack();
            if(HasPlayer)_desktopMovie.Configure(EffectivePlayerFps,_followMode);
        }
        void EndLocalTrack()
        {
            if(_localTrack!=null)_localTrack.End();
            _localTrack=null;
            _wantsLine=false;_voiceOwnsTrack=false;_resumeTextLip=false;
        }
        void ActivateLine(bool animate=true)
        {
            if(!_wantsLine || _intent==null || !HasPlayer || _localFailed || _localPaused || _powerSave || ReducePetMotion)return;
            if(_performanceTime.ElapsedMilliseconds-_intentAt>3600 && _speechPrompt==null && (_typer==null||!_typer.IsEnabled)){
                EndLocalTrack();return;
            }
            if(_localTrack!=null)_localTrack.End();
            _localTrack=new SpeechTrack(_desktopMovie,_intent,animate && _autoPoses,_mouthEnabled && (_voiceOwnsTrack || !_bubbleIsReminder || _agentLineVisible));
            if(_voiceOwnsTrack && _speechPrompt!=null)return;
            if(_typed>0 && _typed<=_textElements.Length && _typer!=null && _typer.IsEnabled)UpdateTextMouth();
        }
        void Deliver(Delivery style,bool reading)
        {
            EndLocalTrack();_intent=style;_intentAt=_performanceTime.ElapsedMilliseconds;
            _wantsLine=true;_voiceOwnsTrack=reading;
            ActivateLine();
        }
        Delivery ClickDelivery(Delivery style)
        {
            if(String.IsNullOrEmpty(_spokenHit) || _localIdx<0 || _bubbleIsReminder)return style;
            var view=Packs.Players[_localIdx];
            string[] choices;
            if(!view.Owner.motions.spokenHits || !view.Owner.motions.gestures.TryGetValue(_spokenHit,out choices) ||
               choices==null || choices.Length==0 || Array.IndexOf(choices,style.Clip)>=0)return style;
            foreach(var clip in choices)
                if(view.HasClip(clip))return new Delivery(style.Key,style.Name,clip,style.Form);
            return style;
        }
        bool StartSpokenLine(Line line)
        {
            _utterance++;
            if(!LiveRole)return false;
            var cue=_bubbleIsReminder?PortraitCue.Reminder:line.Cue;
            var style=ClickDelivery(SelectDelivery(Book,line.Text,line.DeliveryKey,line.Face,cue));
            if(_autoVoice && !_speechMuted && !_selfTest && !_closing && IsVisible && WindowState!=WindowState.Minimized && !AmbientDialogueQuiet &&
               !_bubbleIsReminder && line.Readable && line.Text.Length<=180 &&
               !line.Text.Contains("《") && line.Text.IndexOf("http",StringComparison.OrdinalIgnoreCase)<0){
                string text=line.Text.Split('\n')[0];
                if(TryReadLocal(text,null,true,style))return true;
            }
            Deliver(style,false);
            return false;
        }
        string CurrentGlyph()
        {
            if(_typed<1 || _typed>_textElements.Length)return "";
            int left=_textElements[_typed-1],right=_typed==_textElements.Length?_full.Length:_textElements[_typed];
            return _full.Substring(left,right-left);
        }
        void UpdateTextMouth()
        {
            if(!LiveRole||_voiceOwnsTrack||_localTrack==null||_typed<1||_typed>_textElements.Length)return;
            if(_typed>1 && _full.IndexOf("\n好感 +",StringComparison.Ordinal)>=0 &&
               _textElements[_typed-1]>=_full.IndexOf('\n')){_localTrack.Shape(0,0,60);return;}
            _localTrack.Text(CurrentGlyph(),Math.Max(0,_typed-1));
        }
        TimeSpan TextInterval()
        {
            return TimeSpan.FromMilliseconds(LiveRole && _mouthEnabled && !ReducePetMotion && !_powerSave?
                GlyphDelay(CurrentGlyph()):28);
        }
        void EndTypedLine()
        {
            if(_voiceOwnsTrack)return;
            if(_localTrack==null && _wantsLine && BubbleReading)return;
            EndLocalTrack();
        }
        void VoiceViseme(int id,int duration)
        {
            if(_localTrack==null || !_voiceOwnsTrack)return;
            _localTrack.Viseme(id,duration>0?duration:78);
        }
        void VoiceWord(string word)
        {
            if(_localTrack==null || !_voiceOwnsTrack || String.IsNullOrEmpty(word))return;
            if(_performanceTime.ElapsedMilliseconds-_lastViseme>225)
                _localTrack.Text(word,_wordIndex++);
        }
        bool TryReadLocal(string text,TextBlock status,bool auto,Delivery prepared)
        {
            if(String.IsNullOrWhiteSpace(text)||_speechMuted||AmbientQuiet||
                (!auto && _closing) || (auto && (AmbientDialogueQuiet || !LiveRole)))return false;
            try{
                var voice=GetChineseVoice();
                if(voice==null){
                    if(status!=null)status.Text="Windows 尚未提供可用的中文语音。";
                    return false;
                }
                StopCompanionSpeech("已停止朗读。");
                if(!auto && LiveRole){
                    CancelSequence();
                    if(BubbleReading && !_bubbleIsReminder && !IsHeld)DismissBubble();
                }
                voice.Rate=_speechRate;
                _lastViseme=-1000;_wordIndex=0;_speechMouth=1;
                _speechIsBubble=auto;
                _speechStatus=status;
                _speechPrompt=voice.SpeakAsync(text);
                if(LiveRole)Deliver(prepared??SelectDelivery(Book,text,null,0,PortraitCue.Speak),true);
                if(status!=null)status.Text="正在朗读 · "+voice.Voice.Name;
                return true;
            }catch(Exception error){
                Log("speech unavailable: "+error.GetType().Name);
                StopCompanionSpeech("朗读未能开始。");
                _speechIsBubble=false;_speechStatus=null;
                if(status!=null)status.Text="Windows 暂时无法播放，请检查语音和音频设备。";
                return false;
            }
        }
        void FinishVoice(string message)
        {
            bool wasBubble=_speechIsBubble;
            _speechIsBubble=false;
            _speechPrompt=null;
            _lastViseme=-1000;_speechMouth=1;
            if(_voiceOwnsTrack)EndLocalTrack();
            if(_speechStatus!=null)_speechStatus.Text=message;
            _speechStatus=null;
            if(wasBubble && !_closing && BubbleReading)ArmBubbleHide();
        }
        void VoiceOptions(StackPanel panel)
        {
            CompanionOption(panel,"动态立绘说话口型", "companion-live-mouth",_mouthEnabled,value=>{
                _mouthEnabled=value;
                if(!value && _localTrack!=null)_localTrack.End();
                if(value && _wantsLine && HasPlayer)ActivateLine(false);
                SaveState();
            });
            CompanionOption(panel,"自动朗读动态立绘的日常台词", "companion-live-voice",_autoVoice,value=>{
                _autoVoice=value;
                if(!value && _speechIsBubble)StopCompanionSpeech("自动朗读已关闭。");
                SaveState();
            });
            UtilityText(panel,"默认只随文字开口。开启自动朗读后使用 Windows 中文语音，不自动读提醒、便条和番名。静音、专注或免打扰时不自动朗读。");
        }
    }
}
