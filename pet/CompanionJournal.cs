using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // The toolbar stays outside the reading viewport. Its search box survives
        // asynchronous activity and favorite changes, including IME composition.
        DockPanel _journalRoot;
        StackPanel _journalToolbar;
        ScrollViewer _journalScroll;
        TextBox _journalSearch;
        TextBlock _journalCount, _journalStatus;
        int _journalGeneration = -1, _journalTab = -1, _journalLayout;
        string _journalPage;
        readonly string[] _journalQueries = { "", "" };
        readonly Dictionary<string,double> _journalOffsets = new Dictionary<string,double>();
        readonly Dictionary<FrameworkElement,string> _journalRows = new Dictionary<FrameworkElement,string>();

        static StackPanel JournalCard(Panel parent)
        {
            var body = new StackPanel();
            parent.Children.Add(new Border {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(14,12,14,8),
                Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.White,
                BorderBrush = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : ToolsLine, BorderThickness = new Thickness(1),
                Margin = new Thickness(0,0,0,10), Child = body
            });
            return body;
        }

        static TextBlock JournalText(Panel parent, string text, double size, bool heading = false)
        {
            var label = ScheduleText(text, size, SystemParameters.HighContrast ? SystemColors.WindowTextBrush :
                heading || size >= 14 ? ScheduleInk : ToolsDim, heading);
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = new Thickness(0,0,0,7);
            label.LineHeight = Math.Ceiling(size * 1.55);
            parent.Children.Add(label);
            return label;
        }

        void PrepareJournal()
        {
            Window window = _companionWindow;
            window.Width = 520;
            window.MinWidth = 430;
            window.SizeToContent = SizeToContent.Manual;
            window.Height = Math.Min(635, window.MaxHeight);
            window.MinHeight = Math.Min(330, window.MaxHeight);
            _journalScroll = (ScrollViewer)window.Content;
            AutomationProperties.SetAutomationId(_journalScroll, "companion-pages");
            _companionContent.Margin = new Thickness(16,4,16,8);
            window.Content = null;
            _journalRoot = new DockPanel();
            _journalToolbar = new StackPanel { Margin = new Thickness(16,14,16,4) };
            DockPanel.SetDock(_journalToolbar, Dock.Top);
            _journalRoot.Children.Add(_journalToolbar);
            _journalRoot.Children.Add(_journalScroll);
            window.Content = _journalRoot;
            window.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) {
                    if (_journalSearch == null) OpenCompanionTab(1);
                    _journalSearch.Focus();
                    _journalSearch.SelectAll();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape && _journalSearch != null && _journalSearch.Text.Length > 0) {
                    _journalSearch.Clear();
                    _journalSearch.Focus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape && _openStory != null) {
                    OpenCompanion(false);
                    e.Handled = true;
                }
            };
        }

        void ClearJournalState()
        {
            _journalRows.Clear();
            _journalOffsets.Clear();
            _journalPage = null;
            _journalQueries[0] = _journalQueries[1] = "";
            _journalTab = -1;
            _journalGeneration = -1;
            _journalSearch = null;
            _journalStatus = _journalCount = null;
            ++_journalLayout;
        }

        void JournalNavigation()
        {
            _journalToolbar.Children.Clear();
            _journalSearch = null;
            _journalStatus = _journalCount = null;
            var tabs = new Grid();
            _journalToolbar.Children.Add(tabs);
            int[] pages = { 0,1,2,4,5,3 };
            string[] labels = { "手账","最近台词","收藏","偏好","来信","观看周报" };
            string[] ids = { "home","recent","favorites","preferences","letter","watch-report" };
            if (_newYearLetter != null && !_newYearLetter.read) labels[4] = "来信 ●";
            foreach (int page in pages) {
                int tab = page;
                bool selected = tab == _companionTab;
                tabs.ColumnDefinitions.Add(new ColumnDefinition {
                    Width = new GridLength(tab == 1 || tab == 5 ? 1.46 : 1, GridUnitType.Star)
                });
                var button = UtilityButton(tabs,labels[tab],"companion-"+ids[tab],delegate {
                    if (tab == 0 || tab == 1) OpenCompanion(tab==1);
                    else OpenCompanionTab(tab);
                });
                button.Margin = new Thickness(0,0,tab==3?0:4,7);
                button.Padding = new Thickness(2,3,2,3);
                button.MinWidth = 0;
                Grid.SetColumn(button, tabs.ColumnDefinitions.Count - 1);
                if (selected) {
                    EmphasizeToolButton(button);
                    button.FontWeight = FontWeights.Bold;
                    AutomationProperties.SetItemStatus(button,"当前页");
                }
                if (tab==4 && labels[4]!="来信") AutomationProperties.SetName(button,"来信（未读）");
            }
            if (_companionTab != 1 && _companionTab != 2) return;
            int slot = _companionTab - 1;
            var searchBar = new DockPanel();
            _journalToolbar.Children.Add(searchBar);
            var title = ScheduleText("搜索",13,SystemParameters.HighContrast?SystemColors.WindowTextBrush:ScheduleInk,true);
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Margin = new Thickness(2,0,9,0);
            searchBar.Children.Add(title);
            var clear = UtilityButton(searchBar,"清空","companion-search-clear",delegate {
                _journalSearch.Clear();
                _journalSearch.Focus();
            });
            clear.Margin = new Thickness(6,0,0,0);
            DockPanel.SetDock(clear,Dock.Right);
            var search = _journalSearch = new TextBox {
                Text = _journalQueries[slot], MaxLength = 320,
                MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Ctrl+F 搜索当前列表，Esc 清空"
            };
            AutomationProperties.SetAutomationId(search,"companion-search");
            AutomationProperties.SetName(search, slot==0 ? "搜索最近台词" : "搜索收藏台词");
            searchBar.Children.Add(search);
            clear.IsEnabled = search.Text.Length > 0;
            search.TextChanged += delegate {
                if (search != _journalSearch) return;
                _journalQueries[slot] = search.Text;
                clear.IsEnabled = search.Text.Length > 0;
                _journalRows.Clear();
                _journalPage = null;
                _journalOffsets.Remove(_companionTab.ToString());
                RefreshCompanion();
                _journalScroll.ScrollToTop();
            };
            var info = new DockPanel { Margin = new Thickness(2,5,0,0) };
            _journalToolbar.Children.Add(info);
            var stop = UtilityButton(info,"停止朗读","companion-speech-stop",() => StopCompanionSpeech("已停止朗读。"));
            stop.Margin = new Thickness(4,0,0,0);
            stop.FontSize = 12;
            DockPanel.SetDock(stop,Dock.Right);
            _journalCount = ScheduleText("",12,SystemParameters.HighContrast?SystemColors.WindowTextBrush:ToolsDim);
            _journalCount.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(_journalCount,"companion-search-count");
            info.Children.Add(_journalCount);
            _journalStatus = ScheduleText("",12,SystemParameters.HighContrast?SystemColors.WindowTextBrush:ScheduleInk);
            _journalStatus.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(_journalStatus,"companion-line-status");
            _journalToolbar.Children.Add(_journalStatus);
        }

        // Preserve either the page offset or the first readable line. A newly
        // inserted recent line should not move the passage being read offscreen.
        void ChangeJournalPage()
        {
            if (_journalScroll == null) return;
            if (_journalGeneration != _roleRevision) {
                ClearJournalState();
                _journalGeneration = _roleRevision;
            }
            string page = _openStory == null ? _companionTab.ToString() : "story:" + _openStory.Id;
            double anchorTop = double.PositiveInfinity;
            string anchor = null;
            if (_journalPage != null) {
                _journalOffsets[_journalPage] = _journalScroll.VerticalOffset;
                if (page == _journalPage && _journalScroll.VerticalOffset > 0) {
                    foreach (var pair in _journalRows) {
                        var row = pair.Key;
                        if (!row.IsLoaded) continue;
                        double y = row.TranslatePoint(new Point(),_journalScroll).Y;
                        if (y + row.ActualHeight > 0 && y < anchorTop) {
                            anchorTop = y;
                            anchor = pair.Value;
                        }
                    }
                }
            }
            _journalRows.Clear();
            _journalPage = page;
            if (_journalTab != _companionTab || _companionTab == 4 || _companionTab == 0) {
                _journalTab = _companionTab;
                JournalNavigation();
            }
            double offset;
            _journalOffsets.TryGetValue(page,out offset);
            int layout = ++_journalLayout;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate {
                if (layout != _journalLayout || _journalScroll == null) return;
                if (anchor != null) {
                    foreach (var pair in _journalRows) {
                        if (anchor != pair.Value || !pair.Key.IsLoaded) continue;
                        offset = _journalScroll.VerticalOffset + pair.Key.TranslatePoint(new Point(),_journalScroll).Y - anchorTop;
                        break;
                    }
                }
                _journalScroll.ScrollToVerticalOffset(Math.Max(0,offset));
            }));
        }

        void ShowJournalLines(StackPanel panel)
        {
            bool favorites = _companionTab == 2;
            string query = _journalQueries[_companionTab-1].Trim();
            var lines = favorites ? _favoriteLines : _recentLines;
            int shown = 0;
            int generation = _roleRevision;
            var status = _journalStatus;
            for (int i=lines.Count-1;i>=0;i--) {
                string line = lines[i];
                if (query.Length>0 && line.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0) continue;
                ++shown;
                var body = JournalCard(panel);
                _journalRows.Add(body,line);
                var text = JournalText(body,line,14);
                AutomationProperties.SetAutomationId(text,"companion-line-"+i);
                var actions = new WrapPanel();
                body.Children.Add(actions);
                UtilityButton(actions,"复制","companion-copy-"+i,delegate {
                    if (generation!=_roleRevision) return;
                    try { Clipboard.SetText(line); status.Text = "已复制台词。"; }
                    catch (System.Runtime.InteropServices.ExternalException) { status.Text = "剪贴板忙，请稍候重试。"; }
                });
                UtilityButton(actions,"重播","companion-replay-"+i,()=>ReplayNotebookLine(line,generation,status));
                UtilityButton(actions,"朗读","companion-speech-"+i,delegate {
                    if(generation==_roleRevision)ReadCompanionLine(line,status);
                });
                bool saved = _favoriteLines.Contains(line);
                var toggle = UtilityButton(actions,saved?"取消收藏":"收藏","companion-favorite-"+i,delegate {
                    if(generation!=_roleRevision || !ToggleCompanionFavorite(line,status))return;
                    status.Text = _favoriteLines.Contains(line) ? "已加入收藏。" : "已取消收藏。";
                    RefreshCompanion();
                });
                toggle.IsEnabled = saved || _favoriteLines.Count < FavoriteLimit;
                if (saved && !favorites) EmphasizeToolButton(toggle);
                if (!toggle.IsEnabled) {
                    toggle.ToolTip = "已收藏 50 句，取消部分收藏后可再添加。";
                    ToolTipService.SetShowOnDisabled(toggle,true);
                }
            }
            _journalCount.Text = (query.Length>0 ? "匹配 "+shown+" / "+lines.Count+" 句" :
                (favorites ? "收藏 "+lines.Count+" / "+FavoriteLimit+" 句" : "最近 "+lines.Count+" 句")) + "    ·    从新到旧";
            if (shown==0)
                JournalText(JournalCard(panel),query.Length>0 ? "没有匹配的台词，请换个关键词。" :
                    favorites ? "点气泡上的星标即可收藏台词。" : "伙伴说过的话会出现在这里，最多保留最近 12 句。",14);
        }
    }
}
