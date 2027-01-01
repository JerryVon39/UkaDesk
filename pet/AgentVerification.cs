using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        sealed class AgentVerdict
        {
            internal string Description, WaitResult, LastHold;
            internal long Confirmed, DisplayedAt;
        }
        readonly Dictionary<string,AgentVerdict> _agentVerdicts=new Dictionary<string,AgentVerdict>();
        readonly CodexWaitEvidence _codexEvidence=new CodexWaitEvidence(CodexWaitEvidence.CurrentHome());
        bool _checkingCodex;
        long _nextVerification;
        int _verifyEpoch;

        static string ReceiptKey(AgentNotice item){return item.Source+"/"+item.Session+"/"+item.Turn;}
        AgentVerdict Verdict(AgentNotice item)
        {
            string key=ReceiptKey(item);
            AgentVerdict value;
            if(!_agentVerdicts.TryGetValue(key,out value))
            {
                if(_agentVerdicts.Count>=128)
                {
                    var active=new HashSet<string>(_agents.Snapshot(AgentNow()).Select(ReceiptKey));
                    foreach(string old in _agentVerdicts.Keys.Where(n=>!active.Contains(n)).ToArray())_agentVerdicts.Remove(old);
                }
                value=new AgentVerdict();
                _agentVerdicts[key]=value;
            }
            return value;
        }

        void DescribeAgent(AgentNotice item,string text)
        {
            var v=Verdict(item);
            if(v.Description==text)return;
            v.Description=text;
            _agentDirty=true;
            _agentListKey=null;
        }

        string AgentOutcome(AgentNotice item)
        {
            var v=Verdict(item);
            string note=v.Description;
            if(String.IsNullOrEmpty(note))
                note=item.State=="started"?"收到开始信号":item.State=="completed"?"正在确认本轮结束":
                     item.State=="request_reported"?"权限请求可能已由系统处理，仅记录":
                     item.State=="checking_input"?"核对提问调用中，未确认前不提示":
                     RequiresHuman(item.State)?"等待满 10 秒再提醒":"已记录";
            if(item.ExpiredBeforePoll)note="恢复运行时结束信号已过期，仅记录";
            if(item.State=="cancelled")note="已取消，不提示";
            if(item.State=="unknown")note="核验过期，不再显示";
            if(item.State=="resumed")
            {
                if(item.AnsweredAsync)return v.DisplayedAt>0?"异步问题已回答 · 等待气泡已撤下":"异步问题已回答，未弹出提醒";
                note="调用已返回，等待已解除";
            }
            if(item.AsyncId!=null && String.IsNullOrEmpty(v.Description))note="任务可继续，问题满 10 秒未答才提醒";
            if(!String.IsNullOrEmpty(v.WaitResult) && !RequiresHuman(item.State) && item.State!="checking_input")
                return v.WaitResult+"  ·  "+note;
            return note;
        }

        void InvalidateAgentCheck(string source)
        {
            ++_verifyEpoch;
            foreach(string key in _agentVerdicts.Keys.Where(k=>source==null||k.StartsWith(source+"/",StringComparison.Ordinal)).ToArray())
                _agentVerdicts.Remove(key);
        }

        static bool IsInputCheck(AgentNotice row)
        {
            return row.Source=="codex" && row.AsyncId==null && (row.State=="checking_input" || row.State=="waiting_input");
        }

        void VerifyAgentInputs(List<AgentNotice> rows,long now)
        {
            if(_checkingCodex || now<_nextVerification || _agentModes["codex"]==3)return;
            var requests=rows.Where(IsInputCheck).ToList();
            if(requests.Count==0)return;
            int epoch=_verifyEpoch;
            _checkingCodex=true;
            _nextVerification=now+1450;
            var dispatcher=Dispatcher;
            Task.Run(delegate
            {
                return requests.Select(row=>_codexEvidence.Inspect(row,now)).ToArray();
            }).ContinueWith(job=>
            {
                if(dispatcher.HasShutdownStarted)return;
                var results=job.Status==TaskStatus.RanToCompletion ? job.Result : null;
                if(job.IsFaulted)Log("agent timing: "+job.Exception.GetBaseException().GetType().Name);
                dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate
                {
                    _checkingCodex=false;
                    if(epoch!=_verifyEpoch || _closing || AgentNow()-now>4000)return;
                    var latest=_agents.SyncRows(AgentNow());
                    for(int i=0;i<requests.Count;i++)
                    {
                        var row=requests[i];
                        var current=latest.FirstOrDefault(x=>IsInputCheck(x) && x.Session==row.Session && x.Turn==row.Turn && x.At==row.At);
                        if(current==null)continue;
                        string state=results==null?"unknown":results[i];
                        _agents.ConfirmWait(row.Source,row.Session,row.Turn,state,now);
                        if(_agents.Snapshot(AgentNow()).Any(x=>x.Session==row.Session && x.Turn==row.Turn && x.AsyncId!=null))continue;
                        var receipt=Verdict(row);
                        if(state=="waiting_input")
                        {
                            receipt.Confirmed=now;
                            if(current.State=="checking_input")DescribeAgent(row,"调用尚未返回，等待满 10 秒再提示");
                        }
                        else if(state=="resumed")
                        {
                            receipt.WaitResult=receipt.DisplayedAt>=row.At?"等待气泡已显示":"提问已返回，未显示等待气泡";
                            DescribeAgent(row,"本次调用已经结束");
                        }
                        else
                        {
                            receipt.Confirmed=0;
                            DescribeAgent(row,"等待尚未核实，仅记录");
                        }
                    }
                    _agentDirty=true;
                }));
            });
        }

        void NoteAgentArrival(AgentSignal msg)
        {
            if(msg.State=="ready")return;
            var row=_agents.Snapshot(AgentNow()).FirstOrDefault(x=>x.Session==msg.Session && x.Turn==msg.Turn && x.Source==msg.Source);
            if(row==null)return;
            if(row.AsyncId==null && row.At==msg.At)
            {
                if(row.State=="checking_input" || RequiresHuman(row.State))
                {
                    var prior=Verdict(row);
                    prior.LastHold=null;
                    prior.WaitResult=null;
                    if(RequiresHuman(row.State))DescribeAgent(row,"等待满 10 秒再提醒");
                }
                if(row.State=="checking_input")
                {
                    _nextVerification=0;
                    Verdict(row).Confirmed=0;
                    DescribeAgent(row,"正在核对提问是否仍待处理");
                }
                if(row.State=="resumed" || row.State=="cancelled")DescribeAgent(row,"等待已解除");
                if(row.State=="completed" || row.State=="failed")
                {
                    Verdict(row).LastHold=null;
                    DescribeAgent(row,"已收到结束信号，正在核对");
                }
            }
        }

        static bool SameCandidate(AgentNotice a,AgentNotice b)
        {
            return SameAgentEvent(a,b) || (IsInputCheck(a) && IsInputCheck(b) &&
                a.Session==b.Session && a.Turn==b.Turn && a.At==b.At);
        }
        static string AtTime(long ms){return DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime.ToString("HH:mm:ss");}
    }
}
