using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace UkagakaBangumi
{
    // Owned by one companion on its UI thread. The caller clears this on
    // role, provider or permissions changes. No screen or dialogue data here.
    internal sealed class AiQuipMemory
    {
        sealed class Topic
        {
            internal readonly string Code, Name;
            internal readonly int Family;
            internal Topic(string code,string name,int family)
            {
                Code=code;Name=name;Family=family;
            }
        }

        // All task hints and labels are derived from this finite vocabulary,
        // never from the model's spelling, screen text or the process name.
        static readonly Topic[] Topics={
            new Topic("code","编写代码",1),new Topic("debug","排错",1),
            new Topic("test","测试",1),new Topic("pass","测试通过",1),
            new Topic("pick","选片",2),new Topic("watch","观看",2),
            new Topic("card","选牌",3),new Topic("route","规划路线",3),new Topic("play","游戏对局",3),
            new Topic("forum","读帖",4),new Topic("reply","讨论回帖",4),
            new Topic("read","查资料",5),new Topic("compare","比较方案",5),
            new Topic("write","写作",6),new Topic("edit","改稿",6),
            new Topic("draw","绘图",7),new Topic("design","设计",7)
        };
        static readonly string[] Categories={"编程开发","视频播放","游戏","音乐播放","网页浏览","文字编辑","其他应用"};
        static readonly string[] Angles={"成本","返工","拖延","反问","比喻"};

        internal static string Instructions
        {
            get{
                var b=new StringBuilder("仅按本图判定任务，不沿用旧猜测。能判断时在短评前单列一个任务标签，如 [task:debug]。冒号后只填英文代码，限");
                foreach(var t in Topics)b.Append(t.Code).Append('=').Append(t.Name).Append('、');
                b.Length--;
                return b.Append("。通过须有明确证据。无把握或沉默时省略标签。").ToString();
            }
        }
        static Topic Find(string code)
        {
            foreach(var t in Topics)if(t.Code==code)return t;
            return null;
        }
        internal static string Label(string tag)
        {
            var t=Find(tag);return t==null?"":t.Name;
        }

        // Strip just one exact metadata line before the normal two-candidate
        // parser. Malformed or duplicated metadata must not reach the bubble.
        internal static string Extract(string raw,out string tag)
        {
            tag="";
            if(String.IsNullOrWhiteSpace(raw) || raw.Length>688)return "";
            int index=raw.IndexOf("[task",StringComparison.OrdinalIgnoreCase);
            if(index<0)return raw;
            string s=raw.TrimStart();
            if(!s.StartsWith("[task:",StringComparison.Ordinal))return "";
            int breakAt=s.IndexOf('\n');
            if(breakAt<7 || breakAt>24)return "";
            var field=s.Substring(0,breakAt).TrimEnd(' ','\t','\r');
            if(!field.EndsWith("]",StringComparison.Ordinal))return "";
            var topic=Find(field.Substring(6,field.Length-7));
            var rest=s.Substring(breakAt+1).Trim();
            if(topic==null || rest.Length==0 || rest.Length>650 ||
               rest.IndexOf("[task",StringComparison.OrdinalIgnoreCase)>=0)return "";
            if(rest.IndexOf("[SKIP]",StringComparison.OrdinalIgnoreCase)<0)tag=topic.Code;
            return rest;
        }

        const int Capacity=3, LifetimeMinutes=20, CooldownSeconds=15;
        sealed class Entry
        {
            internal uint Pid;
            internal ulong Application;
            internal int Category, Angle, Motif;
            internal Topic Previous, Latest;
            internal DateTime Seen, PriorSeen, Prompted;
        }
        readonly List<Entry> entries=new List<Entry>(Capacity);
        DateTime lastClock;
        internal int Count { get {return entries.Count;} }
        internal void Clear(){entries.Clear();lastClock=default(DateTime);}
        internal void Expire(DateTime now)
        {
            if(now<lastClock)Clear();
            lastClock=now;
            for(int i=entries.Count-1;i>=0;i--){
                var e=entries[i];
                if((now-e.Seen).TotalMinutes>=LifetimeMinutes)entries.RemoveAt(i);
                else if(e.Previous!=null && (now-e.PriorSeen).TotalMinutes>=LifetimeMinutes)e.Previous=null;
            }
        }
        static bool AppKey(string exe,out ulong key)
        {
            key=0;
            if(String.IsNullOrWhiteSpace(exe)||exe.Length>132)return false;
            string name=exe.Trim().ToLowerInvariant();
            if(name.EndsWith(".exe",StringComparison.Ordinal))name=name.Substring(0,name.Length-4);
            if(name.Length==0 || name.Length>128 || name.EndsWith(".",StringComparison.Ordinal))return false;
            foreach(char c in name)
                if(!Char.IsLetterOrDigit(c) && " _-.+()（）".IndexOf(c)<0)return false;
            using(var sha=SHA256.Create())
                key=BitConverter.ToUInt64(sha.ComputeHash(Encoding.UTF8.GetBytes(name)),0);
            return true;
        }
        // Derive a broad motif from the *shown* quip, never a fragment
        // from an earlier screenshot, a title or user text.
        static readonly string[] Motifs={"形式与实效","效率与负担","进度与验收","承诺与执行","规则与例外","选择与代价","人气与口碑","过程与结果"};
        static int Motif(string line)
        {
            if(Has(line,"排版","格式","规范","字号","字母","大小写","标点","措辞","对齐","字体","拼写","文案","字眼"))return 0;
            if(Has(line,"效率","省时","省事","自动化","加班","减负","工时","省下"))return 1;
            if(Has(line,"验收","交付","测试","上线","排期","延期","交差","检查"))return 2;
            if(Has(line,"承诺","保证","兑现","计划","落实"))return 3;
            if(Has(line,"规定","例外","制度","规则","标准"))return 4;
            if(Has(line,"选牌","路线","选择","代价","取舍","成本","账单"))return 5;
            if(Has(line,"评分","口碑","人气","热门","冷门"))return 6;
            if(Has(line,"结果","过程","结局","收尾","终点","起点"))return 7;
            return -1;
        }
        static bool Has(string value,params string[] candidates)
        {
            foreach(string c in candidates)if(value.Contains(c))return true;
            return false;
        }
        static int Angle(string text)
        {
            if(text.Contains("成本")||text.Contains("工资")||text.Contains("代价")||text.Contains("账单")||text.Contains("经费"))return 0;
            if(text.Contains("返工")||text.Contains("重来")||text.Contains("重做")||text.Contains("重写"))return 1;
            if(text.Contains("拖延")||text.Contains("明天")||text.Contains("下次再"))return 2;
            if(text.Contains("？")||text.Contains("?"))return 3;
            if(text.Contains("像")||text.Contains("仿佛"))return 4;
            return -1;
        }

        // Retain at most one thread per PID, using the category and app key
        // to guard against process reuse or a changed local classification.
        Entry Lookup(uint pid,ulong key,int category)
        {
            for(int i=0;i<entries.Count;i++){
                var e=entries[i];
                if(e.Pid!=pid)continue;
                if(e.Application==key && e.Category==category)return e;
                entries.RemoveAt(i);break;
            }
            return null;
        }
        internal string Hint(string exe,uint pid,string category,DateTime now)
        {
            Expire(now);
            int kind=Array.IndexOf(Categories,category);
            ulong key;
            if(pid==0 || kind<0 || !AppKey(exe,out key))return "";
            Entry e=Lookup(pid,key,kind);
            if(e==null || (now-e.Seen).TotalSeconds<CooldownSeconds ||
               (now-e.Prompted).TotalSeconds<CooldownSeconds)return "";
            e.Prompted=now;
            var b=new StringBuilder("上次话题可能是");
            if(e.Previous==e.Latest)b.Append("持续").Append(e.Latest.Name);
            else{
                if(e.Previous!=null)b.Append(e.Previous.Name).Append("转到");
                b.Append(e.Latest.Name);
            }
            if(e.Motif>=0)b.Append("（上个笑点：").Append(Motifs[e.Motif]).Append("）");
            b.Append("，只是假设。本图相关时先接梗说变化，再给独立短评。无关就换话题，不编造进度。");
            if(e.Angle>=0)b.Append("换个角度，避开").Append(Angles[e.Angle]).Append("。");
            return b.ToString();
        }

        // Called only after display. A new, unrelated or unclassified activity
        // breaks the chain; a skipped or delayed generation cannot prolong it.
        internal void Remember(string exe,uint pid,string category,string tag,string displayedLine,DateTime now)
        {
            Expire(now);
            int kind=Array.IndexOf(Categories,category);
            ulong key;
            if(pid==0 || kind<0 || !AppKey(exe,out key))return;
            var entry=Lookup(pid,key,kind);
            var topic=Find(tag);
            if(entry!=null)entries.Remove(entry);
            if(topic==null || String.IsNullOrWhiteSpace(displayedLine) || displayedLine.Length>320)return;
            if(entry==null)entry=new Entry{Pid=pid,Application=key,Category=kind};
            entry.PriorSeen=entry.Seen;
            entry.Previous=entry.Latest!=null && entry.Latest.Family==topic.Family?entry.Latest:null;
            entry.Latest=topic;
            entry.Angle=Angle(displayedLine);entry.Motif=Motif(displayedLine);
            entry.Seen=now;
            if(entries.Count==Capacity)entries.RemoveAt(0);
            entries.Add(entry);
        }
    }
}
