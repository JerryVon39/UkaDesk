using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        const int SnapshotHotkeyId=0x51C;
        string _snapshotHotkey="";
        internal bool AiPaused {get;private set;}
        bool _pauseSaveFailed;
        Action _syncAiPower;
        Action<string> _visionHelp;
        bool _snapshotStarting, _snapshotPermitted;
        int _snapshotVersion;
        DateTime _lastSnapshot;

        void ToggleAiPaused()
        {
            if(_selfTest || _closing)return;
            bool next=!AiPaused;
            try{
                AiVault.SetPaused(next);
                _pauseSaveFailed=false;
            }catch{
                // On failure, keep this process quiet. Never silently resume.
                next=true;_pauseSaveFailed=true;
            }
            AiPaused=next;
            if(next && _aiChat!=null)_aiChat.Pause();
            ResetQuips();
            if(_syncAiPower!=null)_syncAiPower();
            RefreshAiChat();
            if(_pauseSaveFailed)Notify("UkaDesk · AI 已暂停","无法保存 AI 开关。本次运行已暂停，请检查本机设置后再恢复。");
        }

        // No title, executable or pixels in this cache. Only the most recent
        // window identity can bridge the short transfer to the taskbar.
        [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="GetClassNameW")]
        static extern int SnapshotClass(IntPtr hwnd,StringBuilder name,int count);
        [DllImport("user32.dll",EntryPoint="IsWindowVisible")]
        static extern bool VisibleForSnapshot(IntPtr hwnd);
        struct SnapshotTarget
        {
            internal IntPtr Handle;
            internal uint Pid;
            internal DateTime At;
            internal bool Alive()
            {
                uint id;
                return Handle!=IntPtr.Zero && Pid!=0 && VisibleForSnapshot(Handle) && !IsIconic(Handle) &&
                    GetWindowThreadProcessId(Handle,out id)!=0 && id==Pid;
            }
            internal bool Matches(IntPtr handle,uint pid)
            {
                return handle!=IntPtr.Zero && Handle==handle && pid!=0 && Pid==pid;
            }
        }
        SnapshotTarget _recentTarget,_requestedTarget;

        bool Handoff(IntPtr hwnd)
        {
            if(hwnd==IntPtr.Zero)return false;
            if(hwnd==new WindowInteropHelper(this).Handle ||
                (_deskMenu!=null && hwnd==new WindowInteropHelper(_deskMenu).Handle))return true;
            var cls=new StringBuilder(96);
            if(SnapshotClass(hwnd,cls,cls.Capacity)==0)return false;
            string name=cls.ToString();
            return name=="Shell_TrayWnd" || name=="Shell_SecondaryTrayWnd" || name=="NotifyIconOverflowWindow" ||
                name=="TopLevelWindowForOverflowXamlIsland";
        }
        static SnapshotTarget IdentityOfWindow(IntPtr handle)
        {
            uint id;
            if(handle==IntPtr.Zero || GetWindowThreadProcessId(handle,out id)==0)return new SnapshotTarget();
            return new SnapshotTarget{Handle=handle,Pid=id,At=DateTime.UtcNow};
        }
        void TrackQuipTarget(IntPtr current)
        {
            if(!_snapshotPermitted || AiPaused || DeskMenuOpen || _snapshotStarting)return;
            if(!Handoff(current))_recentTarget=IdentityOfWindow(current);
        }
        void RememberQuipTarget()
        {
            _requestedTarget=new SnapshotTarget();
            if(AiPaused || !_snapshotPermitted)return;
            IntPtr fg=GetForegroundWindow();
            if(!Handoff(fg)){_requestedTarget=IdentityOfWindow(fg);return;}
            double age=(DateTime.UtcNow-_recentTarget.At).TotalSeconds;
            if(age>=0 && age<=4 && _recentTarget.Alive())_requestedTarget=_recentTarget;
        }
        void RestoreQuipTarget()
        {
            if(AiPaused || _closing || !_snapshotPermitted || _deskMenu==null)return;
            var h=GetForegroundWindow();
            if(h!=new WindowInteropHelper(_deskMenu).Handle && h!=new WindowInteropHelper(this).Handle)return;
            if(_requestedTarget.Alive() && (DateTime.UtcNow-_requestedTarget.At).TotalMinutes<2)
                SetForegroundWindow(_requestedTarget.Handle);
        }
        void SnapshotKeyPressed()
        {
            if(AiPaused || DeskMenuOpen || _snapshotStarting || _quipRequest!=null || _closing)return;
            _requestedTarget=IdentityOfWindow(GetForegroundWindow());
            RequestSnapshotQuip();
        }
        void SnapshotNote(string message)
        {
            if(_closing || _selfTest || AiPaused || String.IsNullOrEmpty(message))return;
            _quipNote=message;
            if(BubbleReading){LineNotice(message);return;}
            if(IsVisible && !_userHidden && !_autoHidden && !_agentLineVisible && !DeskMenuOpen && !PanelOpen &&
                !_dragging && _seq==null && _speechPrompt==null && _pendingAgentAlerts.Count==0 && _pendingReminders.Count==0){
                try{if(SayAi(message,"calm",true))return;}catch{}
            }
            Notify("UkaDesk · 截图吐槽",message);
        }
        void SnapshotSetup(string message)
        {
            OpenAiSettings();
            if(_visionHelp!=null)_visionHelp(message);
            else SnapshotNote(message);
        }
        async void RequestSnapshotQuip()
        {
            SnapshotTarget target=_requestedTarget;
            _requestedTarget=new SnapshotTarget();
            if(_closing || _selfTest || AiPaused || _snapshotStarting || _quipRequest!=null)return;
            if((DateTime.UtcNow-_lastSnapshot).TotalMilliseconds<800)return;
            _lastSnapshot=DateTime.UtcNow;
            int version=++_snapshotVersion;
            _snapshotStarting=true;
            try{
                var o=AiVault.Load();
                if(AiPaused || o.AiPaused)return;
                if(o.VisionMode!=2 || o.VisionRecipient!=o.QuipProvider){
                    SnapshotSetup("要手动截图，请先选择允许传图、核对范围与接收方并保存。可保持自动吐槽关闭。");return;
                }
                if(!AiVault.HasKey(o.QuipProvider)){
                    SnapshotSetup("请先在 AI 设置中为吐槽模型保存密钥。");return;
                }
                if(!target.Alive() || (DateTime.UtcNow-target.At).TotalMinutes>=2){
                    SnapshotNote("找不到原窗口。请切回目标应用，用截图吐槽快捷键重试。");return;
                }
                _previewAt=default(DateTime);
                if(_aiLine && !IsHeld && !_bubbleIsReminder)DismissBubble();
                // Let the compositor remove both the menu and any old AI bubble.
                await Task.Delay(170);
                if(version!=_snapshotVersion || _closing || AiPaused)return;
                for(int i=0;i<8 && Handoff(GetForegroundWindow());i++){
                    await Task.Delay(75);
                    if(version!=_snapshotVersion || _closing || AiPaused)return;
                }
                if(GetForegroundWindow()!=target.Handle || !target.Alive() || DeskMenuOpen){
                    SnapshotNote("前台窗口已变化，未截图。请切回目标应用后重试。");return;
                }
                TickDesktopVisibility();
                uint pid;string cause;
                string exe=SampleQuipApp(out pid,out cause);
                if(exe==null || !target.Matches(GetForegroundWindow(),pid)){
                    SnapshotNote((cause??"无法确认目标窗口")+"，未截图。");return;
                }
                if(!AiWindowCapture.Allowed(exe,o.VisionApps,o.VisionAnyApp)){
                    SnapshotNote("该应用不在允许截图的范围内，未发送。");return;
                }
                if(_bubbleIsChatter && BubbleReading && !IsHeld && !_bubbleIsReminder)DismissBubble();
                if(!QuipAvailable(true)){SnapshotNote(QuipBlocked()+"，未截图。");return;}
                var scheduler=_activity??AiActivity.ForManualSnapshot();
                string category;int seconds;
                if(!scheduler.Tick(o,exe,DateTime.Now,true,true,out category,out seconds,pid)){
                    SnapshotNote(scheduler.Status??"当前应用不可用，未截图。");return;
                }
                if(version!=_snapshotVersion || _closing || AiPaused || _quipRequest!=null)return;
                GenerateQuip(o,category,seconds,true,exe,pid,target.Handle,scheduler);
            }catch{SnapshotNote("无法安全发起截图吐槽，请检查 AI 设置。");}
            finally{if(version==_snapshotVersion)_snapshotStarting=false;}
        }
    }
}
