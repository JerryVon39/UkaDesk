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
            public bool ReduceMotion, Recall;
            public FullscreenOptions Fullscreen;
            public bool HideFullscreen { get { return Fullscreen.Mode=="immersive"; } }

            public bool SameAppearance(AppearanceDraft other)
            {
                return Rate == other.Rate && Follow == other.Follow && PortraitA == other.PortraitA && PortraitC == other.PortraitC &&
                    Shell == other.Shell && Layer == other.Layer && Theme == other.Theme && TextSize == other.TextSize &&
                    BubbleTime == other.BubbleTime && ReduceMotion == other.ReduceMotion &&
                    Fullscreen.SameAs(other.Fullscreen) && Recall == other.Recall;
            }
        }

        AppearanceDraft CurrentAppearance()
        {
            return new AppearanceDraft
            {
                Shell = _shellName, Layer = _layer, Scale = _requestedScale, Rate=_playerFps, Follow=_followMode,
                PortraitA = _portraitA, PortraitC = _portraitC,
                Theme = _bubbleThemeIndex, TextSize = _bubbleSizeIndex, BubbleTime = _bubbleTimeIndex,
                ReduceMotion = _reduceMotion, Fullscreen = CurrentFullscreenOptions(), Recall = _recallKeyEnabled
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
            SetFullscreenOptions(draft.Fullscreen);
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
                Fullscreen = CurrentFullscreenOptions(StateValue<bool>(serializer, value, "hide_fullscreen")),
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
            FullscreenPreferencesChanged();
            return true;
        }

        void SaveAppearance(AppearanceDraft draft, ShellSkin skin, string previousShell, bool saveScale, Action<string> done, bool quick=false)
        {
            if (_selfTest || _closing || _profilesReadError) { done("本机设置暂时无法保存。"); return; }
            if (_appearanceSavePending || _settingsWritePending || _settingsPatch.Count > 0)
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
                string error = quick ? "设置未能保存，请稍后重试。" : "外观未能保存。当前外观未更改，草稿仍可重试。";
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
                    if(saved!=null)
                    {
                        saved.Rate=draft.Rate; saved.Follow=draft.Follow;
                        // Only hide_fullscreen crosses the legacy panel API. Verify it
                        // before merging the desktop-only fields from this exact draft.
                        if(saved.HideFullscreen==draft.HideFullscreen)saved.Fullscreen=draft.Fullscreen;
                    }
                    if (!_closing && saved != null && saved.SameAppearance(draft) && previous == previousShell &&
                        (!saveScale || Math.Abs(saved.Scale - draft.Scale) < 0.005))
                    {
                        if(quick)ApplyQuickAppearance(saved);
                        else
                        {
                            _parkedShell=null;
                            ShowAppearance(saved, skin, previous);
                        }
                        bool persisted=SaveState();
                        FullscreenPreferencesChanged();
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
            if (name == "master") return "默认 · 随尺寸切换";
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

        enum AppearanceTarget { Portrait, Display, Bubble, Packs, LocalTrial, OriginalTrial }
        Action<AppearanceTarget> _visitAppearance;

        void OpenAppearance() { OpenAppearanceAt(AppearanceTarget.Portrait); }
        void OpenDisplaySettings() { OpenAppearanceAt(AppearanceTarget.Display); }
        void OpenBubbleSettings() { OpenAppearanceAt(AppearanceTarget.Bubble); }

        static int AppearanceTabIndex(AppearanceTarget target)
        {
            switch (target)
            {
                case AppearanceTarget.Display: return 1;
                case AppearanceTarget.Bubble: return 2;
                case AppearanceTarget.Packs: return 3;
                default: return 0;
            }
        }

        void OpenAppearanceAt(AppearanceTarget target)
        {
            if (_closing) return;
            if (_appearanceWindow == null && _appearanceSavePending) return;
            if (_packEditor != null) { BringUtilityForward(_packEditor); return; }
            if (_appearanceWindow != null)
            {
                BringUtilityForward(_appearanceWindow);
                if (_wardrobeTabs != null && _wardrobeTabs.IsEnabled && _visitAppearance != null)
                    _visitAppearance(target);
                return;
            }
            StackPanel panel;
            var win = UtilityWindow("UkaDesk · 换装与显示", out panel);
            _appearanceWindow = win;
            win.Closed += delegate { _appearanceWindow = null; _visitAppearance = null; };
            win.SizeToContent = SizeToContent.Manual;
            var area = CurrentWorkAreaDip();
            win.MinWidth = Math.Min(452, Math.Max(340, area.Width - 24));
            win.Width = Math.Min(876, area.Width - 24);
            win.MinHeight = Math.Min(410, win.MaxHeight);
            win.Height = Math.Min(700, win.MaxHeight);
            win.Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : ToolsCanvas;
            var scroll = (ScrollViewer)win.Content;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.Padding = new Thickness(0);
            scroll.Background = win.Background;
            var root = new DockPanel { LastChildFill = true, Margin = new Thickness(16,14,16,8) };
            scroll.Content = root;
            var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            var banner = new DockPanel { Margin = new Thickness(2,0,2,12) };
            DockPanel.SetDock(banner, Dock.Top);
            root.Children.Add(banner);
            var state = ScheduleText("", 13, WardrobeAccent, true);
            state.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(state, "appearance-draft-state");
            DockPanel.SetDock(state, Dock.Right);
            banner.Children.Add(state);
            var current = ScheduleText("", 15, ScheduleInk, true);
            current.TextTrimming = TextTrimming.CharacterEllipsis;
            current.Margin = new Thickness(0,0,8,0);
            banner.Children.Add(current);

            var draft = CurrentAppearance();
            var savedAtOpen = CurrentAppearance();
            var tabs = WardrobeTabs();
            _wardrobeTabs=tabs;
            win.Closed+=delegate{if(_wardrobeTabs==tabs)_wardrobeTabs=null;};
            root.Children.Add(tabs);
            StackPanel stage, positionPanel, bubblePanel, manage;
            var wardrobe = WardrobeTab(tabs, "立绘与试演", "appearance-tab-shell", out stage);
            var display = WardrobeTab(tabs, "显示与召回", "appearance-tab-display", out positionPanel);
            var bubbles = WardrobeTab(tabs, "气泡", "appearance-tab-bubble", out bubblePanel);
            var packsTab = WardrobeTab(tabs, "角色包", "appearance-tab-packs", out manage);
            tabs.SelectedIndex = AppearanceTabIndex(target);

            var names = ShellOptions();
            Func<AppearanceTarget, string> trialShell = page =>
            {
                if (page == AppearanceTarget.OriginalTrial && Registered(OriginalId) != null)
                    return Registered(OriginalId).primary;
                if (page == AppearanceTarget.LocalTrial && PlayerIndex(PortraitFor(draft.Shell, ClampScale(draft.Scale))) < 0)
                    return PlayerSkins.FirstOrDefault(names.Contains) ?? draft.Shell;
                return draft.Shell;
            };
            draft.Shell = trialShell(target);
            var partnerBar = new DockPanel();
            wardrobe.Children.Add(partnerBar);
            var packLink = UtilityButton(partnerBar,"管理角色包","wardrobe-open-packs",OpenPackLibrary);
            DockPanel.SetDock(packLink,Dock.Right);
            var title = WardrobeLabel(partnerBar, "选择伙伴", true);
            title.VerticalAlignment = VerticalAlignment.Center;
            var partner = AppearanceOptions("预览伙伴", "wardrobe-partner", Packs.items.Select(p=>p.name), -1);
            wardrobe.Children.Add(partner);
            WardrobeLabel(wardrobe,"立绘套装");
            var shell = AppearanceOptions("立绘套装", "appearance-shell", names.Select(ShellDisplayName), Math.Max(0, names.IndexOf(draft.Shell)));
            wardrobe.Children.Add(shell);
            bool selecting = false;
            partner.SelectionChanged += delegate
            {
                if (selecting || partner.SelectedIndex < 0 || partner.SelectedIndex >= Packs.items.Length) return;
                int next = names.IndexOf(Packs.items[partner.SelectedIndex].primary);
                if (next >= 0) shell.SelectedIndex = next;
            };
            var roleHint=ScheduleText("",12,ScheduleMuted);
            roleHint.TextWrapping=TextWrapping.Wrap;
            roleHint.Margin=new Thickness(0,0,0,8);
            AutomationProperties.SetAutomationId(roleHint,"appearance-identity");
            wardrobe.Children.Add(roleHint);
            WardrobeRule(wardrobe);
            var previewHeader = new DockPanel();
            stage.Children.Add(previewHeader);
            var meter = ScheduleText("",12,ScheduleMuted);
            AutomationProperties.SetAutomationId(meter,"local-live-fps");
            meter.Margin = new Thickness(8,0,0,9);
            meter.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(meter,Dock.Right);
            previewHeader.Children.Add(meter);
            var previewName = WardrobeLabel(previewHeader, "立绘预览", true);
            AutomationProperties.SetAutomationId(previewName, "wardrobe-preview-name");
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
            var theater = new StackPanel { Background = ScheduleWash };
            stage.Children.Add(new Border { Background = ScheduleWash, CornerRadius = new CornerRadius(9),
                Padding = new Thickness(6,6,6,0), Child = theater, Margin = new Thickness(0,0,0,10) });
            var preview = new Grid { Height = 254, Background = ScheduleWash };
            theater.Children.Add(preview);
            var hint = ScheduleText("", 12, ScheduleMuted);
            hint.TextWrapping = TextWrapping.Wrap;
            stage.Children.Add(hint);

            var localPreview = new LocalPreview(this, wardrobe, theater, preview, meter, hint, draft);
            win.Closed += delegate { localPreview.Dispose(); };
            var scales = new SortedSet<double> { 0.5, 0.65, 0.7, 0.85, 1, 1.25, 1.5, 1.75, 2, draft.Scale }.ToArray();
            var scale = AppearanceOptions("桌宠尺寸", "appearance-scale",
                scales.Select(value => (value * 100).ToString("0", CultureInfo.InvariantCulture) + "%"), Array.IndexOf(scales, draft.Scale));
            scale.IsEnabled = !_scaleFromEnv;
            var scaleHint = ScheduleText("", 12, ScheduleMuted);
            scaleHint.TextWrapping = TextWrapping.Wrap;
            WardrobeLabel(display, "桌面显示", true);
            WardrobeLabel(display, "桌宠尺寸");
            display.Children.Add(scale);
            display.Children.Add(scaleHint);
            WardrobeLabel(display, "窗口层级");
            var layer = AppearanceOptions("窗口层级", "appearance-layer", new[] { "置顶", "普通", "沉底" }, Array.IndexOf(WindowLayers, draft.Layer));
            display.Children.Add(layer);
            Action updateFullscreen = null;
            Action resetFullscreen = AddFullscreenControls(display, positionPanel, draft.Fullscreen, layer, () => {
                if(updateFullscreen!=null)updateFullscreen();
            });
            WardrobeLabel(positionPanel, "找回立绘", true);
            var recall = CompanionOption(positionPanel, "启用找回快捷键 " + RecallKeys, "window-recall-hotkey", draft.Recall, value => draft.Recall = value);
            WardrobeRule(display);
            UtilityButton(display, "恢复默认显示", "appearance-reset-display", () =>
            {
                if (!_scaleFromEnv) scale.SelectedIndex = Array.IndexOf(scales, 1d);
                layer.SelectedIndex = 0;
                resetFullscreen();
                recall.IsChecked = false;
            });
            UtilityText(display, "恢复默认显示会先改动草稿，点「应用」后保存。");
            var recallStatus = ScheduleText("", 12, ScheduleMuted);
            recallStatus.TextWrapping = TextWrapping.Wrap;
            positionPanel.Children.Add(recallStatus);
            WardrobeRule(positionPanel);
            WardrobeLabel(positionPanel, "立即移动", true);
            var position = new WrapPanel();
            positionPanel.Children.Add(position);
            UtilityButton(position, "在本屏找回", "appearance-recall", () => RecallDesktop(false));
            AddPositionReset(position, "appearance-reset-position");
            WardrobeLabel(positionPanel, "找回会使用本屏上次的位置，重置会移到本屏中央。两项都立即生效。");

            WardrobeLabel(bubbles, "气泡外观", true);
            WardrobeLabel(bubbles,"配色");
            var theme = AppearanceOptions("气泡配色", "appearance-theme", Array.ConvertAll(BubbleThemes, item => item.Name), draft.Theme);
            var size = AppearanceOptions("气泡字号", "appearance-size", new[] { "小", "标准", "大" }, draft.TextSize);
            bubbles.Children.Add(theme);
            WardrobeLabel(bubbles, "字号");
            bubbles.Children.Add(size);
            WardrobeRule(bubbles);
            WardrobeLabel(bubbles, "气泡停留时间");
            var delay = AppearanceOptions("气泡停留时间", "appearance-bubble-time",
                new[] { "按台词长度", "至少 15 秒", "30 秒", "手动翻句与关闭" }, draft.BubbleTime);
            bubbles.Children.Add(delay);
            var motion = CompanionOption(bubbles, "减弱动作与气泡动画", "appearance-reduce-motion", draft.ReduceMotion, value => draft.ReduceMotion = value);
            var bubble = new Grid {Margin=new Thickness(0,9,0,4),HorizontalAlignment=HorizontalAlignment.Center};
            AutomationProperties.SetAutomationId(bubble,"appearance-preview-balloon");
            WardrobeLabel(bubblePanel,"气泡预览",true);
            bubblePanel.Children.Add(bubble);
            WardrobeRule(bubblePanel);
            WardrobeLabel(bubblePanel,"「跟随角色」读取预览伙伴的主题。固定配色会用于所有伙伴。");
            WardrobeLabel(bubblePanel,"桌面气泡可点正文显示整句，按 Esc 或点 × 收起。手动模式下点「下一句」继续。");

            var status = ScheduleText("", 12, ScheduleMuted);
            status.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(status, "appearance-status");
            var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(actions,Dock.Right);
            footer.Children.Add(actions);
            status.VerticalAlignment=VerticalAlignment.Center;
            status.Margin=new Thickness(0,0,12,0);
            footer.Children.Add(status);
            footer.SizeChanged += delegate
            {
                DockPanel.SetDock(actions,footer.ActualWidth<590 ? Dock.Bottom : Dock.Right);
            };
            Button apply = null, undo = null, close = null;
            ShellSkin stagedSkin = null;
            string stagedName = null;
            bool saving = false, canApply = false, dirty = false;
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
                dirty = !draft.SameAppearance(savedAtOpen) || Math.Abs(draft.Scale - savedAtOpen.Scale) > 0.001;
                if(dirty && (status.Text=="已应用。" || status.Text=="已切回上一套立绘。")) status.Text="";
                current.Text = "使用中   " + ShellDisplayName(_shellName);
                current.ToolTip = current.Text;
                state.Text = saving ? "保存中…" : dirty ? "预览中 · 尚未应用" : "与桌面一致";
                state.Foreground = dirty && !SystemParameters.HighContrast ? Tint("#875416") : WardrobeAccent;
                previewName.Text = "预览    " + ShellDisplayName(draft.Shell);
                var chosen=RegisteredView(draft.Shell);
                selecting = true;
                partner.SelectedIndex = chosen == null ? -1 : Array.IndexOf(Packs.items, chosen.Owner);
                selecting = false;
                if(chosen!=null && chosen.automatic!=null){
                    var shown=RegisteredView(PortraitFor(draft.Shell,ClampScale(draft.Scale)));
                    if(shown!=null)previewName.Text="预览    "+shown.label+"（低于 "+Math.Round(chosen.automatic.threshold*100)+"% 使用半身）";
                }
                if(_refreshPackMarker!=null)_refreshPackMarker();
                roleHint.Text = PreviewRole(draft.Shell);
                tabs.IsEnabled = !saving;
                apply.IsEnabled = !saving && canApply && dirty;
                close.IsEnabled = !saving;
                close.Content = dirty ? "放弃修改" : "关闭";
                AutomationProperties.SetName(close, close.Content.ToString());
                undo.IsEnabled = !saving && !string.IsNullOrEmpty(_previousShellName);
                undo.ToolTip = undo.IsEnabled ? "切回 " + ShellDisplayName(_previousShellName) : null;
                recallStatus.Text = !_recallKeyEnabled ? "也可从托盘找回桌宠。" : _recallKeyRegistered
                    ? "找回快捷键已启用。" : "快捷键当前不可用，可从托盘找回。";
                scaleHint.Text = _scaleFromEnv ? "尺寸由当前启动参数指定。" :
                    draft.Scale > MaxScale() ? "本屏放不下此尺寸，桌宠会暂时缩小。" : "";
            };
            localPreview.Refresh=refresh;
            updateFullscreen=refresh;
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
            EmphasizeToolButton(apply);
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
            ProtectWardrobeEdits(win, () => dirty && !saving && !_closing, () =>
            {
                status.Text = "仍有未应用的修改。点「应用」保存，或点「放弃修改」退出。";
                close.Focus();
            });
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
            foreach (var option in new[] { recall, motion })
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
            BuildPackLibrary(packsTab,manage,win,delegate(string next){
                int selected=names.IndexOf(next);
                if(selected<0){status.Text="该立绘暂时不可用。";return;}
                shell.SelectedIndex=selected;tabs.SelectedIndex=0;
                previewBubble();localPreview.FocusTrial();
                status.Text="预览中，点「应用」切换。";
            },delegate(bool busy){
                saving=busy;refresh();
            },delegate{
                string keep=draft.Shell;
                stagedName=null;stagedSkin=null;
                localPreview.Dispose();shell.Items.Clear();
                selecting = true;
                partner.Items.Clear();
                foreach (var item in Packs.items) partner.Items.Add(item.name);
                selecting = false;
                names.Clear();names.AddRange(ShellOptions());
                foreach(var n in names)shell.Items.Add(ShellDisplayName(n));
                shell.SelectedIndex=Math.Max(0,names.IndexOf(keep));
                status.Text="";
            });
            // Keep the active window and its unsaved choices. A preview shortcut
            // may suggest a dynamic model only while the draft is untouched.
            _visitAppearance = page =>
            {
                bool trial = page == AppearanceTarget.LocalTrial || page == AppearanceTarget.OriginalTrial;
                if (trial)
                {
                    readDraft();
                    int next = names.IndexOf(trialShell(page));
                    if (next >= 0 && next != shell.SelectedIndex)
                    {
                        if (draft.SameAppearance(savedAtOpen) && Math.Abs(draft.Scale - savedAtOpen.Scale) <= 0.001)
                            shell.SelectedIndex = next;
                        else
                            status.Text = "已保留未应用的设置。可从立绘套装中选择要试演的角色。";
                    }
                }
                tabs.SelectedIndex = AppearanceTabIndex(page);
                scroll.ScrollToHome();
                if (trial && localPreview.FocusTrial()) return;
                if (page == AppearanceTarget.Portrait) localPreview.TrialMode(false);
                ((TabItem)tabs.SelectedItem).Focus();
            };
            showPreview();
            previewBubble();
            win.Show();
            if (target == AppearanceTarget.LocalTrial || target == AppearanceTarget.OriginalTrial)
                localPreview.FocusTrial();
        }
    }
}
