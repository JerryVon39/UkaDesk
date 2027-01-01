using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace UkagakaBangumi
{
    // A PreToolUse callback precedes the client's own validation. Reconcile
    // only that exact candidate with its local call / return envelope. No
    // prompts, argument strings, output values or chat text are deserialized.
    internal sealed class CodexWaitEvidence
    {
        const int MaxTail=512*1024;
        static readonly Regex RolloutName=new Regex(@"^rollout-[0-9T:-]+-([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\.jsonl$",RegexOptions.CultureInvariant);
        static readonly Regex Marker=new Regex(@"^\{""timestamp"":""(?<stamp>[0-9T:.Z+-]+)"",(?:""ordinal"":[0-9]+,)?""type"":""(?:event_msg|response_item)"",""payload"":\{""type"":""(?<kind>task_started|task_complete|turn_aborted|function_call|function_call_output|custom_tool_call|custom_tool_call_output)""",RegexOptions.CultureInvariant);
        static readonly byte[] Payload=Encoding.ASCII.GetBytes("\"payload\":{\"type\":\"");
        static readonly byte[] Turn=Encoding.ASCII.GetBytes("\"turn_id\":\"");
        static readonly byte[] Name=Encoding.ASCII.GetBytes("\"name\":\"");
        static readonly byte[] Call=Encoding.ASCII.GetBytes("\"call_id\":\"");
        static readonly byte[] Output=Encoding.ASCII.GetBytes("\"output\":");
        static readonly byte[] Input=Encoding.ASCII.GetBytes("\"input\":");
        static readonly byte[] Meta=Encoding.ASCII.GetBytes("\"internal_chat_message_metadata_passthrough\":{");
        readonly string sessions;
        readonly Dictionary<string,string> paths=new Dictionary<string,string>();
        readonly Dictionary<string,long> lastMiss=new Dictionary<string,long>();
        sealed class Stamp { internal long Length, Modified, At; internal string State,Turn; }
        readonly Dictionary<string,Stamp> cache=new Dictionary<string,Stamp>();
        internal CodexWaitEvidence(string root) { sessions=Path.Combine(root,"sessions"); }

        internal static string CurrentHome()
        {
            string path=Environment.GetEnvironmentVariable("CODEX_HOME");
            return String.IsNullOrWhiteSpace(path) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex") : path;
        }

        internal static string Tag(string value)
        {
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value)),0,16).Replace("-","").ToLowerInvariant();
        }

        static bool Local(string path)
        {
            return (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
        }
        static IEnumerable<string> DateDirs(string dir,int n)
        {
            foreach(var entry in Directory.EnumerateDirectories(dir).OrderByDescending(x=>x,StringComparer.Ordinal))
            {
                string name=Path.GetFileName(entry);
                if(name.Length==n && name.All(c=>c>='0'&&c<='9') && Local(entry))yield return entry;
            }
        }
        string Find(string session,long now)
        {
            if(!Regex.IsMatch(sessions,@"^[A-Za-z]:\\") || session.Length!=32 || !Directory.Exists(sessions) || !Local(sessions))return null;
            string cached;
            if(paths.TryGetValue(session,out cached) && File.Exists(cached) && Local(cached))return cached;
            long miss;
            if(lastMiss.TryGetValue(session,out miss) && now-miss<12000)return null;
            int budget=20000;
            foreach(string year in DateDirs(sessions,4))
            foreach(string month in DateDirs(year,2))
            foreach(string day in DateDirs(month,2))
            foreach(string file in Directory.EnumerateFiles(day,"rollout-*.jsonl"))
            {
                if(--budget<0){if(lastMiss.Count>=64)lastMiss.Clear();lastMiss[session]=now;return null;}
                var m=RolloutName.Match(Path.GetFileName(file));
                if(!m.Success || Tag(m.Groups[1].Value)!=session || !Local(file))continue;
                if(paths.Count>=32)paths.Clear();
                paths[session]=file;
                return file;
            }
            if(lastMiss.Count>=64)lastMiss.Clear();
            lastMiss[session]=now;
            return null;
        }

        static int Index(byte[] data,int pos,int end,byte[] field)
        {
            int stop=end-field.Length;
            while(pos<=stop)
            {
                pos=Array.IndexOf(data,field[0],pos,stop-pos+1);
                if(pos<0)break;
                if(pos==0 || data[pos-1]==',' || data[pos-1]=='{')
                {
                    int i=1;
                    while(i<field.Length && data[pos+i]==field[i])i++;
                    if(i==field.Length)return pos+field.Length;
                }
                pos++;
            }
            return -1;
        }
        static string Token(byte[] data,int pos,int end)
        {
            if(pos<0)return "";
            for(int i=pos;i<end && i-pos<128;i++)
            {
                byte c=data[i];
                if(c=='"')return Encoding.ASCII.GetString(data,pos,i-pos);
                if(!((c>='a'&&c<='z') || (c>='A'&&c<='Z') || (c>='0'&&c<='9') || c=='-'||c=='_'))break;
            }
            return "";
        }

        internal static string Evaluate(byte[] buffer,int count,bool tail,AgentNotice item)
        {
            int start=0;
            if(tail)
            {
                int eol=Array.IndexOf(buffer,(byte)10,0,count);
                if(eol<0)return "unknown";
                start=eol+1;
            }
            bool sameTurn=false;
            string open=null;
            for(int end;start<count;start=end+1)
            {
                end=Array.IndexOf(buffer,(byte)10,start,count-start);
                if(end<0)return "unknown"; // incomplete last write
                if(end<=start)continue;
                // Only the fixed envelope prefix can identify a lifecycle row.
                int cap=Math.Min(end,start+160);
                int payload=Index(buffer,start,cap,Payload);
                if(payload<0)continue;
                int header=Array.IndexOf(buffer,(byte)'"',payload,cap-payload);
                if(header<0)continue;
                var match=Marker.Match(Encoding.ASCII.GetString(buffer,start,header-start+1));
                if(!match.Success)continue;
                string kind=match.Groups["kind"].Value;
                if(kind=="task_started")
                {
                    string id=Token(buffer,Index(buffer,start,Math.Min(end,start+600),Turn),end);
                    sameTurn=id.Length>0 && Tag(id)==item.Turn;
                    open=null;continue;
                }
                if(kind=="task_complete" || kind=="turn_aborted")
                { if(sameTurn)return "resumed"; open=null; continue; }
                DateTimeOffset stamp;
                if(!DateTimeOffset.TryParse(match.Groups["stamp"].Value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out stamp))continue;
                long delta=item.At-stamp.ToUnixTimeMilliseconds();
                if(delta>3500)continue;
                int meta=Index(buffer,Math.Max(start,end-640),end,Meta);
                bool matches=sameTurn;
                if(meta>=0)
                {
                    string id=Token(buffer,Index(buffer,meta,end,Turn),end);
                    matches=id.Length!=0 && Tag(id)==item.Turn;
                }
                bool output=kind.EndsWith("_output",StringComparison.Ordinal);
                if(!matches && open==null)continue;
                int bound=Index(buffer,start,Math.Min(end,start+16384),output?Output:Input);
                int stop=bound>=0?bound:Math.Min(end,start+16384);
                string call=Token(buffer,Index(buffer,start,stop,Call),stop);
                if(output)
                {
                    if(open!=null && call==open)
                    {
                        if(delta>0){open=null;continue;}
                        return "resumed";
                    }
                    continue;
                }
                if(open!=null)return "unknown"; // ambiguous parallel call
                if(!matches || delta < -100 || call.Length==0)continue;
                string name=Token(buffer,Index(buffer,start,stop,Name),stop);
                if(name=="request_user_input" || (kind=="custom_tool_call" && name=="exec"))open=call;
            }
            return open!=null?"waiting_input":"unknown";
        }

        internal string Inspect(AgentNotice item,long now)
        {
            if(item.Source!="codex" || (item.State!="checking_input" && item.State!="waiting_input"))return "unknown";
            try
            {
                string path=Find(item.Session,now);
                if(path==null)return "unknown";
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                {
                    long length=file.Length;
                    long modified=File.GetLastWriteTimeUtc(path).Ticks;
                    Stamp previous;
                    if(cache.TryGetValue(item.Session,out previous) && previous.Turn==item.Turn &&
                       previous.At==item.At && previous.Length==length && previous.Modified==modified)
                        return previous.State;
                    int size=(int)Math.Min(length,MaxTail);
                    var bytes=new byte[size];
                    try
                    {
                        file.Position=length-size;
                        int pos=0;
                        while(pos<size)
                        {
                            int n=file.Read(bytes,pos,size-pos);
                            if(n==0)return "unknown";
                            pos+=n;
                        }
                        if(file.Length!=length)return "unknown";
                        string state=Evaluate(bytes,size,length>size,item);
                        if(cache.Count>=32)cache.Clear();
                        cache[item.Session]=new Stamp{At=item.At,Turn=item.Turn,Length=length,Modified=modified,State=state};
                        return state;
                    }
                    finally {Array.Clear(bytes,0,size);}
                }
            }
            catch (Exception) {return "unknown";}
        }
    }
}
