using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Web.Script.Serialization;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        public sealed class RoleBook
        {
            public string id {get;set;}
            public string description {get;set;}
            public bool usePackVoice {get;set;}
            public string address {get;set;}
            public string focus {get;set;}
            public string fallback {get;set;}
            public string emptySchedule {get;set;}
            public string tone {get;set;}
            public string sampleText {get;set;}
            public int[] thresholds {get;set;}
            public int count {get;set;}
            internal Dictionary<string,ActionRule> actions;
            internal Dictionary<string,Delivery> resolved;
            public string activity {get;set;}
            public string[] options {get;set;}
            public string[] levels {get;set;}
            public string[][] stories {get;set;}
            public string episode {get;set;}
            public string[] endpoints {get;set;}
            public string[][] opening {get;set;}
            public string[][][] endings {get;set;}
            public string[] letter {get;set;}
            public string[] sample {get;set;}
            public Dictionary<string,object> pools {get;set;}
        }
        RoleBook Book {get{RoleBook b;return _books.TryGetValue(_who,out b)?b:null;}}
        // The storage key is independent from the active personality.
        bool PackVoice { get { return Book!=null && (Station || Book.usePackVoice); } }
        string Address {
            get {
                if(!Station)return String.IsNullOrWhiteSpace(_stationAddress)?(Book==null?V("nickname","邻座"):Book.address):_stationAddress;
                return String.IsNullOrWhiteSpace(_stationAddress)?Book.address:_stationAddress;
            }
        }
        string _stationAddress;
        void ReadStationAddress(){
            _stationAddress=null;
            try{
                var js=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
                var file=Path.Combine(_root,"data","library.json");
                var lib=js.Deserialize<Dictionary<string,object>>(File.ReadAllText(file,Encoding.UTF8));
                var user=StateValue<Dictionary<string,object>>(js,lib,"user");
                if(user==null)return;
                _stationAddress=StateValue<string>(js,user,Station?"nickname_for_"+_who:"nickname_for_pet");
                if(!Station && PackVoice){
                    var own=StateValue<string>(js,user,"nickname_for_"+_who);
                    if(!String.IsNullOrWhiteSpace(own))_stationAddress=own.Trim();
                    else if(_stationAddress!=null && (_stationAddress.Trim()=="邻座" || _stationAddress.Trim()=="邻座"))_stationAddress=null;
                }
            }catch(Exception ex){Log("role address: "+ex.GetType().Name);}
        }
        void LoadRoleBooks(){
            _books.Clear();
            foreach(var p in Packs.items)_books[p.id]=p.book;
            if(!_books.ContainsKey(OriginalId)){
                // The embedded factory voice works even if a pack cannot be read.
                using(var stream=typeof(PetWindow).Assembly.GetManifestResourceStream("UkaDesk.ShioriVoice")){
                    if(stream==null)throw new InvalidDataException("本机备用人格缺失。");
                    using(var reader=new StreamReader(stream,Encoding.UTF8)){
                        var voice=new JavaScriptSerializer().Deserialize<RoleBook>(reader.ReadToEnd());
                        _books.Add(OriginalId,voice);
                    }
                }
            }
        }
        string VisitLabel {get{return Book!=null?Book.activity:"喝杯茶";}}
        string SharedTimer {get{return Book!=null?Book.focus:"一起专注";}}
        string MissingDialogue {get{return Book==null?"我在。":Book.fallback;}}
        string PersonText(string key)
        {
            var line=PickFrom(key,null,0,MissingDialogue);
            return Fill(line.Text);
        }
        Line PersonaLine(string key,int face=0){return PickFrom(key,null,face,MissingDialogue);}
        CompanionStory[] ActiveStories {
            get{
                if(Book==null)return Stories;
                return Book.stories.Select(s=>new CompanionStory(s[0],s[1],s[2],s[3],s[4],s[5],s[6],Int32.Parse(s[7],CultureInfo.InvariantCulture))).ToArray();
            }
        }
        string RememberedMoment(){
            if(!PackVoice)return "";
            var options=new List<string>();
            foreach(var s in Book.stories){
                int branch;
                if(_storyProgress.TryGetValue(s[0],out branch) && branch>=1 && branch<=2)options.Add(s[7+branch]);
            }
            if(FinishedLampChoice!=0)options.Add(PersonText("episodeMemory"+FinishedLampChoice));
            if(UI("ritual")==1 || UI("ritual")==2)options.Add(PersonText("recall"+UI("ritual")));
            return options.Count==0?"":options[_rnd.Next(options.Count)];
        }
        Line StationGreeting(){
            var l=PersonaLine("greet"+RelationshipStage,1);
            string memory=RememberedMoment();
            if(memory.Length>0)l.Text+="\n"+memory;
            return l;
        }
        Line Conversation(){
            string memory=RememberedMoment();
            int round=UI("chat_count");
            SetU("chat_count",(round+1).ToString(CultureInfo.InvariantCulture));
            if(memory.Length>0 && round%4==1)return new Line(memory,1);
            if(round%4==3)return PersonaLine("closeChat"+RelationshipStage);
            if(round%8==6 && Book.pools.ContainsKey("filmTalk"))return PersonaLine("filmTalk");
            return PersonaLine("chat",1);
        }
        void StationVisit(){
            if(_dailyPrompt==DailyPrompt.Tea && KeepDailyPrompt())return;
            int generation=_roleRevision;
            Action<int> choose=delegate(int pick){
                if(generation!=_roleRevision)return;
                if(pick==0){if(ReadyForRole(generation))Say(PersonaLine("later"),true);return;}
                int gain=0;
                if(!ChangePage(generation,delegate{
                    gain=CompleteCompanionActivity("tea");
                    SetU("ritual",pick.ToString(CultureInfo.InvariantCulture));
                    SetU("ritual_date",TodayTag());
                    SetU("ritual_total",(UI("ritual_total")+1).ToString(CultureInfo.InvariantCulture));
                }))return;
                RefreshCompanion();
                var line=PersonaLine("option"+pick,1);
                if(gain>0)line.Text+="\n好感 +"+gain;
                Say(line.WithCue(PortraitCue.Tea),true);
            };
            SayDailyPrompt(DailyPrompt.Tea,PersonaLine("invite",1),
                new Choice(Book.options[0],()=>choose(1)),new Choice(Book.options[1],()=>choose(2)),
                new Choice("晚点再说",()=>choose(0)));
        }
        Line CharacterTouch(int today){
            var pick=PersonaLine(today==1?"touch"+RelationshipStage:today%5==0?"manyPats":"nade",1);
            return pick.WithCue(PortraitCue.Pat);
        }
        void StationFocusClosing(int gain){
            var line=PersonaLine(FinishedLampChoice==2?"episodeMemory2":"dutyDone",1);
            if(gain>0)line.Text+="\n好感 +"+gain;
            if(_reminderTrayOnly||!ChatterCanSpeak){Notify(SpeakerName+" · 专注结束",line.Text);return;}
            SayDailyPrompt(DailyPrompt.Duty,line,
                new Choice("休息一会儿",()=>Say(PersonaLine("rest"),true)),
                new Choice("收到了",null));
        }
        string PreviewRole(string shell){
            string id=RoleId(shell);
            MemoryPage pg;
            string val="0";
            if(id==_who) val=UV("affinity","0");
            else if(_people.TryGetValue(id,out pg))val=pg.vars.ContainsKey("affinity")?pg.vars["affinity"]:"0";
            return RoleName(id)+"  ·  好感 "+val+" / 100   "+(id==_who?"同一角色，保留手账":"应用后切换到这位伙伴的手账");
        }
        string EpisodeTitle {get{return Book!=null?Book.episode:LampTitle;}}
        DialogueLine[] ActiveSample {get{
            if(Book==null)return SampleDialogue;
            return Book.sample.Skip(1).Select((text,i)=>new DialogueLine(i%2==1,text)).ToArray();
        }}
    }
}
