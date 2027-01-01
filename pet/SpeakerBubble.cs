using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Collections.Generic;

namespace UkagakaBangumi {
    public partial class PetWindow {
        // Legacy theme IDs 0–2 are part of the backup format.
        const int FollowSpeakerTheme = 3;
        bool SpeakerStyle {get {return _bubbleThemeIndex==FollowSpeakerTheme && CharacterColors!=null && CharacterColors.styled && !SystemParameters.HighContrast;}}
        bool InNight {get {return SpeakerStyle && CharacterColors.night;}}
        static readonly Dictionary<string,SolidColorBrush> TintCache = new Dictionary<string,SolidColorBrush>();
        static SolidColorBrush Tint(string rgb) {
            SolidColorBrush brush;
            if(!TintCache.TryGetValue(rgb,out brush)){
                brush=(SolidColorBrush)new BrushConverter().ConvertFromString(rgb);
                brush.Freeze();TintCache.Add(rgb,brush);
            }
            return brush;
        }
        static Brush Sheet(PackTheme p) {
            var fill=new LinearGradientBrush(Tint(p.top).Color,Tint(p.bottom).Color,90);
            fill.Freeze();return fill;
        }
        sealed class SignalIcon : FrameworkElement {
            public string Badge;
            public string Accent;
            public bool Night, Alert;
            public SignalIcon(){IsHitTestVisible=false;Width=24;Height=24;}
            static Pen Stroke(string color,double width) {
                var pen=new Pen(Tint(color),width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round, LineJoin=PenLineJoin.Round};
                pen.Freeze();return pen;
            }
            static void Spark(DrawingContext d, double x,double y,double radius,Brush fill){
                var geo=new StreamGeometry();
                using(var c=geo.Open()){
                    c.BeginFigure(new Point(x,y-radius),true,true);
                    c.QuadraticBezierTo(new Point(x+.12*radius,y-.15*radius),new Point(x+radius,y),true,true);
                    c.QuadraticBezierTo(new Point(x+.14*radius,y+.12*radius),new Point(x,y+radius),true,true);
                    c.QuadraticBezierTo(new Point(x-.13*radius,y+.15*radius),new Point(x-radius,y),true,true);
                    c.QuadraticBezierTo(new Point(x-.1*radius,y-.12*radius),new Point(x,y-radius),true,true);
                }
                geo.Freeze();d.DrawGeometry(fill,null,geo);
            }
            protected override void OnRender(DrawingContext d){
                if(Alert){
                    var rim=Stroke(Night?"#FFCD7C":"#A84F23",1.45);
                    d.DrawLine(rim,new Point(12,2.5),new Point(12,5));
                    d.DrawEllipse(Tint(Night?"#FFCB82":"#E78A42"),null,new Point(12,19),2.8,2.8);
                    d.DrawGeometry(Tint(Night?"#FFDC9F":"#FFE1A8"),rim,Geometry.Parse("M4,17 Q6.4,15 6.4,11 C6.4,2.3 17.6,2.3 17.6,11 Q17.6,15 20,17 Q20.8,18.8 12,18.8 Q3.2,18.8 4,17Z"));
                    d.DrawGeometry(null,Stroke(Night?"#E2A353":"#BC622D",1.5),Geometry.Parse("M2.5,10 Q2.4,6 5,4 M21.5,10 Q21.6,6 19,4"));
                    return;
                }
                if(Badge=="leaf"){
                    d.DrawGeometry(Tint(Accent??"#116859"),null,Geometry.Parse("M4,18 C2,4 14,6 21,2 C22,16 16,22 4,18 Z"));
                    d.DrawGeometry(null,Stroke("#FFFDFB",1.5),Geometry.Parse("M4,19 Q9,12.5 17,8.5 M11,12 L11,9"));
                    return;
                }
                if(Badge=="moon"){
                    var blue=Tint("#9CD8FF");
                    d.DrawGeometry(blue,null,Geometry.Parse("M13.7,2.5 C7,1.4 1.3,6.8 2.2,13.8 C3.2,22.8 17.3,25.7 21.2,14.9 C12.6,19.2 6,8.4 13.7,2.5 Z"));
                    Spark(d,17.7,7.9,5.2,Tint("#FFE0A1"));
                    Spark(d,22,3,1.8,blue);
                    d.DrawEllipse(Tint("#FFF3E4"),null,new Point(12.5,11.2),.85,.85);
                }else{
                    var color=Tint("#EF537E");var ink=Stroke("#D63867",1.55);
                    d.DrawLine(ink,new Point(6.8,1.9),new Point(11,6.2));
                    d.DrawLine(ink,new Point(11.1,6.2),new Point(15.7,1.8));
                    d.DrawRoundedRectangle(color,null,new Rect(1.3,5.7,21.4,15.7),4,4);
                    d.DrawRoundedRectangle(Tint("#FFFDFB"),null,new Rect(3.9,8.3,16.2,10.4),2.3,2.3);
                    d.DrawLine(ink,new Point(8,12.1),new Point(8,14.4));
                    d.DrawLine(ink,new Point(15.9,12.1),new Point(15.9,14.4));
                    d.DrawGeometry(null,Stroke("#D63867",1.2),Geometry.Parse("M10.5,14.5 Q12,16.2 13.5,14.5"));
                }
            }
            public void Paint(bool night,bool alert){Night=night;Alert=alert;InvalidateVisual();}
        }
        sealed class ChannelTrim : FrameworkElement {
            public string Accent;
            public bool Night;
            public ChannelTrim(){IsHitTestVisible=false;Height=24;VerticalAlignment=VerticalAlignment.Center;ClipToBounds=true;}
            protected override void OnRender(DrawingContext d){
                if(ActualWidth<25)return;
                double right=ActualWidth-4;
                if(!Night){
                    double[] bars={2,5,10,6,13,9,4,6,2};
                    for(int i=0;i<bars.Length;i++){
                        double x=right-(bars.Length-i)*3.8;
                        if(x>1)d.DrawRoundedRectangle(Accent==null?Tint(i%3==0?"#F391AC":"#F7B5C7"):Tint(Accent),null,new Rect(x,12-bars[i]/2,2,bars[i]),1,1);
                    }
                }else{
                    var track=Tint("#6186A9");
                    double x=right-34;
                    d.DrawLine(new Pen(track,.85),new Point(x,14.2),new Point(x+10,8));
                    d.DrawLine(new Pen(track,.85),new Point(x+10,8),new Point(x+22,15));
                    d.DrawLine(new Pen(track,.85),new Point(x+22,15),new Point(x+31,10.5));
                    d.DrawEllipse(Tint("#77A3C9"),null,new Point(x,14.2),1.5,1.5);
                    d.DrawEllipse(Tint("#B5DEF6"),null,new Point(x+10,8),2,2);
                    d.DrawEllipse(Tint("#77A3C9"),null,new Point(x+22,15),1.5,1.5);
                    d.DrawEllipse(Tint("#B5DEF6"),null,new Point(x+31,10.5),1.7,1.7);
                }
            }
        }
        SignalIcon _channel;
        ChannelTrim _trim;
        Button _bubbleNext;
        System.Windows.Shapes.Path _rim;
        bool _textFollow;
        bool _textQueued;

