using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        sealed class MenuReminderSummary
        {
            public bool ok { get; set; }
            public object[] pending { get; set; }
        }
        DateTime _menuReminderRead;
        int _menuReminderCount;
        bool _menuReminderPending;

        void RefreshMenuReminderCount()
        {
            if (_selfTest || _closing || _menuReminderPending ||
                (DateTime.UtcNow - _menuReminderRead).TotalSeconds < 5) return;
            _menuReminderPending = true;
            UsePanel(port =>
            {
                System.Threading.Tasks.Task.Run(delegate
                {
                    try
                    {
                        var data = ReadPanelJson<MenuReminderSummary>(port, "/api/reminder/history", 1600);
                        if (data != null && data.ok && data.pending != null) return data.pending.Length;
                    }
                    catch (Exception ex) { Log("menu reminders: " + ex.GetType().Name); }
                    return -1;
                }).ContinueWith(task =>
                {
                    if (Dispatcher.HasShutdownStarted) return;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _menuReminderPending = false;
                        if (_closing) return;
                        if (task.Result >= 0)
                        {
                            _menuReminderRead = DateTime.UtcNow;
                            _menuReminderCount = task.Result;
                        }
                        if (_deskMenu != null) _deskMenu.DisplayReminderCount();
                    }));
                });
            }, false, () => _menuReminderPending = false);
        }

        sealed partial class DeskMenu
        {
            Button reminderButton;
            TextBlock reminderDetail;
            void ReminderRow()
            {
                var line = new DockPanel();
                Align(line,MenuIcon("reminder-center",muted),Dock.Left,9);
                reminderDetail=LabelText("",accent,12,true);
                Align(line,reminderDetail,Dock.Right,5);
                line.Children.Add(LabelText(ReminderCenterMenuLabel,ink,14));
                reminderButton=Make("reminder-center",ReminderCenterMenuLabel,line,Brushes.Transparent);
                body.Children.Add(reminderButton);
                DisplayReminderCount();
                pet.RefreshMenuReminderCount();
            }
            public void DisplayReminderCount()
            {
                if (disposed || page!="home" || reminderDetail==null) return;
                int queued=pet._pendingReminders.Count(r=>r.FireAt<=UnixNow());
                int pending=(DateTime.UtcNow-pet._menuReminderRead).TotalSeconds<=5 ? pet._menuReminderCount : 0;
                reminderDetail.Text = pending>0 ? pending+" 待处理" : queued>0 ? queued+" 条排队中" : "";
                AutomationProperties.SetName(reminderButton,(ReminderCenterMenuLabel+" "+reminderDetail.Text).Trim());
            }

            // Keep the on-screen order unchanged across +1 and undo. A title that
            // finished remains in its slot until the next visit to this page.
            readonly List<MenuShow> records = new List<MenuShow>();
            readonly List<Button> addButtons = new List<Button>();
            readonly List<TextBlock> progressText = new List<TextBlock>();
            readonly HashSet<string> finished = new HashSet<string>();
            Button undo;
            TextBlock status;
            string undoRevision;
            bool progressReady;
            bool Busy { get { return pet._progressPending.Count != 0 || pet._progressUndoPending; } }

            void ProgressPage()
            {
                int seq=++generation;
                progressReady=false;
                records.Clear(); addButtons.Clear(); progressText.Clear(); finished.Clear();
                SubHeader("记一话");
                status=LabelText("正在读取在追番剧…",muted,12);
                status.Margin=new Thickness(8,0,0,0);
                status.TextWrapping=TextWrapping.Wrap;
                status.MaxHeight=38;
                AutomationProperties.SetAutomationId(status,prefix+"progress-status");
                var feedback = new DockPanel { Height=42 };
                undo = Make("undo-progress",UndoMenuLabel,LabelText("撤销",accent,13,true),wash,delegate{
                    if (!Busy && pet.CanUndoProgress && undoRevision != null) pet.UndoLast(undoRevision);
                });
                undo.ToolTip=UndoMenuLabel;
                Align(feedback,undo,Dock.Right,5);
                feedback.Children.Add(status);
                header.Children.Add(feedback);
                RefreshProgressControls();
                pet.GetMenuShowsAsync(delegate(List<MenuShow> rows,bool ok)
                {
                    if (!OnProgressPage || generation!=seq) return;
                    progressReady=ok;
                    if (!ok) status.Text="番库暂时无法读取，请返回重试。";
                    else if (rows.Count==0) status.Text="还没有在追番剧，可在网页面板添加。";
                    else status.Text=Busy ? "正在提交进度…" : "置顶与最近观看";
                    foreach(var show in pet.QuickMenuShows(rows))
                    {
                        int index=records.Count;
                        records.Add(show);
                        var layout=new DockPanel();
                        var text=LabelText(show.Progress,muted,12);
                        progressText.Add(text);
                        var plus=LabelText("＋1",accent,13,true);
                        plus.Margin=new Thickness(6,2,6,2);
                        Align(layout,new Border { Child=plus, Background=wash, CornerRadius=new CornerRadius(5), VerticalAlignment=VerticalAlignment.Center },Dock.Right,8);
                        Align(layout,text,Dock.Right,8);
                        layout.Children.Add(LabelText(show.Name,ink,13));
                        var b=Make("mark-"+index,show.Name+" 记一话",layout,Brushes.Transparent,delegate{
                            if (Busy || !progressReady || finished.Contains(show.Id)) return;
                            pet.MarkOneFromMenu(show);
                        });
                        b.Height=39;
                        b.ToolTip=show.Name;
                        addButtons.Add(b);
                        body.Children.Add(b);
                    }
                    Rule(body);
                    Row("all-watching",AllWatchingLabel);
                    RefreshProgressControls();
                    if (IsActive && (Keyboard.FocusedElement == undo || !body.IsKeyboardFocusWithin))
                    {
                        var first=addButtons.FirstOrDefault(b=>b.IsEnabled);
                        if(first!=null)first.Focus();
                        else if(!undo.IsEnabled)buttons.Last().Focus();
                    }
                });
            }

            void RefreshProgressControls()
            {
                undoRevision=pet._lastProgressRevision;
                undo.Visibility=undoRevision!=null ? Visibility.Visible : Visibility.Hidden;
                undo.IsEnabled=pet.CanUndoProgress;
                for(int i=0;i<records.Count;i++)
                {
                    addButtons[i].IsEnabled=progressReady && !Busy && !finished.Contains(records[i].Id);
                    AutomationProperties.SetName(addButtons[i],records[i].Name+" "+progressText[i].Text+" 记一话");
                }
            }

            public void UpdateProgress(string message)
            {
                if(!OnProgressPage)return;
                status.Text=message; status.ToolTip=message;
                bool pending=Busy;
                progressReady=false;
                RefreshProgressControls();
                if (pending) return;
                int seq=generation;
                pet.GetMenuShowsAsync(delegate(List<MenuShow> rows,bool ok)
                {
                    if (!OnProgressPage || seq!=generation) return;
                    progressReady=ok;
                    if(!ok)status.Text="暂时无法重新读取进度，请返回重试。";
                    else
                    {
                        finished.Clear();
                        for(int i=0;i<records.Count;i++)
                        {
                            string id=records[i].Id;
                            var current=rows.FirstOrDefault(x=>x.Id==id);
                            if(current==null)finished.Add(id);
                            progressText[i].Text=current==null ? "已移出" : current.Progress;
                        }
                    }
                    RefreshProgressControls();
                });
            }
        }
    }
}
