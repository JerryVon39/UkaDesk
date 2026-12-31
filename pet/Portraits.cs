using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        const string DefaultPortrait = "default:0:0:0";
        string _portraitA = DefaultPortrait, _portraitC = DefaultPortrait;

        public sealed class PoseInfo
        {
            public string key, title;
            public int recommend;
            public int[] head, face, clip;
            public bool ownLayers;
        }

        public sealed class FaceInfo
        {
            public string title, file;
        }

        public sealed class PortraitCatalog
        {
            public PoseInfo[] poses;
            public FaceInfo[] faces;
        }

        sealed partial class ShellSkin
        {
            public PortraitCatalog Catalog;
            public bool Incomplete;
            public PoseInfo Pose;
            public int Expression, FaceChoice, MouthChoice, EyeChoice;
            public string LayerFolder;
            ShellImage _portrait;
            static readonly string[] Mouths = { "", "closed", "small", "open", "smile" };
            static readonly string[] Eyes = { "", "half", "closed" };

            void LoadPortrait(string selection)
            {
                if (Name != DutySkin && Name != MiniSkin) return;
                string file = Path.Combine(_directory, "portraits.json");
                if (!File.Exists(file)) return;
                try
                {
                    var book = new JavaScriptSerializer().Deserialize<PortraitCatalog>(File.ReadAllText(file, Encoding.UTF8));
                    if (book == null || book.poses == null || book.poses.Length == 0 || book.poses[0].key != "default" ||
                        book.faces == null || book.faces.Length != 16 ||
                        book.faces.Any(f => f == null || string.IsNullOrEmpty(f.title)) ||
                        book.poses.Any(p => p == null || string.IsNullOrEmpty(p.key) || p.recommend < 0 ||
                            p.recommend >= book.faces.Length || (p.head != null && (p.head.Length != 4 || p.face == null || p.face.Length != 4)))) return;
                    var fields = (selection ?? "").Split(':');
                    var pose = book.poses.FirstOrDefault(p => p.key == fields[0]);
                    if (pose == null) { Incomplete = true; pose = book.poses[0]; }
                    int face = Choice(fields, 1, book.faces.Length + 1);
                    int mouth = Choice(fields, 2, Mouths.Length);
                    int eyes = Choice(fields, 3, Eyes.Length);
                    // The three resting poses use a different head projection and their own hit regions.
                    var body = Image(pose.key == "default" ? "surface0.png" : "poses/" + pose.key + ".png");
                    if (body == null || body.PixelWidth != Canvas.Width || body.PixelHeight != Canvas.Height)
                    {
                        Incomplete = true;
                        pose = book.poses[0];
                        body = Image("surface0.png");
                    }
                    if (body == null) return;
                    var layers = new List<BitmapImage>();
                    if (pose.head != null)
                    {
                        Regions["head"] = Region(pose.head);
                        Regions["face"] = Region(pose.face);
                    }
                    // Use the matching artwork for the face angle. Never substitute standing features.
                    string folder = pose.ownLayers ? "layers/" + pose.key + "/" : "layers/";
                    int index = face == 0 ? pose.recommend : face - 1;
                    if (index > 0) AddLayer(layers, folder + Path.GetFileName(book.faces[index].file));
                    if (eyes > 0) AddLayer(layers, folder + "eyes-" + Eyes[eyes] + ".png");
                    if (mouth > 0) AddLayer(layers, folder + (index == 9 ? "blush-" : "") + "mouth-" + Mouths[mouth] + ".png");
                    Pose = pose;
                    Expression = index;
                    FaceChoice = face;
                    EyeChoice = eyes;
                    MouthChoice = mouth;
                    LayerFolder = folder;
                    Catalog = book;
                    _portrait = new ShellImage { Base = body, Overlays = layers.ToArray(), Slot = 0, ClipPolygon = pose.clip };
                }
                catch (Exception ex) { Log("portrait fallback: " + ex.Message); }
            }

            static int Choice(string[] fields, int i, int limit)
            {
                int value;
                return fields.Length > i && int.TryParse(fields[i], out value) && value >= 0 && value < limit ? value : 0;
            }

            static Rect Region(int[] r) { return new Rect(r[0], r[1], r[2], r[3]); }

            void AddLayer(List<BitmapImage> layers, string file)
            {
                var image = Image(file);
                if (image == null || image.PixelWidth != Canvas.Width || image.PixelHeight != Canvas.Height)
                { Incomplete = true; return; }
                layers.Add(image);
            }
        }

        sealed class PortraitPicker
        {
            readonly StackPanel _panel = new StackPanel();
            readonly ComboBox _pose, _face, _mouth, _eyes;
            string _skin;
            PortraitCatalog _book;
            bool _loading;
            public Action<string, string> Changed;

            public PortraitPicker(PetWindow owner, Panel host)
            {
                host.Children.Add(_panel);
                var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
                _panel.Children.Add(row);
                _pose = Add(owner, row, "姿势", "pose");
                _face = Add(owner, row, "表情", "face");
                _mouth = Add(owner, row, "口型", "mouth", "随表情", "闭口", "小开口", "大开口", "微笑开口");
                _eyes = Add(owner, row, "眉眼", "eyes", "随表情", "半闭", "闭眼");
                owner.UtilityButton(_panel, "还原本套默认立绘", "portrait-reset", () => {
                    if (Changed != null) Changed(_skin, DefaultPortrait);
                });
            }

            ComboBox Add(PetWindow owner, Panel row, string label, string key, params string[] options)
            {
                var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
                row.Children.Add(panel);
                owner.UtilityText(panel, label);
                var box = AppearanceOptions(label, "portrait-" + key, options, options.Length == 0 ? -1 : 0);
                panel.Children.Add(box);
                box.SelectionChanged += delegate
                {
                    if (_loading || _book == null || _pose.SelectedIndex < 0 || Changed == null) return;
                    var pose = _book.poses[_pose.SelectedIndex];
                    if (box == _pose) { Changed(_skin, pose.key + ":0:0:0"); return; }
                    Changed(_skin, pose.key + ":" + _face.SelectedIndex + ":" + _mouth.SelectedIndex + ":" + _eyes.SelectedIndex);
                };
                return box;
            }

            public void Bind(ShellSkin skin, string selection)
            {
                _book = skin.Catalog;
                _panel.Visibility = _book == null ? Visibility.Collapsed : Visibility.Visible;
                if (_book == null) { _skin = null; return; }
                _loading = true;
                try
                {
                    if (_skin != skin.Name)
                    {
                        _skin = skin.Name;
                        _pose.ItemsSource = _book.poses.Select(p => p.title).ToArray();
                        _face.ItemsSource = new[] { "推荐表情" }.Concat(_book.faces.Select(f => f.title)).ToArray();
                    }
                    var fields = selection.Split(':');
                    int index = Math.Max(0, Array.FindIndex(_book.poses, p => p.key == fields[0]));
                    _pose.SelectedIndex = index;
                    var boxes = new[] { _face, _mouth, _eyes };
                    for (int i = 0; i < boxes.Length; i++)
                    {
                        int selected;
                        boxes[i].SelectedIndex = fields.Length > i + 1 && int.TryParse(fields[i + 1], out selected) &&
                            selected >= 0 && selected < boxes[i].Items.Count ? selected : 0;
                    }
                }
                finally { _loading = false; }
            }
        }
    }
}