        static Geometry ClassicOutline(double W,double H,double tailHeight,double at,double s,bool below)
        {
            double r = Math.Max(0, Math.Min(Math.Round(14 * s), Math.Min(W / 2, (H - tailHeight) / 2)));
            double th = tailHeight;
            double bodyH = Math.Max(r * 2 + 2, H - th);

            // 尾巴跟着锚点走（at 是气泡内坐标）；留出圆角宽度，别贴着角
            double half = Math.Min(Math.Round(10 * s), Math.Max(2, W / 2 - r - 2));
            double ax = Math.Max(r + half + 2, Math.Min(W - r - half - 2, at));

            var body = new RectangleGeometry(new Rect(0, 0, W, bodyH), r, r);
            var tail = new PathGeometry();
            var fig = new PathFigure
            {
                StartPoint = new Point(ax - half, bodyH - 1),
                IsClosed = true,
                IsFilled = true
            };
            // 两条二次曲线收成一个圆头的尖：风格跟圆角气泡是一套，不是硬邦邦的三角形
            fig.Segments.Add(new QuadraticBezierSegment(new Point(ax - half * 0.55, bodyH + th * 0.62), new Point(ax, bodyH + th), true));
            fig.Segments.Add(new QuadraticBezierSegment(new Point(ax + half * 0.55, bodyH + th * 0.62), new Point(ax + half, bodyH - 1), true));
            tail.Figures.Add(fig);

            var geo = new CombinedGeometry(GeometryCombineMode.Union, body, tail);
            // 气泡在立绘下方时整块轮廓上下翻个身：圆角矩形对称，尾巴就跑到上边去指着她了
            if (below) geo.Transform = new ScaleTransform(1, -1, W / 2, H / 2);
            geo.Freeze();
            return geo;
        }

