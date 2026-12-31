using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // Times in milliseconds. The same drawing and timing code is used in the wardrobe and on the desktop.
        internal enum PortraitCue
        {
            Speak, Home, Glance, Hello, Tea, Pat, Protest, Poke, Hug, Noted, Reminder, Finale,
            Read, Think, Rest, Doze, Sleep, Stretch, Wake, Focus, Proud, TeaBreak
        }

        sealed partial class ShellSkin
        {
            public ShellSkin Variant(string pose, int expression)
            {
                if (Catalog == null) return this;
                int face = FaceChoice != 0 ? FaceChoice : expression + 1;
                if (pose == Pose.key && (face == FaceChoice || (face > 0 && Expression == face - 1))) return this;
                var other = new ShellSkin(_directory.TrimEnd(Path.DirectorySeparatorChar),
                    pose + ":" + face + ":" + MouthChoice + ":" + EyeChoice);
                return other.Catalog != null && !other.Incomplete ? other : this;
            }

            // Blink and lip frames are only sampled during a cue. Keep the cache local to this pose.
            public BitmapImage Detail(string part)
            {
                string key = LayerFolder + part + ".png";
                BitmapImage existing;
                if (_files.TryGetValue(key, out existing)) return existing;
                try
                {
                    string path = Path.GetFullPath(Path.Combine(_directory, key));
                    if (path.StartsWith(_directory, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                    {
                        var b = new BitmapImage();
                        b.BeginInit();
                        b.CacheOption = BitmapCacheOption.OnLoad;
                        b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                        b.DecodePixelWidth = 720;
                        b.UriSource = new Uri(path);
                        b.EndInit();
                        if (Math.Abs(b.PixelHeight - 720 * Canvas.Height / Canvas.Width) <= 1)
                        {
                            b.Freeze();
                            existing = b;
                        }
                    }
                }
                catch (Exception e) { Log("portrait part " + part + ": " + e.GetType().Name); }
                _files[key] = existing;
                return existing;
            }
        }

        // A rigid joint uses two complementary silhouettes from one drawing. The arm and head
        // turn around their own pivots, leaving the shoes, clothes and the rest of the body fixed.
        sealed class PortraitRig : Canvas
        {
            public readonly ShellSkin Skin;
            public readonly List<Image> Layers = new List<Image>();
            readonly Image _eye, _lip;
            readonly MatrixTransform _joint = new MatrixTransform();
            readonly MatrixTransform _head = new MatrixTransform();
            readonly Geometry _jointShape, _stationaryCut;
            readonly Point _pivot;
            readonly bool _wave, _mini;
            readonly string _pose;
            public int EyeFrame { get; private set; }
            public int MouthFrame { get; private set; }
            static readonly string[] LipParts = { "", "closed", "small", "open", "smile" };

            public PortraitRig(ShellSkin skin)
            {
                Skin = skin;
                _mini = skin.Name == MiniSkin;
                _pose = skin.Pose.key;
                Width = skin.Canvas.Width;
                Height = skin.Canvas.Height;
                IsHitTestVisible = false;
                var art = skin.Resolve(0);
                var body = new Image { Source = art.Base, Width = Width, Height = Height, Stretch = Stretch.Fill };
                Children.Add(body);
                _wave = _pose == "hello";
                // Coordinates are in the supplied drawings, before the DPI / desktop scale.
                if (_wave)
                {
                    _pivot = _mini ? new Point(378, 555) : new Point(322, 301);
                    _jointShape = Geometry.Parse(_mini
                        ? "M264,405 L390,405 398,481 428,466 437,495 400,551 352,570 260,523 Z"
                        : "M254,153 L367,153 390,218 388,277 350,303 295,303 254,278 Z");
                }
                else if (!skin.Pose.ownLayers && _pose != "rub" && _pose != "stretch" &&
                    _pose != "think" && _pose != "cover" && _pose != "cheer" && _pose != "sign" &&
                    !(_mini && _pose == "default"))
                {
                    _pivot = _mini ? new Point(630, 520) : new Point(516, 260);
                    _jointShape = Geometry.Parse(_mini
                        ? "M285,0 L958,0 958,510 694,510 677,502 645,515 615,523 586,522 490,524 285,518 Z"
                        : "M365,0 L650,0 650,262 557,262 544,248 530,254 513,265 501,271 490,267 470,265 365,276 Z");
                }
                if (_jointShape != null)
                {
                    _jointShape.Freeze();
                    // Leave a few pixels of overlap at the wrist / neck for the joint.
                    Geometry cut;
                    if (_wave)
                    {
                        var wrist = _jointShape.Clone();
                        wrist.Transform = new TranslateTransform(0, _mini ? -8 : -4);
                        cut = wrist;
                    }
                    else
                    {
                        var neck = Geometry.Parse(_mini
                            ? "M607,516 L674,493 676,530 607,530 Z"
                            : "M490,262 L500,265 519,258 544,241 544,275 490,275 Z");
                        cut = new CombinedGeometry(GeometryCombineMode.Exclude, _jointShape, neck);
                    }
                    _stationaryCut = cut;
                    body.Clip = new CombinedGeometry(GeometryCombineMode.Exclude,
                        new RectangleGeometry(new Rect(0, 0, Width, Height)), cut);
                    Children.Add(new Image { Source = art.Base, Width = Width, Height = Height,
                        Stretch = Stretch.Fill, Clip = _jointShape, RenderTransform = _joint });
                }
                foreach (var overlay in art.Overlays) Layers.Add(Part(art, overlay));
                _eye = Part(art, null);
                _lip = Part(art, null);
            }

            Image Part(ShellImage art, BitmapImage source)
            {
                var image = art.OverlayImage(source, Stretch.Fill);
                image.Width = Width;
                image.Height = Height;
                image.RenderTransform = _head;
                Children.Add(image);
                return image;
            }

            public Point ArtworkPoint(Point p)
            {
                if (_jointShape == null || _joint.Matrix.IsIdentity) return p;
                Matrix m = _joint.Matrix;
                m.Invert();
                var before = m.Transform(p);
                if (_jointShape.FillContains(before)) return before;
                return _stationaryCut.FillContains(p) ? new Point(-1, -1) : p;
            }

            public void Draw(int eye, int mouth, double angle, double drop)
            {
                if (EyeFrame != eye)
                {
                    _eye.Source = eye == 0 ? null : Skin.Detail(eye == 1 ? "eyes-half" : "eyes-closed");
                    EyeFrame = eye;
                }
                if (MouthFrame != mouth)
                {
                    _lip.Source = mouth == 0 ? null :
                        Skin.Detail((Skin.Expression == 9 ? "blush-" : "") + "mouth-" + LipParts[mouth]);
                    MouthFrame = mouth;
                }
                if (_jointShape == null) return;
                var m = Matrix.Identity;
                if (angle != 0) m.RotateAt(angle, _pivot.X, _pivot.Y);
                if (!_wave && drop != 0) m.Translate(0, drop * (_mini ? 1.65 : 1));
                if (_joint.Matrix != m)
                {
                    _joint.Matrix = m;
                    if (!_wave) _head.Matrix = m;
                }
            }

            // Horizontal eye closures and mouth articulation have separate clocks. Punctuation
            // holds the closed pose. A manually chosen layer is always authoritative.
            public static int LipFrame(long elapsed, bool smile, bool pause)
            {
                if (pause) return 1;
                int phase = (int)((elapsed / 85) % 10);
                if (phase == 0 || phase == 3 || phase == 6 || phase == 8) return 2;
                if (phase == 4 || phase == 9) return 1;
                return smile && phase != 5 ? 4 : 3;
            }

            public static int BlinkFrame(long elapsed, bool twice)
            {
                if (twice && elapsed >= 275) elapsed -= 275;
                if (elapsed < 0 || elapsed >= 205) return 0;
                return elapsed < 52 || elapsed >= 147 ? 1 : 2;
            }

            static double Arc(double ms, double length)
            {
                if (ms <= 0 || ms >= length) return 0;
                double x = Math.Sin(Math.PI * ms / length);
                return x * x;
            }

            public void CloseMouth()
            {
                if (MouthFrame == 0) return;
                _lip.Source = null;
                MouthFrame = 0;
            }

            public void RenderCue(PortraitCue cue, long elapsed, int blink, int mouth)
            {
                double angle = 0, drop = 0;
                bool asleep = Skin.Expression == 13 || Skin.Expression == 2 || Skin.Expression == 10 ||
                    (_pose == "sleep" && Skin.Expression == 0);
                if (asleep) blink = 0;
                if (_wave)
                {
                    if ((cue == PortraitCue.Hello || cue == PortraitCue.Finale) && elapsed < 1340)
                        angle = (Math.Sin(elapsed * 2 * Math.PI / 480) - 0.36) * (_mini ? 8 : 10)
                            * Math.Min(1, Math.Min(elapsed, 1340 - elapsed) / 180.0);
                }
                else if (cue == PortraitCue.Noted || cue == PortraitCue.Pat || cue == PortraitCue.Tea || cue == PortraitCue.TeaBreak)
                {
                    double beat = Arc(elapsed, 500) + 0.38 * Arc(elapsed - 480, 355);
                    drop = 9 * beat;
                    angle = -3.5 * beat;
                    if (cue == PortraitCue.Pat && elapsed > 125 && elapsed < 430) blink = 2;
                }
                else if (cue == PortraitCue.Doze)
                {
                    drop = 8 * Arc(elapsed, 1420);
                    angle = -4 * Arc(elapsed, 1420);
                    if (elapsed > 180 && elapsed < 1210) blink = elapsed < 310 || elapsed > 1090 ? 1 : 2;
                }
                else if (cue == PortraitCue.Protest)
                    angle = 3 * Math.Sin(elapsed * Math.PI / 185) * Arc(elapsed, 760);
                else if (cue == PortraitCue.Think || cue == PortraitCue.Glance || cue == PortraitCue.Poke || cue == PortraitCue.Hug)
                    angle = 4.5 * Arc(elapsed, 1340);
                if (Skin.EyeChoice != 0) blink = 0;
                if (Skin.MouthChoice != 0) mouth = 0;
                Draw(blink, mouth, angle, drop);
            }
        }
    }
}
