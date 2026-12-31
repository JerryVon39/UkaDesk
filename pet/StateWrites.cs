using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // Every write receives a number on the dispatcher. Only the immutable
        // JSON and path metadata leave that thread. While a background write is
        // preparing its temporary file, a newer foreground write can overtake it.
        sealed class StateFile
        {
            readonly object gate = new object();
            long published;
            bool closed;
            internal int foreground, background;

            internal bool Publish(string path, string json, long order, bool delayed, DateTime importStamp)
            {
                string folder = Path.GetDirectoryName(path);
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                Directory.CreateDirectory(folder);
                try {
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    lock (gate) {
                        if (closed) return false;
                        if (order <= published) return true;
                        if (File.Exists(Path.Combine(folder, ".migration-pending.json"))) return false;
                        if (delayed) {
                            string import = Path.Combine(folder, "companion-import.json");
                            if (File.Exists(import) && File.GetLastWriteTimeUtc(import) != importStamp)
                                return false;
                        }
                        if (File.Exists(path)) File.Replace(tmp, path, null);
                        else File.Move(tmp, path);
                        published = order;
                        if (delayed) background++; else foreground++;
                        return true;
                    }
                } finally {
                    // Cleanup must not turn a successfully committed change into a rollback.
                    try { if (File.Exists(tmp)) File.Delete(tmp); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }

            internal void Close() { lock (gate) closed = true; }
        }

        const int RecentWindowMs = 420;
        const string RecentPending = "最近台词暂存在内存中，稍后会重试保存。";
        readonly StateFile _stateFile = new StateFile();
        DispatcherTimer _recentTimer;
        Task<bool> _recentJob;
        long _writeOrder, _recentEdit, _recentSaved;
        int _recentRetries;
        bool HasPendingRecent { get { return _recentEdit > _recentSaved; } }
        bool CanWriteState {
            get {
                return !_selfTest && !_profilesReadError && _profilesBound && !String.IsNullOrEmpty(_statePath)
                    && !File.Exists(Path.Combine(_root, "data", ".migration-pending.json"));
            }
        }

        // Transactional changes (affinity, story, import, role switch, stars,
        // reminders and exit) are never delayed or acknowledged optimistically.
        bool CommitState()
        {
            if (!CanWriteState) return false;
            try {
                string json = CaptureStateJson();
                if (!_stateFile.Publish(_statePath,json,++_writeOrder,false,_companionImportStamp)) return false;
                AcknowledgeRecent(_recentEdit);
                return true;
            }
            catch (Exception ex) { Log("state save failed " + ex.GetType().Name); return false; }
        }

        void AcknowledgeRecent(long revision)
        {
            _recentSaved = Math.Max(_recentSaved, revision);
            if (!HasPendingRecent && _recentTimer!=null) _recentTimer.Stop();
            _recentRetries = 0;
            if (_memoryNotice == RecentPending) _memoryNotice = "";
        }

        void QueueRecentLines()
        {
            ++_recentEdit;
            ScheduleRecentWrite(RecentWindowMs);
        }

        // The first edit opens a fixed window. Later lines do not move the
        // deadline, so a long conversation cannot postpone saving forever.
        void ScheduleRecentWrite(int delay)
        {
            if (_closing || !HasPendingRecent || _recentJob != null || _selfTest) return;
            if (_recentTimer == null) {
                _recentTimer = new DispatcherTimer(DispatcherPriority.Background);
                _recentTimer.Tick += delegate { FlushRecentLines(); };
            }
            if (_recentTimer.IsEnabled) return;
            _recentTimer.Interval = TimeSpan.FromMilliseconds(delay);
            _recentTimer.Start();
        }

        void RetryRecentWrite()
        {
            if (_closing || !HasPendingRecent) return;
            _recentRetries = Math.Min(5, _recentRetries+1);
            if (_recentRetries == 2) MemoryWarning(RecentPending);
            ScheduleRecentWrite(500 << _recentRetries);
        }

        void FlushRecentLines()
        {
            _recentTimer.Stop();
            if (_closing || !HasPendingRecent || _recentJob != null || _selfTest || _profilesReadError) return;
            if (!CanWriteState || _applyingImport || _stagingPage || _appearanceSavePending || HasWaitingImport()) {
                ScheduleRecentWrite(1000);
                return;
            }
            try {
                string json = CaptureStateJson();
                long order = ++_writeOrder, revision = _recentEdit;
                string file = _statePath;
                DateTime stamp = _companionImportStamp;
                StateFile store = _stateFile;
                var dispatcher = Dispatcher;
                _recentJob = Task.Run(() => store.Publish(file, json, order, true, stamp));
                _recentJob.ContinueWith(job => {
                    bool ok = job.Status == TaskStatus.RanToCompletion && job.Result;
                    if (job.IsFaulted) Log("recent lines save failed " + job.Exception.GetBaseException().GetType().Name);
                    if (dispatcher.HasShutdownStarted) return;
                    dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {
                        _recentJob = null;
                        if (_closing || !HasPendingRecent) return;
                        if (revision > _recentSaved && !ok) { RetryRecentWrite(); return; }
                        if (ok) AcknowledgeRecent(revision);
                        ScheduleRecentWrite(RecentWindowMs);
                    }));
                }, TaskScheduler.Default);
            } catch (Exception ex) {
                Log("recent lines snapshot failed " + ex.GetType().Name);
                RetryRecentWrite();
            }
        }

        void StopRecentWrites()
        {
            if (_recentTimer != null) _recentTimer.Stop();
            _stateFile.Close();
            // A queued temporary file may still be in flight. Its writer never
            // waits on the UI and cannot publish after Close.
            try { if (_recentJob != null) _recentJob.Wait(350); }
            catch (AggregateException) { }
        }
    }
}
