using System;
using System.Collections.Generic;
using System.Linq;

namespace UkagakaBangumi
{
    // Only the local reader can supply these observations. There is no new
    // wire state and the six trusted hook registrations remain unchanged.
    internal sealed partial class AgentTracker
    {
        // A session has one visible waiting interval. Concurrent questions
        // share it, but each reply must retire its own request ID.
        sealed class Questions
        {
            public readonly Dictionary<string,long> Pending=new Dictionary<string,long>();
            public AgentNotice View;
            public bool Raised;
        }
        readonly Dictionary<string,long> asyncStarts=new Dictionary<string,long>();
        readonly HashSet<string> asyncSeen=new HashSet<string>();
        readonly Queue<string> asyncOrder=new Queue<string>();
        const int MaxOpen=32;
        void Remember(string token)
        {
            if(!asyncSeen.Add(token))return;
            asyncOrder.Enqueue(token);
            if(asyncOrder.Count>1024)asyncSeen.Remove(asyncOrder.Dequeue());
        }

        static AgentNotice Visible(Entry e)
        {
            return e.Questions==null ? e.Notice : e.Questions.View;
        }

        static void CloseQuestions(Entry e,string state,long at)
        {
            if(e.Questions==null)return;
            e.Questions=null;
            var row=e.Notice;
            if(Terminal(row.State))return;
            // A verified blocking question can remain outstanding when an
            // asynchronous one is answered. Its verifier owns that state.
            if((Waiting(row.State) || row.State=="checking_input") && state=="resumed")return;
            row.State=state;
            row.At=Math.Max(row.At,at);
            row.AnsweredAsync=state=="resumed";
            e.Candidate=null;
            e.LastWaitRaised=null;
            e.Raised=false;
        }

        static void PruneQuestions(Entry e,long now)
        {
            var q=e.Questions;
            if(q!=null && now-q.View.At>=3600000)CloseQuestions(e,"unknown",now);
        }

        // Called in append order on the UI thread. All identifiers are opaque
        // hashes supplied by CodexAsyncReader, never user text or client arguments.
        internal bool ObserveQuestion(string kind,string session,string turn,string call,long at,long now)
        {
            if(String.IsNullOrEmpty(session) || at<=0 || at>now+2000)return false;
            string key="codex/"+session;
            Entry e;
            current.TryGetValue(key,out e);
            if(kind=="lost")
            {
                if(e==null || e.Questions==null)return false;
                CloseQuestions(e,"unknown",now);return true;
            }
            if(String.IsNullOrEmpty(turn))return false;
            string group=key+"/"+turn;
            bool same=e!=null && e.Notice.Turn==turn;
            if(kind=="start")
            {
                if(asyncStarts.Count>=128)asyncStarts.Remove(asyncStarts.OrderBy(x=>x.Value).First().Key);
                asyncStarts[group]=at;
                if(e!=null && !same && e.Questions!=null && at>e.Questions.View.At && at>e.LastAt)
                {
                    Retire(key);return true;
                }
                return false;
            }
            if(kind=="end" || kind=="abort")
            {
                Remember(group);
                asyncStarts.Remove(group);
                if(!same || e.Questions==null)return false;
                CloseQuestions(e,kind=="abort"?"cancelled":"unknown",at);
                return true;
            }
            if(String.IsNullOrEmpty(call))return false;
            string token=group+"/"+call;
            if(kind=="reply")
            {
                Remember(token);
                if(!same || e.Questions==null || !e.Questions.Pending.Remove(call))return false;
                var q=e.Questions;
                if(q.Pending.Count==0)CloseQuestions(e,"resumed",at);
                else if(!q.Raised && q.View.AsyncId==call)
                {
                    var next=q.Pending.OrderBy(x=>x.Value).First();
                    q.View.AsyncId=next.Key;
                    q.View.At=next.Value;
                }
                return true;
            }
            if(kind!="ask" || asyncSeen.Contains(group) || asyncSeen.Contains(token) ||
               retired.Contains(group) || now-at>30000)return false;
            Remember(token);
            if(!same)
            {
                if(e!=null && at<=Math.Max(e.LastAt,Visible(e).At))return false;
                long start;
                bool began=asyncStarts.TryGetValue(group,out start) && start<=at;
                Push(new AgentSignal { Source="codex", State="started", Session=session, Turn=turn, At=began?start:at });
                if(!current.TryGetValue(key,out e) || e.Notice.Turn!=turn)return false;
                if(!began)e.Notice.StartedAt=0;
            }
            if(Terminal(e.Notice.State))return false;
            if(e.Questions==null)
            {
                if(!Waiting(e.Notice.State))e.HandledWait=false;
                var copy=e.Notice.Copy();
                copy.At=at;
                copy.State="waiting_input";
                copy.AsyncId=call;
                copy.AnsweredAsync=false;
                e.Questions=new Questions {View=copy,Raised=e.HandledWait};
            }
            if(e.Questions.Pending.Count>=MaxOpen)
            {
                CloseQuestions(e,"unknown",now);Remember(group);return true;
            }
            e.Questions.Pending[call]=at;
            return true;
        }

        // An already delivered or intentionally suppressed wait must not fire
        // again when the other evidence source becomes the only one left.
        internal void MarkWaitHandled(AgentNotice shown)
        {
            Entry e;
            if(shown.Source!="codex" || !Waiting(shown.State) ||
                !current.TryGetValue("codex/"+shown.Session,out e) || e.Notice.Turn!=shown.Turn)return;
            e.HandledWait=true;
            if(e.Questions!=null)e.Questions.Raised=true;
            if(Waiting(e.Notice.State) || e.Notice.State=="checking_input")
            { e.Raised=true; e.LastWaitRaised="waiting_input"; }
        }

        internal List<AgentNotice> SyncRows(long now)
        {
            foreach(var entry in current.Values)ExpireWait(entry,now);
            return current.Values.Select(e=>e.Notice.Copy()).ToList();
        }
        internal void ClearQuestions(long now)
        {
            foreach(var e in current.Values)CloseQuestions(e,"unknown",now);
            asyncStarts.Clear();asyncSeen.Clear();asyncOrder.Clear();
        }
    }
}
