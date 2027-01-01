using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace UkagakaBangumi
{
    // The existing trusted hook does not fire for request_user_input_async.
    // Watch new local writes, including appends to a session from an earlier day.
    // Watcher callbacks enqueue paths only. The one Drain worker owns the cursors.
    internal sealed class CodexAsyncReader : IDisposable
    {
        const int MaxChanges=128, MaxFiles=512, MaxEvents=256, MaxBytes=512*1024, MaxBatch=4*1024*1024;
        static readonly byte[] EventType=Encoding.ASCII.GetBytes("\"event_msg\"");
        const long EpochTicks=621355968000000000L;
        static readonly Regex Relative=new Regex(
            @"\A[0-9]{4}\\[0-9]{2}\\[0-9]{2}\\rollout-[a-zA-Z0-9_.-]{1,72}-(?<id>[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12})\.jsonl\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        readonly string dir;
        readonly object gate=new object();
        readonly Dictionary<string,bool> pending=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,Cursor> files=new Dictionary<string,Cursor>(StringComparer.OrdinalIgnoreCase);
        FileSystemWatcher watcher;
        volatile bool disposed;
        bool gap,discover=true;
        long since;

        sealed class Cursor
        {
            internal string Session;
            internal long Floor,Offset,Length,ActiveUntil;
            internal ulong Key;
            internal uint Volume;
            internal bool Known,SkipFragment;
            internal readonly HashSet<string> Asks=new HashSet<string>();
            internal string Turn;

            internal void Track(CodexAsyncEnvelope e)
            {
                if(e.Kind=="start" && e.Turn!=Turn)Asks.Clear();
                if(e.Kind=="ask")
                {
                    if(e.Turn!=Turn)Asks.Clear();
                    Turn=e.Turn;
                    if(Asks.Count>=64)throw new IOException();
                    Asks.Add(e.Call);
                }
                if(e.Turn!=Turn)return;
                if(e.Kind=="reply")Asks.Remove(e.Call);
                if(e.Kind=="abort" || e.Kind=="end")Asks.Clear();
            }
        }

        // Validate the opened handle too, before reading a byte. Checking the
        // directory names alone would race a junction swap or a file rotation.
        [StructLayout(LayoutKind.Sequential)]
        struct FileInfoWin
        {
            internal uint Attributes,CreatedLow,CreatedHigh,AccessLow,AccessHigh,WriteLow,WriteHigh;
            internal uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInfoWin info);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder name,uint length,uint flags);

        internal CodexAsyncReader(string home,long enabledAt)
        {
            since=enabledAt;
            if(String.IsNullOrWhiteSpace(home) || !Regex.IsMatch(home,@"\A[A-Za-z]:[\\/]"))return;
            try
            {
                string full=Path.GetFullPath(Path.Combine(home,"sessions"));
                var drive=new DriveInfo(Path.GetPathRoot(full));
                if(drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable)return;
                dir=full;
                Bind();
            }
            catch(Exception) { } // A missing directory is normal on a fresh profile.
        }

        static bool Local(string path)
        {
            for(string p=path;!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)return false;
            return true;
        }

        string SessionId(string path)
        {
            if(path==null || path.Length>1024 || !path.StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase))return null;
            var match=Relative.Match(path,dir.Length+1,path.Length-dir.Length-1);
            return match.Success?match.Groups["id"].Value.ToLowerInvariant():null;
        }

        void Enqueue(object owner,string path,bool removed)
        {
            if(disposed || SessionId(path)==null)return;
            lock(gate)
            {
                if(disposed || owner!=watcher || gap)return;
                bool old;
                if(!pending.TryGetValue(path,out old) && pending.Count>=MaxChanges){gap=true;return;}
                pending[path]=removed||old;
            }
        }

        void Bind()
        {
            if(disposed || dir==null || watcher!=null || !Directory.Exists(dir) || !Local(dir))return;
            var w=new FileSystemWatcher(dir,"rollout-*.jsonl");
            w.IncludeSubdirectories=true;
            w.NotifyFilter=NotifyFilters.FileName|NotifyFilters.Size|NotifyFilters.LastWrite;
            w.InternalBufferSize=32768;
            w.Created+=(o,e)=>Enqueue(o,e.FullPath,false);
            w.Changed+=(o,e)=>Enqueue(o,e.FullPath,false);
            w.Deleted+=(o,e)=>Enqueue(o,e.FullPath,true);
            w.Renamed+=(o,e)=>{Enqueue(o,e.OldFullPath,true);Enqueue(o,e.FullPath,false);};
            w.Error+=(o,e)=>{lock(gate){if(o==watcher)gap=true;}};
            lock(gate)
            {
                if(disposed){w.Dispose();return;}
                watcher=w;
            }
            try {w.EnableRaisingEvents=true;}
            catch {Detach();throw;}
            discover=true;
        }

        void Detach()
        {
            FileSystemWatcher old;
            lock(gate){old=watcher;watcher=null;pending.Clear();gap=false;}
            if(old!=null)old.Dispose();
        }

        // One metadata-only catch-up at bind covers a directory created
        // between polls. No historic index, database, or transcript scan.
        IEnumerable<string> Recent(string path,int level,long lower,int[] budget)
        {
            if(level==3)
            {
                foreach(var info in new DirectoryInfo(path).EnumerateFiles("rollout-*.jsonl"))
                {
                    if(disposed || --budget[0]<0)yield break;
                    if((info.Attributes&FileAttributes.ReparsePoint)==0 &&
                       (info.LastWriteTimeUtc.Ticks-EpochTicks)/10000>=lower && SessionId(info.FullName)!=null)
                        yield return info.FullName;
                }
                yield break;
            }
            int n=level==0?4:2;
            var children=new List<string>();
            foreach(var entry in Directory.EnumerateDirectories(path))
            {
                if(disposed || --budget[0]<0)yield break;
                var name=Path.GetFileName(entry);
                if(name.Length==n && name.All(c=>c>='0'&&c<='9') && Local(entry))children.Add(entry);
            }
            foreach(var sub in children.OrderByDescending(x=>x,StringComparer.Ordinal))
            {
                if(disposed || budget[0]<0)yield break;
                foreach(var file in Recent(sub,level+1,lower,budget))yield return file;
            }
        }

        static CodexAsyncEnvelope Lost(string session,long now)
        {
            return new CodexAsyncEnvelope{Kind="lost",Session=session,At=now};
        }

        List<CodexAsyncEnvelope> Reset(long now)
        {
            var losses=files.Values.Select(c=>Lost(c.Session,now)).ToList();
            since=Math.Max(since,now+1);
            files.Clear();
            Detach();
            return losses;
        }

        // Drain is serialized by the owner. Dispose never waits for filesystem I/O.
        internal List<CodexAsyncEnvelope> Drain(long now)
        {
            var output=new List<CodexAsyncEnvelope>();
            if(disposed || dir==null)return output;
            try
            {
                if(!Directory.Exists(dir) || !Local(dir))
                    return watcher==null && files.Count==0 ? output : Reset(now);
                Bind();
                if(disposed || watcher==null)return output;
                Dictionary<string,bool> changes;
                bool missed;
                lock(gate)
                {
                    missed=gap;
                    changes=new Dictionary<string,bool>(pending,StringComparer.OrdinalIgnoreCase);
                    pending.Clear();
                }
                if(missed)return Reset(now);
                if(discover)
                {
                    discover=false;
                    foreach(string path in Recent(dir,0,since,new[]{20000}))
                    {
                        if(changes.Count>=MaxChanges)break;
                        if(!changes.ContainsKey(path))changes.Add(path,false);
                    }
                }
                // Keep checking file lengths for open writers whose last-write
                // notifications are delayed until the handle is closed.
                foreach(var entry in files)
                    if((entry.Value.Asks.Count!=0 || entry.Value.ActiveUntil>=now) && !changes.ContainsKey(entry.Key))
                        changes.Add(entry.Key,false);

                int available=MaxBatch;
                foreach(var pair in changes)
                {
                    if(disposed)return new List<CodexAsyncEnvelope>();
                    string id=SessionId(pair.Key);
                    if(id==null)continue;
                    Cursor c;
                    if(!files.TryGetValue(pair.Key,out c))
                    {
                        if(files.Count>=MaxFiles)
                        {
                            var oldest=files.Where(x=>x.Value.Asks.Count==0).OrderBy(x=>x.Value.ActiveUntil).FirstOrDefault();
                            if(oldest.Key==null)return Reset(now);
                            files.Remove(oldest.Key);
                        }
                        c=new Cursor{Floor=since,Session=CodexWaitEvidence.Tag(id)};
                        files.Add(pair.Key,c);
                    }
                    int checkpoint=output.Count;
                    try
                    {
                        if(pair.Value || !Local(pair.Key))throw new IOException();
                        Read(pair.Key,id,c,now,ref available,output);
                    }
                    catch(Exception)
                    {
                        output.RemoveRange(checkpoint,output.Count-checkpoint);
                        output.Add(Lost(c.Session,now));
                        // Quarantine this cursor until a newer row arrives. A
                        // delayed Changed callback must not revive a lost ask.
                        c.Known=false;c.Floor=Math.Max(c.Floor,now+1);
                        c.Asks.Clear();c.ActiveUntil=File.Exists(pair.Key)?now+1000:0;
                    }
                    if(output.Count>MaxEvents || available<0)return Reset(now);
                }
                lock(gate){missed=gap;}
                if(missed)return Reset(now);
                return disposed ? new List<CodexAsyncEnvelope>() : output;
            }
            catch(Exception) {return Reset(now);}
        }

        static bool EventRow(byte[] bytes,int start,int end)
        {
            // The top-level type precedes the payload in local rollouts.
            // Compare bytes in a small prefix without allocating a line string.
            int last=Math.Min(end,start+256)-EventType.Length;
            for(int at=start;at<=last;at++)
            {
                if(bytes[at]!='"')continue;
                int i=1;
                while(i<EventType.Length && bytes[at+i]==EventType[i])i++;
                if(i==EventType.Length)return true;
            }
            return false;
        }

        static void Read(string path,string id,Cursor c,long now,ref int budget,List<CodexAsyncEnvelope> events)
        {
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            {
                var resolved=new StringBuilder(1024);
                uint n=GetFinalPathNameByHandle(f.SafeFileHandle,resolved,1024,0);
                FileInfoWin info;
                if(n==0 || n>=1024 || !String.Equals(resolved.ToString(),@"\\?\"+path,StringComparison.OrdinalIgnoreCase)
                    || !GetFileInformationByHandle(f.SafeFileHandle,out info) || info.Links!=1)throw new IOException();
                ulong index=((ulong)info.IndexHigh<<32)|info.IndexLow;
                long length=f.Length;
                if(c.Known && (index!=c.Key || c.Volume!=info.Volume || length<c.Length || length-c.Offset>MaxBytes))
                    throw new IOException();
                if(c.Known && c.Length==length)return;
                c.ActiveUntil=now+6000;
                long offset=c.Known ? c.Offset : Math.Max(0,length-MaxBytes);
                int size=(int)(length-offset);
                budget-=size;
                if(budget<0)throw new IOException();
                byte[] bytes=new byte[size];
                try
                {
                    f.Position=offset;
                    for(int p=0;p<size;)
                    {
                        int got=f.Read(bytes,p,size-p);
                        if(got<=0)throw new IOException();
                        p+=got;
                    }
                    int pos=0;
                    if(c.Known ? c.SkipFragment : offset>0)
                    {
                        int nl=Array.IndexOf(bytes,(byte)10);
                        c.SkipFragment=nl<0;
                        pos=nl<0 ? size : nl+1;
                    }
                    else c.SkipFragment=false;
                    while(pos<size)
                    {
                        int end=Array.IndexOf(bytes,(byte)10,pos,size-pos);
                        if(end<0)break; // incomplete write, retain only the starting offset
                        int begin=pos;
                        if(offset+pos==0 && end>=3 && bytes[0]==239 && bytes[1]==187 && bytes[2]==191)begin+=3;
                        pos=end+1;
                        if(end-begin>128*1024 || !EventRow(bytes,begin,end))continue;
                        var e=CodexAsyncEnvelope.Parse(bytes,begin,end);
                        if(e==null || e.At<c.Floor || e.At>now+2000)continue;
                        if(e.Session!=null && !String.Equals(e.Session,id,StringComparison.OrdinalIgnoreCase))continue;
                        if((e.Kind=="ask" || e.Kind=="reply") && String.IsNullOrEmpty(e.Session))continue;
                        e.Session=c.Session;
                        if(!String.IsNullOrEmpty(e.Turn))e.Turn=CodexWaitEvidence.Tag(e.Turn);
                        if(!String.IsNullOrEmpty(e.Call))e.Call=CodexWaitEvidence.Tag(e.Call);
                        c.Track(e);
                        events.Add(e);
                        if(events.Count>MaxEvents)throw new IOException();
                    }
                    c.Length=length;c.Offset=offset+pos;c.Key=index;c.Volume=info.Volume;c.Known=true;
                }
                finally {Array.Clear(bytes,0,bytes.Length);}
            }
        }

        public void Dispose()
        {
            disposed=true;
            Detach();
        }
    }
}
