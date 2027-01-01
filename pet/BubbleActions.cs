using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // This small toolbar knows only paint, layout and callbacks. The preview
        // supplies its own in-memory actions, never the live window's commands.
        enum LineTool { Pin, Replay, Star, Close }
        sealed class LineGlyph : FrameworkElement
        {
            readonly LineTool kind;
            public bool Selected;
            public Brush Color;
            static readonly Geometry PinShape=Geometry.Parse(
                "M6.7,3.2 Q6.7,2.5 7.4,2.5 L16.6,2.5 Q17.3,2.5 17.3,3.2 L17.3,4.3 L15.6,5.6 L16,10.5 Q19.2,12 19.2,15.1 L4.8,15.1 Q4.8,12 8,10.5 L8.4,5.6 L6.7,4.3 Z");
            static readonly Geometry StarShape=Geometry.Parse(
                "M12,2.6 L15,8.6 L21.7,9.6 L16.8,14.2 L18,21 L12,17.8 L6,21 L7.2,14.2 L2.3,9.6 L9,8.6 Z");
            static readonly Geometry ReplayShape=Geometry.Parse(
                "M4,9.2 A8.2,8.2 0 1 1 4.4,16 M3.6,4.1 L3.6,9.5 L9,9.5");
            static readonly Geometry PlayTriangle=Geometry.Parse("M10.8,8.7 L16.1,12.05 L10.8,15.35 Z");
            public LineGlyph(LineTool tool){kind=tool;Width=Height=17;IsHitTestVisible=false;}
            protected override void OnRender(DrawingContext dc)
            {
                Brush ink=Color??Brushes.Black;
                var pen=new Pen(ink,1.9){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
                dc.PushTransform(new ScaleTransform(ActualWidth/24,ActualHeight/24));
                if(kind==LineTool.Pin){
                    dc.PushTransform(new RotateTransform(Selected?0:37,12,12));
                    dc.DrawGeometry(Selected?ink:null,pen,PinShape);
                    dc.DrawLine(pen,new Point(12,15.1),new Point(12,22));
                    dc.Pop();
                }else if(kind==LineTool.Star){
                    dc.DrawGeometry(Selected?ink:null,pen,StarShape);
                }else if(kind==LineTool.Replay){
                    dc.DrawGeometry(null,pen,ReplayShape);dc.DrawGeometry(ink,null,PlayTriangle);
                }else{
                    dc.DrawLine(pen,new Point(6,6),new Point(18,18));
                    dc.DrawLine(pen,new Point(18,6),new Point(6,18));
                }
                dc.Pop();
            }
        }
        sealed class LineTools
        {
            public readonly StackPanel Row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            public readonly Button Pin,Replay,Star;
            readonly bool preview;
            readonly bool inert;
            public bool Pinned,Starred;
            bool night,vivid;
            BubbleTheme palette;
            PackTheme rolePalette;
            static ControlTemplate ToolShape(){
                var outer=new FrameworkElementFactory(typeof(Border));
                outer.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
                outer.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
                outer.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
                outer.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
                var icon=new FrameworkElementFactory(typeof(ContentPresenter));
                icon.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
                icon.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
                outer.AppendChild(icon);
                return new ControlTemplate(typeof(Button)){VisualTree=outer};
            }
            public LineTools(string prefix,Action pin,Action replay,Action star)
            {
                preview=prefix!="bubble";inert=pin==null;
                Pin=Create(LineTool.Pin,prefix+"-pin",pin);
                Replay=Create(LineTool.Replay,prefix+"-replay",replay);
                Star=Create(LineTool.Star,prefix+"-favorite",star);
                Row.Children.Add(Pin);Row.Children.Add(Replay);Row.Children.Add(Star);
                AutomationProperties.SetAutomationId(Row,prefix+"-tools");
            }
            public Button Create(LineTool kind,string id,Action invoke)
            {
                var b=new Button{Template=ToolShape(),Content=new LineGlyph(kind),Width=27,Height=27,
                    BorderThickness=new Thickness(1),Padding=new Thickness(0),Background=Brushes.Transparent,
                    Cursor=inert?Cursors.Arrow:Cursors.Hand,Focusable=!inert,IsHitTestVisible=!inert};
                AutomationProperties.SetAutomationId(b,id);
                ToolTipService.SetInitialShowDelay(b,260);
                ToolTipService.SetShowDuration(b,6000);
                if(invoke!=null)b.Click+=delegate{
                    if(b.IsMouseOver && b.IsKeyboardFocused)Keyboard.ClearFocus();
                    invoke();
                };
                b.IsKeyboardFocusedChanged+=delegate{Paint(b);};
                b.MouseEnter+=delegate{Paint(b);};b.MouseLeave+=delegate{Paint(b);};
                return b;
            }
            static void Name(Button b,string label,string tip,bool? state){
                b.ToolTip=tip;AutomationProperties.SetName(b,label);
                AutomationProperties.SetHelpText(b,tip);
                if(state.HasValue)AutomationProperties.SetItemStatus(b,state.Value?"已开启":"已关闭");
                var glyph=(LineGlyph)b.Content;
                glyph.Selected=state==true;
            }
            void Paint(Button b){
                if(palette==null)return;
                var glyph=(LineGlyph)b.Content;
                bool marked=glyph.Selected;
                Brush ink=vivid?Tint(rolePalette.accent):palette.Accent;
                Brush hover=vivid?Tint(rolePalette.hover):palette.Hover;
                Brush active=vivid?Tint(rolePalette.active):palette.Button;
                if(b==Star && marked){
                    ink=Tint(night?"#FFDB78":"#B56300");
                    active=Tint(night?"#524334":"#FFF0CF");
                }
                if(SystemParameters.HighContrast){
                    ink=b.IsMouseOver?SystemColors.HighlightTextBrush:SystemColors.WindowTextBrush;
                    hover=SystemColors.HighlightBrush;active=SystemColors.WindowBrush;
                }
                b.Background=b.IsMouseOver?hover:marked?active:Brushes.Transparent;
                b.BorderBrush=b.IsKeyboardFocused?ink:Brushes.Transparent;
                glyph.Color=ink;glyph.InvalidateVisual();
            }
            public void Style(BubbleTheme theme,PackTheme selected,bool custom,bool dark,bool reminder, bool pinned, bool saved)
            {
                rolePalette=selected;palette=theme;vivid=custom;night=dark;Pinned=pinned;Starred=saved;
                Replay.Visibility=Star.Visibility=reminder?Visibility.Collapsed:Visibility.Visible;
                Name(Pin,pinned?"取消固定":"固定气泡",pinned?"取消固定，恢复正常停留时间":"固定这条气泡，暂停自动收起和翻句",pinned);
                Name(Replay,"重播台词",preview?"重新试说本句，不朗读":"重播本句，保留当前选项",null);
                Name(Star,saved?"取消收藏":"收藏台词",preview?"仅试演收藏效果，不写手账":saved?"已收藏，点击取消":"收藏到这位伙伴的手账",saved);
                Paint(Pin);Paint(Replay);Paint(Star);
            }
            public void PaintClose(Button close){
                Name(close,"关闭试演气泡","关闭试演气泡",null);Paint(close);
            }
            public static bool Compact(double width,bool hasNext,bool reminder){
                return !reminder && (width<259 || hasNext && width<322);
            }
        }

        DockPanel _toolHeader, _toolFooter;
        LineTools _lineTools;
        TextBlock _bubbleNotice;
        bool _bubblePinned;
        Line _displayedLine;
        PortraitCue _resolvedCue;
        int _displayedRevision=-1;
        string _displayedOwner;
        bool SameReader {get{return _displayedRevision==_roleRevision && _displayedOwner==_who;}}
        bool IsHeld {get{return _bubblePinned && BubbleReading;}}
        bool CanRepeatBubble {get{return BubbleReading && SameReader && !_aiLine && !_bubbleIsReminder && !String.IsNullOrEmpty(_full);}}
        static void MoveTool(FrameworkElement el,DockPanel host,int index,Dock side)
        {
            DockPanel.SetDock(el,side);
            if(el.Parent==host)return;
            var old=el.Parent as Panel;
            if(old!=null)old.Children.Remove(el);
            host.Children.Insert(Math.Min(index,host.Children.Count),el);
        }
        void CreateLineTools(DockPanel header)
        {
            _toolHeader=header;
            _lineTools=new LineTools("bubble",ToggleBubblePin,ReplayBubble,QuickFavorite);
            _toolFooter=new DockPanel{LastChildFill=false,Margin=new Thickness(0,5,0,0),Visibility=Visibility.Collapsed};
            _bubbleNotice=new TextBlock{FontFamily=new FontFamily("Microsoft YaHei UI"),TextWrapping=TextWrapping.Wrap,
                FontSize=12,Margin=new Thickness(0,5,0,0),Visibility=Visibility.Collapsed};
            AutomationProperties.SetAutomationId(_bubbleNotice,"bubble-notice");
        }
        static double ToolMinimum(bool vivid,bool pink,bool lower,bool multi,bool reminder){
            return reminder?194:lower?184:multi?322:vivid?(pink?288:269):231;
        }
        void ApplyToolLayout(){
            bool multi=_bubbleNext.Visibility==Visibility.Visible;
            bool tagged=_sourceTag!=null && _sourceTag.Visibility==Visibility.Visible;
            bool lower=LineTools.Compact(BubbleMaxW,multi,_bubbleIsReminder) || (tagged && ! _aiLine && BubbleMaxW<298);
            _toolFooter.Visibility=lower?Visibility.Visible:Visibility.Collapsed;
            if(lower){
                MoveTool(_lineTools.Row,_toolFooter,0,Dock.Right);
                MoveTool(_bubbleNext,_toolFooter,1,Dock.Left);
            }else{
                MoveTool(_lineTools.Row,_toolHeader,1,Dock.Right);
                MoveTool(_bubbleNext,_toolHeader,2,Dock.Right);
            }
            if(SpeakerStyle && (_bubbleIsReminder || CharacterColors.badge!="none") && (!_bubbleIsReminder || BubbleMaxW>=215 || _bubbleHeading.Text.Length<6))
                _channel.Visibility=Visibility.Visible;
            else _channel.Visibility=Visibility.Collapsed;
            double minimum=ToolMinimum(SpeakerStyle,SpeakerStyle && CharacterColors.badge=="tv",lower,multi,_bubbleIsReminder);
            if(tagged && BubbleMaxW<315)_channel.Visibility=Visibility.Collapsed;
            if(tagged)minimum=Math.Max(minimum,lower?204:(_aiLine?239:287));
            _bubble.MinWidth=Math.Min(BubbleMaxW,minimum);
            _bubbleNotice.Foreground=SystemParameters.HighContrast?SystemColors.WindowTextBrush:SpeakerStyle?Tint(CharacterColors.accent):ActiveBubbleTheme.Accent;
            UpdateLineTools();
        }
        void UpdateLineTools(){
            if(_lineTools==null)return;
            bool saved=!_bubbleIsReminder && SameReader && !String.IsNullOrWhiteSpace(_full) &&
                       _favoriteLines.Contains(NotebookText(_full));
            _lineTools.Style(ActiveBubbleTheme,CharacterColors,SpeakerStyle,InNight,_bubbleIsReminder || _aiLine,_bubblePinned,saved);
        }
        void LineNotice(string message){
            if(_bubbleNotice==null)return;
            bool hadNotice=_bubbleNotice.Visibility==Visibility.Visible;
            _bubbleNotice.Text=message??"";
            _bubbleNotice.Visibility=String.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
            if((hadNotice || _bubbleNotice.Visibility==Visibility.Visible) && BubbleReading)ApplyHeight(true);
        }
        void ResetLineTools(){
            _bubblePinned=false;_displayedRevision=-1;_displayedOwner=null;
            _displayedLine=default(Line);_aiLine=false;
            if(_bubbleNotice!=null){_bubbleNotice.Text="";_bubbleNotice.Visibility=Visibility.Collapsed;}
        }
        void ToggleBubblePin(){
            if(!BubbleReading || _closing)return;
            _bubblePinned=!_bubblePinned;
            if(_bubblePinned)CancelClick();
            UpdateLineTools();ArmSequence();ArmBubbleHide();
        }
        void QuickFavorite(){
            if(!CanRepeatBubble || _closing)return;
            string text=NotebookText(_full);
            if(String.IsNullOrWhiteSpace(text))return;
            var status=new TextBlock();
            if(!ToggleCompanionFavorite(text,status)){
                LineNotice(_profilesReadError?"手账只读，暂时不能修改收藏。":status.Text);return;
            }
            LineNotice(null);
            if(_companionContent!=null && (_companionTab==1 || _companionTab==2))RefreshCompanion();
            ArmBubbleHide();
        }
        void ReplayBubble(){
            if(!CanRepeatBubble || _closing)return;
            // Keep the resolved text, cue, role, choice handlers and sequence index.
            // No pre-click event, counters, journal insert, network call or callback.
            if(_seqTimer!=null)_seqTimer.Stop();
            if(_hideTimer!=null)_hideTimer.Stop();
            StopTyping();
            if(_speechPrompt!=null)StopCompanionSpeech("重新播放本句。");
            EndLocalTrack();LineNotice(null);
            if(_hideTimer!=null)_hideTimer.Stop();
            SetFace(_displayedLine.Face);ChangeCue(_resolvedCue,_displayedLine.Face);
            Mouth(true);_bubbleScroll.ScrollToTop();
            _textFollow=!ReducePetMotion;
            _bubbleText.Text=_textFollow?FirstGlyph():Displayed(_full);
            if(!UsesSmoothEntry(_who))PlayLocal("Idle:0");
            PlayLineText(_displayedLine);
            ArmSequence();
        }
        Line RecoverDialogue(string text){
            var result=new Line(text,0);
            if(Book==null)return result;
            // Only an authored, non-personal pool is eligible for automatic voice.
            // All other saved text can still be replayed visually or read manually.
            string first=text.Split('\n')[0];
            foreach(var pool in Book.pools){
                var rows=AsList(pool.Value);
                if(rows==null)continue;
                foreach(var raw in rows){
                    var row=raw as Dictionary<string,object>;
                    if(row==null || !TemplateMatches(Tpl(row,"text"),first))continue;
                    result.Face=FaceIndex(Tpl(row,"face"));
                    var tag=Tpl(row,"delivery");
                    bool allow=!PersonalPools.Contains(pool.Key)&&(Station||!Tpl(row,"text").Contains("{"));
                    return result.Styled(!Station&&String.IsNullOrEmpty(tag)?"auto":tag,allow);
                }
            }
            return result;
        }
        void ReplayNotebookLine(string text,int revision,TextBlock status){
            if(_closing || revision!=_roleRevision || String.IsNullOrWhiteSpace(text))return;
            if(CanRepeatBubble && _full==text){
                ReplayBubble();status.Text="已在桌面重播。";return;
            }
            if(IsHeld || BubbleReading && (_bubbleIsReminder || _choices.Visibility==Visibility.Visible)){
                status.Text="先收起当前固定的气泡、提醒或选项，再重播其他台词。";return;
            }
            if(!IsVisible || WindowState==WindowState.Minimized)ShowFromTray();
            PresentLine(RecoverDialogue(text),true,null,true);
            status.Text="已在桌面重播，不重复记入手账。";
        }
    }
}
