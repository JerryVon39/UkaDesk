using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        Window _preferencesWindow;
        Window _startupWindow;

        static Border ToolCard(UIElement child, double padding = 14)
        {
            return new Border { Child = child, Padding = new Thickness(padding), CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1), BorderBrush = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : ToolsLine,
                Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.White };
        }

        static TextBox ToolInput(string id, string label, int limit)
        {
            var editor = new TextBox { MaxLength=limit, MinWidth=50 };
            AutomationProperties.SetAutomationId(editor,id);
            AutomationProperties.SetName(editor,label);
            editor.ToolTip = label;
            return editor;
        }

        void OpenToolPreferences()
        {
            if (_preferencesWindow != null) { BringUtilityForward(_preferencesWindow); return; }
            StackPanel scrollBody;
            var win = _preferencesWindow = UtilityWindow("UkaDesk · 全部设置", out scrollBody);
            win.Closed += delegate { _preferencesWindow=null; _refreshPreferenceTheme=null; };
            win.Width = 650; win.MinWidth = 425;
            win.Height = Math.Min(win.MaxHeight,656);
            win.SizeToContent = SizeToContent.Manual;
            win.MinHeight = Math.Min(350,win.MaxHeight);
            var scroll = (ScrollViewer)win.Content;
            var root = new DockPanel { Background=win.Background };
            win.Content = null;
            win.Content = root;
            var head = new StackPanel { Margin=new Thickness(18,16,18,0) };
            DockPanel.SetDock(head,Dock.Top);
            root.Children.Add(head);
            var title = new DockPanel { Margin=new Thickness(0,0,0,12) };
            var context = ScheduleText("",12,ToolsDim);
            context.VerticalAlignment=VerticalAlignment.Center;
            context.MaxWidth=215;
            context.TextTrimming=TextTrimming.CharacterEllipsis;
            DockPanel.SetDock(context,Dock.Right);
            title.Children.Add(context);
            title.Children.Add(ScheduleText("全部设置",21,ScheduleInk,true));
            head.Children.Add(title);
            var searchBar = new DockPanel { Margin=new Thickness(0,0,0,3) };
            var search = ToolInput("prefs-search","搜索设置",60);
            var clear = UtilityButton(searchBar,"清除","prefs-clear",delegate{search.Clear();search.Focus();});
            clear.Margin=new Thickness(6,0,0,0);
            DockPanel.SetDock(clear,Dock.Right);
            var prompt = ScheduleText("搜索设置",13,ToolsDim);
            prompt.Margin=new Thickness(0,0,9,0);
            prompt.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(prompt,Dock.Left);
            searchBar.Children.Add(prompt);
            searchBar.Children.Add(search);
            head.Children.Add(searchBar);
            root.Children.Add(scroll);
            scrollBody.Margin = new Thickness(18,4,12,14);

            var themeBar=new DockPanel { Margin=new Thickness(0,9,6,0) };
            var themeTitle=ScheduleText("菜单配色",14,ScheduleInk,true);
            themeTitle.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(themeTitle,Dock.Left);
            themeBar.Children.Add(themeTitle);
            var theme=AppearanceOptions("菜单配色","prefs-theme",MenuThemeLabels,Array.IndexOf(MenuThemeIds,_menuTheme));
            theme.Width=166;
            theme.Margin=new Thickness(5,0,0,0);
            DockPanel.SetDock(theme,Dock.Right);
            themeBar.Children.Add(theme);
            var themeHint=ScheduleText("",12,ToolsDim);
            themeHint.Margin=new Thickness(10,0,0,0);
            themeHint.VerticalAlignment=VerticalAlignment.Center;
            themeHint.TextWrapping=TextWrapping.Wrap;
            themeBar.Children.Add(themeHint);
            scrollBody.Children.Add(themeBar);
            bool applyingTheme=false;
            _refreshPreferenceTheme=delegate
            {
                applyingTheme=true;
                try
                {
                    theme.SelectedIndex=Array.IndexOf(MenuThemeIds,_menuTheme);
                    var palette=new MenuPalette(this,false,true);
                    SetPreferencePalette(win,palette);
                    themeHint.Text=SystemParameters.HighContrast ? "系统高对比度优先" :
                        _menuTheme=="classic" ? "角色配色与原版托盘" :
                        _menuTheme=="system" ? (palette.Night ? "当前为粉黑" : "当前为粉白") :
                        "立绘与托盘已同步";
                }
                finally { applyingTheme=false; }
            };
            theme.SelectionChanged+=delegate
            {
                if (applyingTheme || theme.SelectedIndex<0) return;
                if (!SaveMenuTheme(MenuThemeIds[theme.SelectedIndex]))
                {
                    _refreshPreferenceTheme();
                    themeHint.Text="保存失败，已保留原色";
                }
            };

            var categories=new List<KeyValuePair<FrameworkElement,UniformGrid>>();
            var entries=new List<KeyValuePair<string,Button>>();
            var grids=new List<UniformGrid>();
            Func<string,UniformGrid> group = label =>
            {
                var caption=ScheduleText(label,13,ToolsAccent,true);
                caption.Margin=new Thickness(1,11,0,7);
                scrollBody.Children.Add(caption);
                var grid = new UniformGrid { Columns=2 };
                categories.Add(new KeyValuePair<FrameworkElement,UniformGrid>(caption,grid));
                grids.Add(grid);
                scrollBody.Children.Add(grid);
                return grid;
            };
            var current = group("伙伴与外观");
            Action<string,string,string,string,Action> link=(id,glyph,label,help,open)=>
            {
                var row = new DockPanel();
                var icon = ScheduleText(glyph,17,ToolsAccent);
                icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
                icon.Margin = new Thickness(1,0,11,0);
                icon.VerticalAlignment=VerticalAlignment.Center;
                DockPanel.SetDock(icon,Dock.Left);
                row.Children.Add(icon);
                var info = new StackPanel();
                info.Children.Add(ScheduleText(label,14,ScheduleInk,true));
                var hint=ScheduleText(help,12,ToolsDim);
                hint.TextWrapping=TextWrapping.Wrap;
                hint.Margin=new Thickness(0,3,0,0);
                info.Children.Add(hint);
                row.Children.Add(info);
                var b = UtilityButton(current,label,"prefs-"+id,open);
                b.Content=row; b.Padding=new Thickness(12,9,10,9);
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.ToolTip=help;
                AutomationProperties.SetHelpText(b,help);
                entries.Add(new KeyValuePair<string,Button>(label+" "+help,b));
            };

            link("appearance","\uE790","立绘与换装","选择造型、构图和桌宠尺寸",OpenAppearance);
            link("pack","\uE7B8","角色包","切换伙伴、新建或编辑角色",OpenPackLibrary);
            link("trial","\uE768","动态立绘 试演","预览动作、表情和口型",OpenLocalGallery);
            link("bubble","\uE8BD","气泡与阅读","配色、字号、停留时间和动画",OpenBubbleSettings);
            link("display","\uE7F4","显示与召回","层级、全屏隐藏和找回快捷键",OpenDisplaySettings);
            link("persona","\uE82D","陪伴偏好","问候、报时、朗读和自动动作",()=>OpenCompanionTab(3));
            current=group("AI 陪伴");
            link("ai-chat","\uE8F2","和她聊聊","手动发送、停止、重新生成、清空上下文",OpenAiChat);
            link("ai-personas","\uE77B","人格管理","编辑人格卡、切换、试聊与导入导出",OpenAiPersonas);
            link("ai-settings","\uE713","AI 设置","DeepSeek、OpenAI、API Key、思考强度与预算",OpenAiSettings);
            current=group("提醒与桌面");
            link("agents","\uE8BD","Agent 动态","Codex 和 dsh 的回复与等待提醒",OpenAgentCenter);
            link("notes","\uE70B","桌面便条","记录、查询与设置到期提醒",OpenNotes);
            link("timer","\uE916","专注与安静","计时、临时安静和托盘提醒",()=>OpenFocus());
            link("reminders","\uEA8F","提醒设置","提前量、免打扰和测试提醒 · 网页",()=>OpenWebPanel("?reminder-settings=1"));
            link("startup","\uE7E8","开机自启","检查或更换启动路径",OpenAutostartSettings);
            link("web","\uE774","网页设置","番库、账号、备份与恢复 · 网页",()=>OpenWebPanel("?settings=1"));
            var shortcutsLabel=ScheduleText("右键菜单快捷栏",13,ToolsAccent,true);
            shortcutsLabel.Margin=new Thickness(1,11,0,7);
            scrollBody.Children.Add(shortcutsLabel);
            var rows=new UniformGrid{Columns=2};
            grids.Add(rows);
            scrollBody.Children.Add(rows);
            var feedback=ScheduleText("",12,ToolsDim);
            feedback.TextWrapping=TextWrapping.Wrap;
            feedback.Margin=new Thickness(2,3,5,0);
            scrollBody.Children.Add(feedback);
            AutomationProperties.SetAutomationId(feedback,"prefs-feedback");
            var selectors=new ComboBox[2,QuickPinLimit];
            bool syncing=false;
            Action refresh=delegate
            {
                syncing=true;
                context.Text=SpeakerName+"  ·  "+Math.Round(_requestedScale*100)+"%  ·  "+
                    (_layer=="top" ? "置顶" : _layer=="bottom" ? "沉底" : "普通");
                for(int side=0;side<2;side++)
                {
                    var pins=side==0?_petPins:_trayPins;
                    for(int i=0;i<QuickPinLimit;i++)
                        selectors[side,i].SelectedIndex=Array.IndexOf(QuickKeys,pins[i]);
                }
                syncing=false;
            };
            for(int k=0;k<2;k++)
            {
                int side=k;
                bool tray=side!=0;
                string sideTitle=tray ? "托盘右键" : "立绘右键";
                var column=new StackPanel();
                var caption=ScheduleText(sideTitle,13,ScheduleInk,true);
                caption.Margin=new Thickness(0,0,0,6);
                column.Children.Add(caption);
                for(int i=0;i<QuickPinLimit;i++)
                {
                    int index=i;
                    var line=new DockPanel();
                    var number=ScheduleText((i+1).ToString(),13,ToolsDim);
                    number.Margin=new Thickness(1,0,10,0);
                    number.VerticalAlignment=VerticalAlignment.Center;
                    DockPanel.SetDock(number,Dock.Left);
                    line.Children.Add(number);
                    var pick=AppearanceOptions(sideTitle+"位置 "+(i+1),"prefs-"+(tray?"tray":"pet")+"-"+i,QuickNames,-1);
                    selectors[side,i]=pick;
                    pick.Margin=new Thickness(0,3,0,3);
                    pick.SelectionChanged+=delegate
                    {
                        if(syncing || pick.SelectedIndex<0)return;
                        string key=QuickKeys[pick.SelectedIndex];
                        bool ok=SetMenuSlot(tray,index,key);
                        refresh();
                        feedback.Text=ok ? sideTitle+"已保存。选中已有功能会交换位置。" : "暂时无法保存，原设置已保留。";
                    };
                    line.Children.Add(pick); column.Children.Add(line);
                }
                var card=ToolCard(column,12);
                card.Margin=new Thickness(0,0,6,6);
                rows.Children.Add(card);
            }
            feedback.Text="选择后自动保存。选中已有功能会交换位置。";
            var none=ScheduleNote("没有匹配的设置。请尝试「气泡」「提醒」或「快捷栏」。");
            scrollBody.Children.Add(none);
            Action filter=delegate
            {
                string q=search.Text.Trim();
                clear.IsEnabled=q.Length>0;
                int count=0;
                foreach(var pair in entries)
                {
                    bool match=pair.Key.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0;
                    pair.Value.Visibility=match ? Visibility.Visible : Visibility.Collapsed;
                    if(match)count++;
                }
                foreach(var pair in categories)
                {
                    var visible=pair.Value.Children.OfType<Button>().Any(b=>b.Visibility==Visibility.Visible);
                    pair.Key.Visibility=pair.Value.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
                }
                bool shortcuts=("右键菜单快捷栏 托盘 固定 立绘 "+String.Join(" ",QuickNames)).IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0;
                shortcutsLabel.Visibility=rows.Visibility=feedback.Visibility=shortcuts?Visibility.Visible:Visibility.Collapsed;
                bool showTheme="菜单配色 色调 主题 粉白 粉黑 黑色 白色 深色 浅色 暗色 夜间模式 经典 跟随系统 右键 托盘 立绘".IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0;
                themeBar.Visibility=showTheme?Visibility.Visible:Visibility.Collapsed;
                none.Visibility=count==0&&!shortcuts&&!showTheme ? Visibility.Visible:Visibility.Collapsed;
                scroll.ScrollToTop();
            };
            search.TextChanged+=delegate {filter();};
            win.PreviewKeyDown+=delegate(object sender,KeyEventArgs e)
            {
                if (e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control)
                { search.Focus();search.SelectAll();e.Handled=true; }
                else if (e.Key==Key.Escape && search.IsKeyboardFocused && search.Text.Length>0)
                { search.Clear();e.Handled=true; }
                else if(e.Key==Key.Enter && search.IsKeyboardFocused)
                {
                    var b=entries.Select(p=>p.Value).FirstOrDefault(item=>item.IsVisible);
                    if(themeBar.IsVisible && search.Text.Trim().Length>0)theme.Focus();
                    else if(b!=null)b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else if(rows.IsVisible)selectors[0,0].Focus();
                    e.Handled=true;
                }
            };
            win.SizeChanged+=delegate{foreach(var grid in grids)grid.Columns=win.ActualWidth<555?1:2;};
            BindPreferenceBrushes(root);
            win.SetResourceReference(Control.BackgroundProperty,"UkaCanvas");
            root.SetResourceReference(Panel.BackgroundProperty,"UkaCanvas");
            _refreshPreferenceTheme();
            win.Activated+=delegate{refresh();if(_refreshPreferenceTheme!=null)_refreshPreferenceTheme();};
            refresh();filter();win.Show();search.Focus();
        }
    }
}
