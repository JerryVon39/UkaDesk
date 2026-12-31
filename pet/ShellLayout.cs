using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        static readonly string[] ShellFaces = { "normal", "happy", "sad", "surprise", "sleepy", "think", "bashful" };
        static readonly string[] ShellFaceLabels = { "平静", "微笑", "不悦", "惊讶", "困倦", "思考", "害羞" };
        static readonly string[] ShellRegions = { "face", "head", "body" };
        const byte HitAlpha = 24;

        Canvas _spriteLayout;
        ShellSkin _activeSkin;
        ShellImage _activeArt;
        Rect _spriteBounds = Rect.Empty;
        readonly ScaleTransform _gestureScale = new ScaleTransform();
        DispatcherTimer _drowsyTimer;
        int _faceBeforeDrowsy;
        bool _drowsyShown;

        enum PetGesture { Nod, Drowsy, Pat }

        static int GestureFace(PetGesture gesture)
        {
            return FaceIndex(gesture == PetGesture.Drowsy ? "sleepy" : gesture == PetGesture.Pat ? "bashful" : "happy");
        }

        static void AnimateGesture(ScaleTransform scale, PetGesture gesture)
        {
            int down = gesture == PetGesture.Drowsy ? 260 : 140;
            int up = gesture == PetGesture.Drowsy ? 620 : 320;
            double depth = gesture == PetGesture.Nod ? 0.024 : 0.014;
            var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(1 - depth, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(down))));
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(up))));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }

        void PlayPetGesture(PetGesture gesture)
        {
            if (HasPlayer) return;
            if (ReducePetMotion || _powerSave || !IsVisible || _dragging) return;
            if (_portraitRig != null) return;
            _hopT = -1;
            _offset.Y = 0;
            _gestureScale.ScaleY = 1;
            AnimateGesture(_gestureScale, gesture);
        }

        void EndDrowsy()
        {
            if (_drowsyTimer == null || !_drowsyTimer.IsEnabled) return;
            _drowsyTimer.Stop();
            _gestureScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            SetFace(_faceBeforeDrowsy);
        }

        void TryDrowsy()
        {
            if (_homeSkin != null && _homeSkin.Catalog != null) { UpdateRestingPortrait(); return; }
            if (_drowsyShown || _powerSave || !_idleChatter || (DateTime.Now - _lastTouch).TotalMinutes < 5 ||
                !ChatterCanSpeak || PanelOpen || (ContextMenu != null && ContextMenu.IsOpen) || AmbientDialogueQuiet) return;
            _drowsyShown = true;
            if (HasPlayer) { if (_restPoses) PlayMappedGesture("rest"); return; }
            _faceBeforeDrowsy = _curFace;
            SetFace(GestureFace(PetGesture.Drowsy));
            PlayPetGesture(PetGesture.Drowsy);
            if (_drowsyTimer == null)
            {
                _drowsyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
                _drowsyTimer.Tick += delegate { EndDrowsy(); };
            }
            _drowsyTimer.Start();
        }

        static int FaceIndex(string name)
        {
            return Math.Max(0, Array.IndexOf(ShellFaces, name));
        }

        static int FallbackFace(int index)
        {
            if (index == 4) return 2;
            if (index == 6) return 1;
            return 0;
        }

        sealed class ShellImage
        {
            public BitmapImage Base;
            public BitmapImage[] Overlays;
            public int Slot;
            public AlphaMask Mask;
            public int[] ClipPolygon;

            // Keep a hand touching the cheek or chin in front of the face layers.
            public Image OverlayImage(BitmapImage layer, Stretch stretch)
            {
                var image = new Image { Source = layer, Stretch = stretch, IsHitTestVisible = false };
                if (ClipPolygon != null && ClipPolygon.Length >= 6 && ClipPolygon.Length % 2 == 0)
                    image.SizeChanged += delegate
                    {
                        var path = new StreamGeometry();
                        using (var ctx = path.Open())
                        {
                            for (int i = 0; i < ClipPolygon.Length; i += 2)
                            {
                                var point = new Point(ClipPolygon[i] * image.ActualWidth / Base.PixelWidth,
                                    ClipPolygon[i + 1] * image.ActualHeight / Base.PixelHeight);
                                if (i == 0) ctx.BeginFigure(point, true, true);
                                else ctx.LineTo(point, true, false);
                            }
                        }
                        path.Freeze();
                        image.Clip = path;
                    };
                return image;
            }
        }

        sealed partial class ShellSkin
        {
            readonly string _directory;
            public readonly string Name;
            readonly Dictionary<string, object> _faces;
            readonly Dictionary<string, BitmapImage> _files = new Dictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<int, ShellImage> _art = new Dictionary<int, ShellImage>();
            public readonly Dictionary<string, Rect> Regions = new Dictionary<string, Rect>();
            public readonly Size Canvas = Size.Empty;
            public readonly string MouthFile;
            public readonly Rect MouthRect = Rect.Empty;

            readonly bool _packArt;
            public ShellSkin(string directory, string selection = DefaultPortrait, string registeredName = null)
            {
                _packArt=registeredName!=null;
                Name = registeredName??Path.GetFileName(directory);
                _directory = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var file = Path.Combine(_directory, "faces.json");
                if (!File.Exists(file)) return;
                try
                {
                    if(_packArt)file=LocalFile(_directory,"faces.json");
                    var manifest = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }
                        .Deserialize<Dictionary<string, object>>(File.ReadAllText(file, Encoding.UTF8));
                    var canvas = AsList(Value(manifest, "canvas"));
                    double width, height;
                    if (canvas != null && canvas.Count == 2 && Number(canvas[0], out width) && Number(canvas[1], out height) &&
                        width > 0 && height > 0) Canvas = new Size(width, height);
                    var rows = AsList(Value(manifest, "regions"));
                    if (rows != null) foreach (var row in rows)
                    {
                        var region = row as Dictionary<string, object>;
                        string name = Str(Value(region, "name"));
                        Rect rect;
                        if (name.Length > 0 && ReadRect(Value(region, "rect"), out rect)) Regions[name] = rect;
                    }
                    var mouth = Value(manifest, "mouth") as Dictionary<string, object>;
                    MouthFile = Str(Value(mouth, "src"));
                    Rect clip;
                    if (ReadRect(Value(mouth, "rect"), out clip)) MouthRect = clip;
                    _faces = Value(manifest, "faces") as Dictionary<string, object>;
                }
                catch (Exception ex) { Log("shell manifest: " + ex.Message); }
                if(!_packArt)LoadPortrait(selection);
            }

            static object Value(Dictionary<string, object> obj, string key)
            {
                object value;
                return obj != null && obj.TryGetValue(key, out value) ? value : null;
            }

            static bool Number(object value, out double number)
            {
                return double.TryParse(Str(value), NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
                    !double.IsNaN(number) && !double.IsInfinity(number);
            }

            static bool ReadRect(object value, out Rect rect)
            {
                rect = Rect.Empty;
                var list = AsList(value);
                double x, y, w, h;
                if (list == null || list.Count != 4 || !Number(list[0], out x) || !Number(list[1], out y) ||
                    !Number(list[2], out w) || !Number(list[3], out h) || x < 0 || y < 0 || w <= 0 || h <= 0) return false;
                rect = new Rect(x, y, w, h);
                return true;
            }

            public BitmapImage Image(string file)
            {
                if (string.IsNullOrEmpty(file)) return null;
                BitmapImage loaded;
                if (_files.TryGetValue(file, out loaded)) return loaded;
                try
                {
                    if(_packArt && !file.EndsWith(".png",StringComparison.OrdinalIgnoreCase))return null;
                    var path = _packArt?LocalFile(_directory,file):Path.GetFullPath(Path.Combine(_directory, file));
                    if (path.StartsWith(_directory, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                    {
                        loaded = LocalBitmap(path);
                        if (loaded.PixelWidth > 4096 || loaded.PixelHeight > 4096) loaded = null;
                    }
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch (Exception ex) { Log("shell image: " + ex.GetType().Name); }
                _files[file] = loaded;
                return loaded;
            }

            ShellImage ReadArt(int slot)
            {
                ShellImage art;
                if (_art.TryGetValue(slot, out art)) return art;
                var face = Value(_faces, ShellFaces[slot]) as Dictionary<string, object>;
                var image = Image(Str(Value(face, "base")));
                var overlays = image == null ? null : AsList(Value(face, "overlay"));
                var layers = new List<BitmapImage>();
                if (overlays != null) foreach (var layer in overlays)
                {
                    var bitmap = Image(Str(Value(layer as Dictionary<string, object>, "src")));
                    if (bitmap != null) layers.Add(bitmap);
                }
                if (image == null) image = Image("surface" + slot + ".png");
                int shown = object.Equals(Value(face, "fallback"), true) ? FallbackFace(slot) : slot;
                art = image == null ? null : new ShellImage { Base = image, Overlays = layers.ToArray(), Slot = shown };
                _art[slot] = art;
                return art;
            }

            public ShellImage Resolve(int slot)
            {
                return _portrait ?? ReadArt(slot) ?? ReadArt(FallbackFace(slot)) ?? ReadArt(0);
            }

            public Size CanvasFor(ShellImage art)
            {
                return Canvas.IsEmpty ? new Size(art.Base.PixelWidth, art.Base.PixelHeight) : Canvas;
            }
        }

        // Keep "master" as the saved automatic choice. Explicit skins never follow scale.
        const string DutySkin = "tiara-a", MiniSkin = "tiara-c";

        static string PortraitFor(string name, double scale)
        {
            var view=RegisteredView(name);
            if(view!=null&&view.automatic!=null)
                return Math.Round(scale,3)<view.automatic.threshold?view.automatic.half:view.automatic.full;
            if(name!="master" || (view!=null&&!String.IsNullOrEmpty(view.art)))return name;
            return Math.Round(scale, 3) < 0.70 ? MiniSkin : DutySkin;
        }

        ShellSkin OpenShellSkin(string name, double? scale = null, AppearanceDraft draft = null)
        {
            string actual = PortraitFor(name, scale ?? _scale);
            string a = draft == null ? _portraitA : draft.PortraitA;
            string c = draft == null ? _portraitC : draft.PortraitC;
            var declared=RegisteredView(actual);
            if(declared!=null && !String.IsNullOrEmpty(declared.art))
                return new ShellSkin(declared.ArtDirectory,DefaultPortrait,actual);
            var skin = new ShellSkin(Path.Combine(_root, "shell", actual), actual == MiniSkin ? c : a);
            if (name != "master" || skin.Resolve(0) != null) return skin;
            if (actual == MiniSkin)
            {
                skin = new ShellSkin(Path.Combine(_root, "shell", DutySkin), a);
                if (skin.Resolve(0) != null) return skin;
            }
            return new ShellSkin(Path.Combine(_root, "shell", "master"));
        }

        void LoadShell()
        {
            var skin = OpenShellSkin(_shellName);
            if (_shellName != "master" && skin.Resolve(0) == null)
            {
                _parkedShell=_shellName;_shellName = "master";
                skin = OpenShellSkin(_shellName);
            }
            UseShellSkin(skin);
        }

        void UseShellSkin(ShellSkin skin)
        {
            ChooseRole(skin.Name);
            _homeSkin = skin;
            _cue = PortraitCue.Home;
            _cueStart = _performanceTime.ElapsedMilliseconds;
            ScheduleBlink(_cueStart);
            DisplayShell(skin);
            SyncLocalSkin();
        }

        void DisplayShell(ShellSkin skin)
        {
            _activeSkin = skin;
            _mouthImg.Source = skin.Image(string.IsNullOrEmpty(skin.MouthFile) ? "talk.png" : skin.MouthFile);
            SetFace(_curFace);
            Log("shell=" + _shellName + " portrait=" + skin.Name);
        }

        void SetFace(int slot)
        {
            _curFace = slot >= 0 && slot < ShellFaces.Length ? slot : 0;
            if (_activeSkin == null) return;
            var next = _activeSkin.Resolve(_curFace);
            if (next != null && next == _activeArt) return;
            _activeArt = next;
            if (_portraitRig == null) foreach (var overlay in _overlayImgs) _spriteLayout.Children.Remove(overlay);
            _overlayImgs.Clear();
            _sprite.Source = _activeArt == null ? null : _activeArt.Base;
            InstallPortraitRig();
            if (HasPlayer && _activeSkin == _homeSkin && PlayerIndex(_homeSkin.Name) == _localIdx) _sprite.Opacity=0;
            if (_portraitRig == null && _activeArt != null) foreach (var layer in _activeArt.Overlays)
            {
                var image = _activeArt.OverlayImage(layer, Stretch.Fill);
                image.SnapsToDevicePixels = true;
                _spriteLayout.Children.Add(image);
                _overlayImgs.Add(image);
            }
            ApplySpriteLayout();
            Mouth(_typer != null && _typer.IsEnabled);
        }

        void Mouth(bool talking)
        {
            if (_portraitRig != null)
            {
                _mouthImg.Visibility = Visibility.Collapsed;
                if (!talking) _portraitRig.CloseMouth();
                return;
            }
            // 未声明口型的旧套装可能用了整张 talk.png，只在平静表情时覆盖。
            bool safeLayer = _activeSkin != null && (_curFace == 0 || !string.IsNullOrEmpty(_activeSkin.MouthFile));
            if (_mouthImg != null)
                _mouthImg.Visibility = talking && safeLayer && _mouthImg.Source != null ? Visibility.Visible : Visibility.Collapsed;
        }

        sealed class AlphaMask
        {
            public int Width, Height;
            public byte[] Pixels;
            public double FootX, Bottom, HalfWidth;

            public AlphaMask(ShellImage art)
            {
                Width = art.Base.PixelWidth;
                Height = art.Base.PixelHeight;
                Pixels = new byte[Width * Height];
                foreach (var layer in new[] { art.Base }.Concat(art.Overlays))
                {
                    if (layer.PixelWidth != Width || layer.PixelHeight != Height) continue;
                    var bitmap = new FormatConvertedBitmap(layer, PixelFormats.Bgra32, null, 0);
                    var bgra = new byte[Pixels.Length * 4];
                    bitmap.CopyPixels(bgra, Width * 4, 0);
                    for (int i = 0; i < Pixels.Length; i++)
                        Pixels[i] += (byte)((255 - Pixels[i]) * bgra[i * 4 + 3] / 255);
                }

                int top = Height, bottom = 0, left = Width, right = 0;
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++)
                        if (Pixels[y * Width + x] > HitAlpha)
                        {
                            top = Math.Min(top, y);
                            bottom = Math.Max(bottom, y + 1);
                            left = Math.Min(left, x);
                            right = Math.Max(right, x + 1);
                        }
                if (bottom == 0) { Bottom = Height; FootX = HalfWidth = Width / 2.0; return; }
                int footLeft = Width, footRight = 0;
                int firstFootRow = bottom - Math.Max(1, (bottom - top) / 20);
                for (int y = firstFootRow; y < bottom; y++)
                    for (int x = left; x < right; x++)
                        if (Pixels[y * Width + x] > HitAlpha)
                        {
                            footLeft = Math.Min(footLeft, x);
                            footRight = Math.Max(footRight, x + 1);
                        }
                FootX = (footLeft + footRight) / 2.0;
                Bottom = bottom;
                HalfWidth = Math.Max(FootX - left, right - FootX);
            }
        }

        static void PlaceSpriteLayer(Image image, Rect bounds)
        {
            Canvas.SetLeft(image, bounds.X);
            Canvas.SetTop(image, bounds.Y);
            image.Width = bounds.Width;
            image.Height = bounds.Height;
        }

        void ApplySpriteLayout()
        {
            _gestureScale.CenterX = ScaledW / 2;
            _gestureScale.CenterY = ScaledH;
            if (_activeArt == null) { _spriteBounds = Rect.Empty; return; }
            var mask = _activeArt.Mask ?? (_activeArt.Mask = new AlphaMask(_activeArt));
            double scale = Math.Min(ScaledH / mask.Height, ScaledW / Math.Max(mask.Width, mask.HalfWidth * 2));
            _spriteBounds = new Rect(ScaledW / 2 - mask.FootX * scale, ScaledH - mask.Bottom * scale,
                mask.Width * scale, mask.Height * scale);
            PlaceSpriteLayer(_sprite, _spriteBounds);
            PlaceSpriteLayer(_mouthImg, _spriteBounds);
            if (_portraitRig == null)
            {
                foreach (var overlay in _overlayImgs) PlaceSpriteLayer(overlay, _spriteBounds);
            }
            else
            {
                Canvas.SetLeft(_portraitRig, _spriteBounds.Left);
                Canvas.SetTop(_portraitRig, _spriteBounds.Top);
                _portraitRig.RenderTransform = new ScaleTransform(scale, scale);
            }
            var canvas = _activeSkin.CanvasFor(_activeArt);
            var clip = _activeSkin.MouthRect;
            _mouthImg.Clip = clip.IsEmpty ? null : new RectangleGeometry(new Rect(
                clip.X * _spriteBounds.Width / canvas.Width, clip.Y * _spriteBounds.Height / canvas.Height,
                clip.Width * _spriteBounds.Width / canvas.Width, clip.Height * _spriteBounds.Height / canvas.Height));
            PositionBubble();
        }

        double BubbleAnchorX()
        {
            if (HasPlayer) return _desktopMovie.FaceX * ScaledW;
            if (_activeArt == null || _spriteBounds.IsEmpty) return ScaledW / 2;
            Rect head;
            if (!_activeSkin.Regions.TryGetValue("head", out head)) return ScaledW / 2;
            double x = (head.X + head.Width / 2) / _activeSkin.CanvasFor(_activeArt).Width;
            return Math.Max(0, Math.Min(ScaledW, _spriteBounds.X + _spriteBounds.Width * x));
        }

        bool IsOpaque(double x, double y)
        {
            if (HasPlayer) return PlayerHit(new Point(x,y)) != "none";
            if (_activeArt == null || _spriteBounds.IsEmpty || x < 0 || y < 0 ||
                x >= _spriteBounds.Width || y >= _spriteBounds.Height) return false;
            var mask = _activeArt.Mask;
            var source = new Point(x * mask.Width / _spriteBounds.Width, y * mask.Height / _spriteBounds.Height);
            if (_portraitRig != null) source = _portraitRig.ArtworkPoint(source);
            if (source.X < 0 || source.Y < 0 || source.X >= mask.Width || source.Y >= mask.Height) return false;
            return mask.Pixels[(int)source.Y * mask.Width + (int)source.X] > HitAlpha;
        }

        string RegionAt(Point point)
        {
            if (HasPlayer) return PlayerHit(point);
            if (!IsOpaque(point.X, point.Y)) return "none";
            var canvas = _activeSkin.CanvasFor(_activeArt);
            var art = new Point(point.X * canvas.Width / _spriteBounds.Width, point.Y * canvas.Height / _spriteBounds.Height);
            if (_portraitRig != null) art = _portraitRig.ArtworkPoint(art);
            foreach (string key in ShellRegions)
            {
                Rect region;
                if (_activeSkin.Regions.TryGetValue(key, out region) && region.Contains(art)) return key;
            }
            return _activeSkin.Regions.Count == 0 && art.Y < canvas.Height * 0.26 ? "head" : "body";
        }
    }
}
