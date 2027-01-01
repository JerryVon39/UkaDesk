using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        sealed class CompanionStory
        {
            public readonly string Id, Title, Opening, First, Second, FirstEnding, SecondEnding;
            public readonly int RequiredAffinity;
            public CompanionStory(string id, string title, string opening, string first, string second, string firstEnding, string secondEnding, int requiredAffinity = 0)
            {
                Id = id; Title = title; Opening = opening; First = first; Second = second;
                FirstEnding = firstEnding; SecondEnding = secondEnding;
                RequiredAffinity = requiredAffinity;
            }
        }

        static readonly CompanionStory[] Stories =
        {
            new CompanionStory("first-page", "手账第一页",
                "邻座，手账印歪了。第一页只够写一行。是写今天的日期，还是把位置留给我们第一次忘记看时间的那一晚？",
                "写下今天", "留一个空格",
                "日期写好了。我在下面画了一条很短的线。以后要是忘了从哪天开始，就沿着这条线找回来。",
                "那就空着。我夹了张纸条，免得以后以为自己漏填。上面写的是——等邻座有空的时候。"),
            new CompanionStory("after-credits", "片尾之后",
                "片尾字幕都走完了，桌面还亮着。我本来要把这页归档……邻座，最后一话该写「看完了」，还是「还想再看」？",
                "写「看完了」", "写「还想再看」",
                "好。「看完了」。我把句号写小一点，给你下次想起它的时候留个位置。",
                "那我先不夹书签。……等等，夹在第一话好了。万一有一天你想从头再来呢。"),
            new CompanionStory("next-season", "寄给下一季",
                "下一季的表还是空白。我想在页角给未来的我们留句话。你想提醒自己别追太多，还是记得把喜欢的留到有空的时候？",
                "别排太满", "把喜欢的留好",
                "我写了「留一个晚上给自己」。如果到时候你忘了，我可以装作这是影院的规定。",
                "写好了。等你有空，我把那一页翻给你。今天先合上，喜欢的东西可以慢慢看。"),
            new CompanionStory("two-cups", "两杯茶",
                "放映室有两只杯子。一只放在我的记录簿旁，一只给邻座。下次见面，先喝茶，还是先看今天的安排？",
                "先喝茶", "先说今天的安排",
                "我把茶杯放在门边了。下次你一来，我就先把杯子递给你。",
                "好。今日安排放在最上面，茶放右手边。邻座进门就能看到。", 20),
            new CompanionStory("after-duty", "散场后的十分钟",
                "散场以后，还有十分钟才到锁门的时间。邻座想安静坐一会儿，还是让我记得叫你起来休息？",
                "让我安静一会儿", "提醒我休息",
                "好。我只说一声时间到了。剩下的事，等邻座准备好再聊。",
                "那我会提醒你放下笔，喝水，走两步。工作可以等十分钟。", 45),
            new CompanionStory("president-note", "给邻座的便笺",
                "我写了一张便笺，写到最后才想起，影院的便笺要有落款。邻座想把它夹在手账里，还是贴在最后一页？",
                "夹在手账里", "贴在最后一页",
                "邻座，今天看到哪里，我都替你记着。没做完的事，明天来得及。\n——栞",
                "邻座，下次翻到这里时，可以从你喜欢的那一页开始。放映室的灯，我给你留着。\n——栞", 75),
        };

        public sealed class AffinityDay
        {
            public string date { get; set; }
            public int touch { get; set; }
            public string activity { get; set; }
            public int activity_points { get; set; }
            public int story { get; set; }
        }

        public sealed class HolidayLetter
        {
            public string received { get; set; }
            public bool read { get; set; }
            public bool announced { get; set; }
        }

        static readonly int[] DefaultThresholds = { 0, 20, 45, 75 };
        int[] RelationshipThresholds {get{return Book==null?DefaultThresholds:Book.thresholds;}}
        static readonly string[] RelationshipNames = { "初识", "熟络", "默契", "信赖" };
        AffinityDay _affinityDay = new AffinityDay();
        const int RecentLimit = 12;
        const int FavoriteLimit = 50;
        List<string> _recentLines = new List<string>();
        List<string> _favoriteLines = new List<string>();
        string _firstDuty = "";
        HolidayLetter _newYearLetter;
        bool _idleChatter = true, _hourlyChatter = true, _reduceMotion;
        int _bubbleTimeIndex;
        Action _pendingChatter;
        bool _pendingHour;
        bool _speakingChatter, _bubbleIsChatter;
        long _chatterExpires;
        Dictionary<string, int> _storyProgress = new Dictionary<string, int>();
        string _companionImport = "";
        DateTime _companionImportStamp;
        Window _companionWindow, _focusWindow;
        StackPanel _companionContent, _focusContent;
        TextBlock _focusStatus;
        CompanionStory _openStory;
        int _companionTab;
        long _focusUntil, _quietUntil;
        int _focusPausedSeconds;
        int _focusMinutes = 25;
        bool _reminderTrayOnly;
        bool _chooseDuty, _focusDuty;

        enum DailyPrompt { None, Chat, Tea, Duty, Finale }
        DailyPrompt _dailyPrompt;
        readonly Dictionary<Line[], int> _dailyLinePositions = new Dictionary<Line[], int>();

        static class DailyLines
        {
            public static readonly Line[] Chat =
            {
                new Line("邻座，我在排片表上留了个空格。今晚可以什么都不安排。", FaceIndex("think")),
                new Line("放映室刚安静下来。窗外那阵风，比我翻书的声音还轻。", FaceIndex("normal")),
                new Line("我在手账边上画了个杯子。……第一眼看成碗的话，也算画得像。", FaceIndex("bashful")),
                new Line("今天的记录都在这里。邻座想多坐一会儿，这张椅子也还空着。", FaceIndex("happy")),
            };
            public static readonly Line[] TeaInvitations =
            {
                new Line("茶刚泡好，邻座。要一起喝吗？", FaceIndex("happy")),
                new Line("我多拿了一只杯子。邻座，现在方便坐一会儿吗？", FaceIndex("bashful")),
                new Line("水烧开了。邻座，要把手头的事先放一放吗？", FaceIndex("normal")),
            };
            public static readonly Line[] TeaReplies =
            {
                new Line("茶不烫了。邻座尝尝，我今天少放了一点茶叶。", FaceIndex("happy")),
                new Line("杯子先捧一会儿。等手暖了，再翻下一页。", FaceIndex("normal")),
                new Line("我也歇一口气。……水声一停，放映室还挺安静的。", FaceIndex("bashful")),
            };
            public static readonly Line[] DutyClosings =
            {
                new Line("专注结束。邻座，今天这页可以合上了。", FaceIndex("happy")),
                new Line("时间到了。我已经把笔收好，邻座也歇一会儿吧。", FaceIndex("normal")),
            };
            public static readonly Line[] DutyQuietClosings =
            {
                new Line("专注结束。按约定，我只来告诉邻座一声时间到了。", FaceIndex("normal")),
                new Line("时间到了。灯还亮着，邻座想坐多久都可以。", FaceIndex("happy")),
            };
            public static readonly Line[] DutyRestClosings =
            {
                new Line("专注结束。邻座，约好了要喝口水，再起来走两步。", FaceIndex("happy")),
                new Line("铃响了。先活动一下肩膀，记录簿待会儿再合。", FaceIndex("normal")),
            };
            public static readonly Line[] LampDutyClosings =
            {
                new Line("专注结束。邻座，按交接条上的约定，放下笔一起歇几分钟吧。", FaceIndex("happy")),
                new Line("邻座，簿子已经合上了。上次说要留几分钟休息，我记得。", FaceIndex("normal")),
            };
            public static readonly Line[] LampQuietDutyClosings =
            {
                new Line("专注结束。邻座，按交接条上的约定，安静坐几分钟吧。", FaceIndex("normal")),
                new Line("时间到了。灯给邻座留着，我们像约好的那样安静歇一会儿。", FaceIndex("happy")),
            };
            public static readonly Line[] Finale =
            {
                new Line("片尾看完了。我帮邻座把这一部划到看过那一边。", FaceIndex("happy")),
                new Line("这次不用留个「下回继续」的书签了。邻座，进度已经记好。", FaceIndex("think")),
                new Line("刚才还想问邻座下次看哪一话。……原来已经到最后了。", FaceIndex("bashful")),
            };
        }

        bool BubbleReading
        {
            get { return _bubbleHost != null && _bubbleHost.Visibility == Visibility.Visible; }
        }

        bool CompanionReading
        {
            get { return (_companionWindow != null && _companionWindow.IsVisible) || (_dialogueWindow != null && _dialogueWindow.IsVisible); }
        }
        bool ReducePetMotion { get { return _reduceMotion || !SystemParameters.ClientAreaAnimation; } }

        bool ChatterCanSpeak
        {
            get { return IsVisible && !_closing && !DeskMenuOpen && !_dragging && _speechPrompt==null && !BubbleReading && !CompanionReading &&
                _seq == null && !_recoverReminders && !_snoozeClaimPending && _pendingReminders.Count == 0 &&
                _snoozeSettingsPending == 0 && _progressPending.Count == 0 && !_progressUndoPending; }
        }

        bool ReminderCanSpeak
        {
            get
            {
                return !FullscreenRemindersPaused && IsVisible && !IsHeld && !_reminderTrayOnly && !_dragging && !CompanionReading &&
                    _snoozeSettingsPending == 0 && _progressPending.Count == 0 && !_progressUndoPending &&
                    !PanelOpen && !DeskMenuOpen &&
                    (!BubbleReading || (!_bubble.IsMouseOver && !_bubble.IsKeyboardFocusWithin &&
                        (_dailyPrompt == DailyPrompt.Duty || (_bubbleIsChatter && _choices.Visibility != Visibility.Visible))));
            }
        }

        void OfferChatter(Action speak, bool hourly = false)
        {
            if ((!hourly && DeferIdleLine) || _aiChat!=null || !IsVisible || (hourly ? !_hourlyChatter : !_idleChatter) || AmbientDialogueQuiet) return;
            long now = UnixNow();
            if (_pendingChatter != null && _pendingHour && !hourly && now < _chatterExpires && _hourlyChatter) return;
            _pendingChatter = speak;
            _pendingHour = hourly;
            _chatterExpires = now + (hourly ? 300 : 120);
            TryChatter();
        }

        void TryChatter()
        {
            if (_pendingChatter == null) return;
            if ((!_pendingHour && DeferIdleLine) || _aiChat!=null || !IsVisible || UnixNow() >= _chatterExpires || (_pendingHour ? !_hourlyChatter : !_idleChatter) || AmbientDialogueQuiet)
            {
                _pendingChatter = null;
                return;
            }
            if (!ChatterCanSpeak) return;
            var speak = _pendingChatter;
            _pendingChatter = null;
            _speakingChatter = true;
            try { speak(); }
            finally { _speakingChatter = false; }
        }

        static string CompanionDate(string value)
        {
            DateTime date;
            return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ? value : "";
        }

        static HolidayLetter ValidHolidayLetter(HolidayLetter letter)
        {
            DateTime received;
            return letter != null &&
                DateTime.TryParseExact(letter.received, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out received) &&
                received.Month == 1 && received.Day <= 7 ? letter : null;
        }

        void TickHolidayLetter(DateTime now)
        {
            if (_selfTest || _closing || now.Month != 1 || now.Day > 7) return;
            if (_newYearLetter == null)
            {
                _newYearLetter = new HolidayLetter { received = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
                if (!SaveState()) { _newYearLetter = null; return; }
                if (_companionTab == 4 || (_companionTab == 0 && _openStory == null)) RefreshCompanion();
            }
            if (_newYearLetter.read || _newYearLetter.announced || !_idleChatter || FullscreenChatterPaused || AmbientQuiet ||
                !_newYearLetter.received.StartsWith(now.Year.ToString(CultureInfo.InvariantCulture) + "-", StringComparison.Ordinal) ||
                ReminderQuiet(ReadReminderSettings(), UnixNow())) return;
            _newYearLetter.announced = true;
            if (!SaveState()) { _newYearLetter.announced = false; return; }
            Notify("UkaDesk · 元旦来信", PackVoice?PersonText("newLetter"):"邻座，陪伴手账里有一封信。什么时候想读，什么时候来。");
        }

        static List<string> ValidFavorites(List<string> lines)
        {
            var result = new List<string>();
            var seen = new HashSet<string>();
            if (lines == null) return result;
            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line) || line.Length > 320 || !seen.Add(line)) continue;
                result.Add(line);
                if (result.Count == FavoriteLimit) break;
            }
            return result;
        }

        static string AffinityDate() { return DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        AffinityDay AffinityToday()
        {
            string date = AffinityDate();
            if (_affinityDay.date != date) _affinityDay = new AffinityDay { date = date };
            return _affinityDay;
        }

        int RelationshipStage
        {
            get
            {
                int affinity = UI("affinity");
                for (int i = RelationshipThresholds.Length - 1; i > 0; i--)
                    if (affinity >= RelationshipThresholds[i]) return i;
                return 0;
            }
        }

        int AddAffinity(int points)
        {
            int current = Math.Max(0, Math.Min(100, UI("affinity")));
            int gain = Math.Min(points, 100 - current);
            SetU("affinity", (current + gain).ToString(CultureInfo.InvariantCulture));
            return gain;
        }

        void AwardTouchAffinity(int points)
        {
            var day = AffinityToday();
            day.touch += AddAffinity(Math.Min(points, Math.Max(0, 3 - day.touch)));
        }

        int CompleteCompanionActivity(string kind)
        {
            var day = AffinityToday();
            if (!string.IsNullOrEmpty(day.activity)) return 0;
            day.activity = kind;
            day.activity_points = AddAffinity(2);
            return day.activity_points;
        }

        readonly Dictionary<string,Line[]> _legacyPools=new Dictionary<string,Line[]>();
        Line[] DailyPool(string key,Line[] fallback){
            Line[] lines;
            if(!_legacyPools.TryGetValue(key,out lines))_legacyPools[key]=lines=Pool(key)??fallback;
            return lines;
        }
        Line NextDailyLine(Line[] lines)
        {
            int index;
            if (!_dailyLinePositions.TryGetValue(lines, out index)) index = _rnd.Next(lines.Length);
            _dailyLinePositions[lines] = (index + 1) % lines.Length;
            return lines[index];
        }

        bool KeepDailyPrompt()
        {
            if (_dailyPrompt == DailyPrompt.None || !BubbleReading) return false;
            if (_typer != null && _typer.IsEnabled) CompleteBubbleText();
            return true;
        }

        void SayDailyPrompt(DailyPrompt prompt, Line line, params Choice[] choices)
        {
            var cue = prompt == DailyPrompt.Tea ? PortraitCue.Tea :
                prompt == DailyPrompt.Finale ? PortraitCue.Finale :
                prompt == DailyPrompt.Duty ? PortraitCue.Stretch :
                line.Face == FaceIndex("think") ? PortraitCue.Think : PortraitCue.Speak;
            SayWithChoices(line.WithCue(cue), choices);
            _dailyPrompt = prompt;
            ArmBubbleHide();
        }

        void ChatWithTiara()
        {
            if (_dailyPrompt == DailyPrompt.Chat && KeepDailyPrompt()) return;
            int version=_roleRevision;
            var message=new Line("",0);
            if(PackVoice){
                if(!ChangePage(version,delegate{message=Conversation();}))return;
            }else{
                if(!ReadyForRole(version))return;
                message=NextDailyLine(DailyPool("chat",DailyLines.Chat));
            }
            SayDailyPrompt(DailyPrompt.Chat, message,
                new Choice("再聊一句", ChatWithTiara), new Choice("先到这里", null));
            ScheduleIdleTalk();
        }

        void InviteToTea()
        {
            if (_dailyPrompt == DailyPrompt.Tea && KeepDailyPrompt()) return;
            int version=_roleRevision;
            if(!ReadyForRole(version))return;
            if(PackVoice){StationVisit();return;}
            SayDailyPrompt(DailyPrompt.Tea, NextDailyLine(DailyPool("invite",DailyLines.TeaInvitations)),
                new Choice(Book==null?"一起喝茶":Book.options[0], () =>
                {
                    int gain=0;
                    if(!ChangePage(version,delegate{gain=CompleteCompanionActivity("tea");}))return;
                    RefreshCompanion();
                    var reply = NextDailyLine(DailyPool("teaReply",DailyLines.TeaReplies));
                    if (gain > 0) reply.Text += "\n好感 +" + gain;
                    Say(reply.WithCue(PortraitCue.Tea), true);
                    PlayPetGesture(PetGesture.Nod);
                }), new Choice(Book==null?"晚点再喝":Book.options[1], () => Say(PickFrom("later",null,0,"好，杯子先搁在我这边。邻座有空再来。"),true)));
        }

        void ShowFinale(int port, string id, string name, string revision, string feedback)
        {
            if (!IsVisible) { Notify("UkaDesk · 观看进度", feedback); return; }
            var line = PackVoice ? PersonaLine("finale",1) : NextDailyLine(DailyPool("finale",DailyLines.Finale));
            line.Text = feedback + "\n" + line.Text;
            SayDailyPrompt(DailyPrompt.Finale, line,
                new Choice("归档", () => ArchiveCompleted(port, id, name)),
                new Choice("撤销记录", () => UndoLast(revision)));
        }

        Line RelationshipGreeting(Dictionary<string, string> context)
        {
            if(PackVoice)return StationGreeting();
            string[] lines = {
                "{nickname}，今天的片单已经翻开了。",
                "{nickname}，你来了。我把常用的那页翻好了。",
                "{nickname}，今天也从上次停下的地方接着来吧。",
                "{nickname}，你的座位留好了。我在这里。"
            };
            int choice;
            string preference = "";
            if (_storyProgress.TryGetValue("two-cups", out choice))
            {
                if (choice == 1) preference = "先坐一会儿，茶还热着。";
                if (choice == 2) preference = "今天有 {count} 部排片，我把清单放在手边了。";
            }
            if (FinishedLampChoice == 1) preference += "桌灯给邻座留着，坐下再慢慢说。";
            var greeting=PickFrom("greet"+RelationshipStage,context,RelationshipStage>0?1:0,lines[RelationshipStage]);
            greeting.Text+=FillCtx(preference,context);
            return greeting;
        }

        static T StateValue<T>(JavaScriptSerializer serializer, Dictionary<string, object> state, string key)
        {
            object value;
            return state.TryGetValue(key, out value) && value != null ? serializer.ConvertToType<T>(value) : default(T);
        }

        static Dictionary<string, int> ValidStoryProgress(Dictionary<string, int> progress)
        {
            var result = new Dictionary<string, int>();
            if (progress == null) return result;
            foreach (var story in Stories)
            {
                int step;
                if (progress.TryGetValue(story.Id, out step) && step >= 0 && step <= 2) result[story.Id] = step;
            }
            foreach (var pair in progress)
                if (System.Text.RegularExpressions.Regex.IsMatch(pair.Key,@"^tiara-[a-z0-9_-]{1,60}$") && pair.Value>=0 && pair.Value<=2)
                    result[pair.Key]=pair.Value;
            return result;
        }

        void LoadCompanionState(JavaScriptSerializer serializer, Dictionary<string, object> state)
        {
            _companionImport = StateValue<string>(serializer, state, "companion_import") ?? "";
            var originalStories=StateValue<Dictionary<string,int>>(serializer,state,"stories");
            _storyProgress=ValidStoryProgress(originalStories);
            if(originalStories!=null&&originalStories.Count!=_storyProgress.Count){
                _profilesReadError=true;
                _readIssue="原始手账内存在无法确认归属的剧情。请保留原档后检查。";
            }
            _lastLamp = ReadLampProgress(state);
            _affinityDay = StateValue<AffinityDay>(serializer, state, "affinity_daily") ?? new AffinityDay();
            var lines = StateValue<List<string>>(serializer, state, "recent_lines");
            if (lines != null)
            {
                _recentLines.AddRange(lines.FindAll(line => !string.IsNullOrEmpty(line) && line.Length <= 320));
                if (_recentLines.Count > RecentLimit) _recentLines.RemoveRange(0, _recentLines.Count - RecentLimit);
            }
            _focusUntil = StateValue<long>(serializer, state, "focus_until");
            _focusPausedSeconds = Math.Max(0, Math.Min(180 * 60, StateValue<int>(serializer, state, "focus_paused_seconds")));
            int duration = StateValue<int>(serializer, state, "focus_minutes");
            if (duration >= 1 && duration <= 180) _focusMinutes = duration;
            _focusDuty = FocusActive && StateValue<bool>(serializer, state, "focus_duty");
            _quietUntil = StateValue<long>(serializer, state, "quiet_until");
            LoadQuietPeriods(serializer, state);
            _reminderTrayOnly = StateValue<bool>(serializer, state, "reminder_tray_only");
            _favoriteLines = ValidFavorites(StateValue<List<string>>(serializer, state, "favorite_lines"));
            _firstDuty = CompanionDate(StateValue<string>(serializer, state, "first_duty"));
            _newYearLetter = ValidHolidayLetter(StateValue<HolidayLetter>(serializer, state, "new_year_letter"));
            if (state.ContainsKey("auto_poses")) _autoPoses = StateValue<bool>(serializer, state, "auto_poses");
            if (state.ContainsKey("rest_poses")) _restPoses = StateValue<bool>(serializer, state, "rest_poses");
            if (state.ContainsKey("idle_chatter")) _idleChatter = StateValue<bool>(serializer, state, "idle_chatter");
            if (state.ContainsKey("hourly_chatter")) _hourlyChatter = StateValue<bool>(serializer, state, "hourly_chatter");
            _bubbleTimeIndex = Math.Max(0, Math.Min(3, StateValue<int>(serializer, state, "bubble_time")));
            _reduceMotion = StateValue<bool>(serializer, state, "reduce_motion");
        }

        bool _applyingImport;
        void CheckCompanionImport()
        {
            if (_selfTest || _closing || _appearanceSavePending || _applyingImport) return;
            string data = Path.Combine(_root, "data");
            string file = Path.Combine(data, "companion-import.json");
            string journal = Path.Combine(data, ".migration-pending.json");
            try
            {
                var stamp = File.GetLastWriteTimeUtc(file);
                if (stamp == _companionImportStamp || !File.Exists(file) || File.Exists(journal)) return;
                var serializer = new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
                Dictionary<string, object> envelope;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    envelope = serializer.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                if (File.Exists(journal)) return;
                string id = StateValue<string>(serializer, envelope, "id");
                if (id == _companionImport) { _companionImportStamp = stamp; return; }
                Guid key;
                var memory = StateValue<Dictionary<string, object>>(serializer, envelope, "companion");
                var desktop = StateValue<Dictionary<string, object>>(serializer, envelope, "desktop");
                var pages=StateValue<Dictionary<string,Dictionary<string,object>>>(serializer,envelope,"companion_profiles");
                if(!Guid.TryParseExact(id,"N",out key) || (memory==null && desktop==null && pages==null) || _profilesReadError)return;
                _people[_who]=SnapshotRole();
                var before=serializer.Deserialize<Dictionary<string,MemoryPage>>(serializer.Serialize(_people));
                var original=_people[OriginalId];
                var incoming=new Dictionary<string,MemoryPage>();
                if(memory!=null || (desktop!=null && desktop.ContainsKey("favorites"))){
                    // A backup with no character identity predates separate companions.
                    var t=serializer.Deserialize<MemoryPage>(serializer.Serialize(original));
                    if(memory!=null){
                        string first=StateValue<string>(serializer,memory,"first_seen");
                        DateTime meeting;
                        if(DateTime.TryParseExact(first,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out meeting)){
                            t.vars["first_seen"]=first;
                            int days=(DateTime.Now.Date-meeting).Days+1;
                            foreach(int mark in new[]{7,30,100,200,365})t.vars["milestone_"+mark]=days>=mark?"1":"0";
                        }
                        var counters=StateValue<Dictionary<string,string>>(serializer,memory,"counters");
                        if(counters!=null){
                            foreach(var field in new[]{"nade_today","nade_total","poke_today","poke_total","hug_total","chat_count","ritual_total","nosebleed_total"}){
                                string value;int amount;
                                if(counters.TryGetValue(field,out value)&&Int32.TryParse(value,out amount)&&amount>=0&&amount<=999999999)
                                    t.vars[field]=amount.ToString(CultureInfo.InvariantCulture);
                            }
                            string date;
                            if(counters.TryGetValue("v_date",out date) && !String.IsNullOrEmpty(CompanionDate(date)))t.vars["v_date"]=date;
                        }
                        if(memory.ContainsKey("affinity"))
                            t.vars["affinity"]=Math.Max(0,Math.Min(100,StateValue<int>(serializer,memory,"affinity"))).ToString(CultureInfo.InvariantCulture);
                        t.stories=ValidStoryProgress(StateValue<Dictionary<string,int>>(serializer,memory,"stories"));
                        var lamp=ReadLampProgress(memory);
                        if(lamp!=null)t.last_lamp=lamp;
                        t.affinity_daily=StateValue<AffinityDay>(serializer,memory,"affinity_daily")??new AffinityDay();
                        if(memory.ContainsKey("first_duty"))t.first_duty=CompanionDate(StateValue<string>(serializer,memory,"first_duty"));
                        if(memory.ContainsKey("new_year_letter"))t.new_year_letter=ValidHolidayLetter(StateValue<HolidayLetter>(serializer,memory,"new_year_letter"));
                    }
                    if(desktop!=null && desktop.ContainsKey("favorites"))t.favorite_lines=ValidFavorites(StateValue<List<string>>(serializer,desktop,"favorites"));
                    incoming.Add(OriginalId,t);
                }
                if(pages!=null)foreach(var pair in pages){
                    if(pair.Key==OriginalId || !ValidRoleId(pair.Key))throw new InvalidDataException("profile id");
                    var page=serializer.ConvertToType<MemoryPage>(pair.Value);
                    MemoryPage prior;
                    if(_people.TryGetValue(pair.Key,out prior)){
                        if(!pair.Value.ContainsKey("favorite_lines"))page.favorite_lines=prior.favorite_lines;
                        if(!pair.Value.ContainsKey("recent_lines"))page.recent_lines=prior.recent_lines;
                    }
                    ValidatePage(pair.Key,page);
                    incoming.Add(pair.Key,page);
                }
                // An import can change the active role as well as the notebook.
                // Keep a deep copy of every page and commit the whole desktop once.
                string previousImport=_companionImport, who=_who, previousSkin=_previousShellName,previousParked=_parkedShell;
                var look=CurrentAppearance();
                var notesBefore=_notes;
                bool lips=_mouthEnabled,voice=_autoVoice,muted=_speechMuted;
                int speed=_speechRate;
                bool idle=_idleChatter,hourly=_hourlyChatter,automatic=_autoPoses,rest=_restPoses;
                double oldScale=_scale,oldLeft=Left,oldTop=Top;
                bool committed=false;
                _applyingImport=true;
                try {
                    foreach(var pair in incoming)_people[pair.Key]=pair.Value;
                    if(incoming.ContainsKey(_who)){
                        if(_bubbleHost!=null)LeaveRole();
                        BindRole(_who);
                        if(_bubbleHost!=null){LoadTalks();BuildLines();_linesReady=true;}
                    }
                    if(desktop!=null)ApplyDesktopImport(serializer,desktop);
                    // During construction the controls do not exist yet, so LoadShell
                    // has not had the opportunity to bind the imported role.
                    if(_bubbleSkin==null && RoleId(_shellName)!=_who){
                        _people[_who]=SnapshotRole();
                        BindRole(RoleId(_shellName));
                    }
                    _companionImport=id;
                    committed=CommitState();
                } finally {
                    try {
                        if(!committed){
                            _roleRevision++; // invalidate deferred greetings for the failed role
                            _companionImport=previousImport;
                            _people.Clear();
                            foreach(var pair in before)_people[pair.Key]=pair.Value;
                            _notes=notesBefore;
                            _mouthEnabled=lips;_autoVoice=voice;_speechMuted=muted;_speechRate=speed;
                            _idleChatter=idle;_hourlyChatter=hourly;_autoPoses=automatic;_restPoses=rest;
                            _shellName=look.Shell;_parkedShell=previousParked;
                            BindRole(who);
                            SetAppearanceOptions(look,previousSkin);
                            if(_bubbleSkin==null){ _scale=oldScale;_requestedScale=look.Scale; }
                            else {
                                if(!_scaleFromEnv)ApplyScale(look.Scale,false,false);
                                LoadTalks();BuildLines();_linesReady=true;
                                LoadShell();
                                if(!_bubbleIsReminder)_bubbleHeading.Text=SpeakerName;
                                if(_bubbleScroll!=null)System.Windows.Automation.AutomationProperties.SetName(_bubbleScroll,SpeakerName+" 台词");
                                ApplyBubbleTheme();
                                if(!Double.IsNaN(oldLeft))Left=oldLeft;
                                if(!Double.IsNaN(oldTop))Top=oldTop;
                                RefreshNotes();RefreshCompanion();RefreshFocus();
                            }
                            Log("companion import not saved, previous profile retained");
                        }
                    } finally {_applyingImport=false;}
                }
                AnnounceBinding();
                if(!committed)return;
                _companionImportStamp=stamp;
                RefreshCompanion();
                Log("companion import applied");
            }
            catch (Exception ex) { Log("companion import: " + ex.Message); }
        }

        static string NotebookText(string text)
        {
            if(String.IsNullOrEmpty(text) || text.Length<=320)return text;
            int take=0;
            foreach(int boundary in StringInfo.ParseCombiningCharacters(text)){
                if(boundary>319)break;
                take=boundary;
            }
            return text.Substring(0,take)+"…";
        }
        bool AppendRecentLine(string text)
        {
            text=NotebookText(text);
            if (_recentLines.Count > 0 && _recentLines[_recentLines.Count - 1] == text) return false;
            if (_recentLines.Count >= RecentLimit) _recentLines.RemoveAt(0);
            _recentLines.Add(text);
            return true;
        }
        // Only called inside ChangePage on a cloned page. The interaction and
        // its exact, resolved reply commit or roll back together. No playback
        // is started until the atomic replace has succeeded.
        Line StagePackReply(Line reply)
        {
            if(!_stagingPage)throw new InvalidOperationException("Expected a draft page");
            reply.Text=Fill(reply.Text??"");
            if(reply.Text.Length==0)reply.Text="……";
            reply.Recorded=true;
            AppendRecentLine(reply.Text);
            return reply;
        }
        void RememberLine(string text)
        {
            if(!_selfTest && (_profilesReadError || !_profilesBound || _stagingPage || _applyingImport || HasWaitingImport())){
                MemoryWarning("手账处于保护状态，最近台词未更新。");return;
            }
            if(!AppendRecentLine(text))return;
            if(!_selfTest)QueueRecentLines();
            if (_companionTab == 1) RefreshCompanion();
        }

        static void BringUtilityForward(Window window)
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            if (!window.IsVisible) window.Show();
            window.Activate();
        }

        void OpenCompanion(bool recent)
        {
            RecordQuickUse(recent ? "recent" : "companion");
            OpenCompanionTab(recent ? 1 : 0);
        }

        void OpenCompanionTab(int tab)
        {
            CheckCompanionImport();
            _openStory = null;
            _companionTab = tab;
            if (_companionWindow == null)
            {
                _companionWindow = UtilityWindow("UkaDesk · 陪伴手账", out _companionContent);
                PrepareJournal();
                _companionWindow.Closed += delegate
                {
                    if(!_speechIsBubble)StopCompanionSpeech("已停止朗读。");
                    ClearJournalState();
                    _journalToolbar = null;
                    _journalScroll = null;
                    _journalRoot = null;
                    _companionWindow = null;
                    _companionContent = null;
                    _companionTab = 0;
                };
                RefreshCompanion();
                _companionWindow.Show();
            }
            else { RefreshCompanion(); BringUtilityForward(_companionWindow); }
        }

        CheckBox CompanionOption(Panel panel, string label, string id, bool value, Action<bool> change)
        {
            var option = new CheckBox { Content = label, IsChecked = value, Foreground = ScheduleInk, Margin = new Thickness(0, 5, 0, 5) };
            AutomationProperties.SetAutomationId(option, id);
            option.Checked += delegate { change(true); };
            option.Unchecked += delegate { change(false); };
            panel.Children.Add(option);
            return option;
        }

        void AddStoryIllustration(Panel panel, string key, string title)
        {
            string path = Path.Combine(_root, "assets", "stories", key + ".png");
            if (!File.Exists(path)) return;
            try
            {
                var portrait = new Image { Source = LocalBitmap(path), Height = key == "president-note" ? 294 : 222,
                    Stretch = System.Windows.Media.Stretch.Uniform, Margin = new Thickness(0, 0, 0, 10) };
                AutomationProperties.SetAutomationId(portrait, key + "-art");
                AutomationProperties.SetName(portrait, title + " · 剧情插画");
                panel.Children.Add(portrait);
            }
            catch (Exception ex) { Log("note illustration: " + ex.Message); }
        }

        void RefreshCompanion()
        {
            var panel = _companionContent;
            if (panel == null) return;
            if(_companionWindow!=null)_companionWindow.Title="UkaDesk · "+SpeakerName+"的陪伴手账";
            ChangeJournalPage();
            panel.Children.Clear();
            if(_profilesReadError)ProtectedArchiveControls(panel);
            if(_memoryNotice.Length>0){
                var warning=ScheduleText(_memoryNotice,12,Tint("#963D40"));
                warning.TextWrapping=TextWrapping.Wrap;
                AutomationProperties.SetAutomationId(warning,"companion-save-warning");
                panel.Children.Add(warning);
            }
            if (_companionTab == 5)
            {
                ShowCompanionReport(panel);
                return;
            }
            if (_companionTab == 4)
            {
                ShowHolidayLetter(JournalCard(panel));
                return;
            }
            if (_companionTab == 3)
            {
                var behavior = JournalCard(panel);
                JournalText(behavior, "问候与动作", 16, true);
                CompanionOption(behavior, "启动问候和闲聊", "companion-idle-chatter", _idleChatter, value => { _idleChatter = value; SaveState(); });
                CompanionOption(behavior, "整点报时", "companion-hourly-chatter", _hourlyChatter, value => { _hourlyChatter = value; SaveState(); });
                CompanionOption(behavior, LiveRole?"按台词和互动自动播放表情与动作":"互动时临时换姿势", "companion-auto-poses", _autoPoses,
                    value => {
                        _autoPoses=value;
                        if(!value && HasPlayer && !_localPaused)_desktopMovie.Command("play:Idle:0");
                        ResetPortraitMotion();SaveState();
                    });
                CompanionOption(behavior, (PackVoice||LiveRole)?"空闲时允许休息":"默认姿势下自动阅读与休息", "companion-rest-poses", _restPoses,
                    value => { _restPoses = value; ResetPortraitMotion(); SaveState(); });
                UtilityText(behavior, (PackVoice||LiveRole)?"专注和临时安静时暂停闲聊与报时。":"关闭互动换姿后保留当前姿势。指定的表情、眉眼和口型优先。专注和临时安静时暂停闲聊与报时。");
                if(PackVoice || LiveRole) {
                    var voice = JournalCard(panel);
                    JournalText(voice,"口型与自动朗读",16,true);
                    VoiceOptions(voice);
                    UtilityButton(voice,"调整帧率与鼠标跟随","companion-appearance",OpenAppearance);
                }
                CompanionSpeechOptions(JournalCard(panel));
                return;
            }
            if (_companionTab == 1 || _companionTab == 2)
            {
                ShowJournalLines(panel);
                return;
            }
            if (_openStory == null)
            {
                var summary = JournalCard(panel);
                JournalText(summary,SpeakerName+" · 陪伴手账",19,true);
                if(Book!=null)UtilityText(summary,Book.description);
                JournalText(summary, "首次见面 " + UV("first_seen", "—") + "　·　好感 " + UI("affinity") + " / 100",14,true);
                int stage = RelationshipStage;
                var relations=Book!=null ? Book.levels : RelationshipNames;
                UtilityText(summary, "关系 · " + relations[stage] + (stage + 1 < relations.Length ?
                    "　距「" + relations[stage + 1] + "」还差 " + (RelationshipThresholds[stage + 1] - UI("affinity")) + " 点" : "　已达最高阶段"));
                var today = AffinityToday();
                UtilityText(summary, "今日好感 · 摸头与拥抱 +" + today.touch + " / 3　陪伴 +" + today.activity_points + " / 2　剧情 +" + today.story);
                if (!string.IsNullOrEmpty(today.activity)) UtilityText(summary, "今日陪伴 · 已完成" + (today.activity == "tea" ? (PackVoice?VisitLabel:"喝茶") : (PackVoice?SharedTimer:"值日")));
                var actions = new WrapPanel();
                summary.Children.Add(actions);
                EmphasizeToolButton(UtilityButton(actions, VisitLabel, "companion-tea", InviteToTea));
                UtilityButton(actions, SharedTimer, "companion-duty", () => OpenFocus(true));
                UtilityButton(actions, "对白试演", "companion-dialogue", OpenDialoguePrototype);
                var memories = JournalCard(panel);
                JournalText(memories,"相伴记录",16,true);
                DateTime meeting;
                if (DateTime.TryParseExact(UV("first_seen", ""), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out meeting))
                {
                    int days = (DateTime.Today - meeting).Days + 1;
                    if (days > 0) UtilityText(memories, "今天是一起度过的第 " + days + " 天");
                }
                if(PackVoice && (UI("ritual")==1||UI("ritual")==2))
                    UtilityText(memories,"上次约定 · "+Book.options[UI("ritual")-1]+"　"+UV("ritual_date",""));
                string watched = Station?null:FirstCompletedEntry();
                if (watched != null) UtilityText(memories, watched);
                if (_firstDuty.Length > 0) UtilityText(memories, "第一次"+SharedTimer+" · " + _firstDuty);
                if (memories.Children.Count == 1) UtilityText(memories,"完成一次共同专注后，这里会留下第一次的日期。");
                var stories = JournalCard(panel);
                JournalText(stories,"故事",16,true);
                string lampStatus = _lastLamp == null ? "未读" : FinishedLampChoice == 0 ? "继续阅读" : "回看";
                UtilityButton(stories, EpisodeTitle + "　·　" + lampStatus, "last-lamp", OpenLampStory);
                foreach (var story in ActiveStories)
                {
                    int step;
                    bool started = _storyProgress.TryGetValue(story.Id, out step);
                    bool unlocked = started || UI("affinity") >= story.RequiredAffinity;
                    string status = !unlocked ? "好感 " + story.RequiredAffinity + " 解锁" : !started ? "未读" : step == 0 ? "继续" : "回看";
                    var item = story;
                    int ownerRevision=_roleRevision;
                    UtilityButton(stories, story.Title + "　·　" + status, story.Id, () => OpenShort(item,ownerRevision)).IsEnabled = unlocked;
                }
                return;
            }
            var current = _openStory;
            UtilityButton(panel,"返回手账","companion-story-back",()=>OpenCompanion(false)).HorizontalAlignment=HorizontalAlignment.Left;
            panel = JournalCard(panel);
            int progress;
            _storyProgress.TryGetValue(current.Id, out progress);
            UtilityText(panel, current.Title, true);
            if (!PackVoice && current.RequiredAffinity > 0) AddStoryIllustration(panel, current.Id, current.Title);
            JournalText(panel,current.Opening,15);
            if (progress > 0)
            {
                UtilityText(panel, "你的选择 · " + (progress == 1 ? current.First : current.Second));
                if (current.Id == "president-note") UtilityText(panel, SpeakerName+"的便笺", true);
                JournalText(panel, progress == 1 ? current.FirstEnding : current.SecondEnding,15);
            }
            else
            {
                var choices = new WrapPanel();
                panel.Children.Add(choices);
                int binding=_roleRevision;
                UtilityButton(choices, current.First, "story-choice-one", () => { if(binding==_roleRevision && current==_openStory)FinishStory(current,1); });
                UtilityButton(choices, current.Second, "story-choice-two", () => { if(binding==_roleRevision && current==_openStory)FinishStory(current,2); });
            }
        }

        bool ToggleCompanionFavorite(string text, TextBlock status)
        {
            if(!ReadyForRole(_roleRevision)){status.Text=_memoryNotice;return false;}
            var previous = new List<string>(_favoriteLines);
            if (!_favoriteLines.Remove(text))
            {
                if (_favoriteLines.Count >= FavoriteLimit) { status.Text = "收藏已满。"; return false; }
                _favoriteLines.Add(text);
            }
            if(SaveState()){
                LineNotice(null);
                UpdateLineTools();
                return true;
            }
            // SnapshotRole and the bound page share the list. Restore its contents
            // in place if writing state.json failed, including during migration.
            _favoriteLines.Clear();_favoriteLines.AddRange(previous);
            UpdateLineTools();
            status.Text = _profilesReadError?"手账只读，暂时不能修改收藏。":"暂时无法保存，请稍候重试。";
            return false;
        }

        public sealed class CompanionWatchReport
        {
            public bool ok { get; set; }
            public string from { get; set; }
            public string to { get; set; }
            public int count { get; set; }
            public List<CompanionCompletion> completed { get; set; }
            public Dictionary<string, int> mode { get; set; }
            public CompanionMilestones milestones { get; set; }
        }

        public sealed class CompanionCompletion
        {
            public string title { get; set; }
            public string date { get; set; }
        }

        public sealed class CompanionMilestones
        {
            public string first_watch { get; set; }
            public CompanionCompletion first_completion { get; set; }
            public int watching_days { get; set; }
            public CompanionWatchDay best_day { get; set; }
        }

        public sealed class CompanionWatchDay
        {
            public string date { get; set; }
            public int count { get; set; }
        }

        void ShowCompanionReport(StackPanel panel)
        {
            var heading = JournalCard(panel);
            JournalText(heading,"本地观看周报",16,true);
            var report = new StackPanel();
            var controls = new WrapPanel();
            heading.Children.Add(controls);
            panel.Children.Add(report);
            UtilityButton(controls, "刷新本周", "companion-report-refresh", RefreshCompanion);
            UtilityButton(controls, "在网页查看记录", "companion-report-web", () => OpenWebPanel("?tab=library&report=1"));
            UtilityText(JournalCard(report), "正在读取本机观看记录…");
            int generation = _roleRevision;
            Action<CompanionWatchReport> show = result =>
            {
                if (generation != _roleRevision || _companionTab != 5 || _companionContent == null || !_companionContent.Children.Contains(report)) return;
                report.Children.Clear();
                if (result == null || !result.ok)
                    UtilityText(JournalCard(report), "暂时读不到观看记录，可点「刷新本周」重试。");
                else DisplayCompanionReport(report, result);
            };
            if (_selfTest) { show(null); return; }
            UsePanel(port => System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                CompanionWatchReport data = null;
                try { data = ReadPanelJson<CompanionWatchReport>(port, "/api/watch/report", 4000); }
                catch (Exception ex) { Log("companion report: " + ex.GetType().Name); }
                Dispatcher.BeginInvoke(new Action(() => { if (!_closing) show(data); }));
            }), false, () => show(null));
        }

        void DisplayCompanionReport(StackPanel panel, CompanionWatchReport report)
        {
            var points = report.milestones;
            string summary = report.from + " 至 " + report.to + "（北京时间）\n本周净记 " + report.count + " 集" +
                (points == null ? "。" : "，有 " + points.watching_days + " 天记了观看进度。");
            var overview = JournalCard(panel);
            JournalText(overview,summary,15,true);
            if (report.mode != null)
            {
                int airing, catchup, rewatch;
                report.mode.TryGetValue("airing", out airing);
                report.mode.TryGetValue("catchup", out catchup);
                report.mode.TryGetValue("rewatch", out rewatch);
                UtilityText(overview, "追连载 " + airing + " 集 · 补番 " + catchup + " 集 · 重看 " + rewatch + " 集");
            }
            if (report.completed != null && report.completed.Count > 0)
            {
                var completed = JournalCard(panel);
                JournalText(completed, "本周看完 " + report.completed.Count + " 次",16,true);
                for (int i = 0; i < Math.Min(5, report.completed.Count); i++)
                    UtilityText(completed, report.completed[i].title + " · " + report.completed[i].date);
            }
            if (points != null)
            {
                panel = JournalCard(panel);
                JournalText(panel, "追番里程碑",16,true);
                if (points.first_watch != null) UtilityText(panel, "最早一笔保留的观看记录 · " + points.first_watch);
                if (points.first_completion != null)
                    UtilityText(panel, "首次看完 · " + points.first_completion.title + " · " + points.first_completion.date);
                if (points.best_day != null)
                    UtilityText(panel, "本周观看集数最多的一天 · " + points.best_day.date + " · " + points.best_day.count + " 集");
                if (points.first_watch == null && points.first_completion == null) UtilityText(panel, "记录观看进度后会显示里程碑。");
            }
            var actions = new WrapPanel();
            var status = ScheduleText("", 12, ScheduleMuted);
            int revision = _roleRevision;
            overview.Children.Add(actions);
            overview.Children.Add(status);
            UtilityButton(actions, "朗读周报", "companion-report-speech", () => {
                if(revision==_roleRevision) ReadCompanionLine(summary, status);
            });
            Button favorite = null;
            favorite = UtilityButton(actions, _favoriteLines.Contains(summary) ? "取消收藏" : "收藏周报摘要",
                "companion-report-favorite", () =>
                {
                    if (revision==_roleRevision && ToggleCompanionFavorite(summary, status)) {
                        favorite.Content = _favoriteLines.Contains(summary) ? "取消收藏" : "收藏周报摘要";
                        AutomationProperties.SetName(favorite,(string)favorite.Content);
                    }
                });
        }

        void ShowHolidayLetter(StackPanel panel)
        {
            UtilityText(panel, "元旦来信", true);
            if (_newYearLetter == null)
            {
                UtilityText(panel, "1 月 1 日至 7 日启动桌宠，会收到这封信。收到后可以随时回看。");
                return;
            }
            UtilityText(panel, "收到于 " + _newYearLetter.received);
            if (!_newYearLetter.read)
            {
                var status = ScheduleText("", 12, ScheduleMuted);
                int generation = _roleRevision;
                EmphasizeToolButton(UtilityButton(panel, "拆开信封", "companion-letter-read", () =>
                {
                    if(generation!=_roleRevision || _newYearLetter==null || _newYearLetter.read)return;
                    _newYearLetter.read = true;
                    if (SaveState()) RefreshCompanion();
                    else { _newYearLetter.read = false; status.Text = "暂时无法保存，请稍候重试。"; }
                }));
                panel.Children.Add(status);
                return;
            }
            if(Book!=null){
                foreach(var paragraph in Book.letter)JournalText(panel,paragraph,15);
                JournalText(panel,SpeakerName,14,true).HorizontalAlignment=HorizontalAlignment.Right;
                return;
            }
            UtilityText(panel, "邻座，新年好。");
            UtilityText(panel, "我翻到去年的记录簿，发现有几格还是空的。本来想顺手填上，想了想，又把笔放回去了。那几天也许只是想休息。这样也很好。");
            UtilityText(panel, "今年的第一页，我给你留了一整行。想追什么，什么时候看，都等你自己写。今天先喝杯茶吧，水刚烧开。");
            UtilityText(panel, SpeakerName);
        }

        void FinishStory(CompanionStory story, int choice)
        {
            int revision=_roleRevision;
            if((choice!=1 && choice!=2)||!ReadyForRole(revision)||!CurrentStory(story))return;
            int step;
            if (!_storyProgress.TryGetValue(story.Id, out step) || step != 0) return;
            if(!ChangePage(revision,delegate{
                _storyProgress[story.Id]=choice;
                if(story.RequiredAffinity>0)AffinityToday().story+=AddAffinity(3);
            }))return;
            RefreshCompanion();
        }

        string FirstCompletedEntry()
        {
            try
            {
                string file = Path.Combine(_root, "data", "library.json");
                Dictionary<string, object> library;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    library = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                DateTime earliest = DateTime.MaxValue;
                string title = null;
                foreach (string list in new[] { "watching", "paused", "archived" })
                {
                    object entries;
                    var rows = library.TryGetValue(list, out entries) ? AsList(entries) : null;
                    if (rows == null) continue;
                    foreach (object entry in rows)
                    {
                        var row = entry as Dictionary<string, object>;
                        object watched, name;
                        DateTime date;
                        if (row == null || !FinishedWatch(row) ||
                            !row.TryGetValue("last_watched", out watched) ||
                            !DateTime.TryParseExact(Str(watched), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ||
                            date >= earliest) continue;
                        if (!row.TryGetValue("name_cn", out name) || string.IsNullOrWhiteSpace(Str(name))) row.TryGetValue("name", out name);
                        if (string.IsNullOrWhiteSpace(Str(name))) continue;
                        earliest = date;
                        title = Str(name);
                    }
                }
                return title == null ? null : "最早的看完记录 · " + earliest.ToString("yyyy-MM-dd") + " · " + title;
            }
            catch (Exception ex) { Log("companion journal: " + ex.Message); return null; }
        }

        bool FocusActive { get { return _focusUntil > 0 || _focusPausedSeconds > 0; } }
        bool AmbientQuiet { get { return FocusActive || _quietUntil > UnixNow(); } }
        bool AmbientDialogueQuiet { get { return FullscreenChatterPaused || AmbientQuiet || ReminderQuiet(ReadReminderSettings(), UnixNow()); } }

        void OpenFocus(bool duty = false)
        {
            _chooseDuty = duty;
            if (_focusWindow == null)
            {
                _focusWindow = UtilityWindow("UkaDesk · 专注与安静", out _focusContent);
                _focusWindow.Width = 462;
                _focusWindow.MinWidth = 385;
                _focusContent.Margin = new Thickness(14,14,14,4);
                _focusWindow.Closed += delegate {
                    _focusWindow = null; _focusContent = null; _focusStatus = null;
                    _quietStatus = _focusDetail = null;
                    _focusProgress = null;
                    _focusMinutesDraft = null;
                };
                RefreshFocus();
                _focusWindow.Show();
            }
            else { RefreshFocus(); BringUtilityForward(_focusWindow); }
        }

        void FocusChanged()
        {
            if (AmbientQuiet)
            {
                CancelSequence();
                DismissBubble();
                EndDrowsy();
                StopCompanionSpeech("已停止朗读，进入专注或临时安静。");
            }
            SaveState();
            RefreshFocus();
        }

        void StartFocus(int minutes)
        {
            if (FocusActive || !ReadyForRole(_roleRevision)) return;
            _focusMinutes = minutes;
            _focusDuty = _chooseDuty;
            _focusOwner = _who;
            _focusUntil = UnixNow() + minutes * 60;
            FocusChanged();
        }

        void ToggleFocusPause()
        {
            if (_focusUntil > 0)
            {
                int remaining = (int)(_focusUntil - UnixNow());
                if (remaining <= 0) { TickFocus(); return; }
                _focusPausedSeconds = remaining;
                _focusUntil = 0;
            }
            else if (_focusPausedSeconds > 0)
            {
                _focusUntil = UnixNow() + _focusPausedSeconds;
                _focusPausedSeconds = 0;
            }
            FocusChanged();
        }

        TextBlock _quietStatus, _focusDetail;
        ProgressBar _focusProgress;
        string _focusMinutesDraft;

        void RefreshFocus()
        {
            var panel = _focusContent;
            if (panel == null) return;
            panel.Children.Clear();
            var clock = JournalCard(panel);
            JournalText(clock,(FocusActive ? _focusDuty : _chooseDuty) ?
                (FocusActive && _focusOwner!=_who ? "与 "+RoleName(_focusOwner)+" 的专注" : SharedTimer) : "专注计时",16,true);
            _focusStatus = JournalText(clock,"",FocusActive ? 27 : 14,true);
            if (!SystemParameters.HighContrast) _focusStatus.Foreground = ToolsAccent;
            AutomationProperties.SetAutomationId(_focusStatus, "focus-status");
            _focusProgress = null;
            if (FocusActive)
            {
                _focusMinutesDraft = null;
                _focusProgress = new ProgressBar { Minimum=0,Maximum=Math.Max(1,_focusMinutes*60),
                    Height=6,Margin=new Thickness(0,1,0,9) };
                if (!SystemParameters.HighContrast) {
                    _focusProgress.Foreground = ToolsAccent;
                    _focusProgress.Background = ToolsTint;
                    _focusProgress.BorderThickness = new Thickness(0);
                }
                AutomationProperties.SetName(_focusProgress,"已完成的专注时长（秒）");
                AutomationProperties.SetAutomationId(_focusProgress,"focus-progress");
                clock.Children.Add(_focusProgress);
                var buttons = new WrapPanel();
                clock.Children.Add(buttons);
                EmphasizeToolButton(UtilityButton(buttons, _focusUntil > 0 ? "暂停" : "继续", "focus-pause", ToggleFocusPause));
                UtilityButton(buttons, "结束计时", "focus-end", () =>
                {
                    _focusUntil = 0;
                    _focusPausedSeconds = 0;
                    _focusDuty = false;
                    FocusChanged();
                });
            }
            else
            {
                var presets = new System.Windows.Controls.Primitives.UniformGrid { Rows=1,Columns=4 };
                clock.Children.Add(presets);
                foreach(int minutesOption in new[]{15,25,45,60}) {
                    int selected = minutesOption;
                    var option = UtilityButton(presets,selected+" 分钟","focus-preset-"+selected,()=>StartFocus(selected));
                    option.Padding = new Thickness(3,4,3,4);
                    AutomationProperties.SetName(option,"开始专注 "+selected+" 分钟");
                }
                var buttons = new WrapPanel();
                clock.Children.Add(buttons);
                var last = UtilityButton(buttons,"沿用 "+_focusMinutes+" 分钟","focus-last-duration",()=>StartFocus(_focusMinutes));
                last.ToolTip="按上次的时长开始";
                EmphasizeToolButton(last);
                var minutes = new TextBox { Text = _focusMinutesDraft ?? _focusMinutes.ToString(CultureInfo.InvariantCulture),
                    Width = 62, Margin = new Thickness(6, 0, 6, 6), VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(minutes, "自订分钟数");
                AutomationProperties.SetAutomationId(minutes, "focus-minutes");
                buttons.Children.Add(minutes);
                var unit = JournalText(buttons,"分钟",13);
                unit.VerticalAlignment=VerticalAlignment.Center;
                unit.Margin=new Thickness(0,0,8,6);
                var status = ScheduleText("", 12, SystemParameters.HighContrast?SystemColors.WindowTextBrush:Tint("#963D40"));
                status.Visibility=Visibility.Collapsed;
                AutomationProperties.SetAutomationId(status,"focus-validation");
                minutes.TextChanged += delegate { _focusMinutesDraft=minutes.Text; status.Visibility=Visibility.Collapsed; };
                Action startCustom = () =>
                {
                    int value;
                    if (int.TryParse(minutes.Text, out value) && value >= 1 && value <= 180) StartFocus(value);
                    else { status.Text = "请输入 1–180 的整数。"; status.Visibility=Visibility.Visible; minutes.Focus(); minutes.SelectAll(); }
                };
                UtilityButton(buttons, "自订并开始", "focus-custom", startCustom);
                minutes.KeyDown += (s,e) => {
                    if(e.Key==Key.Enter){e.Handled=true;startCustom();}
                };
                clock.Children.Add(status);
            }
            _focusDetail = JournalText(clock,"",12);
            AutomationProperties.SetAutomationId(_focusDetail,"focus-detail");
            bool quiet = _quietUntil > UnixNow();
            var silence = JournalCard(panel);
            JournalText(silence,"临时安静",16,true);
            _quietStatus = JournalText(silence,"",quiet ? 14 : 13,quiet);
            AutomationProperties.SetAutomationId(_quietStatus,"focus-quiet-status");
            if(quiet && !SystemParameters.HighContrast)_quietStatus.Foreground=ToolsAccent;
            UpdateFocusLabel();
            var quietOptions = new WrapPanel();
            silence.Children.Add(quietOptions);
            foreach (int minutes in new[] { 15, 30, 60 })
            {
                int selected = minutes;
                var quietButton = UtilityButton(quietOptions, minutes + " 分钟", "focus-quiet-" + minutes, () =>
                {
                    SetTemporaryQuiet(selected, UnixNow());
                    FocusChanged();
                });
                quietButton.ToolTip="从现在开始安静 "+minutes+" 分钟";
                AutomationProperties.SetName(quietButton,"安静 "+minutes+" 分钟");
            }
            if (quiet) UtilityButton(quietOptions, "取消临时安静", "focus-quiet-cancel", () =>
            {
                SetTemporaryQuiet(0, UnixNow());
                FocusChanged();
            });
            if(quiet)JournalText(silence,"安静期间的开播和补番提醒只记入记录，重新选择时长会从现在起算。",12);
            var notifications = JournalCard(panel);
            JournalText(notifications,"提醒方式",16,true);
            var tray = new CheckBox { Content = "开播与补番提醒只走托盘", IsChecked = _reminderTrayOnly,
                Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : ScheduleInk, Margin = new Thickness(0,0,0,6) };
            AutomationProperties.SetAutomationId(tray, "focus-tray-only");
            tray.Checked += delegate { _reminderTrayOnly = true; SaveState(); };
            tray.Unchecked += delegate { _reminderTrayOnly = false; SaveState(); };
            notifications.Children.Add(tray);
            JournalText(notifications,"全天生效，仍遵守单番静音和计划免打扰。",12);
            var reminders = new WrapPanel();
            notifications.Children.Add(reminders);
            UtilityButton(reminders, ReminderCenterMenuLabel, "focus-reminder-center", OpenReminderCenter);
            UtilityButton(reminders, "提醒设置", "focus-reminder-settings", () => OpenWebPanel("?reminder-settings=1"));
        }

        void UpdateFocusLabel()
        {
            if (_focusStatus == null) return;
            long now = UnixNow();
            int seconds = _focusUntil > 0 ? (int)Math.Max(0, _focusUntil - now) : _focusPausedSeconds;
            string remaining = (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
            _focusStatus.Text = FocusActive ? (_focusUntil > 0 ? "剩余 " : "已暂停 ") + remaining : "选择时长即可开始";
            if (_focusProgress != null) _focusProgress.Value = Math.Max(0,_focusProgress.Maximum-seconds);
            bool quiet = _quietUntil > now;
            _focusDetail.Text = (_focusUntil>0 ? "预计结束 "+ReminderClock(_focusUntil)+"（北京时间）\n" : "") +
                (FocusActive && quiet ? "安静期间只记录提醒，专注计时可继续。" :
                "专注和暂停时停止闲聊与报时，开播和补番提醒排队等候。") +
                (_pendingReminders.Count > 0 ? "\n" + _pendingReminders.Count + " 条提醒排队中" : "");
            _quietStatus.Text = quiet ? "安静至 "+ReminderClock(_quietUntil)+"（北京时间）" :
                "暂停闲聊和报时，开播与补番提醒只记入记录。";
        }

        void TickFocus()
        {
            long now = UnixNow();
            bool finished = _focusUntil > 0 && _focusUntil <= now;
            bool quietExpired = _quietUntil > 0 && _quietUntil <= now;
            if (!finished && !quietExpired) { UpdateFocusLabel(); return; }
            bool duty = finished && _focusDuty;
            int gain;
            if(!StoreFocusEnd(finished,quietExpired,out gain))return;
            RefreshFocus();
            if (duty) RefreshCompanion();
            if (duty)
            {
                if(_focusOwner==_who)ShowDutyClosing(gain);
                else if(!AmbientDialogueQuiet)Notify("UkaDesk · 专注结束","已记在 "+RoleName(_focusOwner)+"的陪伴手账里。");
            }
            else if (finished)
            {
                var line = Book!=null ? PersonaLine("focusDone",1) : new Line("时间到了。邻座，先松一口气吧。",1);
                if (!AmbientQuiet && !_reminderTrayOnly && ChatterCanSpeak) Say(line.WithCue(PortraitCue.Stretch),true);
                else Notify("UkaDesk · 专注结束",Fill(line.Text));
            }
        }

        void ShowDutyClosing(int gain)
        {
            if (AmbientDialogueQuiet) return;
            if(PackVoice){StationFocusClosing(gain);return;}
            int preference;
            _storyProgress.TryGetValue("after-duty", out preference);
            var lines = preference == 1 ? DailyPool("dutyQuiet",DailyLines.DutyQuietClosings) : preference == 2 ? DailyPool("dutyRest",DailyLines.DutyRestClosings) : DailyPool("dutyDone",DailyLines.DutyClosings);
            if (FinishedLampChoice == 2) lines = preference == 1 ? DailyPool("lampQuiet",DailyLines.LampQuietDutyClosings) : DailyPool("lampDuty",DailyLines.LampDutyClosings);
            var line = NextDailyLine(lines);
            if (gain > 0) line.Text += "\n好感 +" + gain;
            if (_reminderTrayOnly || !ChatterCanSpeak)
            {
                Notify("UkaDesk · 值日结束", line.Text);
                return;
            }
            SayDailyPrompt(DailyPrompt.Duty, line,
                new Choice("收好记录", () => { ChangeCue(PortraitCue.Noted); PlayPetGesture(PetGesture.Nod); }),
                new Choice("歇一会儿", () => Say(new Line("好。我把灯留着，邻座慢慢来。", FaceIndex("happy")), true)));
        }
    }
}
