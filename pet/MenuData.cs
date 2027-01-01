using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // The disk snapshot is never exposed to menu actions. Each opening gets
        // its own rows, including today's flags from the UI thread.
        sealed class MenuLibrary
        {
            public readonly DateTime Modified;
            public readonly long Length;
            public readonly List<MenuShow> Rows;

            public MenuLibrary(FileInfo source, List<MenuShow> rows)
            {
                Modified = source.LastWriteTimeUtc;
                Length = source.Length;
                Rows = rows;
            }

            public bool Matches(FileInfo source)
            {
                return source.Exists && source.LastWriteTimeUtc == Modified && source.Length == Length;
            }
        }

        MenuLibrary _menuLibrary;
        int _menuLibraryRevision;
        bool _menuReading;
        readonly List<Action<List<MenuShow>, bool>> _menuReaders = new List<Action<List<MenuShow>, bool>>();

        void WarmMenuShows() { GetMenuShowsAsync(null); }

        void InvalidateMenuShows()
        {
            ++_menuLibraryRevision;
            _menuLibrary = null;
        }

        void GetMenuShowsAsync(Action<List<MenuShow>, bool> ready)
        {
            Dispatcher.VerifyAccess();
            if (ready != null) _menuReaders.Add(ready);
            if (_menuReading) return;
            _menuReading = true;
            var dispatcher = Dispatcher;
            string file = Path.Combine(_root, "data", "library.json");
            var current = _menuLibrary;
            int revision = _menuLibraryRevision;
            Task.Run(() => ReadMenuLibrary(file, current)).ContinueWith(task =>
            {
                var result = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
                if (task.IsFaulted) Log("menu library: " + task.Exception.GetBaseException().GetType().Name);
                if (dispatcher.HasShutdownStarted) return;
                dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate
                {
                    _menuReading = false;
                    if (_closing) { _menuReaders.Clear(); return; }
                    // A +1 or undo can commit while the worker is still reading.
                    // Keep the callbacks and retry once for the latest revision.
                    if (revision != _menuLibraryRevision) { WarmMenuShows(); return; }
                    _menuLibrary = result;
                    var callbacks = _menuReaders.ToArray();
                    _menuReaders.Clear();
                    foreach (var callback in callbacks)
                        callback(result == null ? new List<MenuShow>() : MenuRowsForToday(result.Rows), result != null);
                }));
            }, TaskScheduler.Default);
        }

        static MenuLibrary ReadMenuLibrary(string file, MenuLibrary cached)
        {
            // Allow the panel to atomically replace the file during a read.
            // Discard a stale snapshot if the replacement won the race.
            for (int attempt = 0; attempt < 2; ++attempt)
            {
                var before = new FileInfo(file);
                if (!before.Exists) throw new FileNotFoundException("Missing library", file);
                if (cached != null && cached.Matches(before)) return cached;
                var next = new MenuLibrary(before, ParseMenuLibrary(file, false));
                if (next.Matches(new FileInfo(file))) return next;
            }
            throw new IOException("Library changed during read");
        }

        // Schedule rows and the note editor retain their synchronous API. Notes
        // also need paused and archived entries, unlike the progress menu.
        List<MenuShow> ReadMenuShows(bool includeInactive = false)
        {
            try
            {
                string file = Path.Combine(_root, "data", "library.json");
                if (includeInactive) return MenuRowsForToday(ParseMenuLibrary(file, true));
                _menuLibrary = ReadMenuLibrary(file, _menuLibrary);
                return MenuRowsForToday(_menuLibrary.Rows);
            }
            catch (Exception ex)
            {
                Log("read menu shows: " + ex.GetType().Name);
                return new List<MenuShow>();
            }
        }

        List<MenuShow> MenuRowsForToday(List<MenuShow> rows)
        {
            var today = new HashSet<string>();
            int count = I("count");
            for (int i = 1; i <= count; i++) today.Add(V("show" + i + "_id", ""));
            var shows = new List<MenuShow>(rows.Count);
            foreach (var item in rows)
                shows.Add(new MenuShow {
                    Id = item.Id, Name = item.Name, Progress = item.Progress, Today = today.Contains(item.Id),
                    WatchUrl = item.WatchUrl, BackupLink = item.BackupLink,
                    PinnedAt = item.PinnedAt, WatchedAt = item.WatchedAt
                });
            return shows;
        }

        static List<MenuShow> ParseMenuLibrary(string file, bool includeInactive)
        {
            Dictionary<string, object> lib;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                lib = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }
                    .Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
            if (lib == null || !lib.ContainsKey("watching")) throw new InvalidDataException("Invalid library");
            var shows = new List<MenuShow>();
            foreach (string group in includeInactive ? new[] { "watching", "paused", "archived" } : new[] { "watching" })
            {
                object list;
                if (!lib.TryGetValue(group, out list)) continue;
                var rows = AsList(list);
                if (rows == null || list is System.Collections.IDictionary)
                {
                    if (group == "watching") throw new InvalidDataException("Invalid watching list");
                    continue;
                }
                foreach (object entry in rows)
                {
                    var row = entry as Dictionary<string, object>;
                    object id, name, seen, total;
                    if (row == null || !row.TryGetValue("id", out id) || string.IsNullOrEmpty(Str(id))) continue;
                    if (!includeInactive && FinishedWatch(row)) continue;
                    if (!row.TryGetValue("name_cn", out name) || string.IsNullOrEmpty(Str(name))) row.TryGetValue("name", out name);
                    row.TryGetValue("ep_status", out seen);
                    row.TryGetValue("eps", out total);
                    bool backup;
                    string url = PlaybackFromEntry(row, out backup);
                    object details;
                    row.TryGetValue("user_details", out details);
                    var userDetails = details as Dictionary<string, object>;
                    object pinned = null, watchedAt, watchedOn;
                    if (userDetails != null) userDetails.TryGetValue("pinned_at", out pinned);
                    row.TryGetValue("last_watched_at", out watchedAt);
                    row.TryGetValue("last_watched", out watchedOn);
                    var watched = MenuDate(Str(watchedAt));
                    shows.Add(new MenuShow
                    {
                        Id = Str(id), Name = string.IsNullOrEmpty(Str(name)) ? Str(id) : Str(name),
                        Progress = (seen == null ? "0" : Str(seen)) + "/" + (total == null || Str(total) == "0" ? "?" : Str(total)),
                        WatchUrl = url, BackupLink = backup,
                        PinnedAt = MenuDate(Str(pinned)),
                        WatchedAt = watched == DateTimeOffset.MinValue ? MenuDate(Str(watchedOn)) : watched
                    });
                }
            }
            return shows;
        }
    }
}
