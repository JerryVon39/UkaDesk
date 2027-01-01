using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
        // Drafts stay in memory for this session. The saved notes are untouched
        // until a validated edit is successfully committed through SaveState.
        sealed class NoteDraft
        {
            public DesktopNote Source;
            public string Text, Due, ShowId, ShowName;
            public bool Changed
            {
                get
                {
                    return Text!=(Source==null ? "" : Source.Text) ||
                        ShowId!=(Source==null ? null : Source.ShowId) ||
                        Due!=(Source==null || Source.DueAt==0 ? "" : NoteTime(Source.DueAt));
                }
            }
        }
        NoteDraft _noteDraft;
        StackPanel _noteHeading;
        ScrollViewer _noteScroll;
        TextBox _noteSearch;
        Action _commitEditor;
        string _noteUndoId, _noteMessage;
        bool _noteUndoDone;
        double _noteOffset;

        void OpenNotes()
        {
            RecordQuickUse("notes");
            _notesHiddenByFullscreen = false;
            if (_notesWindow != null) { BringUtilityForward(_notesWindow); return; }
            var win = _notesWindow = UtilityWindow("UkaDesk · 桌面便条", out _notesContent);
            if (IsVisible) win.WindowStartupLocation = WindowStartupLocation.Manual;
            win.Width=456; win.MinWidth=368;
            win.Height=Math.Min(556,win.MaxHeight); win.MinHeight=Math.Min(330,win.MaxHeight);
            win.SizeToContent=SizeToContent.Manual;
            _noteScroll=(ScrollViewer)win.Content;
            win.Content=null;
            var root=new DockPanel { Background=win.Background };
            _noteHeading=new StackPanel { Margin=new Thickness(16,15,16,2) };
            DockPanel.SetDock(_noteHeading,Dock.Top);
            root.Children.Add(_noteHeading);
            _notesContent.Margin=new Thickness(16,6,16,14);
            root.Children.Add(_noteScroll);
            win.Content=root;
            win.SizeChanged += delegate { PlaceNotes(); };
            win.PreviewKeyDown+=delegate(object sender,KeyEventArgs e)
            {
                if (e.IsRepeat || e.Handled) return;
                if(Keyboard.Modifiers==ModifierKeys.Control)
                {
                    if (e.Key==Key.N && !_editingNote && (_noteDraft!=null || _notes.Count<NoteLimit))
                    { e.Handled=true; if (_noteDraft!=null) ShowNoteEditor(true); else EditNote(null); }
                    else if (e.Key==Key.F && !_editingNote && _noteSearch!=null)
                    { e.Handled=true; _noteSearch.Focus();_noteSearch.SelectAll(); }
                    else if ((e.Key==Key.Enter || e.Key==Key.S) && _editingNote && _commitEditor!=null)
                    { e.Handled=true; _commitEditor(); }
                }
                if (e.Key==Key.Escape && !_editingNote && _noteSearch!=null && _noteSearch.IsKeyboardFocused && _noteSearch.Text.Length>0)
                { _noteSearch.Clear();e.Handled=true; }
            };
            win.Closed+=delegate
            {
                if (_noteDraft!=null && !_noteDraft.Changed) _noteDraft=null;
                _notesWindow=null;_notesContent=null;_noteHeading=null;_noteScroll=null;_noteSearch=null;
                _commitEditor=null;_editingNote=false;_notesHiddenByFullscreen=false;
            };
            if (_noteDraft!=null) ShowNoteEditor(true); else RefreshNotes();
            PlaceNotes();
            win.Show();
        }

        static void SelectToolFilter(Button button,bool active)
        {
            if (active)
            {
                button.FontWeight=FontWeights.SemiBold;
                if(!SystemParameters.HighContrast)
                {
                    button.BorderBrush=ToolsAccent;
                    button.Background=ToolsTint;
                    button.Foreground=ToolsAccent;
                }
            }
        }

        void RefreshNotes()
        {
            if (_notesContent==null || _editingNote) return;
            _noteHeading.Children.Clear();
            _noteSearch=null;
            _commitEditor=null;
            var head=new DockPanel();
            var add=_noteDraft!=null ?
                UtilityButton(head,"继续编辑草稿","note-resume",()=>ShowNoteEditor(true)):
                UtilityButton(head,"＋  新便条","note-new",()=>EditNote(null));
            EmphasizeToolButton(add); add.Margin=new Thickness(6,0,0,0); add.ToolTip="新建或继续编辑 (Ctrl+N)";
            add.IsEnabled=_noteDraft!=null || _notes.Count<NoteLimit;
            DockPanel.SetDock(add,Dock.Right);
            var title=ScheduleText("桌面便条",21,ScheduleInk,true);
            title.VerticalAlignment=VerticalAlignment.Center;
            head.Children.Add(title);
            head.Margin=new Thickness(0,0,0,12);
            _noteHeading.Children.Add(head);
            int done=_notes.Count(n=>n.Done);
            var tabs=new DockPanel();
            var sort=AppearanceOptions("排序便条","note-sort",new[]{"新建在前","到期在前","按内容排序"},_notesSort);
            sort.Margin=new Thickness(0,0,0,6);
            sort.Width=113;
            DockPanel.SetDock(sort,Dock.Right);
            tabs.Children.Add(sort);
            var filters=new WrapPanel();
            var open=UtilityButton(filters,"待办 "+(_notes.Count-done),"note-open",()=>SelectNotePage(false));
            var completed=UtilityButton(filters,"已完成 "+done,"note-completed",()=>SelectNotePage(true));
            SelectToolFilter(open,!_showCompletedNotes);SelectToolFilter(completed,_showCompletedNotes);
            tabs.Children.Add(filters);
            _noteHeading.Children.Add(tabs);
            var bar=new DockPanel();
            var search = _noteSearch = ToolInput("note-search","搜索便条或关联番剧 (Ctrl+F)",120);
            search.Text=_notesQuery;
            var clear=UtilityButton(bar,"清除","note-clear",()=>{search.Clear();search.Focus();});
            DockPanel.SetDock(clear,Dock.Right); clear.Margin=new Thickness(5,0,0,0);
            clear.IsEnabled=search.Text.Length>0;
            var label=ScheduleText("搜索",13,ToolsDim,true);
            label.VerticalAlignment=VerticalAlignment.Center;
            label.Margin=new Thickness(0,0,9,0);
            DockPanel.SetDock(label,Dock.Left);
            bar.Children.Add(label);
            bar.Children.Add(search);
            _noteHeading.Children.Add(bar);
            var message=ScheduleNote("");
            message.Margin=new Thickness(1,6,1,2);
            if (!String.IsNullOrEmpty(_noteMessage))message.Text=_noteMessage;
            else if(_notes.Count>=NoteLimit)message.Text="便条已满。可到「已完成」删除旧便条。";
            else
            {
                int late=_notes.Count(n=>!n.Done&&n.DueAt>0&&n.DueAt<=UnixNow());
                message.Text=(!_showCompletedNotes && late>0) ? late+" 条已到期" : "可按内容或关联番剧搜索";
            }
            var feedback=new DockPanel();
            AutomationProperties.SetAutomationId(message,"note-feedback");
            if(!String.IsNullOrEmpty(_noteUndoId))
            {
                var revert=UtilityButton(feedback,"撤销","note-undo",UndoNoteStatus);
                revert.Margin=new Thickness(5,3,0,0);
                DockPanel.SetDock(revert,Dock.Right);
            }
            feedback.Children.Add(message); _noteHeading.Children.Add(feedback);
            search.TextChanged+=delegate
            {
                _notesQuery=search.Text;
                clear.IsEnabled=_notesQuery.Length>0;
                _noteOffset=0;
                RenderNotes();
            };
            sort.SelectionChanged+=delegate
            {
                if (sort.SelectedIndex<0||_notesSort==sort.SelectedIndex) return;
                int old=_notesSort;
                _notesSort=sort.SelectedIndex;
                if(!SaveState())
                {
                    _notesSort=old; sort.SelectedIndex=old;
                    message.Text="排序未能保存，已保留原顺序。";return;
                }
                _noteOffset=0; RenderNotes();
            };
            RenderNotes();
        }

        void SelectNotePage(bool completed)
        {
            _showCompletedNotes=completed;
            _noteOffset=0;
            _noteMessage=null;
            _noteUndoId=null;
            RefreshNotes();
        }

        void RenderNotes()
        {
            if (_notesContent==null||_editingNote) return;
            var panel=_notesContent;
            panel.Children.Clear();
            string query=_notesQuery.Trim();
            IEnumerable<DesktopNote> matches=_notes.Where(n=>n.Done==_showCompletedNotes &&
                (n.Text.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0 ||
                 (n.ShowName??"").IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0));
            if(_notesSort==1)matches=matches.OrderBy(n=>n.DueAt==0?long.MaxValue:n.DueAt);
            if(_notesSort==2)matches=matches.OrderBy(n=>n.Text,StringComparer.CurrentCultureIgnoreCase);
            foreach(var note in matches)
            {
                var cardBody=new StackPanel();
                var card=ToolCard(cardBody,12);
                card.Margin=new Thickness(0,0,0,9);
                AutomationProperties.SetAutomationId(card,"note-row-"+note.Id);
                var text=ScheduleText(note.Text,15,note.Done?ToolsDim:ScheduleInk,true);
                text.TextWrapping=TextWrapping.Wrap;
                cardBody.Children.Add(text);
                if (note.DueAt>0)
                {
                    bool late=!note.Done && note.DueAt<=UnixNow();
                    string date=NoteTime(note.DueAt);
                    string today=DateTime.Now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                    if(date.StartsWith(today))date="今天 "+date.Substring(11);
                    var detail=ScheduleText((note.Done?"原到期":late?"已到期":"到期")+"  ·  "+date,
                        12,late?Tint("#A44932"):ToolsDim);
                    detail.Margin=new Thickness(0,6,0,0);
                    cardBody.Children.Add(detail);
                }
                if (!String.IsNullOrEmpty(note.ShowId))
                {
                    var link=UtilityButton(cardBody,"关联番剧","note-show-"+note.Id,()=>OpenWebPanel("?watch="+Uri.EscapeDataString(note.ShowId)));
                    var name=ScheduleText("↗  "+(String.IsNullOrWhiteSpace(note.ShowName)?"番剧详情":note.ShowName),13,ToolsAccent);
                    name.TextTrimming=TextTrimming.CharacterEllipsis;
                    link.Content=name;
                    link.HorizontalContentAlignment=HorizontalAlignment.Left;
                    link.ToolTip=note.ShowName;
                    link.Margin=new Thickness(0,5,0,0);link.Padding=new Thickness(2,2,2,2);
                    link.BorderBrush=Brushes.Transparent;
                    AutomationProperties.SetName(link,"打开番剧详情 "+note.ShowName);
                }
                var actions=new WrapPanel {Margin=new Thickness(0,9,0,-5)};
                cardBody.Children.Add(actions);
                if(_noteDraft!=null && _noteDraft.Source!=null && _noteDraft.Source.Id==note.Id)
                {
                    UtilityButton(actions,"继续编辑草稿","note-edit-"+note.Id,()=>ShowNoteEditor(true));
                }
                else if(note.Done)
                {
                    UtilityButton(actions,"恢复","note-restore-"+note.Id,()=>ToggleNoteStatus(note));
                    var remove=UtilityButton(actions,"删除","note-delete-"+note.Id,delegate
                    {
                        if(MessageBox.Show(_notesWindow,"删除这条已完成的便条？","桌面便条",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                        {
                            _noteOffset=_noteScroll.VerticalOffset;_noteUndoId=null;
                            _noteMessage=CommitNoteChange(()=>_notes.Remove(note))?"已删除便条。":"删除未能保存，便条已保留。";
                            RefreshNotes();
                        }
                    });
                    remove.Foreground=Tint("#A13F32");
                }
                else
                {
                    var mark=UtilityButton(actions,"完成","note-done-"+note.Id,()=>ToggleNoteStatus(note));
                    SelectToolFilter(mark,true);
                    UtilityButton(actions,"编辑","note-edit-"+note.Id,()=>EditNote(note));
                    if(note.DueAt>0 && note.DueAt<=UnixNow())
                        UtilityButton(actions,"15 分钟后提醒","note-later-"+note.Id,delegate
                        {
                            _noteOffset=_noteScroll.VerticalOffset;_noteUndoId=null;
                            _noteMessage=CommitNoteChange(()=>{note.DueAt=UnixNow()+900;note.NotifiedAt=0;}) ?
                                "已延后 15 分钟。":"未能保存，原到期时间未变。";
                            RefreshNotes();
                        });
                }
                panel.Children.Add(card);
            }
            if (panel.Children.Count==0)
            {
                var empty=new StackPanel { Margin=new Thickness(5,24,5,20) };
                var title=ScheduleText(query.Length>0?"没有匹配的便条":_showCompletedNotes?"还没有已完成的便条":"暂时没有待办",16,ScheduleInk,true);
                title.TextAlignment=TextAlignment.Center;
                var help=ScheduleNote(query.Length>0?"可更换关键词，或切换查看另一组便条。":_showCompletedNotes?"完成的便条会保留在这里，可随时恢复。":"按 Ctrl+N 写一张便条，也可以设置到期提醒。");
                help.TextAlignment=TextAlignment.Center;
                empty.Children.Add(title);empty.Children.Add(help);
                panel.Children.Add(ToolCard(empty));
            }
            _noteScroll.ScrollToVerticalOffset(_noteOffset);
        }

        void ToggleNoteStatus(DesktopNote note)
        {
            _noteOffset=_noteScroll.VerticalOffset;
            bool done=note.Done;
            _noteUndoId=null;
            if(CommitNoteChange(()=>note.Done=!done))
            {
                _noteUndoId=note.Id; _noteUndoDone=done;
                _noteMessage=done?"已恢复到待办。":"已移至已完成。";
            }
            else _noteMessage="修改未能保存，已保留原便条。";
            RefreshNotes();
        }

        void UndoNoteStatus()
        {
            var note=_notes.FirstOrDefault(n=>n.Id==_noteUndoId);
            if(note==null || note.Done==_noteUndoDone) _noteMessage="便条状态已改变，请重新核对。";
            else if(!CommitNoteChange(()=>note.Done=_noteUndoDone))
            { _noteMessage="撤销失败，请重试。";RefreshNotes();return; }
            else _noteMessage="已撤销状态修改。";
            _noteUndoId=null;RefreshNotes();
        }

        void EditNote(DesktopNote note)
        {
            if (_editingNote || (note==null && _notes.Count>=NoteLimit)) return;
            if (_noteDraft!=null)
            {
                _noteMessage="已有未保存的草稿。先点「继续编辑草稿」保存或取消。";
                RefreshNotes();
                return;
            }
            _noteOffset=_noteScroll.VerticalOffset;
            _noteDraft=new NoteDraft { Source=note==null?null:note.Copy(),Text=note==null?"":note.Text,
                ShowId=note==null?null:note.ShowId, ShowName=note==null?null:note.ShowName,
                Due=note==null||note.DueAt==0?"":NoteTime(note.DueAt) };
            ShowNoteEditor(false);
        }

        void EndNoteEdit(bool saved)
        {
            if(saved)
            {
                if (_noteDraft.Source==null) _noteOffset=0;
                _showCompletedNotes=false;
                _notesQuery="";
            }
            _noteDraft=null; _editingNote=false;
            _noteMessage=saved?"便条已保存。":null;
            _noteUndoId=null;
            RefreshNotes();
        }

        void ShowNoteEditor(bool resumed)
        {
            var draft=_noteDraft;
            _editingNote=true;
            _noteHeading.Children.Clear(); _notesContent.Children.Clear();
            _noteSearch=null;
            var title=new DockPanel();
            var count=ScheduleText("",12,ToolsDim);
            count.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(count,Dock.Right);
            title.Children.Add(count);
            title.Children.Add(ScheduleText(draft.Source==null?"新便条":"编辑便条",20,ScheduleInk,true));
            _noteHeading.Children.Add(title);
            var panel=_notesContent;
            var text=ToolInput("note-text","便条内容",240);
            text.TextWrapping=TextWrapping.Wrap;
            text.Text=draft.Text; text.AcceptsReturn=true; text.Height=104;
            text.VerticalContentAlignment=VerticalAlignment.Top;
            text.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            text.Margin=new Thickness(0,5,0,11);
            Action track=delegate{draft.Text=text.Text;count.Text=text.Text.Length+" / 240";};
            text.TextChanged+=delegate{track();};track();
            panel.Children.Add(text);
            UtilityText(panel,"关联番剧（可选）");
            var items=new List<MenuShow>{new MenuShow{Name="未关联"}};
            items.AddRange(ReadMenuShows(true));
            if(!String.IsNullOrEmpty(draft.ShowId) && !items.Exists(i=>i.Id==draft.ShowId))
                items.Add(new MenuShow{Id=draft.ShowId,Name=draft.ShowName??draft.ShowId});
            var select=AppearanceOptions("关联番剧","note-select",items.Select(i=>i.Name),Math.Max(0,items.FindIndex(i=>i.Id==draft.ShowId)));
            select.IsTextSearchEnabled=true;
            select.SelectionChanged+=delegate
            {
                var chosen=items[Math.Max(0,select.SelectedIndex)];
                draft.ShowId=chosen.Id;
                draft.ShowName=chosen.Id==null?null:chosen.Name;
            };
            panel.Children.Add(select);
            UtilityText(panel,"到期时间（本机时间，留空则不提醒）");
            var due=ToolInput("note-deadline","到期时间，格式 年-月-日 时:分",16);
            due.Text=draft.Due;
            due.TextChanged+=delegate{draft.Due=due.Text;};
            panel.Children.Add(due);
            var times=new WrapPanel{Margin=new Thickness(0,7,0,3)};
            Action<DateTime> choose=at=>due.Text=at.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture);
            UtilityButton(times,"15 分钟后","note-in-15",()=>choose(DateTime.Now.AddMinutes(15)));
            UtilityButton(times,"1 小时后","note-in-60",()=>choose(DateTime.Now.AddHours(1)));
            UtilityButton(times,"明早 9 点","note-tomorrow",()=>choose(DateTime.Today.AddDays(1).AddHours(9)));
            UtilityButton(times,"清除","note-no-time",()=>due.Clear());
            panel.Children.Add(times);
            var status=ScheduleNote(resumed?"已恢复上次未保存的便条。":"例如 "+DateTime.Today.AddDays(1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+" 09:00。专注或免打扰结束后再通知。");
            status.Margin=new Thickness(0,2,0,9);
            AutomationProperties.SetAutomationId(status,"note-status");
            panel.Children.Add(status);
            var actions=new WrapPanel();
            panel.Children.Add(actions);
            _commitEditor=delegate
            {
                string value=draft.Text.Trim();
                if(value.Length==0 || value.Length>240) {status.Text="请输入 1–240 个字符。";text.Focus();return;}
                string time=draft.Due.Trim();
                long at=0;
                if(time.Length>0)
                {
                    DateTime local;
                    if(!DateTime.TryParseExact(time,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out local) ||
                        local.Year<1971 || local.Year>9998 || TimeZoneInfo.Local.IsInvalidTime(local))
                    {status.Text="请使用有效的本机时间，例如 2027-02-01 18:30。";due.Focus();return;}
                    at=(long)(local.ToUniversalTime()-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
                    if(draft.Source!=null && draft.Source.DueAt>0 && NoteTime(draft.Source.DueAt)==time)at=draft.Source.DueAt;
                }
                var source=draft.Source;
                var item=source==null?new DesktopNote{Id=Guid.NewGuid().ToString("N")}:_notes.Find(n=>n.Id==source.Id);
                if(source==null && _notes.Count>=NoteLimit){status.Text="便条已满，请先清理已完成的便条。";return;}
                if(source!=null && (item==null || item.Text!=source.Text || item.Done!=source.Done || item.DueAt!=source.DueAt ||
                    item.ShowId!=source.ShowId || item.ShowName!=source.ShowName))
                {status.Text="原便条已更新，请先复制草稿内容，再重新打开便条。";return;}
                bool saved=CommitNoteChange(delegate
                {
                    item.Text=value; item.ShowId=draft.ShowId; item.ShowName=draft.ShowName;
                    if(item.DueAt!=at)item.NotifiedAt=0;
                    item.DueAt=at;
                    if(source==null)_notes.Insert(0,item);
                });
                if(saved) EndNoteEdit(true);
                else status.Text="暂时无法写入，草稿已保留，请重试。";
            };
            var save=UtilityButton(actions,"保存便条","note-save",_commitEditor);
            EmphasizeToolButton(save);
            save.ToolTip="保存 (Ctrl+Enter / Ctrl+S)";
            UtilityButton(actions,"取消","note-cancel",delegate
            {
                if(!draft.Changed || MessageBox.Show(_notesWindow,"放弃这次编辑的内容？","桌面便条",MessageBoxButton.YesNo,
                    MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes) EndNoteEdit(false);
            });
            var keep=UtilityButton(actions,"保留草稿并返回","note-keep",delegate
            {
                if (!draft.Changed) { EndNoteEdit(false);return; }
                _editingNote=false;_noteMessage="草稿仅保留至本次退出。";_noteUndoId=null;
                RefreshNotes();
            });
            keep.ToolTip="本次运行内保留，退出前请保存";
            _noteScroll.ScrollToTop();
            text.CaretIndex=text.Text.Length;
            text.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate { if(text.IsVisible)text.Focus(); }));
        }
    }
}
