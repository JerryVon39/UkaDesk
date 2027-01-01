using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        CodexAsyncReader _asyncReader;
        bool _readingQuestions, _settlingQuestions;
        long _asyncNext, _asyncScanned;
        void EnsureAsyncReader()
        {
            if(_selfTest || _closing || !_asyncQuestionsEnabled || _agentModes["codex"]==3 || _agentPipe==null)
            {
                if(_asyncReader!=null)StopAsyncReader();
                return;
            }
            if(_asyncReader!=null)return;
            string home=CodexWaitEvidence.CurrentHome();
            if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("QA_OUT")))
            {
                string root=Environment.GetEnvironmentVariable("CODEX_PROJECT_TEMP");
                if(String.IsNullOrWhiteSpace(root) || !Path.GetFullPath(home).StartsWith(
                    Path.Combine(root,"tmp")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return;
            }
            _asyncReader=new CodexAsyncReader(home,AgentNow());
            _asyncNext=0;
        }

        void StopAsyncReader()
        {
            var old=_asyncReader; _asyncReader=null;
            _readingQuestions=false;_asyncScanned=0;
            if(old!=null)old.Dispose();
            _agents.ClearQuestions(AgentNow());
            _pendingAgentAlerts.RemoveAll(n=>n.AsyncId!=null);
            if(_agentLineVisible && _agentOnScreen.Any(n=>n.AsyncId!=null))RetireAgentLine();
            _agentDirty=true;
        }

        bool AsyncFresh(AgentNotice n,long now)
        {
            // The check that releases the ten-second gate must include all
            // replies already written at that point, including fast answers.
            return _asyncReader!=null && _asyncScanned-n.At>=10000 && now-_asyncScanned<2700;
        }

        void PollAsyncReader(long now)
        {
            var reader=_asyncReader;
            if(reader==null || _readingQuestions || now<_asyncNext)return;
            _readingQuestions=true;
            _asyncNext=now+700;
            var dispatcher=Dispatcher;
            Task.Run(()=>reader.Drain(now)).ContinueWith(job=>
            {
                if(job.IsFaulted)Log("question reader: "+job.Exception.GetBaseException().GetType().Name);
                if(dispatcher.HasShutdownStarted)return;
                dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>
                {
                    if(reader!=_asyncReader || _closing)return;
                    _readingQuestions=false;
                    if(job.Status!=TaskStatus.RanToCompletion)
                    {
                        _asyncScanned=0;
                        _agents.ClearQuestions(AgentNow());
                        _agentDirty=true;
                        return;
                    }
                    _asyncScanned=now;
                    bool changed=false;
                    foreach(var ev in job.Result)
                    {
                        if(!_agents.ObserveQuestion(ev.Kind,ev.Session,ev.Turn,ev.Call,ev.At,now))continue;
                        changed=true;
                        _agentLastSeen["codex"]=now;
                        var row=_agents.Snapshot(AgentNow()).FirstOrDefault(x=>x.Source=="codex" && x.Session==ev.Session);
                        if(row==null)continue;
                        var verdict=Verdict(row);
                        if(row.AsyncId!=null && ev.Kind=="ask" && ev.Call==row.AsyncId)
                        {
                            verdict.DisplayedAt=0;
                            verdict.WaitResult=null;
                            verdict.LastHold=null;
                            DescribeAgent(row,"任务可继续，问题满 10 秒未答才提醒");
                        }
                        else if(row.AnsweredAsync)
                        {
                            if(String.IsNullOrEmpty(verdict.WaitResult))verdict.WaitResult="异步问题已回答";
                            DescribeAgent(row,"异步提问已解除");
                        }
                    }
                    if(changed){_agentDirty=true;_agentListKey=null;}
                    // Settle the new evidence before stale pending notices can
                    // be released or a now-answered line can linger on screen.
                    if(changed || _pendingAgentAlerts.Any(n=>n.AsyncId!=null && AsyncFresh(n,AgentNow())))
                    {
                        _asyncNext=AgentNow()+500;
                        _settlingQuestions=true;
                        try{AgentTick();}catch(Exception ex){Log("question refresh: "+ex.GetType().Name);}
                        finally{_settlingQuestions=false;}
                    }
                }));
            });
        }
    }
}
