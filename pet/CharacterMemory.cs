using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // The original record belongs to TIARA, even if a different costume was
        // selected before the first upgrade. A costume is not a memory key.
        const string OriginalId="tiara";
        string _who=OriginalId, _focusOwner=OriginalId;
        bool _profilesBound, _profilesReadError;
        int _roleRevision;
        readonly Dictionary<string,MemoryPage> _people=new Dictionary<string,MemoryPage>();
        readonly Dictionary<string,RoleBook> _books=new Dictionary<string,RoleBook>();
        bool Station {get {return _who!=OriginalId;}}
        public sealed class MemoryPage
        {
            public Dictionary<string,string> vars {get;set;}
            public string last_boot_date {get;set;}
            public Dictionary<string,int> stories {get;set;}
            public List<string> recent_lines {get;set;}
            public List<string> favorite_lines {get;set;}
            public AffinityDay affinity_daily {get;set;}
            public string first_duty {get;set;}
            public HolidayLetter new_year_letter {get;set;}
            public LampProgress last_lamp {get;set;}
            public MemoryPage()
            {
                vars=new Dictionary<string,string>();
                last_boot_date=""; first_duty="";
                recent_lines=new List<string>();favorite_lines=new List<string>();
                stories=new Dictionary<string,int>();affinity_daily=new AffinityDay();
            }
        }
        MemoryPage SnapshotRole()
        {
            return new MemoryPage{
                vars=_user, last_boot_date=_lastBootDate, stories=_storyProgress, last_lamp=_lastLamp,
                affinity_daily=_affinityDay,first_duty=_firstDuty,new_year_letter=_newYearLetter,
                recent_lines=_recentLines,favorite_lines=_favoriteLines
            };
        }
        void LoadPages(JavaScriptSerializer ser,Dictionary<string,object> state)
        {
            _focusOwner=StateValue<string>(ser,state,"focus_owner")??OriginalId;
            if(!ValidRoleId(_focusOwner))_focusOwner=OriginalId;
            if(!state.ContainsKey("companion_profiles"))return;
            if(StateValue<int>(ser,state,"profile_version")!=1)throw new InvalidDataException("profile version");
            var pages=StateValue<Dictionary<string,object>>(ser,state,"companion_profiles");
            if(pages==null)throw new InvalidDataException("missing profiles");
            var damaged=new List<string>();
            foreach(var kv in pages){
                try{
                    if(kv.Key==OriginalId || !ValidRoleId(kv.Key))throw new InvalidDataException("profile ID");
                    var page=ser.ConvertToType<MemoryPage>(kv.Value);
                    ValidatePage(kv.Key,page);
                    _people.Add(kv.Key,page);
                }catch{
                    damaged.Add(ValidRoleId(kv.Key)?kv.Key:"无效 ID");
                }
            }
            if(damaged.Count>0){
                _profilesReadError=true;
                _readIssue="需要检查 "+String.Join("、",damaged.Take(6))+" 的档案。其他伙伴可查看，保存已暂停。";
                Log("memory pages protected count="+damaged.Count);
            }
        }
        static bool GoodLamp(LampProgress p){
            return p==null || (p.page>=0 && p.page<=4 && (p.page<=2 ? p.choice==0 : p.choice==1||p.choice==2));
        }
        static void ValidatePage(string key,MemoryPage page)
        {
            VerifyOwner(key,page);
            page.last_boot_date=page.last_boot_date??"";
            page.first_duty=CompanionDate(page.first_duty);
            page.new_year_letter=ValidHolidayLetter(page.new_year_letter);
            page.favorite_lines=ValidFavorites(page.favorite_lines);
            page.recent_lines=page.recent_lines.Where(t=>!String.IsNullOrEmpty(t)&&t.Length<=320).ToList();
            if(page.recent_lines.Count>RecentLimit)page.recent_lines.RemoveRange(0,page.recent_lines.Count-RecentLimit);
        }
        void LoadPeople()
        {
            _people[OriginalId]=SnapshotRole();
            LoadRoleBooks();
            _profilesBound=true;
            BindRole(RoleId(_shellName));
        }
        void BindRole(string who)
        {
            MemoryPage page;
            if(!_people.TryGetValue(who,out page))_people[who]=page=new MemoryPage();
            _who=who;
            if(Station && !page.vars.ContainsKey("affinity"))page.vars["affinity"]="0";
            BindPage(page);
            ResetDailyVars();
        }
        void SavePeople(Dictionary<string,object> state)
        {
            _people[_who]=SnapshotRole();
            foreach(var kv in _people)VerifyOwner(kv.Key,kv.Value);
            var legacy=_people[OriginalId];
            state["vars"]=legacy.vars;state["last_boot_date"]=legacy.last_boot_date;
            state["stories"]=legacy.stories;state["recent_lines"]=legacy.recent_lines;
            state["favorite_lines"]=legacy.favorite_lines;state["new_year_letter"]=legacy.new_year_letter;
            state["affinity_daily"]=legacy.affinity_daily;state["first_duty"]=legacy.first_duty;
            state.Remove("last_lamp"); if(legacy.last_lamp!=null)state["last_lamp"]=legacy.last_lamp;
            state["profile_version"]=1;
            state["active_character"]=_who;
            if(!String.IsNullOrEmpty(_parkedShell))state["parked_shell"]=_parkedShell;
            state["companion_profiles"]=_people.Where(k=>k.Key!=OriginalId).ToDictionary(k=>k.Key,k=>k.Value);
            if(_focusDuty && FocusActive)state["focus_owner"]=_focusOwner;
        }
        void LeaveRole()
        {
            EndAiChat();
            _roleRevision++;_memoryNotice="";
            EndLocalTrack();
            CancelSequence();_seq=null; CancelClick();
            _pendingChatter=null;_pendingHour=false;_pendingHit=null;
            if(_dialogueWindow!=null)_dialogueWindow.Close();
            if(_guessWindow!=null)_guessWindow.Close();
            _guesses.Clear();_guessTarget=0;_guessMessage="";
            StopCompanionSpeech("已切换伙伴。");
            _openStory=null; _lampFrame=null; _lampReview=false;_chooseDuty=false;
            _dailyPrompt=DailyPrompt.None;
            if(_bubbleHost!=null && !_bubbleIsReminder)DismissBubble();
            else if(_bubbleIsReminder){ResetLineTools();UpdateLineTools();ArmBubbleHide();}
            _lastSpoken=""; if(!_bubbleIsReminder)_full="";_lastPoolLine.Clear();_dailyLinePositions.Clear();_ruleAt.Clear();
            _lastNade=_lastNosebleed=_lastPanelSay=_lastIdleSay=DateTime.MinValue;
            _lastPersonaDecay=DateTime.Now;_bumpTimes.Clear();_mood="calm";_birthdaySaid=false;
            _lastPatTime=-10000;_lastLook=-20000;_lastPortraitInput=DateTime.MinValue;
            _drowsyShown=false;_linesReady=false;
        }
        void ChooseRole(string skin)
        {
            string who=RoleId(skin);
            if(!_profilesBound || who==_who)return;
            _people[_who]=SnapshotRole();
            LeaveRole();
            BindRole(who);
            if(UV("first_seen","")=="")SetU("first_seen",TodayTag());
            LoadTalks();BuildLines();_linesReady=true;
            if(!_bubbleIsReminder)_bubbleHeading.Text=SpeakerName;
            if(_bubbleScroll!=null)System.Windows.Automation.AutomationProperties.SetName(_bubbleScroll,SpeakerName+" 台词");
            RefreshCompanion();RefreshFocus();AnnounceBinding();
            int generation=_roleRevision;
            Dispatcher.BeginInvoke(new Action(delegate{
                if(_closing || _roleRevision!=generation || _selfTest)return;
                TickHolidayLetter(DateTime.Now);
                if(!_idleChatter||AmbientDialogueQuiet||_bubbleIsReminder && BubbleReading)return;
                OfferChatter(delegate{
                    if(generation!=_roleRevision)return;
                    bool first=_lastBootDate=="";
                    _lastBootDate=TodayTag();
                    var ctx=new Dictionary<string,string>{{"nickname",Address},{"count",V("count","0")}};
                    var line=first?PickFrom("firstBoot",ctx,1,SpeakerName+"，你好。"):RelationshipGreeting(ctx);
                    Say(line.WithCue(PortraitCue.Hello));
                });
            }));
        }

        // A shared focus timer credits the person with whom it was started, even
        // when another person is on screen when the countdown expires.
        int FinishWithOwner()
        {
            if(_focusOwner==_who){
                if(String.IsNullOrEmpty(_firstDuty))_firstDuty=AffinityDate();
                return CompleteCompanionActivity("duty");
            }
            MemoryPage owner;
            if(!_people.TryGetValue(_focusOwner,out owner))return 0;
            if(String.IsNullOrEmpty(owner.first_duty))owner.first_duty=AffinityDate();
            if(owner.affinity_daily.date!=AffinityDate())owner.affinity_daily=new AffinityDay{date=AffinityDate()};
            var day=owner.affinity_daily;
            if(!String.IsNullOrEmpty(day.activity))return 0;
            string a; int points;
            if(!owner.vars.TryGetValue("affinity",out a)||!Int32.TryParse(a,out points))points=0;
            int gain=Math.Max(0,Math.Min(2,100-points));
            day.activity="duty";day.activity_points=gain;
            owner.vars["affinity"]=(points+gain).ToString(CultureInfo.InvariantCulture);
            return gain;
        }
    }
}
