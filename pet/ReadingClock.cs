using System;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // One timeline per reader. A render and a fallback timer both consult
        // the same deadline, so neither can deliver a glyph twice. The timer
        // keeps the line progressing if composition is suspended (e.g. hidden).
        sealed class ReadingClock
        {
            readonly DispatcherTimer timer;
            readonly Func<double> advance;
            bool onRender, busy;
            int revision;
            double due;
            static double Now { get { return Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency); } }

            public ReadingClock(DispatcherTimer fallback, Func<double> step)
            {
                timer = fallback;
                advance = step;
                timer.Tick += Pulse;
            }

            public void Start(double duration, bool useRendering)
            {
                Stop();
                due = Now + duration;
                if (useRendering) {
                    CompositionTarget.Rendering += Pulse;
                    onRender = true;
                }
                Schedule();
                timer.Start();
            }

            void Schedule()
            {
                timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(due - Now)));
            }

            void Pulse(object sender, EventArgs args)
            {
                if (busy || !timer.IsEnabled) return;
                double now = Now;
                if (now < due) {
                    if (sender == timer) Schedule();
                    return;
                }
                int active = revision;
                busy = true;
                try {
                    double delay = advance();
                    if (revision != active) return;
                    if (delay <= 0) { Stop(); return; }
                    // Correct normal timer jitter against elapsed time. After a
                    // long stall keep each glyph readable, never burst mouth
                    // commands. Commas/periods retain their intentional pauses.
                    double slack = delay >= 90 ? 0 : Math.Min(22, delay * .45);
                    due = Math.Max(due + delay, now + delay - slack);
                    Schedule();
                } finally { busy = false; }
            }

            public void Stop()
            {
                ++revision;
                timer.Stop();
                if (onRender) {
                    CompositionTarget.Rendering -= Pulse;
                    onRender = false;
                }
            }
        }

        ReadingClock _lineClock;
        void StopTyping()
        {
            if (_lineClock != null) _lineClock.Stop();
        }

        void StartTyping()
        {
            if (_lineClock == null) {
                _typer = new DispatcherTimer();
                _lineClock = new ReadingClock(_typer, AdvanceTyping);
            }
            _lineClock.Start(TextInterval().TotalMilliseconds, !_powerSave && !ReducePetMotion);
        }

        double AdvanceTyping()
        {
            if (_typed >= _textElements.Length || ReducePetMotion) {
                CompleteBubbleText();
                return 0;
            }
            int step = Math.Max(1, (int)Math.Ceiling(_textElements.Length / 120.0));
            _typed = Math.Min(_textElements.Length, _typed + step);
            ArticulateText();
            bool last = _typed == _textElements.Length;
            if (last && !(LiveRole && _mouthEnabled)) {
                CompleteBubbleText();
                return 0;
            }
            _bubbleText.Text = Displayed(last ? _full : _full.Substring(0, _textElements[_typed]));
            UpdateTextMouth();
            return TextInterval().TotalMilliseconds;
        }
    }
}
