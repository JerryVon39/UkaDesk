using System;
using System.Collections.Generic;
using System.Linq;
using System.Speech.Synthesis;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        bool _speechMuted;
        int _speechRate;
        SpeechSynthesizer _localSpeech;
        Prompt _speechPrompt;
        TextBlock _speechStatus;

        void LoadCompanionPresentation(JavaScriptSerializer serializer, Dictionary<string, object> state)
        {
            _speechMuted = StateValue<bool>(serializer, state, "speech_muted");
            _speechRate = Math.Max(-2, Math.Min(2, StateValue<int>(serializer, state, "speech_rate")));
        }

        SpeechSynthesizer GetChineseVoice()
        {
            if (_localSpeech != null) return _localSpeech;
            var engine = new SpeechSynthesizer();
            try
            {
                var voice = engine.GetInstalledVoices().Where(item => item.Enabled && item.VoiceInfo.Culture.TwoLetterISOLanguageName == "zh")
                    .OrderByDescending(item => item.VoiceInfo.Culture.Name == "zh-CN").FirstOrDefault();
                if (voice == null) { engine.Dispose(); return null; }
                engine.SelectVoice(voice.VoiceInfo.Name);
                engine.VisemeReached += (sender, result) => Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_closing || result.Prompt != _speechPrompt) return;
                    _lastViseme = _performanceTime.ElapsedMilliseconds;
                    int id = result.Viseme;
                    VoiceViseme(id,(int)Math.Round(result.Duration.TotalMilliseconds));
                    _speechMouth = id == 0 || id == 21 ? 1 :
                        id == 1 || id == 2 || id == 3 || id == 11 ? 3 : id == 6 ? 4 : 2;
                }));
                engine.SpeakProgress += (sender,result) => Dispatcher.BeginInvoke(new Action(delegate
                {
                    if(_closing || result.Prompt!=_speechPrompt)return;
                    VoiceWord(result.Text);
                }));
                engine.SpeakCompleted += (sender, result) => Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (result.Prompt != _speechPrompt) return;
                    FinishVoice(result.Error!=null?"Windows 无法播放这句台词。":result.Cancelled?"已停止朗读。":"朗读结束。");
                }));
                _localSpeech = engine;
                return engine;
            }
            catch { engine.Dispose(); throw; }
        }

        void ReadCompanionLine(string text, TextBlock status)
        {
            if (_speechMuted) { status.Text = "朗读已静音，可在「偏好」开启。"; return; }
            if (AmbientQuiet) { status.Text = "专注或临时安静结束后可以朗读。"; return; }
            TryReadLocal(text,status,false,null);
        }

        void StopCompanionSpeech(string message)
        {
            if (_speechPrompt == null) return;
            FinishVoice(message);
            try { if(_localSpeech!=null)_localSpeech.SpeakAsyncCancelAll(); }
            catch (Exception ex) { Log("speech cancel: " + ex.GetType().Name); }
        }

        void CompanionSpeechOptions(StackPanel panel)
        {
            UtilityText(panel, "离线朗读", true);
            UtilityText(panel, "选择最近台词或收藏中的一句，由 Windows 中文语音朗读。");
            CompanionOption(panel, "朗读静音", "companion-speech-mute", _speechMuted, value =>
            {
                _speechMuted = value;
                if (value) StopCompanionSpeech("已静音。");
                SaveState();
            });
            var speeds = new[] { -2, 0, 2 };
            var rate = AppearanceOptions("朗读语速", "companion-speech-rate", new[] { "较慢", "标准", "较快" },
                _speechRate < 0 ? 0 : _speechRate > 0 ? 2 : 1);
            panel.Children.Add(rate);
            rate.SelectionChanged += delegate
            {
                _speechRate = speeds[rate.SelectedIndex];
                SaveState();
            };
        }

        sealed class DialogueLine
        {
            public bool Narration { get; private set; }
            public string Text { get; private set; }
            public DialogueLine(bool narration, string text) { Narration = narration; Text = text; }
        }

        public sealed class LampProgress
        {
            public int page { get; set; }
            public int choice { get; set; }
        }

        const string LampTitle = "放映室最后一盏灯";
        const string LampQuietChoice = "下次给我留盏灯";
        const string LampRestChoice = "收工后一起休息";
        static readonly string[][] LampOpening =
        {
            new[] { "栞合上窗边的登记簿。走廊的灯一排排熄了，放映室的桌灯还亮着。",
                    "邻座，笔都收好了。还有最后一样……门口那盏灯，要不要也关掉？" },
            new[] { "栞把钥匙放在桌角，压住一张空白的交接条。门外传来拖地的水声。",
                    "我以前总是一写完名字就走。现在倒会多坐一会儿，想想明天见面要先说什么。" },
            new[] { "钥匙底下露出一行小字。「下次值班，从这里开始。」",
                    "邻座替我写下一句吧。是下次来的时候给你留盏灯，还是收工以后一起休息？" },
        };
        static readonly string[][][] LampEndings =
        {
            new[] {
                new[] { "栞往旁边挪了挪桌灯，光圈刚好落在邻座那张椅子上。",
                        "那我下次先开这盏。邻座什么时候来都行，门口那盏就先关了。" },
                new[] { "门锁咔哒一声。两个人站在走廊里，交接条夹进了交接簿。",
                        "晚安，邻座。下次见面，我先告诉你灯在哪儿。" },
            },
            new[] {
                new[] { "栞把交接条翻了个面，画了两只靠在一起的茶杯。",
                        "说定了。以后专注结束，我会先请邻座放下笔。再忙也能留几分钟歇一歇。" },
                new[] { "桌灯熄了。她把钥匙收进口袋，在门外等邻座跟上。",
                        "今天就从这里开始吧。走慢一点，回去的路又没规定要几分钟。" },
            },
        };
        static int LampChoicePage { get { return LampOpening.Length - 1; } }
        static int LampLastPage { get { return LampOpening.Length + LampEndings[0].Length - 1; } }

        LampProgress _lastLamp;
        LampProgress _lampFrame;
        StackPanel _lampActions;
        Button _lampReturn;
        bool _lampReview;

        static LampProgress ReadLampProgress(Dictionary<string, object> data)
        {
            object raw, page, choice;
            if (!data.TryGetValue("last_lamp", out raw)) return null;
            var record = raw as Dictionary<string, object>;
            if (record == null || !record.TryGetValue("page", out page) || !record.TryGetValue("choice", out choice) ||
                !(page is int) || !(choice is int)) return null;
            int index = (int)page, branch = (int)choice;
            if (index < 0 || index > LampLastPage ||
                (index <= LampChoicePage ? branch != 0 : branch < 1 || branch > 2)) return null;
            return new LampProgress { page = index, choice = branch };
        }

        int FinishedLampChoice { get { return _lastLamp != null && _lastLamp.page == LampLastPage ? _lastLamp.choice : 0; } }

        void OpenLampStory()
        {
            if(!ReadyForRole(_roleRevision))return;
            if (_dialogueWindow != null)
            {
                if (_lampFrame != null) { _dialogueWindow.Activate(); return; }
                _dialogueWindow.Close();
            }
            _lampReview = FinishedLampChoice > 0;
            _lampFrame = _lampReview || _lastLamp == null ? new LampProgress() : _lastLamp;
            StackPanel body;
            _dialogueWindow = UtilityWindow("UkaDesk · " + EpisodeTitle, out body);
            _dialogueWindow.Closed += delegate
            {
                _dialogueWindow = null;
                _dialogueCards = null;
                _lampFrame = null;
                _lampActions = null;
                _lampReturn = null;
            };
            UtilityText(body, EpisodeTitle, true);
            if(!PackVoice)AddStoryIllustration(body, "lamp", EpisodeTitle);
            _dialogueStatus = ScheduleText("", 12, ScheduleMuted);
            AutomationProperties.SetAutomationId(_dialogueStatus, "lamp-progress");
            body.Children.Add(_dialogueStatus);
            _dialogueCards = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            body.Children.Add(_dialogueCards);
            _lampActions = new StackPanel();
            body.Children.Add(_lampActions);
            var footer = new WrapPanel();
            body.Children.Add(footer);
            _lampReturn = UtilityButton(footer, "返回手账", "lamp-return", () => { _dialogueWindow.Close(); OpenCompanion(false); });
            RenderLampFrame(false);
            if (!_lampReview && _lastLamp == null && !SaveLampFrame(_lampFrame))
                _dialogueStatus.Text = "书签暂时无法保存。可以继续重试。";
            _dialogueWindow.Show();
        }

        bool SaveLampFrame(LampProgress next)
        {
            var previous = _lastLamp;
            _lastLamp = next;
            if (SaveState())
            {
                if (next.page == 0 || next.page == LampLastPage || previous == null) RefreshCompanion();
                return true;
            }
            _lastLamp = previous;
            return false;
        }

        void AdvanceLamp(LampProgress from, int choice)
        {
            if(!ReadyForRole(_roleRevision) || _lampFrame!=from)return;
            var next = new LampProgress { page = from.page + 1, choice = choice };
            if (!_lampReview && !SaveLampFrame(next))
            {
                _dialogueStatus.Text = "书签暂时无法保存，请重试。";
                return;
            }
            _lampFrame = next;
            RenderLampFrame(true);
        }

        void RenderLampFrame(bool focusControl)
        {
            var current = _lampFrame;
            var lines = current.page <= LampChoicePage ? (Book!=null?Book.opening:LampOpening)[current.page] :
                (Book!=null?Book.endings:LampEndings)[current.choice - 1][current.page - LampOpening.Length];
            _dialogueCards.Children.Clear();
            AddDialogueCard(new DialogueLine(true, lines[0]), true);
            AddDialogueCard(new DialogueLine(false, lines[1]), true);
            _dialogueStatus.Text = (_lampReview ? "回看 · " : "") + (current.page + 1) + " / " + (LampLastPage + 1);
            _lampActions.Children.Clear();
            int choice = _lampReview ? FinishedLampChoice : current.choice;
            if (choice > 0) UtilityText(_lampActions, "你的选择 · " + (choice == 1 ? (Book!=null?Book.endpoints[0]:LampQuietChoice) : (Book!=null?Book.endpoints[1]:LampRestChoice)));
            if (current.page == LampLastPage)
            {
                if (!_lampReview) UtilityText(_lampActions, PackVoice?"下次见面时，我还记得你选的这一句。":choice == 1 ? "这个选择会出现在下次见面的问候里。" : "这个选择会出现在以后的专注结束里。");
                if (focusControl) _lampReturn.Focus();
                return;
            }
            var buttons = new WrapPanel();
            _lampActions.Children.Add(buttons);
            Button first;
            if (!_lampReview && current.page == LampChoicePage)
            {
                first = UtilityButton(buttons, (Book!=null?Book.endpoints[0]:LampQuietChoice), "lamp-choice-one", () => AdvanceLamp(current, 1));
                UtilityButton(buttons, (Book!=null?Book.endpoints[1]:LampRestChoice), "lamp-choice-two", () => AdvanceLamp(current, 2));
            }
            else
            {
                int nextChoice = current.page == LampChoicePage ? choice : current.choice;
                first = UtilityButton(buttons, "下一幕", "lamp-next", () => AdvanceLamp(current, nextChoice));
            }
            if (focusControl) first.Focus();
        }

        static readonly DialogueLine[] SampleDialogue = {
            new DialogueLine(false, "今晚的排片空出了一格。邻座想补哪一部？"),
            new DialogueLine(true, "栞把两张旧票根摆在簿子旁，一张朝上，一张背面还写着片名。"),
            new DialogueLine(false, "先留着吧。哪天想起来，我们就从那张票根接着看。"),
            new DialogueLine(true, "她没催着选，只把写着片名的那面轻轻翻了过来。"),
        };
        readonly Queue<DialogueLine> _dialogueQueue = new Queue<DialogueLine>();
        DialogueLine _dialogueCurrent, _dialogueTiara, _dialogueNarration;
        Window _dialogueWindow;
        StackPanel _dialogueCards;
        Button _dialogueNext;
        TextBlock _dialogueStatus;
        bool _dialogueTwoBubbles;
        int _dialogueRead;

        void OpenDialoguePrototype()
        {
            if (_dialogueWindow != null)
            {
                if (_lampFrame == null) { _dialogueWindow.Activate(); return; }
                _dialogueWindow.Close();
            }
            StackPanel body;
            _dialogueWindow = UtilityWindow(PackVoice?"UkaDesk · "+SpeakerName+" · 对白试演":"UkaDesk · 双角色对白试演", out body);
            _dialogueWindow.Closed += delegate { _dialogueWindow = null; _dialogueCards = null; };
            UtilityText(body, Book!=null?Book.sample[0]:"排片簿的一格", true);
            var mode = new WrapPanel { Margin = new Thickness(0, 0, 0, 7) };
            body.Children.Add(mode);
            var single = new RadioButton { Content = "一个气泡", GroupName = "dialogue", IsChecked = !_dialogueTwoBubbles, Margin = new Thickness(0, 0, 10, 0) };
            var doubleBubble = new RadioButton { Content = "两个气泡", GroupName = "dialogue", IsChecked = _dialogueTwoBubbles };
            AutomationProperties.SetAutomationId(single, "dialogue-single");
            AutomationProperties.SetAutomationId(doubleBubble, "dialogue-two");
            mode.Children.Add(single);
            mode.Children.Add(doubleBubble);
            _dialogueCards = new StackPanel();
            body.Children.Add(_dialogueCards);
            _dialogueStatus = ScheduleText("", 12, ScheduleMuted);
            AutomationProperties.SetAutomationId(_dialogueStatus, "dialogue-progress");
            body.Children.Add(_dialogueStatus);
            var buttons = new WrapPanel();
            body.Children.Add(buttons);
            _dialogueNext = UtilityButton(buttons, "下一句", "dialogue-next", ReadDialogueLine);
            UtilityButton(buttons, "从头播放", "dialogue-replay", ResetDialogue);
            single.Checked += delegate { _dialogueTwoBubbles = false; RefreshDialogue(); };
            doubleBubble.Checked += delegate { _dialogueTwoBubbles = true; RefreshDialogue(); };
            ResetDialogue();
            _dialogueWindow.Show();
        }

        void ResetDialogue()
        {
            _dialogueQueue.Clear();
            foreach (var line in ActiveSample) _dialogueQueue.Enqueue(line);
            _dialogueCurrent = _dialogueTiara = _dialogueNarration = null;
            _dialogueRead = 0;
            ReadDialogueLine();
        }

        void ReadDialogueLine()
        {
            if (_dialogueQueue.Count == 0) return;
            _dialogueCurrent = _dialogueQueue.Dequeue();
            if (_dialogueCurrent.Narration) _dialogueNarration = _dialogueCurrent;
            else _dialogueTiara = _dialogueCurrent;
            _dialogueRead++;
            RefreshDialogue();
        }

        void RefreshDialogue()
        {
            _dialogueCards.Children.Clear();
            if (_dialogueTwoBubbles)
            {
                if (_dialogueTiara != null) AddDialogueCard(_dialogueTiara, true);
                if (_dialogueNarration != null) AddDialogueCard(_dialogueNarration, true);
            }
            else if (_dialogueCurrent != null) AddDialogueCard(_dialogueCurrent, false);
            _dialogueStatus.Text = _dialogueRead + " / " + ActiveSample.Length + (_dialogueQueue.Count == 0 ? " · 结束" : "");
            _dialogueNext.IsEnabled = _dialogueQueue.Count > 0;
        }

        void AddDialogueCard(DialogueLine line, bool twoBubbles)
        {
            string speaker = line.Narration ? ("旁白") : SpeakerName;
            var card = new Border
            {
                Background = line.Narration ? ScheduleWash : SchedulePinkWash, BorderBrush = ScheduleLine,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(10),
                Margin = !twoBubbles ? new Thickness(0, 0, 0, 8) :
                    line.Narration ? new Thickness(22, 0, 0, 8) : new Thickness(0, 0, 22, 8),
            };
            AutomationProperties.SetName(card, speaker);
            AutomationProperties.SetAutomationId(card, line.Narration ? "dialogue-narrator-card" : "dialogue-tiara-card");
            var content = new StackPanel();
            card.Child = content;
            UtilityText(content, speaker);
            UtilityText(content, line.Text);
            _dialogueCards.Children.Add(card);
        }
    }
}
