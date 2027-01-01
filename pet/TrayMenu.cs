using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        sealed partial class DeskMenu
        {
            bool Compact { get { return page=="tray" || page=="fullscreen"; } }
            double PreferredWidth { get { return Compact ? 286 : 300; } }
            double PreferredHeight
            {
                get
                {
                    if (page=="tray") return pet.VisionActive?420:387;
                    if (page=="fullscreen") return 342;
                    return page=="home" || !tray ? 476 : 440;
                }
            }
            bool savingChoice;
            string trayError;

            void TrayPage()
            {
                HomeHeader(true);
                var caption=LabelText(!pet.IsVisible ? (pet._autoHidden?"立绘图层 · 全屏暂隐":"立绘图层 · 已隐藏") :
                    "立绘图层",muted,12,true);
                if(pet.AiPaused)caption.Text+=" · AI 已暂停";
                caption.Height=22;
                caption.Margin=new Thickness(7,0,7,1);
                body.Children.Add(caption);
                var segments=new UniformGrid { Columns=3 };
                AutomationProperties.SetName(segments,"立绘图层");
                var track=new Border { CornerRadius=new CornerRadius(10),Padding=new Thickness(3),
                    Background=soft, Margin=new Thickness(3,0,3,6),Child=segments };
                LayerChoice(segments,"top","置顶","在普通窗口上方显示");
                LayerChoice(segments,"normal","普通","随窗口切换前后顺序");
                LayerChoice(segments,"bottom","沉底","让其他窗口覆盖立绘");
                body.Children.Add(track);

                var primary=new UniformGrid { Columns=2 };
                string key=pet.IsVisible?"hide":"show";
                primary.Children.Add(Tile(key,key,pet.IsVisible?"隐藏立绘":"原位显示",true));
                var recall=Tile("recall","recall","本屏找回",false);
                recall.Height=41;
                recall.ToolTip="在鼠标所在屏幕找回立绘";
                primary.Children.Add(recall);
                body.Children.Add(primary);
                AiQuickActions();
                Rule(body);
                string mode=pet._fullscreenMode=="immersive"?"沉浸模式":
                    pet._fullscreenMode=="companion"?"陪伴模式":"助手模式";
                Row("fullscreen","全屏策略",mode,true,()=>Go("fullscreen","fullscreen")).Height=33;
                bool quiet=pet._quietUntil>UnixNow();
                string detail=quiet?"至 "+ReminderClock(pet._quietUntil).Substring(6):"30 分钟";
                var silence=Row("quiet",quiet?"取消临时安静":"临时安静",detail,false,ToggleQuiet,"quiet",quiet);
                silence.Height=33;
                silence.ToolTip=quiet?"取消临时安静，不中断专注计时":"立即安静 30 分钟。更多时长可在「专注与安静」中选择。";
                AutomationProperties.SetHelpText(silence,(string)silence.ToolTip);
                if(pet.VisionActive){
                    var privacy=Row("stop-vision","立即关闭截图",pet.AiPaused?"AI 已暂停":pet._quipOptions.VisionDisplay?"整屏传图中":"窗口传图中",false,delegate{
                        try{pet.DisableVision();trayError=null;}catch{trayError="未能关闭截图，请打开 AI 设置核对。";}
                        RenderPage("quiet");
                    });
                    privacy.Height=33;
                    privacy.ToolTip="停止后续截图和上传，保留文字吐槽。已发出的请求无法撤回。";
                }
                Row("full","完整菜单","",true,()=>Go("home","full")).Height=33;
                Rule(body);
                Row("quit","退出 UkaDesk").Height=34;
                ShowTrayError();
            }

            void LayerChoice(Panel group,string value,string title,string help)
            {
                bool selected=pet._layer==value;
                var line=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
                if(selected)line.Children.Add(MenuIcon("checked",accent,12));
                var name=LabelText(title,selected?accent:ink,13,selected);
                if(selected)name.Margin=new Thickness(3,0,0,0);
                line.Children.Add(name);
                var button=Make("layer-"+value,"立绘图层 · "+title,line,selected?sheet:Brushes.Transparent,
                    ()=>SaveChoice(value,false));
                button.Padding=new Thickness(1,0,1,0);
                button.Height=32;
                button.ToolTip=help;
                AutomationProperties.SetHelpText(button,help);
                AutomationProperties.SetItemStatus(button,selected?"已选中":"未选中");
                group.Children.Add(button);
            }

            void FullscreenPage()
            {
                SubHeader("全屏策略");
                ModeChoice("assistant","助手模式","保持动画，允许重要气泡提醒");
                ModeChoice("companion","陪伴模式","低帧率陪伴，暂缓气泡提醒");
                ModeChoice("immersive","沉浸模式","全屏时暂时隐藏立绘，暂停动画");
                Rule(body);
                Row("appearance","换装与显示","更多选项",true).Height=33;
                ShowTrayError();
            }

            void ModeChoice(string value,string title,string help)
            {
                bool selected=pet._fullscreenMode==value;
                var content=new DockPanel();
                if(selected)Align(content,MenuIcon("checked",accent),Dock.Right,3);
                var words=new StackPanel{ VerticalAlignment=VerticalAlignment.Center };
                words.Children.Add(LabelText(title,selected?accent:ink,14,true));
                words.Children.Add(LabelText(help,muted,12));
                content.Children.Add(words);
                var button=Make("mode-"+value,title,content,selected?wash:Brushes.Transparent,()=>SaveChoice(value,true));
                button.Height=57;
                button.ToolTip=help;
                AutomationProperties.SetHelpText(button,help);
                AutomationProperties.SetItemStatus(button,selected?"已选中":"未选中");
                body.Children.Add(button);
            }

            // Callbacks are asynchronous. Navigation and closing the menu remain
            // available while the appearance writer serializes its update.
            void SaveChoice(string value,bool fullscreen)
            {
                if(savingChoice || value==(fullscreen?pet._fullscreenMode:pet._layer))return;
                savingChoice=true;
                string key=(fullscreen?"mode-":"layer-")+value;
                Action<string> complete=error=>
                {
                    savingChoice=false;
                    if(disposed)return;
                    trayError=error;
                    if(Compact)RenderPage(key);
                };
                if(fullscreen)pet.SetQuickFullscreen(value,complete);
                else pet.SetQuickLayer(value,complete);
            }

            void ShowTrayError()
            {
                if(String.IsNullOrEmpty(trayError))return;
                var warning=LabelText(trayError,danger,12);
                warning.TextWrapping=TextWrapping.Wrap;
                warning.Margin=new Thickness(7,4,7,6);
                AutomationProperties.SetAutomationId(warning,prefix+"save-error");
                header.Children.Add(warning);
            }

            void ToggleQuiet()
            {
                long now=UnixNow();
                pet.SetTemporaryQuiet(pet._quietUntil>now?0:30,now);
                pet.FocusChanged();
                RenderPage("quiet");
            }
        }
    }
}
