using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        Window _agentCenter;
        StackPanel _agentList;
        TextBlock _agentHealth, _agentSummary, _agentFeedback;
        readonly Dictionary<string,TextBlock> _sourceState = new Dictionary<string,TextBlock>();
        string _agentListKey;
        long _nextAgentPaint;

        static string AgentStatusLabel(AgentNotice notice)
        {
            if(notice.AsyncId!=null)return "异步提问待答";
            if(notice.AnsweredAsync)return "异步问题已答";
            switch (notice.State)
            {
                case "started": return "已开始";
                case "resumed": return "已继续";
                case "request_reported": return "曾请求权限 · 可能已自动处理";
                case "waiting_approval": return "等待确认权限";
                case "checking_input": return "提问待核验";
                case "waiting_input": return "等待你处理";
                case "completed": return "本轮已回复";
                case "failed": return "本轮出错";
                case "cancelled": return "本轮已取消";
                default: return "状态未知";
            }
        }

        string AgentLinkStatus(string id,long now)
        {
            if(_agentModes[id]==3)return "已停用";
            long at;
            if(!_agentLastSeen.TryGetValue(id,out at))return id=="codex"?"等待事件 · 首次需审阅 Hooks":"等待桌面插件连接";
            if(id=="dsh" && now-at<100000)return "已收到连接信号";
            return "最近信号 "+DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime.ToString("HH:mm:ss");
        }

        void BindAgentPanel(Window win,Panel root)
        {
            BindPreferenceBrushes(root);
            root.SetResourceReference(Panel.BackgroundProperty,"UkaCanvas");
            if(!win.AllowsTransparency)win.SetResourceReference(Control.BackgroundProperty,"UkaCanvas");
            SetPreferencePalette(win,new MenuPalette(this,false,true));
        }

        void OpenAgentCenter()
        {
            if(_agentCenter!=null){ BringUtilityForward(_agentCenter);return; }
            StackPanel list;
            var win=_agentCenter=UtilityWindow("UkaDesk · Agent 动态",out list);
            AutomationProperties.SetAutomationId(win,"agent-center");
            win.Width=600; win.MinWidth=500;
            win.Height=Math.Min(660,win.MaxHeight);win.MinHeight=Math.Min(410,win.MaxHeight);
            win.SizeToContent=SizeToContent.Manual;
            var scroller=(ScrollViewer)win.Content;
            _agentList=list;
            list.Margin=new Thickness(16,5,16,12);
            win.Content=null;
            var root=new DockPanel();win.Content=root;
            var fixedArea=new StackPanel {Margin=new Thickness(16,14,16,0)};
            var heading=new DockPanel();
            _agentHealth=ScheduleText("",12,ToolsAccent,true);
            _agentHealth.VerticalAlignment=VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(_agentHealth,"agent-health");
            DockPanel.SetDock(_agentHealth,Dock.Right);
            var setup=UtilityButton(heading,"接入管理","agent-setup-open",OpenAgentSetup);
            setup.Margin=new Thickness(12,0,0,0);
            DockPanel.SetDock(setup,Dock.Right);
            heading.Children.Add(_agentHealth);
            heading.Children.Add(ScheduleText("Agent 动态",20,ScheduleInk,true));
            fixedArea.Children.Add(heading);
            var hint=ScheduleNote("等待满 10 秒再提醒。结束提示可暂缓 10 分钟，手动隐藏立绘时仅记录。");
            fixedArea.Children.Add(hint);
            var sources=new StackPanel();
            foreach(var name in new[]{"codex","dsh"})
            {
                string id=name;
                var line=new DockPanel{ Margin=new Thickness(0,4,0,6) };
                var mode=AppearanceOptions(AgentName(id)+"提醒方式","agent-mode-"+id,AgentOptions,_agentModes[id]);
                mode.Width=137;mode.Margin=new Thickness(6,0,0,0);mode.VerticalAlignment=VerticalAlignment.Center;
                DockPanel.SetDock(mode,Dock.Right);
                line.Children.Add(mode);
                var info=new StackPanel();
                info.Children.Add(ScheduleText(AgentName(id),14,ScheduleInk,true));
                var state=ScheduleText("",12,ToolsDim);
                state.Margin=new Thickness(0,3,0,0);
                _sourceState[id]=state;
                AutomationProperties.SetAutomationId(state,"agent-signal-"+id);
                info.Children.Add(state);line.Children.Add(info);
                sources.Children.Add(line);
                bool reverting=false;
                mode.SelectionChanged+=delegate
                {
                    if(reverting || mode.SelectedIndex<0)return;
                    int old=_agentModes[id];
                    _agentModes[id]=mode.SelectedIndex;
                    if(!SaveState())
                    {
                        _agentModes[id]=old;reverting=true;mode.SelectedIndex=old;reverting=false;
                        _agentFeedback.Text="设置未能保存，已恢复原选项。";return;
                    }
                    if(_agentModes[id]>=2)RemoveAgentPrompts(id);
                    if(_agentModes[id]==3){_agents.Clear(id);_agentLastSeen.Remove(id);InvalidateAgentCheck(id);}
                    if(_agentModes.Values.All(x=>x==3))StopAgentPipe();else StartAgentPipe();
                    if(id=="codex")EnsureAsyncReader();
                    _agentFeedback.Text="已保存。停用后不再接收此来源的动态。";
                    ForceAgentRefresh();
                };
            }
            var longOnly=new CheckBox{IsChecked=_agentLongOnly,Content="不足 1 分钟的正常结束只记入列表",Margin=new Thickness(0,6,0,5)};
            longOnly.SetResourceReference(Control.ForegroundProperty,"UkaText");
            AutomationProperties.SetAutomationId(longOnly,"agent-long-only");
            longOnly.Click+=delegate
            {
                bool old=_agentLongOnly;_agentLongOnly=longOnly.IsChecked==true;
                if(!SaveState()){_agentLongOnly=old;longOnly.IsChecked=old;_agentFeedback.Text="设置未能保存。";}
                else _agentFeedback.Text="已保存。等待处理和错误提示不受短任务限制。";
            };
            sources.Children.Add(longOnly);
            var asyncQuestions=new CheckBox{IsChecked=_asyncQuestionsEnabled,Content="提醒 Codex 异步提问（核对本机会话新增记录）",Margin=new Thickness(0,1,0,5)};
            asyncQuestions.SetResourceReference(Control.ForegroundProperty,"UkaText");
            AutomationProperties.SetAutomationId(asyncQuestions,"agent-codex-async");
            asyncQuestions.ToolTip="只匹配新增问题和答复的标识，不保存问答正文。停用 Codex 时停止监听。";
            asyncQuestions.Click+=delegate
            {
                bool was=_asyncQuestionsEnabled;
                _asyncQuestionsEnabled=asyncQuestions.IsChecked==true;
                if(!SaveState()){_asyncQuestionsEnabled=was;asyncQuestions.IsChecked=was;_agentFeedback.Text="设置未能保存，已恢复原选项。";return;}
                EnsureAsyncReader();
                _agentFeedback.Text=!_asyncQuestionsEnabled?"异步提问监听已关闭。同步提问继续按原设置处理。":
                    _agentModes["codex"]==3?"偏好已保存。启用 Codex 后生效。":"已启用异步提问提醒，从现在开始核对新问题。";
                ForceAgentRefresh();
            };
            sources.Children.Add(asyncQuestions);
            fixedArea.Children.Add(ToolCard(sources,12));
            var buttons=new WrapPanel{ Margin=new Thickness(0,10,0,0) };
            UtilityButton(buttons,"试说一句","agent-test",delegate
            {
                _agentFeedback.Text=ShowAgentLine(new AgentNotice[0]) ? "这是角色试说，不会改变任务或手账。" :
                    !IsVisible ? "立绘已隐藏。请先从托盘显示伙伴再试说。" : "请等当前对话结束，或先收起气泡。";
            });
            var diagnose=UtilityButton(buttons,"检查 Hooks","agent-diagnose",delegate{});
            diagnose.Click+=async delegate
            {
                if(!diagnose.IsEnabled)return;
                diagnose.IsEnabled=false;
                _agentFeedback.Text="正在核对 Codex 钩子…";
                try
                {
                    string result=await AgentHookCheck.DiagnoseAsync();
                    if(win==_agentCenter)_agentFeedback.Text=result;
                }
                catch { if(win==_agentCenter)_agentFeedback.Text="诊断暂不可用，请从 Codex /hooks 查看。"; }
                finally {diagnose.IsEnabled=true;}
            };
            UtilityButton(buttons,"接入说明","agent-help",()=>AgentGuide());
            UtilityButton(buttons,"清空记录","agent-clear",delegate
            {
                foreach (var key in new[]{"codex","dsh"})_agents.Clear(key);
                InvalidateAgentCheck(null);RemoveAgentPrompts(null);
                StopAsyncReader();EnsureAsyncReader();
                _agentFeedback.Text="本次运行记录已清空，仍在等待的任务可能重新出现。";
                ForceAgentRefresh();
            });
            UtilityButton(buttons,"重新监听","agent-retry",delegate
            {
                StopAgentPipe();StartAgentPipe();
                _agentFeedback.Text=_agentPipe!=null && _agentPipe.Listening?"本机接收已就绪。":"请检查来源设置及是否运行了另一份 UkaDesk。";
                ForceAgentRefresh();
            });
            fixedArea.Children.Add(buttons);
            _agentFeedback=ScheduleNote("首次使用请点「接入管理」。动态仅在本机显示，不保存问答正文。");
            AutomationProperties.SetAutomationId(_agentFeedback,"agent-feedback");
            fixedArea.Children.Add(_agentFeedback);
            _agentSummary=ScheduleText("最近活动",14,ToolsAccent,true);
            _agentSummary.Margin=new Thickness(1,4,0,7);
            fixedArea.Children.Add(_agentSummary);
            DockPanel.SetDock(fixedArea,Dock.Top);
            root.Children.Add(fixedArea);root.Children.Add(scroller);
            BindAgentPanel(win,root);
            setup.SetResourceReference(Control.ForegroundProperty,"UkaFocus");
            setup.SetResourceReference(Control.BackgroundProperty,"UkaSelected");
            setup.FontWeight=FontWeights.SemiBold;
            win.Closed+=delegate
            {
                _agentCenter=null;_agentList=null;_sourceState.Clear();_agentListKey=null;
                _agentHealth=null;_agentFeedback=null;_agentSummary=null;
            };
            win.Activated+=delegate
            {
                SetPreferencePalette(win,new MenuPalette(this,false,true));
                ForceAgentRefresh();
            };
            ForceAgentRefresh();
            win.Show();
        }

        void AgentGuide()
        {
            _agentFeedback.Text="点「接入管理」配置客户端。Codex 同步提问需先审阅 Hooks，异步问题可独立监听。dsh 需重启后连接。";
        }

        void RemoveAgentPrompts(string id)
        {
            _pendingAgentAlerts.RemoveAll(x=>id==null||x.Source==id);
            if(_agentLineVisible && (id==null || _agentOnScreen.Any(n=>n.Source==id)))RetireAgentLine();
        }

        void ForceAgentRefresh()
        {
            if(_agentCenter==null)return;
            long now=AgentNow();
            _agentDirty=true; RefreshAgentCenter(now,_agents.Snapshot(now));
        }

        void RefreshAgentCenter(long now,List<AgentNotice> rows)
        {
            if(_agentCenter==null || (!_agentDirty && _nextAgentPaint>now))return;
            _agentDirty=false;_nextAgentPaint=now+2000;
            _agentHealth.Text=_agentModes.Values.All(n=>n==3)?"已停用":
                _agentPipe!=null&&_agentPipe.Listening?"本机接收已就绪":"接收不可用";
            foreach(var pair in _sourceState)pair.Value.Text=AgentLinkStatus(pair.Key,now);
            int waiting=rows.Count(n=>RequiresHuman(n.State));
            _agentSummary.Text="最近活动  ·  "+rows.Count+" 个会话"+(waiting>0?"    "+waiting+" 个待处理":"");
            _agentSummary.ToolTip=_agentDelivery;
            string key=String.Join("|",rows.Select(n=>n.Source+"/"+n.Session+"/"+n.State+"/"+n.At+"/"+n.AsyncId+"/"+n.AnsweredAsync+"/"+n.ExpiredBeforePoll));
            if(_agentListKey==key)return;
            _agentListKey=key;
            _agentList.Children.Clear();
            if(rows.Count==0)
            {
                var empty=new StackPanel();
                empty.Children.Add(ScheduleText("等待第一条动态",15,ScheduleInk,true));
                var text=ScheduleNote("按平时的方式使用 Codex 或 dsh。接入后，这里会显示每个会话的最新状态。");
                empty.Children.Add(text);
                _agentList.Children.Add(ToolCard(empty));
            }
            foreach(var row in rows.OrderByDescending(n=>RequiresHuman(n.State)))
            {
                var line=new DockPanel();
                string app=row.Source;
                var open=UtilityButton(line,"回到应用","agent-open-"+_agentList.Children.Count,delegate
                {
                    if(!ActivateAgentApp(app))_agentFeedback.Text="没找到可切换的窗口，请从原应用或终端查看。";
                });
                DockPanel.SetDock(open,Dock.Right);open.Margin=new Thickness(7,0,0,0);open.VerticalAlignment=VerticalAlignment.Center;
                var info=new StackPanel();
                var title=ScheduleText(AgentName(app)+"  ·  "+AgentStatusLabel(row),13,RequiresHuman(row.State)?ToolsAccent:ScheduleInk,true);
                title.TextWrapping=TextWrapping.Wrap;
                info.Children.Add(title);
                var time=DateTimeOffset.FromUnixTimeMilliseconds(row.At).LocalDateTime;
                string label=time.ToString(time.Date==DateTime.Today?"HH:mm:ss":"MM-dd HH:mm");
                if(row.StartedAt>0 && (row.State=="completed" || row.State=="failed" || row.State=="cancelled"))
                    label+="  ·  用时 "+Math.Max(1,(row.At-row.StartedAt)/1000)+" 秒";
                var detail=ScheduleText(label+"  ·  会话 "+row.Session.Substring(0,5).ToUpperInvariant(),12,ToolsDim);
                detail.Margin=new Thickness(0,5,0,0);
                info.Children.Add(detail);
                var outcome=ScheduleText(AgentOutcome(row),12,ToolsAccent);
                outcome.TextWrapping=TextWrapping.Wrap;
                outcome.Margin=new Thickness(0,4,0,0);
                AutomationProperties.SetAutomationId(outcome,"agent-outcome-"+_agentList.Children.Count);
                info.Children.Add(outcome);
                line.Children.Add(info);
                var card=ToolCard(line,11);card.Margin=new Thickness(0,0,0,7);
                _agentList.Children.Add(card);
            }
            BindPreferenceBrushes(_agentList);
        }

    }
}
