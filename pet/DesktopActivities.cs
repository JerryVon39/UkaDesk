using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        const int QuickPinLimit = 3;
        static readonly string[] QuickKeys = {
            "companion", "notes", "focus", "web", "pack", "trial", "recent", "catchup", "game", "display", "agents"
        };
        static readonly string[] QuickNames = {
            "陪伴手账", "桌面便条", "专注与安静", "网页面板", "角色包", "本机试演", "最近台词", "补番清单", "猜数字", "显示与召回", "Agent 动态"
        };
        static readonly string[] PetDefaults = { "companion", "notes", "focus" };
        static readonly string[] TrayDefaults = { "web", "notes", "focus" };
        const string ScheduleMenuLabel = "我的排片";
        const string MarkMenuLabel = "记一话";
        const string UndoMenuLabel = "撤销上次进度修改";
        const string AppearanceMenuLabel = "换装与显示";
        const string RecallMenuLabel = "找回桌宠";
        const string ReminderCenterMenuLabel = "提醒中心";
        readonly List<string> _trayPins = new List<string>(TrayDefaults);
        readonly List<string> _petPins = new List<string>(PetDefaults);
        // Old versions stored only the pinned entries. Leave the original arrays
        // intact until the user edits the corresponding three-slot bar.
        string[] _savedTrayPins = new string[0], _savedPetPins = new string[0];
        readonly List<string> _recentQuick = new List<string>();
        Window _guessWindow;
        StackPanel _guessContent;
        readonly List<int> _guesses = new List<int>();
        int _guessTarget;
        string _guessMessage = "";

        void LoadDesktopActivities(JavaScriptSerializer serializer, Dictionary<string, object> state)
        {
            _savedTrayPins = LoadMenuKeys(state, "tray_pins");
            _savedPetPins = LoadMenuKeys(state, "pet_pins");
            _trayPins.Clear();
            _trayPins.AddRange(_savedTrayPins.Concat(TrayDefaults).Distinct().Take(QuickPinLimit));
            _petPins.Clear();
            _petPins.AddRange(_savedPetPins.Concat(PetDefaults).Distinct().Take(QuickPinLimit));
            _recentQuick.Clear();
            _recentQuick.AddRange(LoadMenuKeys(state, "recent_quick"));
        }

        static string[] LoadMenuKeys(Dictionary<string, object> state, string name)
        {
            object value;
            var entries = state.TryGetValue(name, out value) ? AsList(value) : null;
            if (entries == null) return new string[0];
            return entries.OfType<string>().Where(QuickKeys.Contains).Distinct().Take(QuickPinLimit).ToArray();
        }

        string[] SavedMenuPins(bool tray) { return tray ? _savedTrayPins : _savedPetPins; }

        bool SetMenuSlot(bool tray, int slot, string key)
        {
            var pins = tray ? _trayPins : _petPins;
            if (slot < 0 || slot >= pins.Count || !QuickKeys.Contains(key)) return false;
            if (pins[slot] == key) return true;
            var previous = SavedMenuPins(tray);
            var next = pins.ToArray();
            int other = pins.IndexOf(key);
            if (other >= 0) next[other] = pins[slot];
            next[slot] = key;
            if (tray) _savedTrayPins = next; else _savedPetPins = next;
            if (!SaveState())
            {
                if (tray) _savedTrayPins = previous; else _savedPetPins = previous;
                return false;
            }
            pins.Clear();
            pins.AddRange(next);
            return true;
        }

        void RecordQuickUse(string action)
        {
            if (!QuickKeys.Contains(action) || (_recentQuick.Count > 0 && _recentQuick[0] == action)) return;
            _recentQuick.Remove(action);
            _recentQuick.Insert(0, action);
            if (_recentQuick.Count > QuickPinLimit) _recentQuick.RemoveAt(QuickPinLimit);
            SaveState();
        }

        string QuickName(string key)
        {
            int index = Array.IndexOf(QuickKeys, key);
            return index < 0 ? "" : QuickNames[index];
        }

        void RunQuickAction(string key)
        {
            switch (key)
            {
                case "schedule": OpenMenuSchedule(); break;
                case "notes": OpenNotes(); break;
                case "companion": OpenCompanion(false); break;
                case "focus": OpenFocus(); break;
                case "web": OpenWebPanel(); break;
                case "snoozes": OpenReminderCenter(); break;
            }
        }

        void OpenGuessGame()
        {
            if (_guessWindow != null) { BringUtilityForward(_guessWindow); return; }
            _guessWindow = UtilityWindow("UkaDesk · 猜数字", out _guessContent);
            _guessWindow.Closed += delegate { _guessWindow = null; _guessContent = null; };
            if (_guessTarget == 0) ResetGuessGame();
            else RenderGuessGame();
            _guessWindow.Show();
        }

        void ResetGuessGame()
        {
            _guessTarget = _rnd.Next(1, 21);
            _guesses.Clear();
            _guessMessage = PackVoice ? PersonText("guess") : "邻座，猜猜我把哪个数字写在记录簿上了。";
            RenderGuessGame();
        }

        void RenderGuessGame()
        {
            var panel = _guessContent;
            if (panel == null) return;
            panel.Children.Clear();
            UtilityText(panel, "猜数字", true);
            UtilityText(panel, "1–20 之间，最多猜 5 次。关闭本窗口后可以回来继续。");
            bool won = _guesses.Contains(_guessTarget);
            bool ended = won || _guesses.Count == 5;
            var status = ScheduleText(_guessMessage, 13, ScheduleInk);
            AutomationProperties.SetAutomationId(status, "guess-status");
            panel.Children.Add(status);
            if (_guesses.Count > 0) UtilityText(panel, "已猜 " + string.Join("、", _guesses) + "　·　剩余 " + (5 - _guesses.Count) + " 次");
            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(actions);
            if (ended)
            {
                UtilityButton(actions, "再来一局", "guess-again", ResetGuessGame);
                return;
            }
            var value = new TextBox { Width = 64, MaxLength = 2, Margin = new Thickness(0, 0, 8, 5), VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(value, "你的答案");
            AutomationProperties.SetAutomationId(value, "guess-value");
            value.Loaded += delegate { value.Focus(); };
            actions.Children.Add(value);
            var submit = UtilityButton(actions, "猜这个数", "guess-submit", () =>
            {
                int guess;
                if (!int.TryParse(value.Text, out guess) || guess < 1 || guess > 20)
                { status.Text = "请输入 1–20 之间的整数。"; value.Focus(); return; }
                if (_guesses.Contains(guess)) { status.Text = "这个数字已经猜过。"; value.Focus(); return; }
                _guesses.Add(guess);
                _guessMessage = guess == _guessTarget ? "答对了，是 " + _guessTarget + "。" :
                    _guesses.Count == 5 ? "这一局结束。答案是 " + _guessTarget + "。" :
                    guess < _guessTarget ? "再大一点。" : "再小一点。";
                RenderGuessGame();
            });
            submit.IsDefault = true;
        }
    }
}
