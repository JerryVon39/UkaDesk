using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        sealed partial class DeskMenu
        {
            Brush sheet, ink, muted, rule, accent, wash, soft, danger;
            static ControlTemplate template;
            void InitTheme()
            {
                var colors = new MenuPalette(pet,tray,false);
                if (!SystemParameters.HighContrast) Resources[typeof(ScrollBar)] = pet.MenuRail(colors);
                else Resources.Remove(typeof(ScrollBar));
                sheet=colors.Sheet; ink=colors.Text; muted=colors.Muted; rule=colors.Rule;
                accent=colors.Accent; wash=colors.Selected; soft=colors.Soft; danger=colors.Danger;
                Resources["MenuHover"]=colors.Hover;
                Resources["MenuEdge"]=SystemParameters.HighContrast ? SystemColors.HighlightBrush : accent;
                if (template == null)
                    template = (ControlTemplate)XamlReader.Parse(@"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
 <Border x:Name='tile' Background='{TemplateBinding Background}' BorderThickness='1.5'
     CornerRadius='7' BorderBrush='Transparent' Padding='{TemplateBinding Padding}'>
   <ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='tile' Property='Background' Value='{DynamicResource MenuHover}'/></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='tile' Property='BorderBrush' Value='{DynamicResource MenuEdge}'/></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='tile' Property='BorderBrush' Value='{DynamicResource MenuEdge}'/></Trigger>
  <Trigger Property='IsEnabled' Value='False'><Setter TargetName='tile' Property='Opacity' Value='0.57'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
            }

            static TextBlock LabelText(string text, Brush color, double size, bool strong = false)
            {
                return new TextBlock { Text = text, FontSize = size, Foreground = color,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal };
            }

            // Windows system symbols, with an accessible name on the containing button.
            static readonly Dictionary<string,string> glyphs = new Dictionary<string,string> {
                {"settings","\uE713"},{"back","\uE72B"},{"close","\uE711"},{"next","\uE76C"},
                {"ai-snapshot","\uE722"},{"ai-pause","\uE769"},{"ai-resume","\uE768"},
                {"ai-chat","\uE8F2"},{"ai-personas","\uE77B"},{"ai-settings","\uE713"},
                {"agents","\uE8BD"},{"chat","\uE8BD"},{"appearance","\uE790"},{"companion","\uE82D"},{"notes","\uE70B"},
                {"web","\uE774"},{"focus","\uE916"},{"schedule","\uE787"},{"mark","\uE710"},
                {"reminder-center","\uEA8F"},{"more","\uECA5"},{"hide","\uED1A"},{"show","\uE7B3"},
                {"recall","\uE7F4"},{"quit","\uE7E8"},{"history","\uE81C"},{"display","\uE7F4"},
                {"trial","\uE768"},{"pack","\uE7B8"},{"recent","\uE8BD"},{"catchup","\uE8FD"},
                {"game","\uE7FC"},{"sync","\uE895"},{"reset","\uE777"},{"refresh","\uE72C"},
                {"startup","\uE7E8"},{"power","\uE945"},{"maintenance","\uE90F"},{"data","\uE8B7"},
                {"logs","\uE8A5"},{"bubble","\uE8BD"},{"all-watching","\uE8A7"},{"undo-progress","\uE7A7"},
                {"head","\uEB51"},{"visit","\uE734"},{"rock","\uE7FC"},{"duty","\uE916"},
                {"checked","\uE73E"},{"pet","\uE8A4"},{"tray","\uE8BD"},{"add","\uE710"},
                {"quiet","\uE7ED"},{"full","\uECA5"},{"fullscreen","\uE740"}
            };

            static TextBlock MenuIcon(string key, Brush color, double size = 16)
            {
                string glyph;
                if (!glyphs.TryGetValue(key, out glyph)) glyph = "\uE8A5";
                var icon = LabelText(glyph, color, size);
                icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
                icon.TextAlignment = TextAlignment.Center;
                icon.Width = size + 4;
                return icon;
            }

            Button Make(string key, string label, UIElement content, Brush bg, Action run = null)
            {
                var b = new Button { Tag = key, Content = content, Template = template, Background = bg,
                    Height = 36, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand,
                    Padding = new Thickness(7,0,7,0), FocusVisualStyle = null };
                AutomationProperties.SetAutomationId(b,prefix + key);
                AutomationProperties.SetName(b,label);
                b.Click += delegate
                {
                    if (!disposed && b.IsEnabled && buttons.Contains(b))
                    {
                        if (run == null) Command(key); else run();
                    }
                };
                buttons.Add(b);
                return b;
            }
            static void Align(DockPanel group, FrameworkElement child, Dock dock, double space)
            {
                DockPanel.SetDock(child,dock);
                child.Margin = dock == Dock.Right ? new Thickness(space,0,0,0) : new Thickness(0,0,space,0);
                group.Children.Add(child);
            }
            Button Tool(string key, string name)
            {
                var b = Make(key,name,MenuIcon(key,muted),Brushes.Transparent);
                b.Width = 35; b.Padding = new Thickness(0); b.ToolTip = name;
                return b;
            }
            void Rule(StackPanel parent)
            {
                parent.Children.Add(new Border { Height = 1, Background = rule, Margin = new Thickness(6,5,6,5) });
            }
            void Note(string text, bool compact = false)
            {
                var note = LabelText(text,muted,12);
                note.TextWrapping = TextWrapping.Wrap;
                note.Margin = compact ? new Thickness(9,2,8,2) : new Thickness(9,7,8,6);
                body.Children.Add(note);
            }
            void SubHeader(string title)
            {
                var line = new DockPanel { Height = 37 };
                Align(line,Tool("back","上一级"),Dock.Left,4);
                Align(line,Tool("close","关闭菜单"),Dock.Right,4);
                if (page=="more")
                    Align(line,Make("history","最近使用",LabelText("最近使用",accent,12),Brushes.Transparent),Dock.Right,2);
                else if (page=="settings")
                    Align(line,Make("preferences","全部设置",LabelText("全部设置",accent,13,true),wash),Dock.Right,2);
                else Align(line,LabelText(tray ? "托盘" : "立绘",muted,12),Dock.Right,4);
                line.Children.Add(LabelText(title,ink,15,true));
                header.Children.Add(line);
                Rule(header);
            }

            Button Row(string key, string text, string detail = "", bool arrow = false,
                Action action = null, string glyph = null, bool selected = false)
            {
                var line = new DockPanel();
                Brush color = key == "quit" ? danger : selected ? accent : ink;
                Align(line,MenuIcon(glyph ?? key, key == "quit" || selected ? color : muted),Dock.Left,9);
                if (arrow) Align(line,MenuIcon("next",muted,12),Dock.Right,4);
                if (!String.IsNullOrEmpty(detail))
                {
                    var right = LabelText(detail,selected ? accent : muted,12);
                    right.MaxWidth = 119;
                    Align(line,right,Dock.Right,5);
                }
                line.Children.Add(LabelText(text,color,14));
                var b = Make(key,(text+" "+detail).Trim(),line,selected ? wash : Brushes.Transparent,action);
                body.Children.Add(b);
                return b;
            }

            Button Tile(string id,string key,string text,bool main,Action action=null)
            {
                var line = new DockPanel();
                Align(line, MenuIcon(key,main ? accent : muted,16), Dock.Left,6);
                line.Children.Add(LabelText(text,main ? accent : ink,13,main));
                var tile = Make(id,text,line,main ? wash : soft,action);
                tile.Height = main ? 41 : 35;
                tile.Margin = new Thickness(3,2,3,2);
                tile.Padding = new Thickness(3,0,3,0);
                tile.HorizontalContentAlignment = HorizontalAlignment.Center;
                tile.ToolTip = text;
                return tile;
            }

            string LayerLabel { get { return pet._layer == "top" ? "置顶" : pet._layer == "bottom" ? "沉底" : "普通"; } }
            List<string> Pins { get { return tray ? pet._trayPins : pet._petPins; } }

            void HomeHeader(bool compact)
            {
                var line = new DockPanel { Height = 41, Margin = new Thickness(4,0,0,2) };
                if (tray && !compact)
                    Align(line,Tool("back","返回托盘快捷菜单"),Dock.Left,4);
                else
                {
                    var badge = new Border { Width = 31, Height = 31, Background = wash, CornerRadius = new CornerRadius(9),
                        Child = MenuIcon(tray ? "tray" : "pet",accent,18) };
                    Align(line,badge,Dock.Left,8);
                }
                Align(line,Tool("settings","菜单与设置"),Dock.Right,6);
                int waiting=pet._agents.Snapshot(AgentNow()).Count(n=>RequiresHuman(n.State));
                var activity=Make("agents",waiting==0?"Agent 动态":"Agent 动态，待处理 "+waiting,
                    LabelText(waiting==0?"Agent":"待处理 "+waiting,accent,12,true),wash);
                activity.ToolTip="Agent 动态 · Codex 和 DeepSeek Harness";
                activity.Height=29;activity.Padding=new Thickness(6,0,6,0);
                Align(line,activity,Dock.Right,5);
                string state = !pet.IsVisible ? (pet._autoHidden ? "全屏暂隐" : "已隐藏") : LayerLabel;
                if (!compact) Align(line,LabelText(state,muted,12),Dock.Right,4);
                string title = tray ? (compact ? "UkaDesk" : "完整菜单") : pet.SpeakerName;
                var name = LabelText(title,ink,15,true);
                name.ToolTip = title;
                line.Children.Add(name);
                header.Children.Add(line);
            }

            void AiQuickActions()
            {
                bool paused=pet.AiPaused;
                var pair=new UniformGrid { Columns=2 };
                var snap=Tile("ai-snapshot","ai-snapshot","截图吐槽",false);
                snap.IsEnabled=!paused;
                snap.ToolTip=paused?"AI 已暂停，恢复后可截图吐槽。":"菜单收起后立即截图发给已授权的模型，计入吐槽额度。关闭自动吐槽时也可使用。";
                ToolTipService.SetShowOnDisabled(snap,true);
                AutomationProperties.SetHelpText(snap,(string)snap.ToolTip);
                pair.Children.Add(snap);

                var toggle=Tile("ai-pause",paused?"ai-resume":"ai-pause",paused?"恢复 AI":"暂停 AI",paused,delegate{
                    pet.ToggleAiPaused();
                    if(!disposed)RenderPage("ai-pause");
                });
                toggle.Height=snap.Height;
                toggle.ToolTip=paused?"AI 已暂停。恢复之前启用的 AI 功能和原有设置。":"暂停聊天和吐槽请求，保留模型、密钥和偏好。";
                AutomationProperties.SetHelpText(toggle,(string)toggle.ToolTip);
                AutomationProperties.SetItemStatus(toggle,paused?"AI 已暂停":"AI 未暂停");
                pair.Children.Add(toggle);
                body.Children.Add(pair);
            }

            void HomePage()
            {
                HomeHeader(false);
                var primary = new UniformGrid { Columns = 2 };
                if (tray)
                {
                    var key = pet.IsVisible ? "hide" : "show";
                    primary.Children.Add(Tile(key,key,pet.IsVisible ? "隐藏立绘" : "原位显示",true));
                    primary.Children.Add(Tile("recall","recall","在本屏找回",true));
                }
                else
                {
                    primary.Children.Add(Tile("chat","chat","说句话",true));
                    primary.Children.Add(Tile("appearance","appearance",AppearanceMenuLabel,true));
                }
                body.Children.Add(primary);
                AiQuickActions();
                Row("ai-chat","和她聊聊",pet.AiPaused?"AI 已暂停":"AI 聊天",true).Height=34;
                var shortcuts = new UniformGrid { Columns = 3, Margin = new Thickness(0,4,0,1) };
                foreach (string k in Pins)
                {
                    string key = k;
                    var group = new StackPanel();
                    var symbol = MenuIcon(key,accent,18);
                    symbol.Margin = new Thickness(0,0,0,4);
                    symbol.HorizontalAlignment = HorizontalAlignment.Center;
                    group.Children.Add(symbol);
                    var text = pet.QuickName(key);
                    if (key == "focus" && (pet.FocusActive || pet._quietUntil > UnixNow()))
                        text = pet.FocusActive ? (pet._focusUntil>0 ? "专注中" : "已暂停") : "安静中";
                    var caption = LabelText(text,ink,12);
                    caption.TextAlignment = TextAlignment.Center;
                    group.Children.Add(caption);
                    var tile = Make("quick-"+key,pet.QuickName(key),group,Brushes.Transparent,()=>Command(key));
                    tile.ToolTip=pet.QuickName(key);
                    tile.Height=59; tile.Padding=new Thickness(1,0,1,0);
                    shortcuts.Children.Add(tile);
                }
                body.Children.Add(shortcuts);
                Rule(body);
                Row("schedule",ScheduleMenuLabel,pet._loadError==null ? "今天 "+pet.I("count")+" 部" : "查看排片");
                Row("mark",MarkMenuLabel,"",true);
                ReminderRow();
                Rule(body);
                Row("more","更多功能","",true);
                Rule(body);
                if (tray) Row("quit","退出 UkaDesk"); else Row("hide","隐藏立绘");
            }

            void MorePage()
            {
                SubHeader("更多功能");
                var grid = new UniformGrid { Columns = 2 };
                Action<string,string> add = (k,t) =>
                {
                    var item = Tile(k,k,t,false);
                    item.Height=34;
                    item.Margin=new Thickness(2,1,2,1);
                    grid.Children.Add(item);
                };
                Note("AI 陪伴",true);
                add("ai-personas","人格管理"); add("ai-settings","AI 设置");
                body.Children.Add(grid);
                grid = new UniformGrid { Columns=2 };
                Note("互动与外观",true);
                if (!tray)
                {
                    add("head","摸摸头"); add("visit",pet.VisitLabel);
                    add("rock","猜拳"); add("duty",pet.SharedTimer);
                }
                add("companion","陪伴手账"); add("recent","最近台词");
                add("appearance",AppearanceMenuLabel); add("bubble","气泡");
                add("pack","角色包"); add("trial","动态立绘 试演");
                body.Children.Add(grid);
                Note("桌面与追番",true);
                grid = new UniformGrid { Columns = 2 };
                add("notes","桌面便条"); add("focus","专注与安静");
                add("web","网页面板"); add("catchup","补番清单");
                add("game","猜数字"); add("display","显示与召回");
                body.Children.Add(grid);
            }

            void SettingsPage()
            {
                SubHeader("菜单与设置");
                string selection = MenuThemeLabels[Array.IndexOf(MenuThemeIds,pet._menuTheme)];
                Row("theme","菜单配色",selection,true,null,"appearance").Height=34;
                Row("ai-settings","AI 设置","模型与用量",true).Height=33;
                for(int i=0;i<Pins.Count;i++)
                {
                    int index=i;
                    string key="slot-"+i;
                    Row(key,pet.QuickName(Pins[i]),(tray ? "完整菜单 · 快捷 " : "快捷 ")+(i+1),true,()=>{slot=index;Go("picker",key);},Pins[i]).Height=31;
                }
                Rule(body);
                Row("display","显示与召回",LayerLabel).Height=34;
                Row("power","省电模式",pet._powerSave ? "开启" : "关闭",false,null,null,pet._powerSave).Height=34;
                var pairs = new UniformGrid { Columns=2, Margin=new Thickness(0,3,0,0) };
                pairs.Children.Add(Tile("recall","recall","在本屏找回",false));
                pairs.Children.Add(Tile("reset","reset","重置到本屏中央",false));
                pairs.Children.Add(Tile("startup","startup","开机自启路径",false));
                pairs.Children.Add(Tile("sync","sync","同步 Bangumi",false));
                body.Children.Add(pairs);
                Row("maintenance","维护与诊断","",true);
            }

            void SlotPicker()
            {
                SubHeader("快捷位置 "+(slot+1));
                Note("选择已固定的功能会交换两个位置。");
                var grid=new UniformGrid{Columns=2};
                foreach(string k in QuickKeys)
                {
                    string key=k;
                    bool active=Pins[slot]==key;
                    var item=Tile("choose-"+key,active ? "checked" : key,pet.QuickName(key),active,delegate {
                        if (pet.SetMenuSlot(tray,slot,key)) Back();
                        else { RenderPage("choose-"+key); Note("未能保存，已保留原快捷栏。"); }
                    });
                    item.Height=42;
                    grid.Children.Add(item);
                }
                body.Children.Add(grid);
            }
        }
    }
}
