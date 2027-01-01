using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        static readonly string[] FullscreenModes = { "assistant", "companion", "immersive" };
        string _fullscreenMode = "assistant";
        bool _keepFullscreenTop = true, _fullscreenCompleted = true, _fullscreenWaiting = true;
        bool _fullscreenReminders = true, _fullscreenChatter;

        sealed class FullscreenOptions
        {
            public string Mode;
            public bool Top, Completed, Waiting, Reminders, Chatter;

            public bool SameAs(FullscreenOptions other)
            {
                return Mode == other.Mode && Top == other.Top && Completed == other.Completed &&
                    Waiting == other.Waiting && Reminders == other.Reminders && Chatter == other.Chatter;
            }
        }

        static bool FullscreenFlag(Dictionary<string,object> state, string key, bool fallback)
        {
            object value;
            return state.TryGetValue(key, out value) && value is bool ? (bool)value : fallback;
        }

        void LoadFullscreenPreferences(Dictionary<string,object> state)
        {
            object value;
            string mode = state.TryGetValue("fullscreen_mode", out value) ? value as string : null;
            if (!FullscreenModes.Contains(mode))
                mode = FullscreenFlag(state, "hide_fullscreen", false) ? "immersive" : "assistant";
            SetFullscreenOptions(new FullscreenOptions {
                Mode = mode,
                Top = FullscreenFlag(state, "keep_fullscreen_top", true),
                Completed = FullscreenFlag(state, "fullscreen_completed", true),
                Waiting = FullscreenFlag(state, "fullscreen_waiting", true),
                Reminders = FullscreenFlag(state, "fullscreen_reminders", true),
                Chatter = FullscreenFlag(state, "fullscreen_chatter", false)
            });
        }

        void AddFullscreenPreferences(Dictionary<string,object> state)
        {
            state["fullscreen_mode"] = _fullscreenMode;
            state["keep_fullscreen_top"] = _keepFullscreenTop;
            state["fullscreen_completed"] = _fullscreenCompleted;
            state["fullscreen_waiting"] = _fullscreenWaiting;
            state["fullscreen_reminders"] = _fullscreenReminders;
            state["fullscreen_chatter"] = _fullscreenChatter;
        }

        FullscreenOptions CurrentFullscreenOptions(bool? panelHide = null)
        {
            // The legacy panel persists hiding. Its non-hidden value is shared
            // by the two visible modes, so it cannot distinguish them.
            string mode = _fullscreenMode;
            if (panelHide.HasValue)
            {
                if (panelHide.Value) mode = "immersive";
                else if (mode=="immersive") mode = "assistant";
            }
            return new FullscreenOptions {
                Mode = mode, Top = _keepFullscreenTop, Completed = _fullscreenCompleted,
                Waiting = _fullscreenWaiting, Reminders = _fullscreenReminders, Chatter = _fullscreenChatter
            };
        }

        void SetFullscreenOptions(FullscreenOptions options)
        {
            _fullscreenMode = options.Mode;
            _hideFullscreen = options.Mode == "immersive";
            _keepFullscreenTop = options.Top;
            _fullscreenCompleted = options.Completed;
            _fullscreenWaiting = options.Waiting;
            _fullscreenReminders = options.Reminders;
            _fullscreenChatter = options.Chatter;
        }

        void ApplyQuickAppearance(AppearanceDraft saved)
        {
            // Never reload the current role, move it or reveal a manually
            // hidden window just to apply a new layer.
            SetFullscreenOptions(saved.Fullscreen);
            if (_layer == saved.Layer) return;
            _layer = saved.Layer;
            if (_recallLayerTimer != null) _recallLayerTimer.Stop();
            ApplyLayer();
        }

        void SetQuickLayer(string layer, Action<string> done)
        {
            if (!WindowLayers.Contains(layer)) { done("请重新选择图层。"); return; }
            SaveQuickAppearance(layer, _fullscreenMode, done);
        }

        void SetQuickFullscreen(string mode, Action<string> done)
        {
            if (!FullscreenModes.Contains(mode)) { done("请重新选择全屏模式。"); return; }
            SaveQuickAppearance(_layer, mode, done);
        }

        void SaveQuickAppearance(string layer, string mode, Action<string> done)
        {
            if (_appearanceWindow != null || _packEditor != null)
            {
                done("请先完成换装或角色编辑，再切换。");
                return;
            }
            if (_appearanceSavePending || _settingsWritePending || _settingsPatch.Count != 0)
            {
                done("正在保存设置，请稍后重试。");
                return;
            }
            if (_closing || !CanWriteState || _applyingImport || _stagingPage || HasWaitingImport())
            {
                done("暂时无法保存设置，请稍后重试。");
                return;
            }
            if (_layer == layer && _fullscreenMode == mode) { done(null); return; }
            var draft = CurrentAppearance();
            draft.Layer = layer;
            draft.Fullscreen.Mode = mode;
            if (_layer == layer && _hideFullscreen == draft.HideFullscreen)
            {
                // The panel sees no difference between assistant and companion.
                // Commit the mode locally without rewriting unrelated settings.
                string prior = _fullscreenMode;
                _fullscreenMode = mode;
                if (!SaveState())
                {
                    _fullscreenMode = prior;
                    done("全屏模式未能保存，请稍后重试。");
                    return;
                }
                FullscreenPreferencesChanged();
                done(null);
                return;
            }
            if (!String.IsNullOrEmpty(_parkedShell))
            {
                done("当前立绘缺失，请先到「换装与显示」确认立绘。");
                return;
            }
            SaveAppearance(draft, null, _previousShellName, false, done, true);
        }

        Action AddFullscreenControls(StackPanel display, StackPanel position, FullscreenOptions draft,
                                     ComboBox layer, Action changed)
        {
            WardrobeRule(display);
            WardrobeLabel(display, "全屏运行策略", true);
            var modes = AppearanceOptions("全屏运行策略", "fullscreen-mode",
                new[] { "助手模式", "陪伴模式", "沉浸模式" }, Array.IndexOf(FullscreenModes, draft.Mode));
            display.Children.Add(modes);
            var hint = WardrobeLabel(display, "");
            var top = CompanionOption(display, "全屏时保持置顶", "fullscreen-keep-top", draft.Top,
                value => { draft.Top = value; changed(); });
            WardrobeLabel(display, "仅增强置顶图层。独占全屏时可能无法覆盖。");

            WardrobeLabel(position, "助手模式下的气泡", true);
            var choices = new StackPanel();
            position.Children.Add(choices);
            var waiting = CompanionOption(choices, "等待我处理", "fullscreen-waiting", draft.Waiting,
                value => { draft.Waiting = value; changed(); });
            var completed = CompanionOption(choices, "任务完成", "fullscreen-completed", draft.Completed,
                value => { draft.Completed = value; changed(); });
            var reminders = CompanionOption(choices, "追番提醒", "fullscreen-reminders", draft.Reminders,
                value => { draft.Reminders = value; changed(); });
            var chatter = CompanionOption(choices, "日常闲聊", "fullscreen-chatter", draft.Chatter,
                value => { draft.Chatter = value; changed(); });
            WardrobeLabel(position, "仍遵循各类提醒的原有设置。锁屏、演示及主动安静期间暂停提示。");
            WardrobeRule(position);
            Action update = () => {
                if (modes.SelectedIndex < 0) return;
                draft.Mode = FullscreenModes[modes.SelectedIndex];
                top.IsEnabled = layer.SelectedIndex == 0 && draft.Mode != "immersive";
                choices.IsEnabled = draft.Mode == "assistant";
                hint.Text = draft.Mode == "immersive" ? "本屏全屏时隐藏立绘并暂停动画，退出全屏后恢复。" :
                    draft.Mode == "companion" ? "保留立绘，动态立绘 最高 30 帧，暂缓提醒和闲聊。" :
                    "保持立绘和动画，按所选类别显示气泡。";
            };
            modes.SelectionChanged += delegate { update(); changed(); };
            layer.SelectionChanged += delegate { update(); };
            update();
            return () => {
                modes.SelectedIndex = 0;
                top.IsChecked = waiting.IsChecked = completed.IsChecked = reminders.IsChecked = true;
                chatter.IsChecked = false;
            };
        }
    }
}
