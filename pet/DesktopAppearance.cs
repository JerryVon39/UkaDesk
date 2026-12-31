using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Web.Script.Serialization;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        static readonly string[] WindowLayers = { "top", "normal", "bottom" };
        string _previousShellName;
        bool _appearanceSavePending;

        sealed class AppearanceDraft
        {
            public string Shell, Layer, PortraitA, PortraitC;
            public double Scale;
            public int Theme, TextSize, BubbleTime, Rate, Follow;
            public bool ReduceMotion, HideFullscreen, Recall;

            public bool SameAppearance(AppearanceDraft other)
            {
                return Rate == other.Rate && Follow == other.Follow && PortraitA == other.PortraitA && PortraitC == other.PortraitC &&
                    Shell == other.Shell && Layer == other.Layer && Theme == other.Theme && TextSize == other.TextSize &&
                    BubbleTime == other.BubbleTime && ReduceMotion == other.ReduceMotion &&
                    HideFullscreen == other.HideFullscreen && Recall == other.Recall;
            }
        }

        AppearanceDraft CurrentAppearance()
        {
            return new AppearanceDraft
            {
                Shell = _shellName, Layer = _layer, Scale = _requestedScale, Rate=_playerFps, Follow=_followMode,
                PortraitA = _portraitA, PortraitC = _portraitC,
                Theme = _bubbleThemeIndex, TextSize = _bubbleSizeIndex, BubbleTime = _bubbleTimeIndex,
                ReduceMotion = _reduceMotion, HideFullscreen = _hideFullscreen, Recall = _recallKeyEnabled
            };
        }

        void SetAppearanceOptions(AppearanceDraft draft, string previousShell)
        {
            SetLivePreferences(draft);
            _previousShellName = previousShell;
            _portraitA = draft.PortraitA;
            _portraitC = draft.PortraitC;
            _bubbleThemeIndex = draft.Theme;
            _bubbleSizeIndex = draft.TextSize;
            bool delayChanged = _bubbleTimeIndex!=draft.BubbleTime;
            _bubbleTimeIndex = draft.BubbleTime;
            if(delayChanged && _seq!=null)ArmSequence();
            _reduceMotion = draft.ReduceMotion;
            _hideFullscreen = draft.HideFullscreen;
            _recallKeyEnabled = draft.Recall;
        }

        void ShowAppearance(AppearanceDraft draft, ShellSkin skin, string previousShell)
        {
            bool portraitChanged = _portraitA != draft.PortraitA || _portraitC != draft.PortraitC;
            SetAppearanceOptions(draft, previousShell);
            if (_shellName != draft.Shell || portraitChanged)
            {
                _shellName = draft.Shell;
                UseShellSkin(skin);
            }
            if (_layer != draft.Layer)
            {
                _layer = draft.Layer;
                if (_recallLayerTimer != null) _recallLayerTimer.Stop();
                ApplyLayer();
            }
            if (!_scaleFromEnv) ApplyScale(draft.Scale, false, false);
            ApplyRecallHotkey(new WindowInteropHelper(this).Handle);
            ApplyBubbleTheme();
            UpdateLayout();
            if (BubbleReading) ApplyHeight(true);
            SnapIntoWorkArea();
            AnnounceBinding();
        }

        AppearanceDraft ReadSavedAppearance(JavaScriptSerializer serializer, Dictionary<string, object> settings, out string previousShell,bool explicitChoice=false)
        {
            previousShell = null;
            var value = settings == null ? null : StateValue<Dictionary<string, object>>(serializer, settings, "desktop_appearance");
            if (value == null) return null;
            string layer = StateValue<string>(serializer, value, "layer");
            string shell = StateValue<string>(serializer, value, "shell");
            if (!WindowLayers.Contains(layer) || string.IsNullOrEmpty(shell)) return null;
            var options = ShellOptions();
            bool missing=!options.Contains(shell);
            if(missing && !explicitChoice)_parkedShell=shell;
            bool parked=!explicitChoice && shell==_parkedShell;
            string effective=missing || parked?"master":shell;
            string previous = StateValue<string>(serializer, value, "previous_shell");
            previousShell = options.Contains(previous) && previous != effective ? previous : null;
            return new AppearanceDraft
            {
                Shell = effective, Rate=_playerFps, Follow=_followMode,
                PortraitA = StateValue<string>(serializer, value, "portrait_a") ?? DefaultPortrait,
                PortraitC = StateValue<string>(serializer, value, "portrait_c") ?? DefaultPortrait,
                Layer = layer,
                Scale = ValidScale(StateValue<double>(serializer, settings, "pet_scale")),
                Theme = ReadTheme(value,"theme"),
                TextSize = Math.Max(0, Math.Min(BubbleFontFactors.Length - 1, StateValue<int>(serializer, value, "size"))),
                BubbleTime = Math.Max(0, Math.Min(3, StateValue<int>(serializer, value, "bubble_time"))),
                ReduceMotion = StateValue<bool>(serializer, value, "reduce_motion"),
                HideFullscreen = StateValue<bool>(serializer, value, "hide_fullscreen"),
                Recall = StateValue<bool>(serializer, value, "recall_hotkey")
            };
        }

        void LoadSavedAppearance(JavaScriptSerializer serializer, Dictionary<string, object> settings)
        {
            string previous;
            var saved = ReadSavedAppearance(serializer, settings, out previous);
            if (saved == null) return;
            _shellName = saved.Shell;
            _layer = saved.Layer;
            SetAppearanceOptions(saved, previous);
        }

        bool ApplySavedAppearance(JavaScriptSerializer serializer, Dictionary<string, object> settings)
        {
            string previous;
            var saved = ReadSavedAppearance(serializer, settings, out previous);
            if (saved == null || (saved.SameAppearance(CurrentAppearance()) && previous == _previousShellName)) return false;
            var skin = OpenShellSkin(saved.Shell, _scaleFromEnv ? _scale : ClampScale(saved.Scale), saved);
            if (skin.Resolve(0) == null)
            {
                _parkedShell=saved.Shell;
                saved.Shell = "master";
                skin = OpenShellSkin(saved.Shell, _scaleFromEnv ? _scale : ClampScale(saved.Scale), saved);
            }
            ShowAppearance(saved, skin, previous);
            SaveState();
            TickDesktopVisibility();
            return true;
        }

        void SaveAppearance(AppearanceDraft draft, ShellSkin skin, string previousShell, bool saveScale, Action<string> done)
        {
            if (_selfTest || _closing || _profilesReadError) { done("本机设置暂时无法保存。"); return; }
            if (_settingsWritePending || _settingsPatch.Count > 0)
            {
                done("还有设置正在保存，请稍后重试。");
                return;
            }
            var serializer = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
            var payload = new Dictionary<string, object> {
                { "appearance", new {
                    shell = draft.Shell, previous_shell = previousShell, layer = draft.Layer,
                    portrait_a = draft.PortraitA, portrait_c = draft.PortraitC,
                    theme = draft.Theme, size = draft.TextSize, bubble_time = draft.BubbleTime,
                    reduce_motion = draft.ReduceMotion, hide_fullscreen = draft.HideFullscreen, recall_hotkey = draft.Recall
                } }
            };
            if (!_scaleFromEnv) payload["fallback_scale"] = Math.Round(_requestedScale, 2);
            saveScale = saveScale && !_scaleFromEnv;
            if (saveScale) payload["pet_scale"] = Math.Round(draft.Scale, 2);
            _appearanceSavePending = true;
            string body = serializer.Serialize(payload);
            Action<string> completed = raw =>
            {
                string error = "外观未能保存。当前外观未更改，草稿仍可重试。";
                try
                {
                    var reply = ReadProgressResponse(serializer, raw);
                    Dictionary<string, object> settings;
                    if (reply != null && StateValue<bool>(serializer, reply, "ok"))
                        settings = StateValue<Dictionary<string, object>>(serializer, reply, "settings");
                    else
                    {
                        // A lost response can follow a successful disk write.
                        string file = Path.Combine(_root, "data", "settings.json");
                        settings = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(file, Encoding.UTF8));
                    }
                    string previous;
                    var saved = ReadSavedAppearance(serializer, settings, out previous,true);
                    if(saved!=null){saved.Rate=draft.Rate; saved.Follow=draft.Follow;}
                    if (!_closing && saved != null && saved.SameAppearance(draft) && previous == previousShell &&
                        (!saveScale || Math.Abs(saved.Scale - draft.Scale) < 0.005))
                    {
                        _parkedShell=null;
                        ShowAppearance(saved, skin, previous);
                        bool persisted=SaveState();
                        TickDesktopVisibility();
                        error = persisted ? null : "外观已应用，陪伴档案暂时未能保存。请检查磁盘后重试。";
                    }
                }
                catch (Exception ex) { Log("appearance save: " + ex.Message); }
                finally
                {
                    _appearanceSavePending = false;
                    if (_settingsPatch.Count > 0) SendSettingsPatch();
                    if (!_closing) done(error);
                }
            };
            UsePanel(port => PostJsonAsync("http://127.0.0.1:" + port + "/api/desktop/appearance", body, completed),
                false, () => completed(null));
        }

        string ShellDisplayName(string name)
        {
            var registered=RegisteredView(name);
            if(registered!=null)return registered.Label;
            if (name == "master") return "栞 · 默认立绘";
            if (name == DutySkin) return "栞 · 全身";
            if (name == MiniSkin) return "栞 · 半身";
            if (name == "tiara2") return "栞 · 静态全身";
            try
            {
                var file = Path.Combine(_root, "shell", name, "descript.txt");
                if (File.Exists(file))
                {
                    var line = File.ReadLines(file, Encoding.UTF8).FirstOrDefault(x => x.StartsWith("name,", StringComparison.OrdinalIgnoreCase));
                    if (line != null && line.Length > 5 && !line.Contains("\ufffd")) return line.Substring(5).Trim();
                }
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            return name;
        }

        static StackPanel AddAppearanceTab(TabControl tabs, string title, string id)
        {
            var content = new StackPanel { Margin = new Thickness(12, 10, 12, 0) };
            var tab = new TabItem { Header = title, Content = content };
            AutomationProperties.SetAutomationId(tab, id);
            tabs.Items.Add(tab);
            return content;
        }

        void OpenAppearance()
        {
            if (_appearanceWindow != null) { _appearanceWindow.Activate(); return; }
            StackPanel panel;
            var win = UtilityWindow("UkaDesk · 换装与显示", out panel);
            _appearanceWindow = win;
            win.Closed += delegate { _appearanceWindow = null; };
            win.Width = 460;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var scroll = (ScrollViewer)win.Content;
            win.Content = null;
            var root = new DockPanel();
            var footer = new StackPanel { Margin = new Thickness(18, 0, 18, 12) };
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            root.Children.Add(scroll);
            win.Content = root;

            var draft = CurrentAppearance();
            var savedAtOpen = CurrentAppearance();
            var tabs = new TabControl();
            _wardrobeTabs=tabs;
            win.Closed+=delegate{if(_wardrobeTabs==tabs)_wardrobeTabs=null;};
            panel.Children.Add(tabs);
            var wardrobe = AddAppearanceTab(tabs, "立绘", "appearance-tab-shell");
            var display = AddAppearanceTab(tabs, "显示与召回", "appearance-tab-display");
            var bubbles = AddAppearanceTab(tabs, "气泡", "appearance-tab-bubble");
            var packsTab=AddAppearanceTab(tabs,"角色包","appearance-tab-packs");
            tabs.SelectedIndex = 0;

            var names = ShellOptions();
            if(_previewOriginal && Registered(OriginalId)!=null)draft.Shell=Registered(OriginalId).primary;
            if (_tryLocal && PlayerIndex(PortraitFor(draft.Shell,draft.Scale))<0)
                draft.Shell = PlayerSkins.FirstOrDefault(s=>names.Contains(s) && RegisteredView(s).half==(draft.Scale<.70)) ?? PlayerSkins.FirstOrDefault(names.Contains) ?? draft.Shell;
            var current = ScheduleText("", 12, ScheduleMuted);
            wardrobe.Children.Add(current);
            UtilityText(wardrobe, "立绘套装");
            var shell = AppearanceOptions("立绘套装", "appearance-shell", names.Select(ShellDisplayName), Math.Max(0, names.IndexOf(draft.Shell)));
            wardrobe.Children.Add(shell);
            var roleHint=ScheduleText("",12,ScheduleMuted);
            roleHint.TextWrapping=TextWrapping.Wrap;
            roleHint.Margin=new Thickness(0,0,0,8);
            AutomationProperties.SetAutomationId(roleHint,"appearance-identity");
            wardrobe.Children.Add(roleHint);
            var portraits = new PortraitPicker(this, wardrobe);
            var classic = new StackPanel();
            wardrobe.Children.Add(classic);
            UtilityText(classic, "逐张预览表情");
            var expression = AppearanceOptions("预览表情", "appearance-expression", ShellFaceLabels, 0);
            classic.Children.Add(expression);
            var reactions = new WrapPanel();
            classic.Children.Add(reactions);
            var rehearsal = new WrapPanel();
            wardrobe.Children.Add(rehearsal);
            PortraitDemo demo = null;
            Action stopDemo = delegate { if (demo != null) demo.Stop(); demo = null; };
            win.Closed += delegate { stopDemo(); };
            var preview = new Grid { Height = 254, Margin = new Thickness(0, 0, 0, 8), Background = ScheduleWash };
            wardrobe.Children.Add(preview);
            var hint = ScheduleText("", 12, ScheduleMuted);
            hint.TextWrapping = TextWrapping.Wrap;
            wardrobe.Children.Add(hint);

            var localPreview = new LocalPreview(this, wardrobe, preview, hint, draft);
            win.Closed += delegate { localPreview.Dispose(); };
            var scales = new SortedSet<double> { 0.5, 0.65, 0.7, 0.85, 1, 1.25, 1.5, 1.75, 2, draft.Scale }.ToArray();
            var scale = AppearanceOptions("桌宠尺寸", "appearance-scale",
                scales.Select(value => (value * 100).ToString("0", CultureInfo.InvariantCulture) + "%"), Array.IndexOf(scales, draft.Scale));
            scale.IsEnabled = !_scaleFromEnv;
            var scaleHint = ScheduleText("", 12, ScheduleMuted);
            scaleHint.TextWrapping = TextWrapping.Wrap;
            UtilityText(display, "桌宠尺寸");
            display.Children.Add(scale);
            display.Children.Add(scaleHint);
            UtilityText(display, "窗口层级");
            var layer = AppearanceOptions("窗口层级", "appearance-layer", new[] { "置顶", "普通", "沉底" }, Array.IndexOf(WindowLayers, draft.Layer));
            display.Children.Add(layer);
            var hide = CompanionOption(display, "本屏全屏时暂时隐藏桌宠", "window-hide-fullscreen", draft.HideFullscreen, value => draft.HideFullscreen = value);
            var recall = CompanionOption(display, "启用找回快捷键 " + RecallKeys, "window-recall-hotkey", draft.Recall, value => draft.Recall = value);
            UtilityButton(display, "恢复默认显示", "appearance-reset-display", () =>
            {
                if (!_scaleFromEnv) scale.SelectedIndex = Array.IndexOf(scales, 1d);
                layer.SelectedIndex = 0;
                hide.IsChecked = false;
                recall.IsChecked = false;
            });
            UtilityText(display, "恢复默认显示会先改动草稿，点「应用」后保存。");
            var recallStatus = ScheduleText("", 12, ScheduleMuted);
            display.Children.Add(recallStatus);
            var position = new WrapPanel();
            display.Children.Add(position);
            UtilityButton(position, "找回桌宠", "appearance-recall", () => RecallDesktop(false));
            AddPositionReset(position, "appearance-reset-position");
            UtilityText(display, "找回和重置位置会立即生效。");

            UtilityText(bubbles, "气泡配色与字号");
            UtilityText(bubbles,"默认读取当前角色包的气泡主题。选择固定配色可让所有伙伴使用相同的气泡。");
            var theme = AppearanceOptions("气泡配色", "appearance-theme", Array.ConvertAll(BubbleThemes, item => item.Name), draft.Theme);
            var size = AppearanceOptions("气泡字号", "appearance-size", new[] { "小", "标准", "大" }, draft.TextSize);
            bubbles.Children.Add(theme);
            bubbles.Children.Add(size);
            UtilityText(bubbles, "气泡停留时间");
            var delay = AppearanceOptions("气泡停留时间", "appearance-bubble-time",
                new[] { "按台词长度", "至少 15 秒", "30 秒", "手动翻句与关闭" }, draft.BubbleTime);
            bubbles.Children.Add(delay);
            var motion = CompanionOption(bubbles, "减弱动作与气泡动画", "appearance-reduce-motion", draft.ReduceMotion, value => draft.ReduceMotion = value);
            var bubble = new Grid {Margin=new Thickness(0,9,0,4),HorizontalAlignment=HorizontalAlignment.Center};
            AutomationProperties.SetAutomationId(bubble,"appearance-preview-balloon");
            bubbles.Children.Add(bubble);
            UtilityText(bubbles,"点正文可显示整句。点 × 或按 Esc 收起整段问候。手动模式下，点「下一句」继续。");

            var status = ScheduleText("", 12, ScheduleMuted);
            status.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(status, "appearance-status");
            UtilityText(footer, "应用前只预览。关闭窗口会放弃未应用的修改。");
            footer.Children.Add(status);
            var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            footer.Children.Add(actions);
            Button apply = null, undo = null, close = null;
            ShellSkin stagedSkin = null;
            string stagedName = null;
            bool saving = false, canApply = false;
            Action readDraft = delegate
            {
                draft.Shell = names[shell.SelectedIndex];
                draft.Layer = WindowLayers[layer.SelectedIndex];
                draft.Scale = scales[scale.SelectedIndex];
                draft.Theme = theme.SelectedIndex;
                draft.TextSize = size.SelectedIndex;
                draft.BubbleTime = delay.SelectedIndex;
            };
            Action refresh = delegate
            {
                if (shell.SelectedIndex < 0 || scale.SelectedIndex < 0) return;
                readDraft();
                bool dirty = !draft.SameAppearance(savedAtOpen) || Math.Abs(draft.Scale - savedAtOpen.Scale) > 0.001;
                current.Text = "正在使用 " + ShellDisplayName(_shellName);
                var chosen=RegisteredView(draft.Shell);
                if(chosen!=null && chosen.automatic!=null){
                    var shown=RegisteredView(PortraitFor(draft.Shell,ClampScale(draft.Scale)));
                    if(shown!=null)current.Text+="\n预览 · "+shown.label+"（低于 "+Math.Round(chosen.automatic.threshold*100)+"% 使用半身）";
                }
                if(_refreshPackMarker!=null)_refreshPackMarker();
                roleHint.Text = PreviewRole(draft.Shell);
                tabs.IsEnabled = !saving;
                apply.IsEnabled = !saving && canApply && dirty;
                close.IsEnabled = !saving;
                close.Content = dirty ? "放弃修改" : "关闭";
                undo.IsEnabled = !saving && !string.IsNullOrEmpty(_previousShellName);
                undo.ToolTip = undo.IsEnabled ? "切回 " + ShellDisplayName(_previousShellName) : null;
                recallStatus.Text = !_recallKeyEnabled ? "也可从托盘找回桌宠。" : _recallKeyRegistered
                    ? "找回快捷键已启用。" : "快捷键当前不可用，可从托盘找回。";
                scaleHint.Text = _scaleFromEnv ? "尺寸由当前启动参数指定。" :
                    draft.Scale > MaxScale() ? "本屏放不下此尺寸，桌宠会暂时缩小。" : "";
            };
            localPreview.Refresh=refresh;
            Action<string> startSaving = message =>
            {
                saving = true;
                status.Text = message;
                refresh();
            };
            Action selectSavedScale = delegate
            {
                int index = Array.IndexOf(scales, savedAtOpen.Scale);
                if (index < 0)
                {
                    scales = new SortedSet<double>(scales) { savedAtOpen.Scale }.ToArray();
                    scale.Items.Clear();
                    foreach (double value in scales)
                        scale.Items.Add((value * 100).ToString("0", CultureInfo.InvariantCulture) + "%");
                    index = Array.IndexOf(scales, savedAtOpen.Scale);
                }
                scale.SelectedIndex = index;
            };
            ScaleTransform previewScale = null;
            Action showPreview = delegate
            {
                stopDemo();
                localPreview.Dispose();
                if (shell.SelectedIndex < 0 || scale.SelectedIndex < 0) return;
                string name = names[shell.SelectedIndex];
                double previewSize = ClampScale(scales[scale.SelectedIndex]);
                string actual = PortraitFor(name, previewSize);
                string key = name + "/" + actual + "/" + draft.PortraitA + "/" + draft.PortraitC;
                if (stagedSkin == null || key != stagedName)
                {
                    stagedName = key;
                    stagedSkin = OpenShellSkin(name, previewSize, draft);
                }
                preview.Children.Clear();
                previewScale = null;
                bool single = stagedSkin.Catalog != null;
                portraits.Bind(stagedSkin, stagedSkin.Name == MiniSkin ? draft.PortraitC : draft.PortraitA);
                int local = PlayerIndex(actual);
                classic.Visibility = single || local >= 0 ? Visibility.Collapsed : Visibility.Visible;
                rehearsal.Visibility = single ? Visibility.Visible : Visibility.Collapsed;
                rehearsal.IsEnabled = single && !draft.ReduceMotion && SystemParameters.ClientAreaAnimation && !_powerSave;
                var normal = stagedSkin.Resolve(0);
                canApply = normal != null && !stagedSkin.Incomplete;
                refresh();
                var art = normal == null ? null : stagedSkin.Resolve(single ? 0 : expression.SelectedIndex);
                hint.Text = art == null ? "这套立绘的首张图片无法读取，当前外观继续使用。" :
                    stagedSkin.Incomplete ? "立绘素材不全，请重新选择或还原默认立绘。" :
                    single ? (name == "master" ? "低于 70% 使用迷你立绘。当前预览 · " : "固定立绘 · ") +
                        ShellDisplayName(stagedSkin.Name) + (rehearsal.IsEnabled ? "。试演只作预览，手动指定的五官优先。"
                        : "。省电或减弱动画期间停用动作试演。") :
                    art.Slot == expression.SelectedIndex ? "" :
                    "缺少「" + ShellFaceLabels[expression.SelectedIndex] + "」，显示「" + ShellFaceLabels[art.Slot] + "」。";
                if (art == null) return;
                previewScale = new ScaleTransform();
                var layers = new Grid { RenderTransform = previewScale, RenderTransformOrigin = new Point(0.5, 1) };
                preview.Children.Add(layers);
                var image = new Image { Source = art.Base, Stretch = Stretch.Uniform };
                AutomationProperties.SetName(image, "立绘预览 · " + (single ? ShellDisplayName(stagedSkin.Name) : ShellFaceLabels[art.Slot]));
                AutomationProperties.SetAutomationId(image, "appearance-preview");
                layers.Children.Add(image);
                foreach (var overlay in art.Overlays)
                    layers.Children.Add(art.OverlayImage(overlay, Stretch.Uniform));
                var declared=RegisteredView(actual);
                if (declared!=null && tabs.SelectedIndex==0 && !String.IsNullOrEmpty(declared.art))
                    localPreview.Show(declared,stagedSkin,image,draft.ReduceMotion);
            };
            portraits.Changed = (skinName, selection) =>
            {
                if (skinName == MiniSkin) draft.PortraitC = selection;
                else draft.PortraitA = selection;
                showPreview();
            };
            Action<PortraitCue> previewCue = cue =>
            {
                if (stagedSkin == null || stagedSkin.Catalog == null || !rehearsal.IsEnabled) return;
                stopDemo();
                demo = new PortraitDemo(preview, stagedSkin, cue, showPreview);
            };
            UtilityButton(rehearsal, "问候", "portrait-hello", () => previewCue(PortraitCue.Hello));
            UtilityButton(rehearsal, "说话", "portrait-speak", () => previewCue(PortraitCue.Speak));
            UtilityButton(rehearsal, "摸头", "portrait-pat", () => previewCue(PortraitCue.Pat));
            UtilityButton(rehearsal, "喝茶", "portrait-tea", () => previewCue(PortraitCue.Tea));
            UtilityButton(rehearsal, "打盹", "portrait-doze", () => previewCue(PortraitCue.Doze));
            Action<PetGesture> previewGesture = gesture =>
            {
                int face = GestureFace(gesture);
                if (expression.SelectedIndex == face) showPreview();
                else expression.SelectedIndex = face;
                if (previewScale != null && !draft.ReduceMotion && SystemParameters.ClientAreaAnimation)
                    AnimateGesture(previewScale, gesture);
            };
            UtilityButton(reactions, "点头", "appearance-preview-nod", () => previewGesture(PetGesture.Nod));
            UtilityButton(reactions, "打瞌睡", "appearance-preview-drowsy", () => previewGesture(PetGesture.Drowsy));
            UtilityButton(reactions, "摸头反应", "appearance-preview-pat", () => previewGesture(PetGesture.Pat));
            Action previewBubble = delegate
            {
                if(theme.SelectedIndex<0 || size.SelectedIndex<0 || shell.SelectedIndex<0 || scale.SelectedIndex<0)return;
                DraftPreview(bubble,names[shell.SelectedIndex],theme.SelectedIndex,size.SelectedIndex,ClampScale(scales[scale.SelectedIndex]));
            };
            apply = UtilityButton(actions, "应用", "appearance-apply", () =>
            {
                if (saving) return;
                readDraft();
                var skin = OpenShellSkin(draft.Shell, _scaleFromEnv ? _scale : ClampScale(draft.Scale), draft);
                if (skin.Resolve(0) == null || skin.Incomplete) { status.Text = "立绘已无法读取，草稿仍保留。"; return; }
                string previous = _shellName == draft.Shell ? _previousShellName : _shellName;
                bool scaleChanged = Math.Abs(draft.Scale - savedAtOpen.Scale) > 0.001;
                startSaving("正在保存外观…");
                SaveAppearance(draft, skin, previous, scaleChanged, error =>
                {
                    saving = false;
                    if (error == null)
                    {
                        savedAtOpen = CurrentAppearance();
                        selectSavedScale();
                    }
                    status.Text = error ?? "已应用。";
                    refresh();
                });
            });
            undo = UtilityButton(actions, "撤销换装", "appearance-undo", () =>
            {
                if (saving || string.IsNullOrEmpty(_previousShellName)) return;
                var original = CurrentAppearance();
                var selectedShellMatches = draft.Shell == original.Shell;
                original.Shell = _previousShellName;
                var skin = OpenShellSkin(original.Shell);
                if (skin.Resolve(0) == null) { status.Text = "上一套立绘已无法读取。"; return; }
                startSaving("正在保存撤销…");
                SaveAppearance(original, skin, null, false, error =>
                {
                    saving = false;
                    if (error == null)
                    {
                        savedAtOpen.Shell = _shellName;
                        if (selectedShellMatches) shell.SelectedIndex = names.IndexOf(_shellName);
                    }
                    status.Text = error ?? "已切回上一套立绘。";
                    refresh();
                });
            });
            close = UtilityButton(actions, "关闭", "appearance-close", () => win.Close());
            win.Closing += (sender, args) => { if (saving && !_closing) args.Cancel = true; };
            tabs.SelectionChanged += (sender,args) =>
            {
                if (args.Source == tabs && RegisteredView(draft.Shell)!=null) showPreview();
            };
            shell.SelectionChanged += delegate { showPreview();previewBubble(); };
            expression.SelectionChanged += delegate { showPreview(); };
            theme.SelectionChanged += delegate { previewBubble(); refresh(); };
            size.SelectionChanged += delegate { previewBubble(); refresh(); };
            scale.SelectionChanged += delegate { showPreview();previewBubble(); };
            layer.SelectionChanged += delegate { refresh(); };
            delay.SelectionChanged += delegate { refresh(); };
            foreach (var option in new[] { hide, recall, motion })
            {
                option.Checked += delegate { refresh(); };
                option.Unchecked += delegate { refresh(); };
            }
            motion.Unchecked += delegate { showPreview(); };
            motion.Checked += delegate
            {
                showPreview();
                if (previewScale != null) previewScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            };
            BuildPackLibrary(packsTab,win,delegate(string next){
                int selected=names.IndexOf(next);
                if(selected<0){status.Text="该立绘暂时不可用。";return;}
                shell.SelectedIndex=selected;tabs.SelectedIndex=0;
                previewBubble();scroll.ScrollToHome();
                status.Text="预览中，点「应用」切换。";
            },delegate(bool busy){
                saving=busy;refresh();
            },delegate{
                string keep=draft.Shell;
                stagedName=null;stagedSkin=null;
                localPreview.Dispose();shell.Items.Clear();
                names.Clear();names.AddRange(ShellOptions());
                foreach(var n in names)shell.Items.Add(ShellDisplayName(n));
                shell.SelectedIndex=Math.Max(0,names.IndexOf(keep));
                status.Text="";
            });
            if(_libraryRequested)tabs.SelectedIndex=3;
            showPreview();
            previewBubble();
            win.Show();
        }
    }
}
