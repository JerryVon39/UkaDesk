using System;
using System.Linq;
using System.Windows;
using System.Windows.Interop;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        bool _presentingAgent, _agentLineVisible, _agentRaised, _agentPreview;
        AgentNotice[] _agentOnScreen = new AgentNotice[0];
        long _agentLiftUntil;
        int _agentPhraseIndex;
        int _agentPresented;
        string _agentLastKind;

        static string AgentWords(string tone, bool theater, string app, string state, int index)
        {
            bool question=state=="waiting_input", approval=state=="waiting_approval";
            if(state=="async_question")
            {
                if(theater)return "邻座，"+app+" 留了个问题。等你有空，回去看看吧。";
                if(tone=="bright")return "叮咚！"+app+" 给你留了个问题，有空回一下呀～";
                if(tone=="quiet")return app+" 留了个问题。……得空回它一句吧。";
                return app+" 有个问题等你回答，任务仍可继续。";
            }
            bool error=state=="failed", trial=state=="preview";
            if(theater)
            {
                if(trial)return "邻座，试音听得清吗？有回信时，我就在这里轻轻叫你。";
                if(approval)return "邻座，"+app+" 等你确认权限。等你点头，这一场才能继续。";
                if(question)return "邻座，"+app+" 有个问题等你回答。我先替你留着座。";
                if(error)return "邻座，"+app+" 这次没能顺利收尾。回去看一眼吧。";
                return index%2==0 ? "邻座，"+app+" 回信了。趁下一场还没开始，要去看看吗？" :
                    app+" 的回复到了，邻座。过道的灯还亮着，慢慢看。";
            }
            if(tone=="bright")
            {
                if(trial)return "试音，试音～右下角的小放送台接通啦！有消息就这样告诉你哦☆";
                if(approval)return "权限确认的信号来啦！"+app+" 正在等你，核对清楚再选哦。";
                if(question)return "叮咚！"+app+" 有个问题等你回答，轮到你发信号啦～";
                if(error)return "咦，"+app+" 这次没能顺利收尾。一起去看看哪里卡住了吧。";
                return index%2==0 ? "天线接到回信啦！"+app+" 的回复到了，快去看看吧☆" :
                    "插播一条好消息～"+app+" 回信啦！";
            }
            if(tone=="quiet")
            {
                if(trial)return "……听得见吧。以后有回信，我就这样叫你。";
                if(approval)return app+" 在等你确认权限。……看清楚再决定。";
                if(question)return app+" 有个问题等你回答。……这次得你来。";
                if(error)return app+" 这次没能顺利收尾。……去看一眼吧。";
                return index%2==0 ? app+" 回信了。……我替你留意着呢。" :
                    app+" 的回复到了。……顺便告诉你一声。";
            }
            if(trial)return "消息来了，我会在这里告诉你。";
            if(approval)return app+" 正在等你确认权限，请到原应用核对。";
            if(question)return app+" 有个问题等你回答。";
            if(error)return app+" 这次没能顺利结束，去看看原因吧。";
            return app+" 已经回复了，现在可以查看。";
        }

        string AgentPhrase(AgentNotice item,int count,int waiting)
        {
            bool theater=_who==OriginalId;
            string tone=Book==null ? "" : Book.tone;
            if(count<=1)
                return AgentWords(tone,theater,item==null?"":AgentName(item.Source),item==null?"preview":item.AsyncId!=null?"async_question":item.State,_agentPhraseIndex++);
            string lead=theater?"邻座，":tone=="bright"?"插播一下～":tone=="quiet"?"……":"";
            return lead+"刚收到 "+count+" 条消息。"+(waiting>0 ? "其中 "+waiting+" 条在等你处理。" : "要一起看看吗？");
        }

        bool AgentBubbleFree()
        {
            return IsVisible && !_userHidden && !_autoHidden && WindowState!=WindowState.Minimized &&
                !_closing && !_dragging && !IsHeld && !BubbleReading && _seq==null &&
                !CompanionReading && _speechPrompt==null && !DeskMenuOpen && !PanelOpen;
        }

        // Use the existing character HWND. Neither SetForegroundWindow nor
        // Activate is appropriate here, including when the pet lives at the back.
        void RaiseForAgent()
        {
            if (_layer=="top"){ReassertFullscreenTop();return;}
            IntPtr hwnd=new WindowInteropHelper(this).Handle;
            if (hwnd==IntPtr.Zero)return;
            _agentRaised=SetWindowPos(hwnd,HWND_TOPMOST,0,0,0,0,SWP_NOSIZE|SWP_NOMOVE|SWP_NOACTIVATE);
            _agentLiftUntil=AgentNow()+15000;
        }

        void ReleaseAgentLayer()
        {
            if(!_agentRaised)return;
            _agentRaised=false;
            IntPtr hwnd=new WindowInteropHelper(this).Handle;
            if(hwnd==IntPtr.Zero || _closing || _layer=="top")return;
            SetWindowPos(hwnd,HWND_NOTOPMOST,0,0,0,0,SWP_NOSIZE|SWP_NOMOVE|SWP_NOACTIVATE);
            if (_recallLayerTimer==null || !_recallLayerTimer.IsEnabled)ApplyLayer();
        }

        void EndAgentLine()
        {
            _agentLineVisible=false;_agentPreview=false;
            _agentOnScreen=new AgentNotice[0];
            ReleaseAgentLayer();
        }

        void RetireAgentLine()
        {
            if(!_agentLineVisible)return;
            if(BubbleReading && _bubbleIsReminder && !IsHeld)DismissBubble();
            else EndAgentLine();
        }

        bool ShowAgentLine(AgentNotice[] items)
        {
            if(!AgentBubbleFree())return false;
            var item=items.FirstOrDefault();
            bool preview=item==null;
            string message=AgentPhrase(item,items.Length,items.Count(n=>RequiresHuman(n.State)));
            bool ask=item!=null && RequiresHuman(item.State);
            var line=new Line(message,ask?2:0).Styled(ask?"curious":
                item!=null && item.State=="failed"?"think":Book!=null && Book.tone=="bright"?"smile":"calm",false);
            _agentLineVisible=true;_agentPreview=preview;_agentOnScreen=items;
            _presentingAgent=true;
            try
            {
                if(preview)SayChoices(line,SpeakerName,new Choice("听到了",null));
                else if(items.Length==1)
                    SayChoices(line,SpeakerName,
                        new Choice("回到应用",delegate { if(!ActivateAgentApp(item.Source))OpenAgentCenter(); }),
                        new Choice("查看动态",OpenAgentCenter),new Choice("知道了",null));
                else SayChoices(line,SpeakerName,new Choice("查看动态",OpenAgentCenter),new Choice("知道了",null));
                RaiseForAgent();
                _agentPresented++;
                _agentLastKind=preview?"preview":item.State;
                _agentDelivery="已通过 "+SpeakerName+" 的聊天气泡提醒。";
                return true;
            }
            catch {EndAgentLine();throw;}
            finally {_presentingAgent=false;}
        }
    }
}
