using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // A visible control belongs to one binding, including restores over the same ID.
        string _memoryNotice="";
        string _readIssue="";
        bool _stagingPage;
        bool _focusWriteDelayed;
        DateTime _lastMemoryNotice=DateTime.MinValue;
        int _lastMemoryRevision=-1;
        // Preserve the on-disk archive byte-for-byte, even when it cannot be
        // deserialized. Never replace an existing backup or the source here.
        string CopyProtectedMemory(){
            if(!_profilesReadError||_selfTest||_closing || !File.Exists(_statePath))
                throw new InvalidOperationException("当前没有需要保全的只读档案。");
            var folder=Path.Combine(_root,"data","desk-recovery");
            Directory.CreateDirectory(folder);
            if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new IOException("无法使用备份目录。");
            var dest=Path.Combine(folder,"state-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".json");
            using(var source=new FileStream(_statePath,FileMode.Open,FileAccess.Read,FileShare.Read)){
                using(var copy=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    source.CopyTo(copy);copy.Flush(true);
                    if(source.Length!=copy.Length)throw new IOException("备份长度不一致。");
                }
            }
            return dest;
        }
        void ProtectedArchiveControls(StackPanel panel){
            UtilityText(panel,ProfileWarning);
            if(_readIssue.Length>0)UtilityText(panel,_readIssue);
            var message=ScheduleText("备份会原样保存本机 state.json。不会修改当前记录。",12,ScheduleMuted);
            message.TextWrapping=TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(message,"companion-protected-notice");
            var actions=new WrapPanel();
            UtilityButton(actions,"备份原档","companion-preserve-raw",delegate{
                try{
                    var file=CopyProtectedMemory();
                    message.Text="原档已另存至 data/desk-recovery/"+Path.GetFileName(file);
                }catch(Exception ex){message.Text="无法完成备份。请检查磁盘及文件占用后重试。";Log("profile backup: "+ex.GetType().Name);}
            });
            UtilityButton(actions,"打开本机档案目录","companion-show-storage",()=>OpenFolder("data"));
            panel.Children.Add(actions);panel.Children.Add(message);
        }
        static readonly HashSet<string> OriginalStories=new HashSet<string>(
            new[]{"first-page","after-credits","next-season","two-cups","after-duty","president-note"},StringComparer.Ordinal);

        static bool OwnedStoryId(string owner,string key){
            if(owner==OriginalId && OriginalStories.Contains(key))return true;
            if(String.IsNullOrEmpty(key)||!key.StartsWith(owner+"-",StringComparison.Ordinal))return false;
            return Regex.IsMatch(key.Substring(owner.Length+1),@"\A[a-z0-9_-]{1,60}\z");
        }
        static void VerifyOwner(string owner,MemoryPage page){
            if(!ValidRoleId(owner)||page==null||page.vars==null||page.stories==null||
                page.affinity_daily==null||page.recent_lines==null||page.favorite_lines==null||!GoodLamp(page.last_lamp))
                throw new InvalidDataException("invalid memory page");
            foreach(var pair in page.stories)
                if(!OwnedStoryId(owner,pair.Key)||pair.Value<0||pair.Value>2)throw new InvalidDataException("story ownership");
            string raw;int score;
            if(page.vars.TryGetValue("affinity",out raw)&&
                (!Int32.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out score)||score<0||score>100))
                throw new InvalidDataException("invalid score");
        }
        static MemoryPage ClonePage(MemoryPage p){
            var js=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
            return js.Deserialize<MemoryPage>(js.Serialize(p));
        }
        void BindPage(MemoryPage page){
            _user=page.vars;_lastBootDate=page.last_boot_date;
            _storyProgress=page.stories;_lastLamp=page.last_lamp;
            _affinityDay=page.affinity_daily;_recentLines=page.recent_lines;_favoriteLines=page.favorite_lines;
            _firstDuty=page.first_duty;_newYearLetter=page.new_year_letter;
        }
        bool MemoryWarning(string message){
            _memoryNotice=message;
            if(_companionContent!=null)RefreshCompanion();
            else if(!_selfTest && !_closing && String.IsNullOrEmpty(Environment.GetEnvironmentVariable("QA_CANCEL_FILE")) &&
                (_lastMemoryRevision!=_roleRevision || (DateTime.Now-_lastMemoryNotice).TotalSeconds>=8)){
                _lastMemoryNotice=DateTime.Now;_lastMemoryRevision=_roleRevision;
                Notify("UkaDesk · 陪伴手账",message);
            }
            return false;
        }
        bool HasWaitingImport(){
            string path=Path.Combine(_root,"data","companion-import.json");
            return File.Exists(Path.Combine(_root,"data",".migration-pending.json"))||
                (File.Exists(path)&&File.GetLastWriteTimeUtc(path)!=_companionImportStamp);
        }
        bool ReadyForRole(int revision){
            if(_closing||_stagingPage||_applyingImport||!_profilesBound||revision!=_roleRevision)return false;
            if(_selfTest)return true;
            if(_profilesReadError)return MemoryWarning("手账处于只读保护，当前操作未记入。请先检查档案。");
            if(_appearanceSavePending)return MemoryWarning("正在切换外观，请稍后再试。");
            string owner=_who;
            CheckCompanionImport();
            if(_closing || revision!=_roleRevision || owner!=_who)
                return MemoryWarning("伙伴或手账已经更新。刚才的操作已取消，请重新选择。");
            if(HasWaitingImport())return MemoryWarning("正在接收迁移资料，请等导入完成后再试。");
            return true;
        }
        // Mutations below are synchronous on the WPF dispatcher. Only a successful
        // replace publishes the new page. Failure restores references, not just numbers.
        bool ChangePage(int revision,Action edit){
            if(!ReadyForRole(revision))return false;
            var owner=_who;var before=SnapshotRole();var oldMood=_mood;
            bool saved=false;
            try{
                var draft=ClonePage(before);
                _stagingPage=true;
                _people[owner]=draft;BindPage(draft);
                edit();
                if(owner!=_who || revision!=_roleRevision)throw new InvalidDataException("role changed during edit");
                _people[owner]=SnapshotRole();
                VerifyOwner(owner,_people[owner]);
                saved=_selfTest || (!HasWaitingImport()&&CommitState());
            }catch(Exception e){Log("memory edit aborted: "+e.GetType().Name);}
            finally{
                _stagingPage=false;
                if(!saved){
                    _people[owner]=before;
                    if(owner==_who){BindPage(before);_mood=oldMood;}
                }
            }
            if(!saved)return MemoryWarning("暂时无法保存，奖励与选择未生效。请检查磁盘或文件占用后重试。");
            _memoryNotice="";
            return true;
        }

        bool CurrentStory(CompanionStory selected){
            return selected!=null && OwnedStoryId(_who,selected.Id) && ActiveStories.Any(x=>x.Id==selected.Id);
        }
        void OpenShort(CompanionStory selected,int revision){
            if(!ReadyForRole(revision)||!CurrentStory(selected))return;
            if(!_storyProgress.ContainsKey(selected.Id)){
                if(UI("affinity")<selected.RequiredAffinity)return;
                if(!ChangePage(revision,delegate{_storyProgress[selected.Id]=0;}))return;
            }
            _openStory=selected;RefreshCompanion();
        }
        // Move an expired timer and its one daily credit in the same state write.
        // If the storage is locked, leave the timer expired and retry on the next tick.
        bool StoreFocusEnd(bool finished,bool expireQuiet,out int gain){
            gain=0;
            if(!_selfTest&&(_profilesReadError||_applyingImport||_appearanceSavePending||HasWaitingImport()))return false;
            var previousTime=_focusUntil;var previousQuiet=_quietUntil;
            bool previousDuty=_focusDuty;string owner=_focusOwner;
            bool award=finished&&previousDuty;
            MemoryPage before=null;bool saved=false;
            try{
                if(award){
                    if(owner==_who)before=SnapshotRole();
                    else if(!_people.TryGetValue(owner,out before))throw new InvalidDataException("missing timer owner");
                    var draft=ClonePage(before);
                    _people[owner]=draft;
                    if(owner==_who)BindPage(draft);
                }
                if(finished){_focusUntil=0;_focusDuty=false;}
                if(expireQuiet)_quietUntil=0;
                if(award)gain=FinishWithOwner();
                saved=_selfTest||(!HasWaitingImport()&&CommitState());
            }catch(Exception e){Log("focus settlement deferred "+e.GetType().Name);}
            finally{
                if(!saved){
                    _focusUntil=previousTime;_focusDuty=previousDuty;_quietUntil=previousQuiet;gain=0;
                    if(before!=null){_people[owner]=before;if(owner==_who)BindPage(before);}
                }
            }
            if(!saved){
                if(!_focusWriteDelayed)MemoryWarning("专注已到时，手账暂时不能写入。恢复后将自动重试。");
                _focusWriteDelayed=true;
                return false;
            }
            if(_focusWriteDelayed)_memoryNotice="";
            _focusWriteDelayed=false;
            return true;
        }
    }
}
