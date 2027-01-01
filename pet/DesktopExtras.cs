using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        public sealed class DesktopNote
        {
            public string Id { get; set; }
            public string Text { get; set; }
            public string ShowId { get; set; }
            public string ShowName { get; set; }
            public bool Done { get; set; }
            public long DueAt { get; set; }
            public long NotifiedAt { get; set; }

            public DesktopNote Copy() { return (DesktopNote)MemberwiseClone(); }
        }

        sealed class BubbleTheme
        {
            public readonly string Name;
            public readonly Brush Fill, Line, Accent, Button, Hover;
            public BubbleTheme(string name, string fill, string line, string accent, string button, string hover)
            {
                Name = name;
                var colors = new BrushConverter();
                Fill = (Brush)colors.ConvertFromString(fill);
                Line = (Brush)colors.ConvertFromString(line);
                Accent = (Brush)colors.ConvertFromString(accent);
                Button = (Brush)colors.ConvertFromString(button);
                Hover = (Brush)colors.ConvertFromString(hover);
            }
        }

        static readonly BubbleTheme[] BubbleThemes =
        {
            new BubbleTheme("暖白", "#F4FFFDF8", "#DCCDB6", "#933D38", "#F8EDE1", "#F3DBD1"),
            new BubbleTheme("樱粉", "#F8FFF2F5", "#E6B8C3", "#8A3E58", "#F9E2EA", "#F3CEDD"),
            new BubbleTheme("晴蓝", "#F8F0F8FF", "#A7C9DF", "#235B7C", "#DEEFFF", "#CCE4F6"),
            new BubbleTheme("跟随角色", "#FFFDF8", "#D7C9B6", "#913F46", "#FAE9E5", "#F4D8D4"),
        };
        static readonly double[] BubbleFontFactors = { 0.9, 1, 1.2 };
        const int NoteLimit = 30;
        List<DesktopNote> _notes = new List<DesktopNote>();
        Window _notesWindow, _appearanceWindow;
        StackPanel _notesContent;
        bool _showCompletedNotes;
        bool _editingNote;
        string _notesQuery = "";
        int _notesSort;
        long _nextNoteCheck;
        const long LastNoteSecond = 253402214399L;
        string _shellName = "master";
        int _bubbleThemeIndex = FollowSpeakerTheme, _bubbleSizeIndex = 1;

        static int ReadTheme(Dictionary<string,object> value,string key)
        {
            object raw;
            if(value==null || !value.TryGetValue(key,out raw) || !(raw is int))return FollowSpeakerTheme;
            int id=(int)raw;
            return id>=0 && id<BubbleThemes.Length?id:FollowSpeakerTheme;
        }
        TextBlock _bubbleHeading;
        Button _bubbleClose;

        BubbleTheme ActiveBubbleTheme { get { return BubbleThemes[_bubbleThemeIndex]; } }

        void LoadDesktopExtras(JavaScriptSerializer serializer, Dictionary<string, object> state)
        {
            var notes = StateValue<List<DesktopNote>>(serializer, state, "desktop_notes");
            if (notes != null) ReplaceDesktopNotes(notes);
            _notesSort = Math.Max(0, Math.Min(2, StateValue<int>(serializer, state, "notes_sort")));
            _portraitA = StateValue<string>(serializer, state, "portrait_a") ?? DefaultPortrait;
            _portraitC = StateValue<string>(serializer, state, "portrait_c") ?? DefaultPortrait;
            string shell = StateValue<string>(serializer, state, "desktop_shell");
            var names = ShellOptions();
            _parkedShell=StateValue<string>(serializer,state,"parked_shell");
            if(String.IsNullOrWhiteSpace(_parkedShell)||_parkedShell.Length>255)_parkedShell=null;
            if (names.Contains(shell)) _shellName = shell;
            else if(!String.IsNullOrEmpty(shell))_parkedShell=shell;
            string previous = StateValue<string>(serializer, state, "previous_shell");
            if (previous != _shellName && names.Contains(previous)) _previousShellName = previous;
            _bubbleThemeIndex=ReadTheme(state,"bubble_theme");
            if (state.ContainsKey("bubble_size"))
                _bubbleSizeIndex = Math.Max(0, Math.Min(BubbleFontFactors.Length - 1, StateValue<int>(serializer, state, "bubble_size")));
        }

        void ReplaceDesktopNotes(List<DesktopNote> notes)
        {
            var restored = new List<DesktopNote>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var note in notes)
            {
                Guid id;
                if (note == null || !Guid.TryParseExact(note.Id, "N", out id) || !ids.Add(note.Id) ||
                    string.IsNullOrWhiteSpace(note.Text) || note.Text.Length > 240) continue;
                if (note.DueAt < 0 || note.DueAt > LastNoteSecond) note.DueAt = 0;
                if (note.DueAt == 0 || note.NotifiedAt < note.DueAt || note.NotifiedAt > LastNoteSecond) note.NotifiedAt = 0;
                restored.Add(note);
                if (restored.Count == NoteLimit) break;
            }
            _notes = restored;
        }

        void ApplyDesktopImport(JavaScriptSerializer serializer, Dictionary<string, object> desktop)
        {
            var notes = StateValue<List<DesktopNote>>(serializer, desktop, "notes");
            if (notes != null)
            {
                ReplaceDesktopNotes(notes);
                RefreshNotes();
            }
            var appearance = StateValue<Dictionary<string, object>>(serializer, desktop, "appearance");
            if (appearance == null) return;
            string requested = StateValue<string>(serializer, appearance, "shell");
            string shell = ShellOptions().Contains(requested) ? requested : "master";
            string a = StateValue<string>(serializer, appearance, "portrait_a") ?? _portraitA;
            string c = StateValue<string>(serializer, appearance, "portrait_c") ?? _portraitC;
            bool changedShell = shell != _shellName || a != _portraitA || c != _portraitC;
            _portraitA = a;
            _portraitC = c;
            _shellName = shell;
            _parkedShell=String.IsNullOrEmpty(requested)||requested==shell?null:requested;
            _previousShellName = null;
            _bubbleThemeIndex=ReadTheme(appearance,"theme");
            _bubbleSizeIndex = Math.Max(0, Math.Min(BubbleFontFactors.Length - 1, StateValue<int>(serializer, appearance, "size")));
            if (appearance.ContainsKey("bubble_time"))
                _bubbleTimeIndex = Math.Max(0, Math.Min(3, StateValue<int>(serializer, appearance, "bubble_time")));
            if (appearance.ContainsKey("reduce_motion")) _reduceMotion = StateValue<bool>(serializer, appearance, "reduce_motion");
            if (appearance.ContainsKey("idle_chatter")) _idleChatter = StateValue<bool>(serializer, appearance, "idle_chatter");
            if (appearance.ContainsKey("auto_poses")) _autoPoses = StateValue<bool>(serializer, appearance, "auto_poses");
            if (appearance.ContainsKey("rest_poses")) _restPoses = StateValue<bool>(serializer, appearance, "rest_poses");
            if (appearance.ContainsKey("hourly_chatter")) _hourlyChatter = StateValue<bool>(serializer, appearance, "hourly_chatter");
            ApplyImportedPlayback(appearance);
            double scale = ClampScale(StateValue<double>(serializer, appearance, "scale"));
            if (_bubbleSkin == null)
            {
                if (!_scaleFromEnv) _scale = _requestedScale = ValidScale(scale);
                return;
            }
            if (_appearanceWindow != null) _appearanceWindow.Close();
            CloseConversation();
            if (!_scaleFromEnv) ApplyScale(scale, false, false);
            if (changedShell) LoadShell();
            ApplyBubbleTheme();
        }

        static Uri ViewingUri(string value)
        {
            Uri uri;
            if (string.IsNullOrEmpty(value) || value.Length > 2048 ||
                (!value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
                return null;
            foreach (char c in value) if (char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\') return null;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Host.Length > 0 && uri.UserInfo.Length == 0 ? uri : null;
        }

        void OpenViewingLink(string value)
        {
            var uri = ViewingUri(value);
            if (uri == null) return;
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex)
            {
                Log("could not open viewing link: " + ex.GetType().Name);
                Say(new Line("打开观看链接失败。", 2), true);
            }
        }

        void PlaceNotes()
        {
            var notes = _notesWindow;
            if (!IsVisible || notes == null || notes.WindowStartupLocation != WindowStartupLocation.Manual ||
                double.IsNaN(Left) || double.IsNaN(Top)) return;
            var work = CurrentWorkAreaDip();
            double atRight = Left + Width + 10;
            double x = atRight + notes.Width <= work.Right ? atRight : Left - notes.Width - 10;
            double y = _bubbleBelow ? Top : Top + Height - (ScaledH + 12);
            notes.Left = Math.Max(work.Left, Math.Min(x, work.Right - notes.Width));
            notes.Top = Math.Max(work.Top, Math.Min(y, work.Bottom - Math.Max(100, notes.ActualHeight)));
        }

        bool CommitNoteChange(Action change)
        {
            var previous = _notes.Select(note => note.Copy()).ToList();
            change();
            if (SaveState()) { _nextNoteCheck = 0; return true; }
            _notes = previous;
            return false;
        }

        static string NoteTime(long seconds)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        void TickNotes()
        {
            if (_selfTest || _closing || _notes.Count == 0) return;
            long now = UnixNow();
            if (_nextNoteCheck > now && _nextNoteCheck <= now + 15) return;
            _nextNoteCheck = now + 15;
            if (AmbientQuiet || _fullscreenOnPetScreen) return;
            var due = _notes.FindAll(note => !note.Done && note.DueAt > 0 && note.DueAt <= now && note.NotifiedAt == 0);
            if (due.Count == 0 || ReminderQuiet(ReadReminderSettings(), now)) return;
            if (!CommitNoteChange(() => due.ForEach(note => note.NotifiedAt = now))) return;
            _nextNoteCheck = now + 15;
            string preview = due[0].Text.Length <= 100 ? due[0].Text : due[0].Text.Substring(0, 99) + "…";
            Notify("UkaDesk · 便条到期", due.Count == 1 ? preview : due.Count + " 条便条到期，请打开桌面便条查看。");
            if (!_editingNote) RefreshNotes();
        }

        List<string> ShellOptions()
        {
            var names = new List<string> { "master" };
            foreach(string key in Packs.Names)if(!names.Contains(key))names.Add(key);
            string root = Path.Combine(_root, "shell");
            if (!Directory.Exists(root)) return names;
            foreach (string folder in Directory.GetDirectories(root).OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(folder);
                if(names.Contains(name,StringComparer.OrdinalIgnoreCase) || Packs.reserved.Contains(name,StringComparer.OrdinalIgnoreCase) ||
                    name.Contains("--") || string.Equals(name, "master", StringComparison.OrdinalIgnoreCase) || name.StartsWith(".") ||
                    !File.Exists(Path.Combine(folder, "surface0.png"))) continue;
                names.Add(name);
            }
            return names;
        }

        static BitmapImage LocalBitmap(string file)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }

        static ComboBox AppearanceOptions(string name, string id, IEnumerable<string> values, int selected)
        {
            var choice = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            AutomationProperties.SetName(choice, name);
            AutomationProperties.SetAutomationId(choice, id);
            foreach (string value in values) choice.Items.Add(value);
            choice.SelectedIndex = selected;
            return choice;
        }

        void ApplyBubbleTheme()
        {
            DressBubble();
            if(BubbleReading){
                BalanceShortLine();_bubbleMeasure.Text=Displayed(_full);
                var partial=_typer!=null && _typer.IsEnabled && _typed<_textElements.Length;
                _bubbleText.Text=Displayed(partial?_full.Substring(0,_textElements[_typed]):_full);
                ArmBubbleHide();
            }
        }

        void PlayRockPaperScissors()
        {
            string[] moves = { "石头", "剪刀", "布" };
            int opponent = _rnd.Next(moves.Length);
            var choices = new Choice[moves.Length];
            for (int i = 0; i < choices.Length; i++)
            {
                int move = i;
                choices[i] = new Choice(moves[move], () =>
                {
                    int outcome = (opponent - move + moves.Length) % moves.Length;
                    string result = PackVoice ? PersonText(outcome==0?"tie":outcome==1?"win":"lose") : outcome == 0 ? "平局。……默契倒是不错。" :
                        outcome == 1 ? "邻座赢了。我会把这局记在心里。" : "这次是我赢。邻座，还来一局吗？";
                    SayWithChoices(new Line("你出" + moves[move] + "，我出" + moves[opponent] + "。\n" + result, 1),
                        new Choice("再来一局", PlayRockPaperScissors), new Choice("结束", delegate { }));
                });
            }
            SayWithChoices(PackVoice ? PersonaLine("rps",1) : new Line("猜拳吧。邻座，三、二、一。", 1), choices);
        }
    }
}
