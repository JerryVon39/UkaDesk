using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;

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
        // The open menu owns a separate identity. Pausing cancels pending
        // captures but must not erase the window behind that same menu.
        SnapshotTarget _recentTarget,_menuTarget,_requestedTarget;
        bool _menuDirect;
        Window _snapshotPicker;
        [DllImport("kernel32.dll",EntryPoint="GetCurrentProcessId")]
        static extern uint SnapshotProcessId();

        bool Handoff(IntPtr hwnd)
        {
            if(hwnd==IntPtr.Zero)return true;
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
            if(handle==IntPtr.Zero || GetWindowThreadProcessId(handle,out id)==0 || id==SnapshotProcessId())
                return new SnapshotTarget();
            return new SnapshotTarget{Handle=handle,Pid=id,At=DateTime.UtcNow};
        }
        static bool RecentEnough(SnapshotTarget target,double seconds)
        {
            double age=(DateTime.UtcNow-target.At).TotalSeconds;
            return age>=0 && age<=seconds && target.Alive();
        }
        void TrackQuipTarget(IntPtr current)
        {
            if(!_snapshotPermitted || AiPaused || DeskMenuOpen || _snapshotStarting || _snapshotPicker!=null)return;
            // Windows can report no foreground window during WM_ACTIVATE.
            // This is not evidence of an application change.
            if(Handoff(current))return;
            _recentTarget=IdentityOfWindow(current);
        }
        void RememberQuipTarget()
        {
            _menuTarget=new SnapshotTarget();_menuDirect=false;
            var fg=GetForegroundWindow();
            if(!Handoff(fg)){
                // One explicit menu open, even if paused. Never take a
                // screenshot or read a process name until the user requests it.
                _menuTarget=IdentityOfWindow(fg);_menuDirect=true;
                return;
            }
            if(fg!=IntPtr.Zero && !AiPaused && _snapshotPermitted && RecentEnough(_recentTarget,4))
                _menuTarget=_recentTarget;
        }
        void MenuTookFocus(IntPtr previous)
        {
            if(previous==IntPtr.Zero || Handoff(previous) || _deskMenu==null)return;
            var target=IdentityOfWindow(previous);
            // A direct observation and a conflicting activation cannot both
            // be the intended target. Require a choice instead of guessing.
            if(_menuDirect && _menuTarget.Handle!=IntPtr.Zero && !_menuTarget.Matches(target.Handle,target.Pid))
                _menuTarget=new SnapshotTarget();
            else _menuTarget=target;
            _menuDirect=true;
        }
        void RestoreQuipTarget()
        {
            _requestedTarget=new SnapshotTarget();
            if(AiPaused || _closing || !_snapshotPermitted || _deskMenu==null)return;
            var h=GetForegroundWindow();
            var target=_menuTarget;
            if(!RecentEnough(target,120))return;
            if(h!=IntPtr.Zero && h!=target.Handle && h!=new WindowInteropHelper(_deskMenu).Handle &&
                h!=new WindowInteropHelper(this).Handle)return;
            // SetForegroundWindow may synchronously close this menu. Copy
            // before restoring, and never follow a newly focused application.
            _requestedTarget=target;
            if(h!=IntPtr.Zero && h!=target.Handle)SetForegroundWindow(target.Handle);
        }

        void CloseSnapshotPicker()
        {
            if(_snapshotPicker!=null)_snapshotPicker.Close();
        }
        void PickSnapshotTarget(string why,AiOptions options)
        {
            if(_closing || AiPaused || !_snapshotPermitted)return;
            CloseSnapshotPicker();
            StackPanel panel;
            var picker=UtilityWindow("UkaDesk · 选择截图目标",out panel);
            picker.Topmost=true;picker.ShowActivated=false;picker.ShowInTaskbar=true;
            picker.Width=366;picker.MinWidth=300;picker.ResizeMode=ResizeMode.NoResize;
            var area=CurrentWorkAreaDip();
            picker.WindowStartupLocation=WindowStartupLocation.Manual;
            picker.Left=Math.Max(area.Left,area.Right-picker.Width-18);
            picker.Top=area.Top+18;
            AiId(picker,"snapshot-picker");
            AiText(panel,"选择截图目标",null,17,true);
            AiText(panel,why+"。请先点一下目标应用，再点下方按钮。确认前不会截图。",null);
            string scope=options.VisionDisplay?"前台所在整屏":"前台窗口";
            AiText(panel,scope+"  ·  "+AiTitle(options.QuipProvider)+"  ·  按用量计费",null,12);
            var hint=AiText(panel,"等待选择应用…","snapshot-hint",13,true);
            var buttons=new WrapPanel{Margin=new Thickness(0,8,0,0)};
            panel.Children.Add(buttons);
            SnapshotTarget candidate=new SnapshotTarget();
            IntPtr pickerHandle=IntPtr.Zero;
            var started=System.Diagnostics.Stopwatch.StartNew();
            var accept=UtilityButton(buttons,"确认截图吐槽","ai-confirm-target",delegate{
                if(_snapshotPicker!=picker || AiPaused || _closing || started.Elapsed.TotalSeconds>=30)return;
                var selected=candidate;
                IntPtr atClick=GetForegroundWindow();
                if(!ConfirmableTarget(selected,atClick,pickerHandle)){
                    hint.Text="目标已变化，请重新选择。";return;
                }
                if(atClick==pickerHandle)SetForegroundWindow(selected.Handle);
                picker.Close();
                _requestedTarget=selected;
                _lastSnapshot=DateTime.MinValue;
                RequestSnapshotQuip();
            });
            accept.IsEnabled=false;
            UtilityButton(buttons,"取消","ai-cancel-target",picker.Close);
            BindAgentPanel(picker,panel);AiPrimary(accept);
            hint.SetResourceReference(TextBlock.ForegroundProperty,"UkaFocus");
            var selection=AiActivity.ForManualSnapshot();
            var clock=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
            Action refresh=delegate{
                if(started.Elapsed.TotalSeconds>=30 || AiPaused || _closing || !_snapshotPermitted){picker.Close();return;}
                try{
                    IntPtr h=GetForegroundWindow();
                    if(h==IntPtr.Zero && RecentEnough(candidate,1))return;
                    if(h==pickerHandle && candidate.Alive()){
                        // The picker can take focus for keyboard navigation.
                        // Keep only the window that handed activation to it.
                        candidate.At=DateTime.UtcNow;
                        return;
                    }
                    uint pid;string reason;
                    string exe=AiActivity.Foreground(out pid,out reason);
                    if(exe==null || !AiWindowCapture.Allowed(exe,options.VisionApps,options.VisionAnyApp) ||
                       !selection.MaySelectSnapshot(options,exe,DateTime.Now) || h!=GetForegroundWindow()){
                        candidate=new SnapshotTarget();accept.IsEnabled=false;
                        hint.Text=exe==null?"请点选可用的前台应用。":"当前应用未获允许、已屏蔽或处于静默时段。";
                        return;
                    }
                    if(!candidate.Matches(h,pid)){
                        candidate=IdentityOfWindow(h);
                        accept.IsEnabled=false;
                    }else {accept.IsEnabled=candidate.Alive();candidate.At=DateTime.UtcNow;}
                    hint.Text=exe+".exe  ·  "+(30-(int)started.Elapsed.TotalSeconds)+" 秒后取消";
                }catch{accept.IsEnabled=false;candidate=new SnapshotTarget();hint.Text="请重新点选应用。";}
            };
            picker.SourceInitialized+=delegate{
                pickerHandle=new WindowInteropHelper(picker).Handle;
                var source=HwndSource.FromHwnd(pickerHandle);
                if(source!=null)source.AddHook(delegate(IntPtr hwnd,int msg,IntPtr w,IntPtr previous,ref bool handled){
                    if(msg==0x0006 && (w.ToInt64()&0xffff)!=0 && candidate.Handle!=IntPtr.Zero &&
                       previous!=IntPtr.Zero && previous!=candidate.Handle){
                        candidate=new SnapshotTarget();accept.IsEnabled=false;
                        hint.Text="请重新点选目标应用。";
                    }
                    return IntPtr.Zero;
                });
            };
            picker.Closed+=delegate{
                clock.Stop();candidate=new SnapshotTarget();
                if(_snapshotPicker==picker)_snapshotPicker=null;
            };
            clock.Tick+=delegate{refresh();};
            _snapshotPicker=picker;
            try{picker.Show();refresh();if(_snapshotPicker==picker)clock.Start();}
            catch{clock.Stop();_snapshotPicker=null;throw;}
        }
        static bool ConfirmableTarget(SnapshotTarget candidate,IntPtr foreground,IntPtr picker)
        {
            return foreground!=IntPtr.Zero && RecentEnough(candidate,4) &&
                (foreground==candidate.Handle || foreground==picker);
        }
        void SnapshotKeyPressed()
        {
            if(AiPaused || DeskMenuOpen || _snapshotStarting || _quipRequest!=null || _closing)return;
            CloseSnapshotPicker();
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
                _previewAt=default(DateTime);
                if(!RecentEnough(target,120)){
                    PickSnapshotTarget(target.Handle==IntPtr.Zero?"打开菜单时前台不明确":
                        !target.Alive()?"原窗口已关闭或最小化":"原窗口记录已过期",o);return;
                }
                if(_aiLine && !IsHeld && !_bubbleIsReminder)DismissBubble();
                // Let the compositor remove both the menu and any old AI bubble.
                await Task.Delay(170);
                if(version!=_snapshotVersion || _closing || AiPaused)return;
                for(int i=0;i<8 && Handoff(GetForegroundWindow());i++){
                    await Task.Delay(75);
                    if(version!=_snapshotVersion || _closing || AiPaused)return;
                }
                if(GetForegroundWindow()!=target.Handle || !target.Alive() || DeskMenuOpen){
                    PickSnapshotTarget("原窗口未恢复或前台已切换",o);return;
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
