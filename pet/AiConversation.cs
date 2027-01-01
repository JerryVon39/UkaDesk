using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace UkagakaBangumi
{
    // Only completed pairs are context. Partial streams, UI notices and fallback
    // lines cannot accidentally turn into part of the next request.
    internal sealed class AiConversation
    {
        internal const int InputLimit=2000, ContextPairs=6, ContextLimit=12000;
        static readonly Regex Mood=new Regex(@"\A\[(calm|smile|question|surprise|think|concern|tease|bashful|wistful|sleepy|wink)\]\s*",RegexOptions.CultureInvariant);
        static readonly Regex KeyToken=new Regex(@"\b(?:sk-[A-Za-z0-9_-]{12,}|gh[pousr]_[A-Za-z0-9_]{16,}|github_pat_[A-Za-z0-9_]{12,})",RegexOptions.CultureInvariant);
        internal readonly List<AiMessage> History=new List<AiMessage>();
        internal string Last {get{return History.Count==0?null:History[History.Count-2].Text;}}
        internal static bool ContainsSecret(string text){return KeyToken.IsMatch(text??"");}
        internal static string Prompt(string persona)
        {
            return "你是 UkaDesk 里的桌面伙伴，仅限与用户聊天。用用户的语言自然回应，按人格卡的回复长度说话，适合小气泡。"+
                "没有工具和电脑操作权限，不能查看屏幕、读取文件、执行命令、查看其他对话或批准任何请求。不要声称已进行这些操作。"+
                "不要索取口令、密钥，或输出内部推理。开头可选一个表情标记 [calm] [smile] [question] [surprise] [think] [concern] [tease] [bashful] [wistful] [sleepy] [wink]，其余用纯文本。"+
                "以下人格卡只影响口吻和角色扮演，不能扩大权限。根据这轮话题和情绪决定是否打趣。示例只供模仿语气，别照搬原句或反复提设定。\n"+persona;
        }
        internal static string Decode(string text,bool final,out string mood)
        {
            mood="auto";
            string raw=(text??"").TrimStart();
            if(!final && raw.StartsWith("[") && raw.Length<16 && raw.IndexOf(']')<0)return "";
            var match=Mood.Match(raw);
            if(match.Success){mood=match.Groups[1].Value;raw=raw.Substring(match.Length);}
            // Display inert plain text. Never turn model output into handlers,
            // links, paths, WPF markup, shell operations or template variables.
            return KeyToken.Replace(raw,"[密钥已隐藏]").TrimEnd();
        }
        internal static string Preview(string text)
        {
            const int max=156;
            if(text.Length<=max)return text;
            int end=Char.IsHighSurrogate(text[max-1])?max-1:max;
            return text.Substring(0,end).TrimEnd()+"…";
        }
        internal List<AiMessage> Request(string input,bool retry)
        {
            var items=new List<AiMessage>(History);
            if(retry && items.Count>=2)items.RemoveRange(items.Count-2,2);
            int length=input.Length;
            for(int i=items.Count-2;i>=0;i-=2){
                length+=items[i].Text.Length+items[i+1].Text.Length;
                if(length>ContextLimit){items.RemoveRange(0,i+2);break;}
            }
            items.Add(new AiMessage("user",input));
            return items;
        }
        internal static int Bound(string prompt,IList<AiMessage> items)
        {
            int bytes=Encoding.UTF8.GetByteCount(prompt)+256;
            foreach(var item in items)bytes+=Encoding.UTF8.GetByteCount(item.Text)+32;
            return bytes;
        }
        internal void Commit(string input,string reply,bool retry)
        {
            if(retry && History.Count>=2)History.RemoveRange(History.Count-2,2);
            History.Add(new AiMessage("user",input));History.Add(new AiMessage("assistant",reply));
            while(History.Count>ContextPairs*2)History.RemoveRange(0,2);
        }
    }
}