        static Geometry SpeechOutline(double width,double height,double tail,double anchor,double corner,bool reverse){
            var path=new StreamGeometry();
            double h=height-tail,r=Math.Min(Math.Min(width,h)/2,corner);
            double mid=Math.Min(width-r-20, Math.Max(r+20,anchor));
            double reach=Math.Min(1.65*tail,20);
            using(var c=path.Open()){
                c.BeginFigure(new Point(r,0),true,true);
                c.LineTo(new Point(width-r,0),true,false);
                c.QuadraticBezierTo(new Point(width,0),new Point(width,r),true,true);
                c.LineTo(new Point(width,h-r),true,false);
                c.QuadraticBezierTo(new Point(width,h),new Point(width-r,h),true,true);
                c.LineTo(new Point(mid+reach*.62,h),true,false);
                c.BezierTo(new Point(mid+reach*.24,h),new Point(mid+reach*.30,h+tail*.6),new Point(mid+reach*.44,h+tail*.88),true,true);
                c.QuadraticBezierTo(new Point(mid+reach*.55,h+tail*1.18),new Point(mid+reach*.17,h+tail*.98),true,true);
                c.BezierTo(new Point(mid-reach*.55,h+tail*.73),new Point(mid-reach*.45,h+.2),new Point(mid-reach,h),true,true);
                c.LineTo(new Point(r,h),true,false);
                c.QuadraticBezierTo(new Point(0,h),new Point(0,h-r),true,true);
                c.LineTo(new Point(0,r),true,false);
                c.QuadraticBezierTo(new Point(0,0),new Point(r,0),true,true);
            }
            if(reverse)path.Transform=new ScaleTransform(1,-1,width/2,height/2);
            path.Freeze();return path;
        }
        void ArrangeRim(){
            if(_rim==null)return;
            _rim.Visibility=SpeakerStyle?Visibility.Visible:Visibility.Collapsed;
            _rim.Data=_bubbleSkin.Data;
            _rim.Width=_bubbleSkin.Width;_rim.Height=_bubbleSkin.Height;
            _rim.Stretch=Stretch.Fill;
            _rim.Stroke=Tint(SpeakerStyle?CharacterColors.rim:"#FFFBFC");
            _rim.Fill=_rim.Stroke;_rim.StrokeThickness=4.5;
            _rim.Width+=3.2;_rim.Height+=3.2;
            Canvas.SetLeft(_rim,-1.6);Canvas.SetTop(_rim,-1.6);
        }
        // Read the model's existing alpha mask at line start. Never follow moving
        // bangs frame by frame: that would make the text shake.
        double _safeInset;
        void PickHeadroom(){
            _safeInset=0;
            if(!HasPlayer)return;
            _safeInset=_desktopMovie.Crown;
        }
        void ProtectFace(){
            if(_localIdx<0)return;
            double stop=HasPlayer?_desktopMovie.FaceTop:(Packs.Players[_localIdx].half?.52:.34);
            double clear=Math.Floor(ScaledH*stop)-Math.Max(12,12*BubbleShapeScale);
            var header=(FrameworkElement)_bubbleContent.Children[0];
            double controls=header.DesiredSize.Height+_padY*2+_tailH+
                (_choices.Visibility==Visibility.Visible?_choices.DesiredSize.Height:0)+
                (_toolFooter.Visibility==Visibility.Visible?_toolFooter.DesiredSize.Height:0)+
                (_bubbleNotice.Visibility==Visibility.Visible?_bubbleNotice.DesiredSize.Height:0)+5;
            double line=_bubbleText.LineHeight;
            if(line>0){
                double rows=Math.Max(1,Math.Floor((clear-controls)/line));
                _bubbleScroll.MaxHeight=Math.Min(_bubbleScroll.MaxHeight,line*rows);
            }
        }
        void SetHeadroom(){
            if(_bubble==null || _art==null)return;
            bool above=!_bubbleBelow && Grid.GetRow(_art)!=Grid.GetRow(_bubbleHost);
            double lift=above && HasPlayer ? Math.Max(0,Math.Min(.225*ScaledH,_safeInset*ScaledH-13*BubbleShapeScale)):0;
            _bubble.RenderTransform=lift<.8?Transform.Identity:new TranslateTransform(0,Math.Round(lift));
        }

