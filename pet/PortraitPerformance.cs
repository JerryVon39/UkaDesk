using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        readonly Stopwatch _performanceTime = Stopwatch.StartNew();
        readonly Random _performanceRandom = new Random();
        // _homeSkin is the saved, editable figure. No cue ever writes the saved pose.
        ShellSkin _homeSkin;
        PortraitRig _portraitRig;
        PortraitCue _cue = PortraitCue.Home;
        long _cueStart, _blinkStart, _lastPunctuation, _lastPatTime = -10000;
        bool _blinkTwice, _autoPoses = true, _restPoses = true;
        DateTime _lastPortraitInput = DateTime.MinValue;
        long _lastLook = -20000;
        long _lastViseme = -1000;
        int _speechMouth;
        bool _inQuietPeriod;
        long _quietCheckedMinute = -1;
        int _lastGlyph;

        bool CanPerform
        {
            get { return _homeSkin != null && _homeSkin.Catalog != null && !_homeSkin.Incomplete &&
                    !_closing && IsVisible && WindowState != WindowState.Minimized && !_powerSave && !ReducePetMotion; }
        }

        static int DialogueFace(int face)
        {
            switch (face)
            {
                case 1: return 1; case 2: return 4; case 3: return 6;
                case 4: return 12; case 5: return 14; case 6: return 8;
                default: return -1;
            }
        }

        static ShellSkin CastPortrait(ShellSkin home, PortraitCue cue, int lineFace, bool changePose)
        {
            if (cue == PortraitCue.Home) return home;
            bool mini = home.Name == MiniSkin;
            string pose = home.Pose.key;
            int face = DialogueFace(lineFace);
            switch (cue)
            {
                case PortraitCue.Glance: face = 9; break;
                case PortraitCue.Hello: pose = "hello"; face = 1; break;
                case PortraitCue.TeaBreak:
                case PortraitCue.Tea: pose = "tea"; face = 11; break;
                case PortraitCue.Pat: pose = mini ? "cover" : "hug"; face = 8; break;
                case PortraitCue.Protest: pose = mini ? "hips" : "cross"; face = 4; break;
                case PortraitCue.Poke: pose = "behind"; face = 6; break;
                case PortraitCue.Hug: pose = "hug"; face = 9; break;
                case PortraitCue.Noted: pose = mini ? "behind" : "default"; face = 11; break;
                case PortraitCue.Reminder: pose = mini ? "sign" : "point"; face = 3; break;
                case PortraitCue.Finale: pose = mini ? "cheer" : "hello"; face = 2; break;
                case PortraitCue.Focus:
                case PortraitCue.Read: pose = mini ? "sit" : "read"; face = 3; break;
                case PortraitCue.Think: pose = mini ? "behind" : "think"; face = 14; break;
                case PortraitCue.Rest: pose = mini ? "knees" : "behind"; face = 15; break;
                case PortraitCue.Doze: pose = mini ? "behind" : "rub"; face = 12; break;
                case PortraitCue.Sleep: pose = mini ? "sleep" : "behind"; face = 13; break;
                case PortraitCue.Stretch: pose = mini ? "cheer" : "stretch"; face = 2; break;
                case PortraitCue.Wake: pose = mini ? "behind" : "stretch"; face = 6; break;
                case PortraitCue.Proud: pose = mini ? "hips" : "turn"; face = 10; break;
            }
            var source=Registered(RoleId(home.Name));
            PoseBinding binding;
            if(source!=null && source.motions.portraitCues.TryGetValue(cue.ToString(),out binding)){
                pose=mini?binding.mini:binding.standard;
                face=binding.expression;
            }
            return home.Variant(changePose ? pose : home.Pose.key, face);
        }

        void ChangeCue(PortraitCue cue, int lineFace = 0)
        {
            if (_homeSkin == null || _homeSkin.Catalog == null) return;
            if (!CanPerform) cue = PortraitCue.Home;
            _cue = cue;
            _lastGlyph = 0;
            _lastPunctuation = -1000;
            var skin = CastPortrait(_homeSkin, cue, lineFace, _autoPoses);
            if (skin != _activeSkin) DisplayShell(skin);
            _cueStart = _performanceTime.ElapsedMilliseconds;
            ScheduleBlink(_cueStart);
            if (_portraitRig != null) _portraitRig.Draw(0, 0, 0, 0);
        }

        void ScheduleBlink(long now)
        {
            _blinkStart = now + _performanceRandom.Next(2750, 6100);
            _blinkTwice = _performanceRandom.Next(7) == 0;
        }

        void StartPortraitLine(Line line)
        {
            var cue = _bubbleIsReminder ? PortraitCue.Reminder : line.Cue;
            if (cue == PortraitCue.Pat)
            {
                long now = _performanceTime.ElapsedMilliseconds;
                if (now - _lastPatTime < 4200) cue = PortraitCue.Protest;
                _lastPatTime = now;
            }
            _resolvedCue=cue;
            ChangeCue(cue, line.Face);
        }

        void ResetPortraitMotion()
        {
            if (_cue != PortraitCue.Home) ChangeCue(PortraitCue.Home);
            if (_portraitRig != null) _portraitRig.Draw(0, 0, 0, 0);
        }

        static bool IsIdleCue(PortraitCue cue)
        {
            return cue == PortraitCue.Read || cue == PortraitCue.Rest || cue == PortraitCue.Sleep || cue == PortraitCue.TeaBreak ||
                cue == PortraitCue.Doze || cue == PortraitCue.Focus;
        }

        // Entering the figure wakes it without needing global cursor tracking.
        void NoticePointer()
        {
            if (!CanPerform || _dragging || BubbleReading || CompanionReading || _speechPrompt != null ||
                !_autoPoses || AmbientQuiet || _inQuietPeriod || PanelOpen || _appearanceWindow != null) return;
            long now = _performanceTime.ElapsedMilliseconds;
            if (IsIdleCue(_cue))
            {
                Touch();
                ChangeCue(PortraitCue.Wake);
                _lastLook = now;
            }
            else if (_cue == PortraitCue.Home && now - _lastLook > 18000 && now > 4000 &&
                _homeSkin.Pose.key == "default" && _homeSkin.FaceChoice == 0)
            {
                _lastLook = now;
                var cursor = Mouse.GetPosition(_sprite);
                bool left = cursor.X < _sprite.ActualWidth / 2;
                if (left == (_homeSkin.Name == MiniSkin)) ChangeCue(PortraitCue.Glance);
                else ChangeCue(PortraitCue.Think);
            }
        }

        double PortraitIdleSeconds
        {
            get { return (DateTime.Now - (_lastPortraitInput > _lastTouch ? _lastPortraitInput : _lastTouch)).TotalSeconds; }
        }

        bool AutomaticRest
        {
            get { return !AssistantActive && !CompanionActive && CanPerform && _autoPoses && _restPoses && _homeSkin.Pose.key == "default"; }
        }

        static PortraitCue RestCue(double quiet, int hour)
        {
            if (quiet >= 303) return PortraitCue.Sleep;
            if (quiet >= 300) return PortraitCue.Doze;
            if (quiet >= 210) return PortraitCue.Rest;
            if (hour >= 14 && hour < 17 && quiet >= 165 && quiet < 185) return PortraitCue.TeaBreak;
            if (quiet >= 120) return PortraitCue.Read;
            return PortraitCue.Home;
        }

        // Only inspect the schedule on a minute boundary, never from the rendering clock.
        void UpdateRestingPortrait()
        {
            if (!CanPerform) { ResetPortraitMotion(); return; }
            if (BubbleReading || _dragging || _speechPrompt != null) return;
            long now = UnixNow();
            if (_quietCheckedMinute != now / 60)
            {
                _quietCheckedMinute = now / 60;
                _inQuietPeriod = ReminderQuiet(ReadReminderSettings(), now);
            }
            var next = PortraitCue.Home;
            if (AutomaticRest && _quietUntil <= now && !_inQuietPeriod && ChatterCanSpeak && !PanelOpen &&
                _appearanceWindow == null && !DeskMenuOpen)
            {
                next = _focusUntil > 0 ? PortraitCue.Focus : FocusActive ? PortraitCue.Rest :
                    RestCue(PortraitIdleSeconds, DateTime.Now.Hour);
            }
            if (_cue != next && (IsIdleCue(_cue) || _cue == PortraitCue.Home ||
                _performanceTime.ElapsedMilliseconds - _cueStart > 1300)) ChangeCue(next);
        }

        void ArticulateText()
        {
            if (_portraitRig == null || _textElements == null) return;
            int last = Math.Min(_typed, _textElements.Length);
            for (int i = _lastGlyph; i < last; i++)
            {
                char c = _full[_textElements[i]];
                if (char.IsPunctuation(c) || char.IsWhiteSpace(c) || c == '…')
                    _lastPunctuation = _performanceTime.ElapsedMilliseconds;
            }
            _lastGlyph = last;
        }

        void TickPortrait()
        {
            if (_portraitRig == null) return;
            if (!CanPerform) { ResetPortraitMotion(); return; }
            long now = _performanceTime.ElapsedMilliseconds;
            if (_cue == PortraitCue.Sleep && _speechPrompt == null)
            {
                _portraitRig.CloseMouth();
                return;
            }
            int blink = 0;
            if (now >= _blinkStart)
            {
                if (now - _blinkStart >= (_blinkTwice ? 480 : 205)) ScheduleBlink(now);
                else blink = PortraitRig.BlinkFrame(now - _blinkStart, _blinkTwice);
            }
            long elapsed = now - _cueStart;
            bool speaking = _typer != null && _typer.IsEnabled && !_bubbleIsReminder;
            bool reading = _speechPrompt != null && !BubbleReading;
            int mouth = 0;
            if (speaking || reading)
            {
                int face = _activeSkin.Expression;
                mouth = PortraitRig.LipFrame(elapsed, face == 1 || face == 2 || face == 10 || face == 11,
                    speaking && now - _lastPunctuation < 115);
            }
            if (reading && now - _lastViseme < 350) mouth = _speechMouth;
            if (_cue == PortraitCue.Sleep) blink = 0;
            _portraitRig.RenderCue(_cue, elapsed, blink, mouth);
        }

        void InstallPortraitRig()
        {
            if (_portraitRig != null) _spriteLayout.Children.Remove(_portraitRig);
            _portraitRig = null;
            _sprite.Opacity = 1;
            if (_activeSkin.Catalog == null || _activeArt == null) return;
            _portraitRig = new PortraitRig(_activeSkin);
            _spriteLayout.Children.Add(_portraitRig);
            // The original Image remains the capture target for WPF mouse events.
            _sprite.Opacity = 0;
            _overlayImgs.AddRange(_portraitRig.Layers);
        }

        // A short, isolated fitting-room rehearsal. No state, history or activity rewards.
        sealed class PortraitDemo
        {
            readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            readonly Stopwatch _clock = new Stopwatch();
            readonly Action _restore;
            readonly PortraitRig _art;
            readonly PortraitCue _cue;
            public PortraitDemo(Grid host, ShellSkin skin, PortraitCue cue, Action restore)
            {
                _restore = restore;
                _cue = cue;
                _art = new PortraitRig(CastPortrait(skin, cue, 0, true));
                host.Children.Clear();
                host.Children.Add(new Viewbox { Child = _art, Stretch = Stretch.Uniform });
                _timer.Tick += Tick;
                _clock.Start();
                _timer.Start();
            }

            void Tick(object sender, EventArgs e)
            {
                long t = _clock.ElapsedMilliseconds;
                if (t >= 2900) { Stop(); _restore(); return; }
                int mouth = t < 1750 ? PortraitRig.LipFrame(t, _cue == PortraitCue.Hello, t >= 730 && t < 940) : 0;
                _art.RenderCue(_cue, t, PortraitRig.BlinkFrame(t - 1050, false), mouth);
            }

            public void Stop()
            {
                _timer.Stop();
                _timer.Tick -= Tick;
            }
        }
    }
}
