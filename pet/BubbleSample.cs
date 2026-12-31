using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ShapePath=System.Windows.Shapes.Path;
namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // Same palette, outline, badge, tools, wrapping and scrolling as the
        // desktop. This sample has no reference to a memory page or the pet.
        sealed class BubbleSample
        {
            readonly Grid sheet;
            readonly ShapePath path,rim;
            readonly TextBlock body;
            readonly ScrollViewer scroll;
            readonly LineTools tools;
            readonly Button close;
            readonly bool dark,vivid;
            readonly BubbleTheme theme;
            readonly PackTheme palette;
            readonly double tail,shape;
            readonly int split,skip;
            readonly string raw;
            bool follow=true;
            public bool Pinned {get{return tools.Pinned;}}
            public bool Starred {get{return tools.Starred;}}
            public BubbleSample(Grid host,string skin,int colors,int size,double scale,string text,
                                Action pin,Action replay,Action star,Action dismiss,PackTheme draft=null,string draftName=null)
            {
                bool interactive=pin!=null, access=SystemParameters.HighContrast;
                var who=RoleId(skin);
                palette=draft??ThemeFor(who);
                vivid=colors==FollowSpeakerTheme && palette!=null && palette.styled && !access;
                var pink=vivid && palette.badge=="tv";
                dark=vivid && palette.night;
                theme=BubbleThemes[colors];raw=text;
                string prefix=interactive?"trial":"theme";
                double fs=BubbleTextSize(scale,size,vivid);
                shape=Math.Max(.9,Math.Min(1.6,scale));
                double px=Math.Round((vivid?16:15)*shape),py=Math.Round((vivid?11:10)*shape);
                tail=Math.Round((vivid?13:12)*shape);
                double width=Math.Min(342,Math.Round(Math.Min(vivid?374:410,Math.Round(WinW*scale)*(vivid?.91:.86))));
                double textWidth=width-2*px;
                bool lower=LineTools.Compact(width,false,false);
                Brush ink=access?SystemColors.WindowTextBrush:vivid?Tint(palette.ink):Ink;
                Brush fg=access?SystemColors.WindowTextBrush:vivid?Tint(palette.accent):theme.Accent;
                host.Children.Clear();
                host.Width=Double.NaN;
                sheet=new Grid{HorizontalAlignment=HorizontalAlignment.Center,MaxWidth=width,
                    MinWidth=Math.Min(width,ToolMinimum(vivid,pink,lower,false,false)),
                    Margin=interactive?new Thickness(0,10,0,0):new Thickness(0),Background=Brushes.Transparent};
                AutomationProperties.SetName(sheet,RoleName(who)+"的气泡预览");
                AutomationProperties.SetAutomationId(sheet,prefix+"-bubble");
                var layer=new Canvas{IsHitTestVisible=false};
                rim=new ShapePath{StrokeLineJoin=PenLineJoin.Round,Stretch=Stretch.Fill,IsHitTestVisible=false};
                if(vivid){
                    rim.Stroke=Tint(palette.rim);rim.Fill=rim.Stroke;rim.StrokeThickness=4.5;
                    rim.Effect=new DropShadowEffect{Color=Tint(palette.shadow).Color,BlurRadius=11,ShadowDepth=3,Direction=270,Opacity=dark?.31:.18};
                    Canvas.SetLeft(rim,-1.6);Canvas.SetTop(rim,-1.6);layer.Children.Add(rim);
                }
                path=new ShapePath{Fill=access?SystemColors.WindowBrush:vivid?Sheet(palette):theme.Fill,
                    Stroke=access?SystemColors.WindowTextBrush:vivid?Tint(palette.outline):theme.Line,
                    StrokeThickness=vivid?1.35:Math.Round(1.1*shape,1),StrokeLineJoin=PenLineJoin.Round,Stretch=Stretch.Fill,
                    IsHitTestVisible=false,SnapsToDevicePixels=true};
                if(!vivid && !access)path.Effect=new DropShadowEffect{Color=Colors.Black,BlurRadius=13,ShadowDepth=2,Direction=270,Opacity=.17};
                layer.Children.Add(path);sheet.Children.Add(layer);
                var inside=new StackPanel{Margin=new Thickness(px,py,px,py+tail)};
                var header=new DockPanel{Margin=new Thickness(0,0,0,4)};
                tools=new LineTools(prefix,pin,replay,star);
                close=tools.Create(LineTool.Close,prefix+"-close",dismiss);
                DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
                if(!lower){DockPanel.SetDock(tools.Row,Dock.Right);header.Children.Add(tools.Row);}
                if(vivid && palette.badge!="none"){
                    var badge=new SignalIcon{Night=dark,Badge=palette.badge,Accent=palette.accent,Margin=new Thickness(0,0,6,1)};
                    DockPanel.SetDock(badge,Dock.Left);header.Children.Add(badge);
                }
                var title=new TextBlock{Text=draftName??RoleName(who),TextTrimming=TextTrimming.CharacterEllipsis,FontFamily=new FontFamily(vivid?"Segoe UI, Microsoft YaHei UI":"Georgia"),
                    FontSize=vivid?13.5:11,FontWeight=vivid?FontWeights.SemiBold:FontWeights.Bold,
                    Foreground=fg,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,vivid?6:14,0)};
                AutomationProperties.SetAutomationId(title,prefix+"-heading");
                DockPanel.SetDock(title,Dock.Left);header.Children.Add(title);
                header.Children.Add(new ChannelTrim{Night=vivid && palette.trim=="stars",Accent=vivid && palette.preset!="signal"?palette.outline:null,Margin=new Thickness(0,0,2,0),Visibility=vivid && palette.trim!="none"?Visibility.Visible:Visibility.Collapsed});
                inside.Children.Add(header);
                var font=new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
                double line=Math.Round(fs*(vivid?1.54:1.58));
                body=new TextBlock{FontFamily=font,FontSize=fs,Foreground=ink,LineHeight=line,MaxWidth=textWidth,
                    TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Top};
                AutomationProperties.SetAutomationId(body,prefix+"-text");
                SoftWrap(text,vivid,false,textWidth,body,out split,out skip);
                var ruler=new TextBlock{Visibility=Visibility.Hidden,IsHitTestVisible=false,Text=VisiblePart(raw,split,skip),
                    FontFamily=font,FontSize=fs,LineHeight=line,MaxWidth=textWidth,TextWrapping=TextWrapping.Wrap};
                var content=new Grid();content.Children.Add(ruler);content.Children.Add(body);
                scroll=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=line*(interactive?4:3),PanningMode=PanningMode.VerticalOnly};
                AutomationProperties.SetName(scroll,"试演台词");
                if(vivid)scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=CompactRail(dark);
                scroll.PreviewMouseWheel+=delegate{follow=false;};
                scroll.PreviewTouchDown+=delegate{follow=false;};
                scroll.PreviewMouseDown+=delegate{follow=false;};
                scroll.PreviewKeyDown+=delegate{follow=false;};
                body.SizeChanged+=delegate{
                    if(!follow)return;
                    scroll.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
                        if(follow && scroll.IsVisible && scroll.ScrollableHeight>0)
                            scroll.ScrollToVerticalOffset(Math.Min(scroll.ScrollableHeight,Math.Max(0,body.ActualHeight-scroll.ViewportHeight+1)));
                    }));
                };
                inside.Children.Add(scroll);
                if(lower){
                    tools.Row.Margin=new Thickness(0,5,0,0);tools.Row.HorizontalAlignment=HorizontalAlignment.Right;
                    inside.Children.Add(tools.Row);
                }
                sheet.Children.Add(inside);
                sheet.SizeChanged+=delegate{Outline();};
                host.Children.Add(sheet);
                SetMarks(false,false);
                if(!interactive){sheet.IsHitTestVisible=false;Render(raw.Length);}
            }
            public void SetMarks(bool pinned,bool starred){
                tools.Style(theme,palette,vivid,dark,false,pinned,starred);tools.PaintClose(close);
            }
            public void Restart(){
                follow=true;scroll.ScrollToTop();body.Text="";
            }
            public void Render(int count){
                body.Text=VisiblePart(raw.Substring(0,Math.Min(count,raw.Length)),split,skip);
            }
            public void OnSkip(Action action){
                body.MouseLeftButtonUp+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e){
                    if(e.Handled)return;
                    action();e.Handled=true;
                };
            }
            void Outline(){
                double width=sheet.ActualWidth,height=sheet.ActualHeight;
                if(width<24 || height<tail+8)return;
                path.Width=width;path.Height=height;
                if(vivid){
                    path.Data=SpeechOutline(width,height,tail,width/2,Math.Round(19*shape),false);
                    rim.Width=width+3.2;rim.Height=height+3.2;rim.Data=path.Data;
                }else path.Data=ClassicOutline(width,height,tail,width/2,shape,false);
            }
        }
    }
}