        // Only reflow the visible text. _full and its grapheme indices, memory,
        // templates and speech prompts stay unchanged.
        int _wrapAfter=-1,_omit;
        string Displayed(string raw){return VisiblePart(raw,_wrapAfter,_omit);}
        static string VisiblePart(string raw,int split,int skip){
            if(split<0||raw.Length<=split+skip)return raw;
            return raw.Substring(0,split).TrimEnd()+"\n"+raw.Substring(split+skip);
        }
        static double LineWidth(TextBlock style,string text){
            var line=new TextBlock{FontFamily=style.FontFamily,FontSize=style.FontSize,Text=text};
            line.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            return line.DesiredSize.Width;
        }
        void BalanceShortLine(){
            SoftWrap(_full,SpeakerStyle,_bubbleIsReminder,BubbleTextMax,_bubbleText,out _wrapAfter,out _omit);
        }
        static void SoftWrap(string content,bool vivid,bool alert,double textMaximum,TextBlock style,out int split,out int skip){
            split=-1;skip=0;
            if(!vivid || String.IsNullOrEmpty(content))return;
            string first=content.Split('\n')[0];
            if(first.Length<6 || first.Length>70)return;
            double max=textMaximum-3;
            double width=LineWidth(style,first);
            if(width<=max)return;
            int dot=first.LastIndexOf(" · ",StringComparison.Ordinal);
            if(alert && dot>0 && LineWidth(style,first.Substring(dot+3))<=max){
                split=dot;skip=3;return;
            }
            if(alert||content.Contains("\n")||width>max*1.85)return;
            double best=Double.PositiveInfinity;
            int[] starts=System.Globalization.StringInfo.ParseCombiningCharacters(first);
            if(starts.Length<6)return;
            for(int k=2;k<starts.Length-1;k++){
                int at=starts[k];
                char left=first[at-1],right=first[at];
                bool natural="。！？，；…～".IndexOf(left)>=0;
                if("，。！？；、…」』》）".IndexOf(right)>=0 || "《「『（".IndexOf(left)>=0)continue;
                if(!natural && (left<0x3400||right<0x3400||width>max*1.6))continue;
                if(!natural && (left>0x9fff||right>0x9fff))continue;
                double a=LineWidth(style,first.Substring(0,at)),b=LineWidth(style,first.Substring(at));
                if(Math.Max(a,b)>max || Math.Min(a,b)<width*.28)continue;
                double cost=Math.Abs(a-b)+(natural?0:width*.31);
                if(cost<best){best=cost;split=at;}
            }
        }

