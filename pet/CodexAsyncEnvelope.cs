using System;
using System.Globalization;
using System.Text;

namespace UkagakaBangumi
{
    // A rollout contains conversation text. Walk bounded byte slices without
    // materializing any body, argument, question, choice or answer as a string.
    // Only the timestamp and the three short ASCII identifiers leave the reader.
    internal sealed class CodexAsyncEnvelope
    {
        internal string Kind,Session,Turn,Call;
        internal long At;
        const int MaxLine=128*1024;
        const string Open="<send_user_message_question_reply>";
        const string Close="</send_user_message_question_reply>";

        // A slice can address JSON, a string containing JSON (the reply),
        // or its questionItemId string containing an encoded JSON tuple.
        struct Slice
        {
            readonly byte[] bytes;
            int pos,end,layer;
            internal Slice(byte[] bytes,int start,int end)
            {
                this.bytes=bytes; pos=start; this.end=end; layer=0;
            }
            internal bool Valid { get {return bytes!=null;} }
            int Read(int level)
            {
                if(level==0)return pos<end?bytes[pos++]:-1;
                int c=Read(level-1);
                if(c!='\\')return c;
                c=Read(level-1);
                switch(c)
                {
                    case '"':case '\\':case '/':return c;
                    case 'n':return 10;
                    case 'r':return 13;
                    case 't':return 9;
                    case 'b':return 8;
                    case 'f':return 12;
                    case 'u':
                        int code=0;
                        for(int i=0;i<4;i++)
                        {
                            int d=Read(level-1);
                            if(d>='0'&&d<='9')d-='0';
                            else if(d>='a'&&d<='f')d=d-'a'+10;
                            else if(d>='A'&&d<='F')d=d-'A'+10;
                            else return -2;
                            code=code*16+d;
                        }
                        return code;
                    default:return -2;
                }
            }
            int Peek()
            {
                if(layer==0)return pos<end?bytes[pos]:-1;
                var copy=this;
                return copy.Read(layer);
            }
            internal bool Take(int ch)
            {
                int old=pos;
                if(Read(layer)==ch)return true;
                pos=old;return false;
            }
            internal bool Literal(string value)
            {
                for(int i=0;i<value.Length;i++)if(Read(layer)!=value[i])return false;
                return true;
            }
            internal void Space()
            {
                while(pos<end)
                {
                    int c=Peek();
                    if(c!=32 && c!=9 && c!=10 && c!=13)return;
                    Read(layer);
                }
            }
            internal bool Done() { Space();return pos==end; }
            internal Slice Quoted()
            {
                if(!Take('"'))return new Slice();
                Slice result=this;
                result.layer++;
                while(pos<end)
                {
                    int here=pos,c=Read(layer);
                    if(c=='"'){result.end=here;return result;}
                    if(c<32)return new Slice();
                    if(c=='\\')
                    {
                        pos=here;
                        if(Read(layer+1)<0)return new Slice();
                    }
                }
                return new Slice();
            }
            bool Digits()
            {
                int start=pos;
                for(int c=Peek();c>='0' && c<='9';c=Peek())Read(layer);
                return pos>start;
            }
            bool Skip(int depth)
            {
                if(depth>32)return false;
                int c=Peek();
                if(c=='"')return Quoted().Valid;
                if(c=='{' || c=='[')
                {
                    int close=c=='{'?'}':']';
                    Read(layer);Space();
                    if(Take(close))return true;
                    do
                    {
                        Space();
                        if(c=='{')
                        {
                            if(!Quoted().Valid)return false;
                            Space();if(!Take(':'))return false;Space();
                        }
                        if(!Skip(depth+1))return false;
                        Space();
                    }while(Take(','));
                    return Take(close);
                }
                if(c=='t')return Literal("true");
                if(c=='f')return Literal("false");
                if(c=='n')return Literal("null");
                Take('-');
                if(!Take('0')&&!Digits())return false;
                if(Take('.')&&!Digits())return false;
                if(Take('e')||Take('E'))
                {
                    if(!Take('+'))Take('-');
                    if(!Digits())return false;
                }
                return true;
            }
            internal Slice Value()
            {
                Space();
                Slice result=this;
                if(!Skip(0))return new Slice();
                result.end=pos;
                Space(); return result;
            }
            bool EqualsAscii(string value)
            {
                return Valid && Literal(value) && pos==end;
            }
            internal bool Is(string value)
            {
                var copy=this;
                return copy.Quoted().EqualsAscii(value);
            }
            // Value() has already validated the surrounding JSON. Read only
            // direct members, discarding ambiguous duplicate fields.
            internal Slice Field(string key)
            {
                Slice scan=this,found=new Slice();
                if(!scan.Take('{'))return found;
                scan.Space();
                if(scan.Take('}'))return found;
                do
                {
                    scan.Space();bool matches=scan.Quoted().EqualsAscii(key);
                    scan.Space();if(!scan.Take(':'))return new Slice();
                    var value=scan.Value();
                    if(!value.Valid)return new Slice();
                    if(matches)
                    {
                        if(found.Valid)return new Slice();
                        found=value;
                    }
                }while(scan.Take(','));
                return found;
            }
            internal string Id(bool call=false)
            {
                var copy=this;
                var text=copy.Quoted();
                if(!text.Valid || text.pos==text.end || text.end-text.pos>128)return null;
                for(int i=text.pos;i<text.end;i++)
                {
                    byte c=bytes[i];
                    if(!(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='-'||c=='_'))return null;
                }
                int begin=text.pos;
                if(call && (text.end-begin<=5 || !text.Literal("call_")))return null;
                return Encoding.ASCII.GetString(bytes,begin,text.end-begin);
            }
            internal bool Stamp(out long ms)
            {
                ms=0;
                var text=Quoted();
                int length=text.end-text.pos;
                if(length<20 || length>40)return false;
                for(int i=text.pos;i<text.end;i++)
                {
                    byte c=bytes[i];
                    if(!(c>='0'&&c<='9'||c=='-'||c=='T'||c==':'||c=='.'||c=='Z'||c=='+'))return false;
                }
                if(bytes[text.end-1]!='Z' && bytes[text.end-6]!='+' && bytes[text.end-6]!='-')return false;
                DateTimeOffset stamp;
                if(!DateTimeOffset.TryParseExact(Encoding.ASCII.GetString(bytes,text.pos,length),
                    "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp))return false;
                ms=stamp.ToUnixTimeMilliseconds();
                return ms>0;
            }
            internal bool HasQuestions()
            {
                if(!Take('['))return false;
                do
                {
                    var q=Value();
                    var title=q.Field("title").Quoted();
                    if(!title.Valid||title.Done())return false;
                }while(Take(','));
                return Take(']') && Done();
            }
            internal string Reply()
            {
                if(!Take('['))return null;
                var first=Value();
                if(!first.Field("type").Is("text"))return null;
                var body=first.Field("text").Quoted();
                if(!body.Valid || !body.Literal(Open))return null;
                body.Space();if(!body.Take('['))return null;
                string id=null;
                do
                {
                    var row=body.Value();
                    var tuple=row.Field("questionItemId").Quoted();
                    if(!tuple.Valid || !tuple.Take('[') || !tuple.Value().Is("request_user_input_async") ||
                       !tuple.Take(','))return null;
                    string key=tuple.Value().Id(true);
                    if(key==null || (id!=null && id!=key) || !tuple.Take(','))return null;
                    tuple.Space();
                    if(!tuple.Digits())return null;
                    tuple.Space();
                    if(!tuple.Take(']') || !tuple.Done() || !row.Field("answer").Valid)return null;
                    id=key;
                }while(body.Take(','));
                if(!body.Take(']'))return null;
                body.Space();
                return body.Literal(Close) && body.Done()?id:null;
            }
        }

        internal static CodexAsyncEnvelope Parse(byte[] data,int start,int end)
        {
            if(data==null||start<0||end>data.Length||end<=start)return null;
            if(data[end-1]==13)end--;
            if(end<=start||end-start>MaxLine || Array.IndexOf(data,(byte)10,start,end-start)>=0 ||
                Array.IndexOf(data,(byte)13,start,end-start)>=0)return null;
            var reader=new Slice(data,start,end);
            var root=reader.Value();
            if(!root.Valid || !reader.Done() || !root.Field("type").Is("event_msg"))return null;
            var payload=root.Field("payload");
            var type=payload.Field("type");
            string kind=type.Is("task_started")?"start":type.Is("task_complete")?"end":
                type.Is("turn_aborted")?"abort":type.Is("item_completed")?"item":null;
            long at;
            if(kind==null || !root.Field("timestamp").Stamp(out at))return null;
            string turn=payload.Field("turn_id").Id();
            if(turn==null)return null;
            string session=payload.Field("thread_id").Id(),call=null;
            if(kind=="item")
            {
                if(session==null)return null;
                var item=payload.Field("item");
                var itemType=item.Field("type");
                if(itemType.Is("AgentMessage") && item.Field("delivery").Is("async") && item.Field("questions").HasQuestions())
                {
                    kind="ask";call=item.Field("id").Id(true);
                }
                else if(itemType.Is("UserMessage"))
                {
                    kind="reply";call=item.Field("content").Reply();
                }
                if(call==null)return null;
            }
            return new CodexAsyncEnvelope {Kind=kind,Session=session,Turn=turn,Call=call,At=at};
        }
    }
}
