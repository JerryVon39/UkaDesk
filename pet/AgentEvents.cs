using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace UkagakaBangumi
{
    internal sealed class AgentSignal
    {
        public string Source, Session, Turn, State;
        public long At;

        // Wire format v1 deliberately has no free text, escaped strings, floating
        // point values, nested objects, duplicate keys or additional fields.
        static readonly Regex Field = new Regex(
            "\\G[ \\t]*\"(v|source|session|turn|state|at)\"[ \\t]*:[ \\t]*(\"[a-zA-Z0-9_]{1,64}\"|[0-9]{1,13})[ \\t]*",
            RegexOptions.CultureInvariant);
        static readonly Regex Identifier = new Regex(@"\A[0-9A-Fa-f]{16,64}\z", RegexOptions.CultureInvariant);

        internal static bool Valid(AgentSignal value)
        {
            if (value == null || value.At <= 0 || (value.Source != "codex" && value.Source != "dsh") ||
                !Identifier.IsMatch(value.Session ?? "") || !Identifier.IsMatch(value.Turn ?? "")) return false;
            switch (value.State)
            {
                case "request_reported": return value.Source == "codex";
                case "started": case "waiting_approval": case "waiting_input": case "resumed":
                case "completed": case "failed": case "cancelled": case "unknown": case "ready": return true;
                default: return false;
            }
        }

        internal static AgentSignal Parse(string line, long nowMs)
        {
            if (String.IsNullOrEmpty(line) || line.Length > AgentEventPipe.MaxBytes) return null;
            line = line.Trim(' ', '\t');
            if (line.Length < 2 || line[0] != '{') return null;
            var value = new AgentSignal();
            var seen = new HashSet<string>();
            int offset = 1;
            for (int i = 0; i < 6; ++i)
            {
                var field = Field.Match(line, offset);
                if (!field.Success) return null;
                string name = field.Groups[1].Value, token = field.Groups[2].Value;
                if (!seen.Add(name)) return null;
                offset += field.Length;
                if (offset >= line.Length || line[offset++] != (i < 5 ? ',' : '}')) return null;
                if (name == "v") { if (token != "1") return null; }
                else if (name == "at")
                {
                    if (token[0] == '0' || !long.TryParse(token, out value.At)) return null;
                }
                else
                {
                    if (token[0] != '"') return null;
                    string text = token.Substring(1, token.Length - 2);
                    switch (name)
                    {
                        case "source": value.Source = text; break;
                        case "state": value.State = text; break;
                        case "session": value.Session = text.ToLowerInvariant(); break;
                        case "turn": value.Turn = text.ToLowerInvariant(); break;
                    }
                }
            }
            // An adapter may attach to a running turn; its original start time
            // is useful for duration only. Never replay a stale completion.
            long age = nowMs - value.At;
            if (offset != line.Length || !Valid(value) || age < -2000L ||
                age > (value.State == "started" ? 86400000L : 30000L)) return null;
            return value;
        }
    }

    internal sealed class AgentNotice
    {
        public string Source, Session, Turn, State;
        public long StartedAt, At;
        public bool ExpiredBeforePoll, AnsweredAsync;
        public string AsyncId;
        internal AgentNotice Copy() { return (AgentNotice)MemberwiseClone(); }
    }

    // UI-thread state only. Each session has one current turn. A bounded
    // retirement list rejects late events from the previous turns of that session.
    internal sealed partial class AgentTracker
    {
        const int Capacity = 64;
        const long WaitDelay = 10000, LostHeartbeat = 20000, CompletionDelay = 3000;
        const long VerificationLifetime = 5000, CandidateLifetime = 120000;

        sealed class Entry
        {
            public AgentNotice Notice;
            public long LastAt;
            public bool Raised;
            public string LastWaitRaised;
            // Verification is local to the WPF thread. Keep its timestamp
            // separate so a late Stop/Interrupt cannot be masked by a poll.
            public string Candidate;
            public long CheckedAt;
            public Questions Questions;
            public bool HandledWait;
        }

        readonly Dictionary<string, Entry> current = new Dictionary<string, Entry>();
        readonly List<string> retired = new List<string>();

        static bool Waiting(string state) { return state == "waiting_approval" || state == "waiting_input"; }
        static bool Terminal(string state) { return state == "completed" || state == "failed" || state == "cancelled"; }

        void Retire(string key)
        {
            retired.Add(key + "/" + current[key].Notice.Turn);
            if (retired.Count > Capacity * 4) retired.RemoveAt(0);
            current.Remove(key);
        }

        static void ExpireWait(Entry entry, long now)
        {
            var notice = entry.Notice;
            if (entry.Candidate != null)
            {
                if (Waiting(notice.State) && now >= entry.CheckedAt && now - entry.CheckedAt < VerificationLifetime) return;
                // A stale confirmation must also withdraw a banner waiting on
                // focus/quiet mode. A later check can renew the same wait, but
                // it cannot generate a second notification for that request.
                notice.State = entry.Candidate;
                if (now - notice.At < CandidateLifetime) return;
                entry.Candidate = null;
                notice.State = "unknown";
                notice.At = now;
                return;
            }
            if (!Waiting(notice.State) || now - entry.LastAt < LostHeartbeat) return;
            notice.State = "unknown";
            notice.At = entry.LastAt + LostHeartbeat;
            entry.Raised = false;
        }

        // Called only by the desktop with the observation timestamp (not the
        // asynchronous callback completion time). No pipe frame can confirm itself.
        public void ConfirmWait(string source, string session, string turn, string confirmedState, long nowMs)
        {
            Entry entry;
            if (source != "codex" || session == null || turn == null || nowMs <= 0 ||
                !current.TryGetValue(source + "/" + session.ToLowerInvariant(), out entry) ||
                !String.Equals(entry.Notice.Turn, turn, StringComparison.OrdinalIgnoreCase) ||
                entry.Candidate == null || nowMs < entry.Notice.At || nowMs < entry.CheckedAt ||
                (nowMs == entry.CheckedAt && Waiting(confirmedState))) return;
            ExpireWait(entry, nowMs);
            if (entry.Candidate == null) return;
            var notice = entry.Notice;
            string expected = entry.Candidate == "checking_input" ? "waiting_input" : "waiting_approval";
            if (confirmedState != expected && confirmedState != "resumed" && confirmedState != "unknown") return;
            entry.CheckedAt = nowMs;
            if (confirmedState == "resumed")
            {
                entry.Candidate = null;
                entry.LastWaitRaised = null;
                entry.Raised = false;
                notice.State = "resumed";
                notice.At = nowMs;
                return;
            }
            notice.State = confirmedState == "unknown" ? entry.Candidate : expected;
            entry.Raised = entry.LastWaitRaised == expected;
        }

        public void Push(AgentSignal signal)
        {
            if (!AgentSignal.Valid(signal) || signal.State == "ready") return;
            string session = signal.Session.ToLowerInvariant(), turn = signal.Turn.ToLowerInvariant();
            string key = signal.Source + "/" + session;
            if (retired.Contains(key + "/" + turn)) return;
            Entry entry;
            if (current.TryGetValue(key, out entry))
            {
                // Concurrent pipe instances may dispatch the final state before
                // its start. Complete the duration without reviving that turn.
                if (turn == entry.Notice.Turn && signal.State == "started" &&
                    entry.Notice.StartedAt == 0 && signal.At <= entry.Notice.At)
                {
                    entry.Notice.StartedAt = signal.At;
                    return;
                }
                if (signal.At < entry.LastAt) return;
                if (turn != entry.Notice.Turn)
                {
                    if (entry.Questions!=null && signal.At<=entry.Questions.View.At)return;
                    if (signal.State == "unknown" || signal.At == entry.LastAt && signal.State != "started") return;
                    Retire(key);
                    entry = null;
                }
            }
            if (entry == null)
            {
                if (current.Count >= Capacity) Retire(current.OrderBy(pair => pair.Value.LastAt).First().Key);
                entry = new Entry { Notice = new AgentNotice { Source = signal.Source, Session = session, Turn = turn } };
                current.Add(key, entry);
            }
            var notice = entry.Notice;
            ExpireWait(entry, Math.Max(signal.At, entry.CheckedAt));
            string candidate = signal.Source != "codex" ? null :
                signal.State == "waiting_input" ? "checking_input" :
                signal.State == "request_reported" || signal.State == "waiting_approval" ? "request_reported" : null;
            if (Terminal(notice.State))
            {
                if (notice.State != "completed" || entry.Raised) return;
                if (candidate != null) return;
                // Another explicit transition during the grace period cancels
                // an unstable completion. A duplicate completion never delays it.
                bool changed = signal.At > notice.At && signal.At - notice.At <= CompletionDelay &&
                    (signal.State == "resumed" || signal.State == "unknown" || Waiting(signal.State));
                if (!changed && signal.State != "cancelled" && signal.State != "failed") return;
            }
            if (signal.State == "started" && notice.State != null) return;
            if(Terminal(signal.State))entry.Questions=null;
            if(candidate=="checking_input" && entry.Candidate==null && entry.Questions==null)
                entry.HandledWait=false;
            if (candidate != null)
            {
                // PermissionRequest may be automatically satisfied or repeated
                // by a parallel tool. It must not erase an actual question.
                if (entry.Candidate == "checking_input" && candidate == "request_reported") return;
                if (candidate == entry.Candidate) return;
                if (signal.At <= entry.CheckedAt && entry.Candidate == null) return;
                if (signal.At == entry.LastAt && notice.State != "started" &&
                    !(candidate == "checking_input" && entry.Candidate == "request_reported")) return;
            }
            else if (signal.At == entry.LastAt && notice.State != "started" &&
                (Waiting(signal.State) || signal.State == "unknown")) return;
            entry.LastAt = signal.At;
            if (signal.State == notice.State) return; // Heartbeats do not restart the 10 s delay.
            if (signal.State == "started") notice.StartedAt = signal.At;
            if (signal.State == "resumed") entry.LastWaitRaised = null;
            entry.Candidate = candidate;
            notice.AnsweredAsync=false;
            if(candidate=="checking_input" && entry.Questions!=null && entry.HandledWait)
                entry.LastWaitRaised="waiting_input";
            entry.CheckedAt = 0;
            notice.State = candidate ?? signal.State;
            notice.At = signal.At;
            entry.Raised = Waiting(signal.State) && signal.State == entry.LastWaitRaised;
        }

        public List<AgentNotice> Poll(long nowMs)
        {
            var notices = new List<AgentNotice>();
            foreach (var entry in current.Values)
            {
                ExpireWait(entry, nowMs);
                PruneQuestions(entry,nowMs);
                if(entry.Questions!=null)
                {
                    var q=entry.Questions;
                    if(!q.Raised && nowMs-q.View.At>=WaitDelay)
                    {
                        q.Raised=true;
                        notices.Add(q.View.Copy());
                    }
                    continue;
                }
                var item = entry.Notice;
                long age = nowMs - item.At;
                if (entry.Raised || age < 0) continue;
                if (Waiting(item.State))
                {
                    if (age < WaitDelay) continue;
                    entry.LastWaitRaised = item.State;
                }
                else if (item.State == "completed" || item.State == "failed")
                {
                    if (item.State == "completed" && age < CompletionDelay) continue;
                    // Avoid a burst of old banners after sleep. Keep the record.
                    if (age > 60000) { item.ExpiredBeforePoll = true; entry.Raised = true; continue; }
                }
                else continue;
                entry.Raised = true;
                notices.Add(item.Copy());
            }
            return notices.OrderByDescending(item => item.At).ToList();
        }

        public List<AgentNotice> Snapshot(long nowMs)
        {
            foreach (var entry in current.Values) {ExpireWait(entry, nowMs);PruneQuestions(entry,nowMs);}
            return current.Values.Select(Visible).OrderByDescending(row=>row.At).Select(row=>row.Copy()).ToList();
        }

        public void Clear(string source)
        {
            foreach (var key in current.Where(p => p.Value.Notice.Source == source).Select(p => p.Key).ToArray())
                current.Remove(key);
            retired.RemoveAll(key => key.StartsWith(source + "/", StringComparison.Ordinal));
            if(source=="codex")ClearQuestions(0);
        }
    }

    internal sealed class AgentEventPipe : IDisposable
    {
        internal const int MaxBytes = 512;
        const int Parallelism = 4, ReadTimeoutMs = 1200;
        const uint DuplexOverlapped = 0x40000003, FirstInstance = 0x00080000, RejectRemote = 8;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        readonly string name;
        readonly Action<AgentSignal> receive;
        readonly object gate = new object();
        readonly NamedPipeServerStream[] slots = new NamedPipeServerStream[Parallelism];
        byte[] security;
        volatile bool listening;
        bool disposed;

        public AgentEventPipe(string pipeName, Action<AgentSignal> onSignal)
        {
            if (!Regex.IsMatch(pipeName ?? "", @"\A[A-Za-z0-9._-]{1,100}\z"))
                throw new ArgumentException("Invalid pipe name", "pipeName");
            if (onSignal == null) throw new ArgumentNullException("onSignal");
            name = @"\\.\pipe\" + pipeName;
            receive = onSignal;
        }

        public bool Listening { get { return listening; } }

        [StructLayout(LayoutKind.Sequential)]
        struct SecurityAttributes
        {
            public int Size;
            public IntPtr Descriptor;
            public int Inherit;
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", CharSet = CharSet.Unicode,
            ExactSpelling = true, SetLastError = true)]
        static extern SafePipeHandle CreateLocalPipe(string path, uint openMode, uint pipeMode,
            uint instances, uint outBuffer, uint inBuffer, uint timeout, ref SecurityAttributes attributes);

        NamedPipeServerStream Open(bool first)
        {
            // Node's net.connect opens a duplex handle. This server never writes.
            // The managed .NET Framework constructor cannot set REJECT_REMOTE_CLIENTS.
            var descriptor = GCHandle.Alloc(security, GCHandleType.Pinned);
            try
            {
                var attributes = new SecurityAttributes {
                    Size = Marshal.SizeOf(typeof(SecurityAttributes)), Descriptor = descriptor.AddrOfPinnedObject()
                };
                var handle = CreateLocalPipe(name, DuplexOverlapped | (first ? FirstInstance : 0),
                    RejectRemote, Parallelism, MaxBytes, MaxBytes, 200, ref attributes);
                if (handle.IsInvalid)
                {
                    var error = new Win32Exception(Marshal.GetLastWin32Error());
                    handle.Dispose();
                    throw error;
                }
                try { return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle); }
                catch { handle.Dispose(); throw; }
            }
            finally { descriptor.Free(); }
        }

        public void Start()
        {
            lock (gate)
            {
                if (disposed || listening) return;
                try
                {
                    var acl = new PipeSecurity();
                    acl.SetAccessRuleProtection(true, false);
                    using (var identity = WindowsIdentity.GetCurrent())
                    {
                        acl.SetOwner(identity.User);
                        acl.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));
                    }
                    security = acl.GetSecurityDescriptorBinaryForm();
                    for (int i = 0; i < slots.Length; i++) slots[i] = Open(i == 0);
                    listening = true;
                    for (int i = 0; i < slots.Length; i++)
                    {
                        int slot = i;
                        Task.Run(() => Listen(slot, slots[slot]));
                    }
                }
                catch { Stop(); } // UI checks Listening. Never fall back to a shared ACL.
            }
        }

        static async Task<AgentSignal> ReadOne(NamedPipeServerStream pipe)
        {
            var bytes = new byte[MaxBytes + 1];
            int used = 0;
            using (var timeout = new CancellationTokenSource(ReadTimeoutMs))
            using (timeout.Token.Register(() => pipe.Dispose()))
            {
                while (used < bytes.Length)
                {
                    int read = await pipe.ReadAsync(bytes, used, bytes.Length - used).ConfigureAwait(false);
                    if (read == 0) return null;
                    int newline = Array.IndexOf(bytes, (byte)10, used, read);
                    used += read;
                    if (newline < 0) continue;
                    if (newline + 1 != used) return null;
                    if (newline > 0 && bytes[newline - 1] == 13) newline--;
                    return AgentSignal.Parse(Utf8.GetString(bytes, 0, newline), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                }
                return null;
            }
        }

        async Task Listen(int slot, NamedPipeServerStream pipe)
        {
            while (listening)
            {
                try
                {
                    await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                    var signal = await ReadOne(pipe).ConfigureAwait(false);
                    if (signal != null && listening) receive(signal);
                }
                catch (ObjectDisposedException) { }
                catch (IOException) { }
                catch (DecoderFallbackException) { }
                catch (OperationCanceledException) { }
                catch (Exception) { /* A bad input or callback must not bring down the desktop. */ }
                lock (gate)
                {
                    if (disposed || !listening) return;
                    pipe.Dispose();
                    try { slots[slot] = pipe = Open(false); }
                    catch { Stop(); return; }
                }
            }
        }

        void Stop()
        {
            listening = false;
            foreach (var stream in slots) if (stream != null) stream.Dispose();
        }

        public void Dispose()
        {
            lock (gate) { disposed = true; Stop(); }
        }
    }
}