        // Scrollbar styling belongs to the one balloon. Window-wide styles would
        // also recolor notebook and appearance dialogs.
        static Style CompactRail(bool night, bool menuPink=false){
            const string markup=@"<Style TargetType=""{x:Type ScrollBar}"" xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
              <Setter Property=""Width"" Value=""15""/>
              <Setter Property=""Template"">
                <Setter.Value>
                  <ControlTemplate TargetType=""{x:Type ScrollBar}"">
                    <Grid Background=""Transparent"" Margin=""3,1,0,1"">
                      <Border Background=""#202F87CE"" Width=""4"" CornerRadius=""2""/>
                      <Track x:Name=""PART_Track"" Orientation=""Vertical"" IsDirectionReversed=""True"">
                       <Track.DecreaseRepeatButton>
                        <RepeatButton Command=""ScrollBar.PageUpCommand"" Focusable=""False"" Opacity=""0""/>
                       </Track.DecreaseRepeatButton>
                       <Track.Thumb>
                        <Thumb Focusable=""False"" MinHeight=""16"">
                          <Thumb.Template>
                           <ControlTemplate TargetType=""{x:Type Thumb}"">
                            <Grid Background=""Transparent""><Border Background=""ACCENT"" Width=""5"" CornerRadius=""2.5""/></Grid>
                           </ControlTemplate>
                          </Thumb.Template>
                        </Thumb>
                       </Track.Thumb>
                       <Track.IncreaseRepeatButton>
                        <RepeatButton Command=""ScrollBar.PageDownCommand"" Focusable=""False"" Opacity=""0""/>
                       </Track.IncreaseRepeatButton>
                      </Track>
                    </Grid>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
              </Style>";
            if(menuPink) return (Style)System.Windows.Markup.XamlReader.Parse(
                markup.Replace("ACCENT",night?"#F486A9":"#CE527F").Replace("#202F87CE",night?"#48313C":"#F7DDE8"));
            return (Style)System.Windows.Markup.XamlReader.Parse(markup.Replace("ACCENT",night?"#9CDAFF":"#DA5B86").Replace("#202F87CE",night?"#375F89":"#F4D0DB"));
        }
        Style _sunRail,_nightRail;
        void UpdateRail(){
            var key=typeof(System.Windows.Controls.Primitives.ScrollBar);
            if(!SpeakerStyle)_bubbleScroll.Resources.Remove(key);
            else _bubbleScroll.Resources[key]=InNight?(_nightRail??(_nightRail=CompactRail(true))):(_sunRail??(_sunRail=CompactRail(false)));
        }
        bool AccentChoice(Button b){
            string label=AutomationProperties.GetName(b);
            return label=="再聊一句"||label=="去观看"||label=="查看番剧"||label=="逐部处理";
        }
        void PaintBubbleControl(Button b){
            if(b==null)return;
            bool compact=b==_bubbleClose || b==_bubbleNext;
            var basic=ActiveBubbleTheme;
            Brush font=basic.Accent;
            Brush fill=compact?Brushes.Transparent:basic.Button;
            Brush border=compact?Brushes.Transparent:basic.Line;
            Brush hover=basic.Hover,focus=basic.Accent;
            if(SpeakerStyle){
                var p=CharacterColors;
                font=Tint(p.accent);focus=font;
                hover=Tint(p.hover);
                if(!compact){
                    fill=Tint(p.secondary);
                    border=Tint(p.edge);
                    if(AccentChoice(b)){
                        fill=border=Tint(p.primary);font=Tint(p.buttonText);
                        hover=Tint(p.primaryHover);
                    }
                }else if(b==_bubbleClose){
                    font=Tint(p.close);
                }
            }
            if(SystemParameters.HighContrast){
                fill=SystemColors.WindowBrush;hover=SystemColors.HighlightBrush;
                font=b.IsMouseOver?SystemColors.HighlightTextBrush:SystemColors.WindowTextBrush;
                border=SystemColors.WindowTextBrush;focus=SystemColors.HighlightBrush;
            }
            b.Foreground=font;b.Background=b.IsMouseOver?hover:fill;
            b.BorderBrush=b.IsKeyboardFocused?focus:border;
        }
        void WatchBubbleControl(Button b){
            b.MouseEnter+=delegate{PaintBubbleControl(b);};
            b.MouseLeave+=delegate{PaintBubbleControl(b);};
            b.IsKeyboardFocusedChanged+=delegate{PaintBubbleControl(b);};
            PaintBubbleControl(b);
        }
        Border _sourceTag;
        TextBlock _sourceText;
        void SetLineSource(bool reminder)
        {
            if(_sourceTag==null)return;
            _sourceTag.Visibility=reminder?Visibility.Collapsed:Visibility.Visible;
            bool ai=_aiLine && !_localAiFallback;
            _sourceText.Text=ai?(_showingQuip?(_showingVisualQuip?"AI 看图":"AI 吐槽"):"AI 聊天"):_localAiFallback?"本地回退":"本地台词";
            _sourceTag.ToolTip=ai?(_showingQuip?(_showingVisualQuip?"本条由模型结合截图生成":"本条由模型根据活动类别生成，未截图"):"AI 聊天回复"):"本机台词，未由模型生成";
            AutomationProperties.SetName(_sourceTag,_sourceText.Text);
            if(SystemParameters.HighContrast){
                _sourceTag.Background=SystemColors.HighlightBrush;
                _sourceText.Foreground=SystemColors.HighlightTextBrush;
            }else{
                _sourceTag.Background=Tint(ai?(_showingVisualQuip?"#6F36AE":"#B21C61"):"#46576A");
                _sourceText.Foreground=Brushes.White;
            }
        }
        void DressBubble(){
            if(_channel==null)return;
            var classic=ActiveBubbleTheme;
            bool vivid=SpeakerStyle,night=InNight;
            bool access=SystemParameters.HighContrast;
            var p=CharacterColors;
            _channel.Badge=vivid?p.badge:null;
            _channel.Accent=vivid?p.accent:null;
            _channel.Paint(night,_bubbleIsReminder && !_agentLineVisible);
            _channel.Visibility=_trim.Visibility=vivid?Visibility.Visible:Visibility.Collapsed;
            if(_bubbleNext.Visibility==Visibility.Visible && BubbleMaxW<232)_channel.Visibility=Visibility.Collapsed;
            UpdateRail();
            _trim.Night=vivid && p.trim=="stars";
            _trim.Accent=vivid && p.preset!="signal"?p.outline:null;
            if(vivid && p.trim=="none")_trim.Visibility=Visibility.Collapsed;
            _trim.InvalidateVisual();
            if(_bubbleIsReminder && !_agentLineVisible)_trim.Visibility=Visibility.Collapsed;
            _bubbleSkin.Fill=access?SystemColors.WindowBrush:vivid?Sheet(p):classic.Fill;
            _bubbleSkin.Stroke=access?SystemColors.WindowTextBrush:vivid?Tint(p.outline):classic.Line;
            _bubbleSkin.Effect=vivid?null:new DropShadowEffect{Color=Colors.Black,BlurRadius=15,ShadowDepth=2,Direction=270,Opacity=.19};
            _rim.Effect=vivid?new DropShadowEffect{Color=Tint(p.shadow).Color,BlurRadius=12,ShadowDepth=3,Direction=270,Opacity=night?.38:.22}:null;
            _bubbleHeading.FontFamily=new FontFamily(vivid?"Segoe UI, Microsoft YaHei UI":"Georgia");
            _bubbleHeading.FontSize=vivid?13.5:11;
            _bubbleHeading.TextTrimming=TextTrimming.CharacterEllipsis;
            _bubbleHeading.ToolTip=_bubbleHeading.Text;
            _bubbleHeading.Margin=new Thickness(0,0,vivid?6:14,0);
            _bubbleHeading.FontWeight=vivid?FontWeights.SemiBold:FontWeights.Bold;
            _bubbleHeading.Foreground=access?SystemColors.WindowTextBrush:vivid?Tint(p.accent):classic.Accent;
            _bubbleText.Foreground=access?SystemColors.WindowTextBrush:vivid?Tint(p.ink):Ink;
            _bubbleText.FontSize=BubbleFontSize;
            _bubbleText.LineHeight=Math.Round(BubbleFontSize*(vivid?1.54:1.58));
            _bubbleText.VerticalAlignment=VerticalAlignment.Top;
            _choices.HorizontalAlignment=vivid?HorizontalAlignment.Left:HorizontalAlignment.Right;
            _choices.Margin=new Thickness(0,vivid?8:6,0,0);
            _bubble.MaxWidth=BubbleMaxW;
            ApplyToolLayout();
            PaintBubbleControl(_bubbleClose);PaintBubbleControl(_bubbleNext);
            foreach(Button b in _choices.Children)PaintBubbleControl(b);
            ApplyBubbleShape();
        }
        void BuildBubbleBar(DockPanel header){
            _bubbleNext=BubbleButton("下一句","下一句",true);
            _bubbleNext.Visibility=Visibility.Collapsed;_bubbleNext.FontSize=12;
            _bubbleNext.MinWidth=46;
            AutomationProperties.SetAutomationId(_bubbleClose,"bubble-close");
            AutomationProperties.SetAutomationId(_bubbleNext,"bubble-next");
            AutomationProperties.SetAutomationId(_bubbleScroll,"bubble-reading");
            _bubbleClose.ToolTip="收起整段对话  Esc";
            AutomationProperties.SetName(_bubbleClose,"收起整段对话");
            _bubbleNext.Click+=delegate{
                if(_seq==null || _seqAt>=_seq.Count)return;
                if(_seqTimer!=null)_seqTimer.Stop();
                StepSequence();
            };
            DockPanel.SetDock(_bubbleNext,Dock.Right);header.Children.Add(_bubbleNext);
            _channel=new SignalIcon{Margin=new Thickness(0,0,6,1)};
            DockPanel.SetDock(_channel,Dock.Left);header.Children.Add(_channel);
            _sourceText=new TextBlock{FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=11.5,FontWeight=FontWeights.SemiBold,
                TextWrapping=TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center};
            _sourceTag=new Border{Child=_sourceText,CornerRadius=new CornerRadius(5),Margin=new Thickness(0,0,6,0),
                Padding=new Thickness(6,2,6,2),Visibility=Visibility.Collapsed,VerticalAlignment=VerticalAlignment.Center};
            AutomationProperties.SetAutomationId(_sourceTag,"bubble-source");
            DockPanel.SetDock(_sourceTag,Dock.Left);header.Children.Add(_sourceTag);
            DockPanel.SetDock(_bubbleHeading,Dock.Left);header.Children.Add(_bubbleHeading);
            _trim=new ChannelTrim{MinWidth=0,Margin=new Thickness(0,0,2,0)};
            header.Children.Add(_trim);
            _rim=new System.Windows.Shapes.Path{StrokeLineJoin=PenLineJoin.Round,IsHitTestVisible=false};
            _skinLayer.Children.Insert(0,_rim);
            WatchBubbleControl(_bubbleClose);WatchBubbleControl(_bubbleNext);
            CreateLineTools(header);
            _bubbleText.SizeChanged+=delegate{FollowNewText();};
            _bubbleScroll.PreviewMouseWheel+=delegate{_textFollow=false;};
            _bubbleScroll.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs ev){
                if(!_bubbleText.IsMouseOver)_textFollow=false;
            };
            _bubbleScroll.PreviewTouchDown+=delegate{_textFollow=false;};
            _bubbleScroll.PreviewKeyDown+=delegate(object sender,KeyEventArgs ev){
                if(ev.Key==Key.Up || ev.Key==Key.PageUp || ev.Key==Key.Home || ev.Key==Key.Down || ev.Key==Key.PageDown || ev.Key==Key.End)_textFollow=false;
            };
        }
        void FollowNewText(){
            if(!_textFollow || _textQueued || _bubbleIsReminder)return;
            _textQueued=true;int generation=_utterance;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
                _textQueued=false;
                if(_closing || !_textFollow || generation!=_utterance || !BubbleReading || _bubbleIsReminder)return;
                double dest=Math.Min(_bubbleScroll.ScrollableHeight,Math.Max(0,_bubbleText.ActualHeight-_bubbleScroll.ViewportHeight+1));
                if(dest>_bubbleScroll.VerticalOffset+1)_bubbleScroll.ScrollToVerticalOffset(dest);
            }));
        }
        void CloseConversation(){
            DismissBubble();
        }
        static void DraftPreview(Grid sample,string shell,int theme,int size,double scale){
            var who=RoleId(shell);
            var declared=Registered(who);
            string text=declared!=null?declared.book.sampleText:"今天的记录也写好了。";
            new BubbleSample(sample,shell,theme,size,scale,text,null,null,null,null);
            AutomationProperties.SetName(sample,RoleName(who)+"气泡预览");
        }
        static double BubbleTextSize(double scale,int index,bool vivid){
            return Math.Round((vivid?15:14.5)*Math.Min(1.6,Math.Max(vivid?.96:.9,scale))*BubbleFontFactors[index]*2)/2;
        }
    }
}
