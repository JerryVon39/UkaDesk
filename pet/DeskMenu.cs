using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;
using PixelPoint = System.Drawing.Point;
using PixelRect = System.Drawing.Rectangle;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // An independent HWND works even when the character itself is hidden.
        // Only explicit character interactions should bring the character back.
        DeskMenu _deskMenu;
        bool DeskMenuOpen { get { return _deskMenu != null; } }
        void CloseDeskMenu()
        {
            if (_deskMenu != null) _deskMenu.Close();
        }

        void OpenDeskMenu(bool tray)
        {
            if (_closing || _dragging) return;
            CloseSnapshotPicker();
            CloseDeskMenu();
            if (PanelOpen) _popup.IsOpen = false;
            CancelClick();
            var anchor = System.Windows.Forms.Cursor.Position;
            try
            {
                // Opening the menu activates its HWND. Remember the user's
                // application before that happens; no image is taken here.
                RememberQuipTarget();
                var menu = new DeskMenu(this, tray, anchor);
                _deskMenu = menu;
                menu.Closed += delegate {
                    if(_deskMenu==menu){_deskMenu=null;_menuTarget=new SnapshotTarget();_menuDirect=false;}
                };
                menu.Present();
            }
            catch (Exception ex)
            {
                Log("desktop menu: " + ex);
                CloseDeskMenu();
                Notify("UkaDesk", "菜单未能打开，请重新右键。双击托盘图标仍可显示或隐藏立绘。");
            }
        }

        void OpenMenuSchedule()
        {
            if (!PanelOpen) TogglePanel();
        }

        void MenuProgressChanged(string text)
        {
            if (_deskMenu != null && _deskMenu.OnProgressPage)
                _deskMenu.UpdateProgress(text);
        }

        void ExecuteDeskCommand(string key)
        {
            switch (key)
            {
                case "hide": HideToTray(); break;
                case "show": ShowFromTray(); break;
                case "recall": RecallFromTray(); break;
                case "reset": ResetPositionFromMenu(); break;
                case "quit": BeginQuit(); break;
                case "chat": ChatWithTiara(); break;
                case "ai-chat": OpenAiChat();break;
                case "ai-snapshot": RequestSnapshotQuip();break;
                case "ai-settings": OpenAiSettings();break;
                case "ai-personas": OpenAiPersonas();break;
                case "head": NadeSay(); break;
                case "visit": InviteToTea(); break;
                case "duty": OpenFocus(true); break;
                case "rock": PlayRockPaperScissors(); break;
                case "game": OpenGuessGame(); break;
                case "appearance": OpenAppearance(); break;
                case "agents": OpenAgentCenter();break;
                case "preferences": OpenToolPreferences(); break;
                case "display": OpenDisplaySettings(); break;
                case "bubble": OpenBubbleSettings(); break;
                case "pack": OpenPackLibrary(); break;
                case "trial": OpenLocalGallery(); break;
                case "recent": OpenCompanion(true); break;
                case "all-watching": OpenWebPanel("?tab=continue"); break;
                case "catchup": OpenWebPanel("?tab=catchup"); break;
                case "reminder-center": OpenReminderCenter(); break;
                case "sync": if (IsVisible) SyncBangumi(); else OpenWebPanel("?sync=1"); break;
                case "refresh": RefreshData(true); break;
                case "data": OpenFolder("data"); break;
                case "logs": OpenFolder("cache", "server.log"); break;
                case "startup": OpenAutostartSettings(); break;
                default: RunQuickAction(key); break;
            }
            if (QuickKeys.Contains(key)) RecordQuickUse(key);
        }

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr handle);

        // Keep positions in monitor pixels until Windows has assigned the final DPI.
        internal static PixelPoint MenuPosition(PixelRect work, PixelPoint cursor,
            PixelRect portrait, int width, int height, int gap)
        {
            int highX = Math.Max(work.Left, work.Right - width);
            int highY = Math.Max(work.Top, work.Bottom - height);
            int right = cursor.X + gap, left = cursor.X - width - gap;
            if (!portrait.IsEmpty && portrait.Contains(cursor))
            {
                // Only move to the edge of the character if it remains close to the pointer.
                right = Math.Min(portrait.Right + gap, cursor.X + 9 * gap);
                left = Math.Max(portrait.Left - width - gap, cursor.X - width - 9 * gap);
            }
            int x = right <= highX ? right : left >= work.Left ? left :
                (cursor.X < work.Left + work.Width / 2 ? highX : work.Left);
            int y = cursor.Y + gap;
            if (y > highY) y = Math.Min(highY, Math.Max(work.Top, cursor.Y - height - gap));
            return new PixelPoint(Math.Max(work.Left, Math.Min(highX, x)), Math.Max(work.Top, Math.Min(highY, y)));
        }

        sealed partial class DeskMenu : Window
        {
            readonly PetWindow pet;
            readonly bool tray;
            readonly PixelPoint anchor;
            readonly StackPanel body = new StackPanel();
            readonly StackPanel header = new StackPanel();
            readonly ScrollViewer scroll;
            readonly List<Button> buttons = new List<Button>();
            readonly Stack<KeyValuePair<string,string>> history = new Stack<KeyValuePair<string,string>>();
            readonly string prefix;
            string page = "home";
            int slot, generation;
            bool disposed, positioning;
            public bool OnProgressPage { get { return !disposed && page == "mark"; } }

            public DeskMenu(PetWindow owner, bool fromTray, PixelPoint point)
            {
                pet = owner;
                tray = fromTray;
                page = tray ? "tray" : "home";
                anchor = point;
                prefix = tray ? "tray-" : "pet-";
                Title = tray ? "UkaDesk · 托盘菜单" : "UkaDesk · 立绘菜单";
                AutomationProperties.SetAutomationId(this, prefix + "menu");
                ShowInTaskbar = false;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.Manual;
                AllowsTransparency = true;
                Background = Brushes.Transparent;
                SizeToContent = SizeToContent.Manual;
                Topmost = true;
                Width = PreferredWidth; Height = PreferredHeight;
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
                FontSize = 14;
                UseLayoutRounding = true;
                SnapsToDevicePixels = true;
                TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
                InitTheme();
                var layout = new DockPanel();
                DockPanel.SetDock(header, Dock.Top);
                layout.Children.Add(header);
                scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
                layout.Children.Add(scroll);
                KeyboardNavigation.SetTabNavigation(layout, KeyboardNavigationMode.Cycle);
                Content = new Border { Margin = new Thickness(4), Padding = new Thickness(7),
                    BorderThickness = new Thickness(1), BorderBrush = rule, Background = sheet,
                    CornerRadius = new CornerRadius(13), Child = layout };
                PreviewKeyDown += NavigateKeys;
                // WM_ACTIVATE also fires synchronously inside Window.Close().
                // Mark the window unavailable before WPF starts tearing it down.
                SourceInitialized+=delegate{
                    var source=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
                    if(source!=null)source.AddHook(ObserveActivation);
                };
                Closing += delegate { disposed = true; generation++; };
                Deactivated += delegate { if (!disposed) Close(); };
                DpiChanged += delegate { Dispatcher.BeginInvoke(new Action(PositionMenu)); };
                RenderPage(null);
            }

            IntPtr ObserveActivation(IntPtr hwnd,int msg,IntPtr w,IntPtr previous,ref bool handled)
            {
                if(msg==0x0006 && !disposed && (w.ToInt64()&0xffff)!=0 && pet._deskMenu==this)
                    pet.MenuTookFocus(previous);
                return IntPtr.Zero;
            }

            void PositionMenu()
            {
                if (disposed || positioning) return;
                positioning = true;
                try
                {
                    IntPtr h = new WindowInteropHelper(this).Handle;
                    var source = HwndSource.FromHwnd(h);
                    if (source == null || source.CompositionTarget == null) return;
                    double scale = source.CompositionTarget.TransformToDevice.M11;
                    var screen = Screen.FromPoint(anchor);
                    var area = screen.WorkingArea;
                    Width = Math.Min(PreferredWidth, area.Width / scale);
                    Height = Math.Min(PreferredHeight, area.Height / scale);
                    PixelRect art = PixelRect.Empty;
                    if (!tray && pet._art.IsVisible)
                    {
                        Point corner = pet._art.PointToScreen(new Point());
                        art = new PixelRect((int)corner.X,(int)corner.Y,
                            (int)(pet._art.ActualWidth * scale), (int)(pet._art.ActualHeight * scale));
                    }
                    int w = (int)Math.Ceiling(Width * scale), ht = (int)Math.Ceiling(Height * scale);
                    var pos = MenuPosition(area, anchor, art, w, ht, (int)Math.Ceiling(10 * scale));
                    SetWindowPos(h, HWND_TOPMOST, pos.X, pos.Y, w, ht, SWP_NOACTIVATE);
                }
                finally { positioning = false; }
            }

            public void Present()
            {
                var handle = new WindowInteropHelper(this).EnsureHandle();
                PositionMenu();
                Show();
                if (disposed) return;
                PositionMenu();
                SetForegroundWindow(handle);
                Activate();
                FocusFirst();
            }

            void FocusFirst()
            {
                if (page=="tray" || page=="fullscreen")
                {
                    var selected = buttons.FirstOrDefault(b => b.IsEnabled && b.IsVisible &&
                        AutomationProperties.GetItemStatus(b)=="已选中");
                    if(selected!=null){selected.Focus();return;}
                }
                var target = buttons.FirstOrDefault(b => b.IsEnabled && b.IsVisible && b.Tag as string != "settings" &&
                    b.Tag as string != "back" && b.Tag as string != "close" && b.Tag as string != "history" &&
                    b.Tag as string != "agents" && b.Tag as string != "preferences" && b.Tag as string != "undo-progress");
                if (target != null) target.Focus();
            }

            void NavigateKeys(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape || e.Key == Key.Back || e.Key == Key.BrowserBack)
                {
                    e.Handled = true;
                    if (!e.IsRepeat) Back();
                    return;
                }
                if (e.IsRepeat && (e.Key == Key.Enter || e.Key == Key.Space)) { e.Handled = true; return; }
                var current = Keyboard.FocusedElement as Button;
                if (current == null) return;
                var direction = e.Key == Key.Up ? FocusNavigationDirection.Up :
                    e.Key == Key.Down ? FocusNavigationDirection.Down :
                    e.Key == Key.Left ? FocusNavigationDirection.Left :
                    e.Key == Key.Right ? FocusNavigationDirection.Right :
                    e.Key == Key.Home ? FocusNavigationDirection.First :
                    e.Key == Key.End ? FocusNavigationDirection.Last : FocusNavigationDirection.Next;
                if (direction == FocusNavigationDirection.Next) return;
                e.Handled = true;
                if (e.Key == Key.Home || e.Key == Key.End)
                {
                    var target = e.Key == Key.Home ? buttons.FirstOrDefault(b=>b.IsVisible && b.IsEnabled) : buttons.LastOrDefault(b=>b.IsVisible && b.IsEnabled);
                    if (target != null) target.Focus();
                }
                else current.MoveFocus(new TraversalRequest(direction));
            }

            void Go(string name, string from)
            {
                history.Push(new KeyValuePair<string,string>(page, from));
                page = name;
                RenderPage(name=="theme" ? "theme-"+pet._menuTheme : null);
            }

            void Back()
            {
                if (history.Count == 0) { Close(); return; }
                var previous = history.Pop();
                page = previous.Key;
                RenderPage(previous.Value);
            }

            void Command(string key)
            {
                if (disposed) return;
                if (key == "back") { Back(); return; }
                if (key == "close") { Close(); return; }
                if (key == "mark" || key == "more" || key == "settings" || key == "theme" || key == "history" || key == "maintenance")
                {
                    Go(key, key);
                    return;
                }
                if (key == "power")
                {
                    pet._powerSave = !pet._powerSave;
                    if (!pet.SaveState())
                    {
                        pet._powerSave = !pet._powerSave;
                        RenderPage(key);
                        Note("省电模式未能保存，请稍后再试。");
                        return;
                    }
                    pet.QueueSettingsPatch("power_save",pet._powerSave);
                    RenderPage(key);
                    return;
                }
                // Restoring focus may synchronously deactivate and close this window.
                if (key == "ai-snapshot") pet.RestoreQuipTarget();
                if (!disposed) Close();
                pet.ExecuteDeskCommand(key);
            }

            void RenderPage(string focus)
            {
                generation++;
                buttons.Clear();
                header.Children.Clear();
                body.Children.Clear();
                scroll.ScrollToTop();
                switch (page)
                {
                    case "tray": TrayPage(); break;
                    case "fullscreen": FullscreenPage(); break;
                    case "home": HomePage(); break;
                    case "more": MorePage(); break;
                    case "mark": ProgressPage(); break;
                    case "settings": SettingsPage(); break;
                    case "theme": ThemePage(); break;
                    case "picker": SlotPicker(); break;
                    case "history":
                        SubHeader("最近使用");
                        if (pet._recentQuick.Count == 0) Note("还没有使用过快捷功能。");
                        foreach (var key in pet._recentQuick) Row(key,pet.QuickName(key));
                        break;
                    case "maintenance":
                        SubHeader("维护与诊断");
                        Row("refresh","重算今日数据");
                        Row("data","打开数据文件夹");
                        Row("logs","查看服务日志");
                        break;
                }
                if (IsVisible)
                {
                    // A subpage can be taller than the taskbar quick menu.
                    // Resize at the original click point, including on Back.
                    if (tray) PositionMenu();
                    var target = buttons.FirstOrDefault(b => (string)b.Tag == focus && b.IsEnabled);
                    if (target != null) target.Focus(); else FocusFirst();
                }
            }
        }
    }
}
