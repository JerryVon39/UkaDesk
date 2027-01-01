using System;
using System.Windows;
using System.Windows.Interop;
using Screen = System.Windows.Forms.Screen;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // Inspect one foreground window per second. No title, process metadata
        // or screen pixels are needed. Never run this from the animation loop.
        bool _fullscreenOnPetScreen, _checkingVisibility;
        IntPtr _lastForeground, _fullTarget;
        string _screenBlock, _lastScreenBlock;
        bool _refreshFullscreen;
        const int ExtendedStyles=-20, TopmostStyle=8;
        int _appliedFullRate;

        int EffectivePlayerFps
        {
            get { return _fullscreenOnPetScreen && _fullscreenMode=="companion" ? Math.Min(30,_playerFps) : _playerFps; }
        }
        bool AssistantActive { get { return _fullscreenOnPetScreen && _fullscreenMode=="assistant"; } }
        bool CompanionActive { get { return _fullscreenOnPetScreen && _fullscreenMode=="companion"; } }
        bool FullscreenChatterPaused
        {
            get { return _fullscreenOnPetScreen && (!AssistantActive || !_fullscreenChatter || _screenBlock!=null); }
        }
        bool FullscreenRemindersPaused
        {
            get { return _fullscreenOnPetScreen && (!AssistantActive || !_fullscreenReminders || _screenBlock!=null); }
        }

        static string ShellBlock()
        {
            int shell;
            return SHQueryUserNotificationState(out shell)==0 ?
                AgentDisplayPolicy.ShellPause(shell) : "无法读取系统通知状态";
        }

        // Windows may report BUSY for an ordinary window. Evaluate geometry
        // independently, including the invisible borders of a maximized window.
        static string InspectForeground(IntPtr foreground, IntPtr pet, out bool full)
        {
            full=false;
            if(foreground==IntPtr.Zero)return "正在切换前台窗口";
            if(foreground==pet || foreground==GetDesktopWindow() || foreground==GetShellWindow())return null;
            RECT r;
            if(IsIconic(foreground) || !GetWindowRect(foreground,out r) || r.Left>=r.Right || r.Top>=r.Bottom)
                return "前台窗口范围暂不可用";
            var screen=Screen.FromHandle(foreground);
            var m=screen.Bounds;
            bool covers=AgentDisplayPolicy.CoversScreen(r.Left,r.Top,r.Right,r.Bottom,m.Left,m.Top,m.Right,m.Bottom);
            bool framed=covers && IsZoomed(foreground) && (GetWindowLong(foreground,-16)&WS_CAPTION)==WS_CAPTION;
            bool client=false;
            if(framed)
            {
                RECT c;
                if(!AgentClientBounds(foreground,out c))return "无法核实最大化窗口范围";
                client=c.Right-c.Left>=m.Width-2 && c.Bottom-c.Top>=m.Height-2;
            }
            if(GetForegroundWindow()!=foreground)return "正在切换前台窗口";
            full=AgentDisplayPolicy.IsFullscreen(covers,framed,client) &&
                screen.DeviceName==Screen.FromHandle(pet).DeviceName;
            return null;
        }

        bool FullscreenOnPetScreen(IntPtr foreground,IntPtr pet)
        {
            bool full;
            return InspectForeground(foreground,pet,out full)==null && full;
        }

        void FullscreenPreferencesChanged()
        {
            _refreshFullscreen=true;
            _fullscreenOverride=IntPtr.Zero;
            TickDesktopVisibility();
        }

        void ReassertFullscreenTop()
        {
            if(!_keepFullscreenTop || _layer!="top" || _fullscreenMode=="immersive" ||
               !_fullscreenOnPetScreen || _fullTarget==IntPtr.Zero || _screenBlock!=null ||
               _closing || _userHidden || _autoHidden || !IsVisible || WindowState==WindowState.Minimized ||
               _dragging || DeskMenuOpen || PanelOpen || GetForegroundWindow()!=_fullTarget)return;
            var hwnd=new WindowInteropHelper(this).Handle;
            if(hwnd==IntPtr.Zero)return;
            // Reorder within the topmost band. Never activate this window or
            // alter the fullscreen application's styles, input or z-order.
            SetWindowPos(hwnd,HWND_TOPMOST,0,0,0,0,SWP_NOACTIVATE|SWP_NOSIZE|SWP_NOMOVE);
        }

        static void RestoreWithoutActivation(Window window)
        {
            bool original=window.ShowActivated;
            try { window.ShowActivated=false; window.Show(); }
            finally { window.ShowActivated=original; }
        }

        void TickDesktopVisibility()
        {
            if(_checkingVisibility || _closing || !_locationReady)return;
            _checkingVisibility=true;
            try
            {
                IntPtr hwnd=new WindowInteropHelper(this).Handle;
                IntPtr foreground=GetForegroundWindow();
                TrackQuipTarget(foreground);
                bool full;
                _screenBlock=InspectForeground(foreground,hwnd,out full);
                if(_screenBlock!=null)return; // don't flash a hidden pet on transient focus loss
                var previous=_fullTarget;
                var priorBlock=_lastScreenBlock;
                _screenBlock=ShellBlock();
                _lastScreenBlock=_screenBlock;
                if(_fullscreenOverride!=IntPtr.Zero && foreground!=hwnd &&
                   (foreground!=_fullscreenOverride || !full)) _fullscreenOverride=IntPtr.Zero;
                bool changed=_refreshFullscreen || previous!=foreground || !_fullscreenOnPetScreen || priorBlock!=_screenBlock;
                _refreshFullscreen=false;
                bool switched=foreground!=_lastForeground;
                _lastForeground=foreground;
                _fullscreenOnPetScreen=full;
                _fullTarget=full ? foreground : IntPtr.Zero;
                bool hide=full && _fullscreenMode=="immersive" && _fullscreenOverride==IntPtr.Zero;
                if(_userHidden)return;
                if(_agentLineVisible && !_agentPreview && full && (_screenBlock!=null ||
                    Array.Exists(_agentOnScreen,item=>FullscreenAgentPause(item)!=null)))RetireAgentLine();
                if(full && FullscreenChatterPaused && _bubbleIsChatter && BubbleReading && !IsHeld && !_bubbleIsReminder)
                    DismissBubble();
                if(hide!=_autoHidden)
                {
                    _autoHidden=hide;
                    if(hide)
                    {
                        _notesHiddenByFullscreen=_notesWindow!=null && _notesWindow.IsVisible;
                        if(_notesHiddenByFullscreen)_notesWindow.Hide();
                        Hide();
                    }
                    else
                    {
                        RestoreWithoutActivation(this);
                        SnapIntoWorkArea();
                        ApplyLayer();
                        if(_notesHiddenByFullscreen && _notesWindow!=null)RestoreWithoutActivation(_notesWindow);
                        _notesHiddenByFullscreen=false;
                    }
                    UpdateLocalSurface(hide || !IsVisible);
                }
                if(_appliedFullRate!=EffectivePlayerFps)
                {
                    _appliedFullRate=EffectivePlayerFps;
                    if(HasPlayer)_desktopMovie.Configure(EffectivePlayerFps,_followMode);
                }
                if(full && changed)ReassertFullscreenTop();
                if(switched && !full && _screenBlock==null && _keepFullscreenTop && _layer=="top" &&
                    IsVisible && !DeskMenuOpen && (GetWindowLong(hwnd,ExtendedStyles)&TopmostStyle)==0)
                    ApplyLayer();
            }
            catch(Exception ex) { _screenBlock="无法核实桌面状态"; Log("fullscreen: "+ex.GetType().Name); }
            finally { _checkingVisibility=false; }
        }

        string FullscreenAgentPause(AgentNotice n)
        {
            return AgentDisplayPolicy.ModePause(_fullscreenOnPetScreen,_fullscreenMode,RequiresHuman(n.State),
                _fullscreenWaiting,_fullscreenCompleted);
        }
    }
}
