using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Text.RegularExpressions;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // Fallback vocabulary also supports static skins and legacy dialogue.
        // The final number is a mild bias of the authored mouth form while talking.
        internal sealed class Delivery
        {
            public readonly string Key, Name, Clip;
            public readonly int Form;
            public Delivery(string key,string name,string clip,int form)
            { Key=key;Name=name;Clip=clip;Form=form; }
        }
        static readonly Delivery[] Deliveries={
            new Delivery("calm","平静","Idle:0",0),
            new Delivery("smile","开心","Greet:0",71),
            new Delivery("wink","得意","Greet:1",76),
            new Delivery("tease","调侃","Page:1",62),
            new Delivery("curious","好奇","Page:0",24),
            new Delivery("question","疑问","Page:0",-6),
            new Delivery("think","思考","Page:0",3),
            new Delivery("surprise","惊讶","React:0",5),
            new Delivery("shock","吃惊","React:0",-23),
            new Delivery("bashful","害羞","Hold:0",-9),
            new Delivery("doubt","怀疑","Page:1",-34),
            new Delivery("protest","抗议","React:2",-72),
            new Delivery("sheepish","尴尬","Hold:0",22),
            new Delivery("concern","担心","React:1",-42),
            new Delivery("wistful","不舍","React:1",-44),
            new Delivery("moved","感动","Hold:1",35),
            new Delivery("sleepy","困倦","Rest:0",-22),
            new Delivery("cry","委屈","React:3",-79)
        };
        static readonly Dictionary<string,Delivery> VoiceStyles=Deliveries.ToDictionary(s=>s.Key);
        static readonly HashSet<string> PersonalPools=new HashSet<string>(StringComparer.Ordinal) {
            "bump","catchupFull","todayHas","todayBehind","todayNext","finale","quick","pending","bumpRapid"
        };
        static string InferStyle(string text,bool bright,int face,PortraitCue cue)
        {
            var t=(text??"").Trim();
            if(cue==PortraitCue.Reminder)return "think";
            if(Regex.IsMatch(t,"别哭|别难过|别生气|别担心|别伤心|不要哭|别不开心|不舒服|不要勉强|别着急|别急|慢慢来|不要硬撑|别太累|喘口气|歇一会"))return "concern";
            if(Regex.IsMatch(t,"不开心|高兴不起来|开心不起来|不高兴|笑不出来|不好受|不快乐"))return "wistful";
            if(Regex.IsMatch(t,"不喜欢|一点都不好|不想再|别闹"))return "protest";
            if(Regex.IsMatch(t,"没生气|不生气|不讨厌|没哭|不困|睡不着|没事啦|没什么事"))return "calm";
            if(Regex.IsMatch(t,"困了|打哈欠|哈欠|晚安|好困|睡觉|睡吧|眯一会|眼皮|休眠"))return "sleepy";
            if(Regex.IsMatch(t,"生气|讨厌|别戳|不准|别碰|住手|过分|够了"))return "protest";
            if(Regex.IsMatch(t,"流泪|想哭|委屈|哭出来"))return "cry";
            if(Regex.IsMatch(t,"舍不得|难过|遗憾|失落|想念|寂寞|伤心|最后一面"))return "wistful";
            if(Regex.IsMatch(t,"惊呆|吓一跳|怎么可能|不会吧|[！!]{2}|[?!？！]{2}"))return "shock";
            if(Regex.IsMatch(t,"惊喜|竟然|居然|天哪|哎呀|哇|咦"))return "surprise";
            if(Regex.IsMatch(t,"没在等|害羞|脸红|别看我|再抱|抱抱|给你留|不好意思|偷偷喜欢"))return "bashful";
            if(Regex.IsMatch(t,"真好|撒花|太好|好耶|开心|好棒|赢了|恭喜|喜欢|谢谢|太棒|万岁|欢迎"))return "smile";
            if(Regex.IsMatch(t,"嘿嘿|得意|早安|上线啦|[☆★]"))return bright?"wink":"smile";
            if(Regex.IsMatch(t,"嘴硬|呵呵|真有你的|刷新我的耐心|假装|算你"))return "tease";
            if(Regex.IsMatch(t,"好奇|猜猜|要不要|想知道|会不会|到底|为什么|怎么会"))return bright?"curious":"question";
            if(t.Contains("？")||t.Contains("?"))return bright?"question":"doubt";
            if(Regex.IsMatch(t,"等等|容我想想|查一查|想想|进度|确认|资料|搬完|更新|时间到|提醒|同步|记录|排片|开播"))return "think";
            if(cue==PortraitCue.Hello||cue==PortraitCue.Proud)return bright?"wink":"smile";
            if(cue==PortraitCue.Hug||cue==PortraitCue.Pat)return bright?"smile":"bashful";
            if(cue==PortraitCue.Sleep||cue==PortraitCue.Doze)return "sleepy";
            if(cue==PortraitCue.Finale)return bright?"smile":"wistful";
            if(cue==PortraitCue.Protest)return "protest";
            if(t.Contains("…")&&!bright)return "calm";
            return face==1?"smile":face==2?"concern":face==3?"surprise":face==4?"sleepy":
                face==5?"think":face==6?"bashful":"calm";
        }
        // Match archived speech even after the nickname changes. No dialogue text or
        // account names cross the webview boundary.
        static bool TemplateMatches(string pattern,string text)
        {
            if(String.IsNullOrEmpty(pattern))return false;
            if(pattern==text)return true;
            if(pattern.IndexOf('{')<0)return false;
            var segments=Regex.Split(pattern,@"\{[a-z_]+\}");
            if(segments.Length<2 || !text.StartsWith(segments[0],StringComparison.Ordinal)
               ||!text.EndsWith(segments.Last(),StringComparison.Ordinal))return false;
            int pos=segments[0].Length;
            for(int n=1;n<segments.Length-1;n++){
                int at=text.IndexOf(segments[n],pos,StringComparison.Ordinal);
                if(at<0)return false;
                pos=at+segments[n].Length;
            }
            return text.Length>=pos+segments.Last().Length;
        }
        static Delivery SelectDelivery(RoleBook book,string text,string explicitStyle,int face,PortraitCue cue)
        {
            Delivery standard=MatchDelivery(book,text,explicitStyle,face,cue);
            if(book==null || book.actions==null)return standard;
            if(book.resolved==null)book.resolved=new Dictionary<string,Delivery>();
            Delivery cached;
            if(book.resolved.TryGetValue(standard.Key,out cached))return cached;
            ActionRule entry;
            book.actions.TryGetValue(standard.Key,out entry);
            var resolved=new Delivery(standard.Key,entry==null?standard.Name:entry.label??standard.Name,
                entry==null?"Idle:0":entry.clip??"Idle:0",entry==null?standard.Form:entry.form??standard.Form);
            book.resolved[standard.Key]=resolved;
            return resolved;
        }
        static Delivery MatchDelivery(RoleBook book,string text,string explicitStyle,int face,PortraitCue cue)
        {
            Delivery style;
            if(cue==PortraitCue.Reminder)return VoiceStyles["think"];
            if(!String.IsNullOrEmpty(explicitStyle) && VoiceStyles.TryGetValue(explicitStyle,out style))return style;
            if(book!=null){
                var lines=(text??"").Split('\n');
                foreach(var line in lines){
                    foreach(var group in book.pools.Values){
                        var arr=AsList(group);if(arr==null)continue;
                        foreach(var raw in arr){
                            var row=raw as Dictionary<string,object>;
                            if(row!=null && TemplateMatches(Tpl(row,"text"),line.Trim()) &&
                               VoiceStyles.TryGetValue(Tpl(row,"delivery"),out style))return style;
                        }
                    }
                }
            }
            return VoiceStyles[InferStyle(text,book!=null&&book.tone=="bright",face,cue)];
        }
        static bool SpeechBreak(string part)
        {
            if(String.IsNullOrEmpty(part))return true;
            var c=CharUnicodeInfo.GetUnicodeCategory(part,0);
            return Char.IsWhiteSpace(part,0)||Char.IsPunctuation(part,0)
                ||c==UnicodeCategory.OtherSymbol||c==UnicodeCategory.MathSymbol||c==UnicodeCategory.ModifierSymbol;
        }
        static int GlyphDelay(string t)
        {
            if(String.IsNullOrEmpty(t))return 42;
            if("。！？!?；…".Contains(t[0]))return 152;
            if("，、,:：;".Contains(t[0]))return 96;
            if(SpeechBreak(t))return 34;
            return t[0]<128?36:52;
        }
        // Each new line or voice owns a distinct session. JS ignores phonemes
        // belonging to a previous cue, including late cancelled speech callbacks.
        sealed class SpeechTrack
        {
            static int _next;
            readonly int ticket;
            readonly LocalSurface target;
            bool live;
            public SpeechTrack(LocalSurface surface,Delivery style,bool gestures,bool lips)
            {
                target=surface;
                ticket=System.Threading.Interlocked.Increment(ref _next);
                if(surface==null||!surface.Ready)return;
                live=lips;
                if(gestures)target.Command("play:"+style.Clip);
                if(live)target.Command("talk:"+ticket+":"+style.Form);
            }
            public void Shape(int amount,int form,int hold)
            {
                if(!live || !target.Ready)return;
                target.Command("phon:"+ticket+":"+amount+":"+form+":"+Math.Max(20,Math.Min(310,hold)));
            }
            public void Text(string chunk,int index)
            {
                if(SpeechBreak(chunk)){Shape(0,0,50);return;}
                // Group the typewriter's fast characters into syllabic accents, not a
                // constant open-close toggle. Silence is explicit at punctuation.
                const string open="啊呀哈哇吧啦大看它嘛加想发家哪啥那太好爱在玩来开☆Aa";
                const string round="哦噢我有喔说不呜呼无噜都喽中后咕么OoUu";
                const string narrow="你一里是第几起谢谢嘻嘿星哩奇只去IiEe";
                int spread=open.IndexOf(chunk[0])>=0?24:round.IndexOf(chunk[0])>=0?-39:narrow.IndexOf(chunk[0])>=0?40:0;
                int peak=spread==24?87:spread==-39?58:spread==40?52:70;
                int[] rhythm={100,68,22,88,58,28,79};
                Shape(peak*rhythm[index%rhythm.Length]/100,spread,67);
            }
            public void Viseme(int id,int ms)
            {
                // Windows SAPI visemes 0 and 21 are silence and closed lips.
                if(id==0||id==21){Shape(0,0,ms);return;}
                int a=id==1||id==2||id==3||id==11?88:
                      id==4||id==5||id==6?55:id>=7&&id<=10?62:
                      id==12||id==13||id==14?42:id==18?17:29;
                int f=id>=7&&id<=10?-48:id==4||id==6||id==15?37:0;
                Shape(a,f,ms);
            }
            public void End()
            {
                if(!live)return;
                live=false;if(target.Ready)target.Command("stop:"+ticket);
            }
        }
    }
}
