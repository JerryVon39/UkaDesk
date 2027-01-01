using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // One local preference for both entry points. Character and speech
        // bubble settings are independent of the desktop menu preference.
        static readonly string[] MenuThemeIds = {"system", "light", "dark", "classic"};
        static readonly string[] MenuThemeLabels = {"粉色 · 跟随系统", "粉白", "粉黑 · 夜间", "经典 · 随角色"};
        string _menuTheme = "system";
        Action _refreshPreferenceTheme;
        Style _pinkMenuRail, _pinkNightMenuRail;

        static string ReadMenuTheme(object value)
        {
            var key = value as string;
            return Array.IndexOf(MenuThemeIds, key) >= 0 ? key : "system";
        }

        static bool DarkWindowsApps()
        {
            try
            {
                var setting = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme",1);
                return Convert.ToInt32(setting ?? 1) == 0;
            }
            catch { return false; }
        }

        static bool NightMenu(string mode, bool windowsNight)
        {
            return mode == "dark" || ((mode == "system" || mode == "classic") && windowsNight);
        }

        bool SaveMenuTheme(string next)
        {
            if (_closing || Array.IndexOf(MenuThemeIds,next)<0) return false;
            if (next == _menuTheme) return true;
            string previous = _menuTheme;
            _menuTheme = next;
            if (!SaveState()) { _menuTheme = previous; return false; }
            if (_refreshPreferenceTheme != null) _refreshPreferenceTheme();
            return true;
        }

        sealed class MenuPalette
        {
            public Brush Sheet, Surface, Text, Muted, Rule, Accent, Selected, Soft, Hover, Danger;
            public bool Night, Classic;

            public MenuPalette(PetWindow pet, bool tray, bool settings)
            {
                Classic = pet._menuTheme == "classic";
                Night = NightMenu(pet._menuTheme,DarkWindowsApps()) && !(Classic && settings);
                if (SystemParameters.HighContrast)
                {
                    Sheet=Surface=Soft=Hover=Selected=SystemColors.MenuBrush;
                    Text=Muted=Accent=Danger=Rule=SystemColors.MenuTextBrush;
                    return;
                }
                if (Classic)
                {
                    var role = pet.CharacterColors;
                    bool rose = !tray && !settings && pet.Book!=null && pet.Book.tone=="bright";
                    bool blue = !tray && !settings && ((role!=null && role.night));
                    Sheet = settings ? ToolsCanvas : Tint(Night ? "#222725" : "#FFFEFC");
                    Surface = settings ? Brushes.White : Sheet;
                    Text = settings ? ScheduleInk : Tint(Night ? "#EFF5F3" : "#24342F");
                    Muted = settings ? ToolsDim : Tint(Night ? "#B9C6C0" : "#566560");
                    Rule = settings ? ToolsLine : Tint(Night ? "#48534F" : "#D8E1DD");
                    Soft = Tint(Night ? "#303935" : "#F1F4F2");
                    Accent = settings ? ToolsAccent : Tint(rose ? (Night ? "#FFB6D0" : "#A13861") :
                        blue ? (Night ? "#AACBFF" : "#345E9A") : (Night ? "#9BE0C7" : "#17634F"));
                    Selected = Tint(rose ? (Night ? "#492B38" : "#FCE9F0") :
                        blue ? (Night ? "#293A55" : "#E7F0FF") : (Night ? "#253F36" : "#E4F2EA"));
                    Hover = Tint(Night ? "#394841" : "#E0EBE6");
                    Danger = Tint(Night ? "#F8B6AD" : "#A34439");
                    return;
                }
                // The light ink and accent match the companion's rose palette.
                // Keep structural surfaces neutral so the accent is easy to spot.
                Sheet = Tint(Night ? "#151417" : settings ? "#FFF7FA" : "#FFFFFF");
                Surface = Tint(Night ? "#211F24" : "#FFFFFF");
                Text = Tint(Night ? "#FAF5F8" : "#392738");
                Muted = Tint(Night ? "#C5BBC1" : "#6F5B66");
                Rule = Tint(Night ? "#443A40" : "#EFD9E1");
                Accent = Tint(Night ? "#FF94B9" : "#AD2856");
                Selected = Tint(Night ? "#482336" : "#FFE7F0");
                Soft = Tint(Night ? "#262329" : "#FFF4F8");
                Hover = Tint(Night ? "#562A40" : "#FFDAE9");
                Danger = Tint(Night ? "#FFA599" : "#AF3939");
            }
        }

        Style MenuRail(MenuPalette palette)
        {
            if (palette.Classic) return palette.Night ?
                (_nightRail ?? (_nightRail=CompactRail(true))) : (_sunRail ?? (_sunRail=CompactRail(false)));
            return palette.Night ?
                (_pinkNightMenuRail ?? (_pinkNightMenuRail=CompactRail(true,true))) :
                (_pinkMenuRail ?? (_pinkMenuRail=CompactRail(false,true)));
        }

        sealed partial class DeskMenu
        {
            void ThemePage()
            {
                SubHeader("菜单配色");
                Note("立绘右键、托盘右键和全部设置共用。");
                bool windowsNight = DarkWindowsApps();
                string[] details = {
                    "随 Windows 切换，当前为"+(windowsNight ? "粉黑" : "粉白"),
                    "白色底，莓粉色点缀",
                    "近黑底，亮粉色点缀",
                    "立绘跟随角色，托盘沿用原色"
                };
                for (int i=0;i<MenuThemeIds.Length;i++)
                {
                    string id = MenuThemeIds[i];
                    bool selected = id==pet._menuTheme;
                    var content = new DockPanel();
                    if (selected) Align(content,MenuIcon("checked",accent),Dock.Right,2);
                    bool dark = NightMenu(id,windowsNight);
                    Brush chip = id=="classic" ? Tint("#31846C") : Tint("#F16B98");
                    var mark = new Border { Width=31,Height=31,CornerRadius=new CornerRadius(8),
                        BorderThickness=new Thickness(1),BorderBrush=dark ? Tint("#65545F") : Tint("#DACDD3"),
                        Background=dark ? Tint("#151417") : Brushes.White,
                        Child=new Border{Width=14,Height=14,Background=chip,CornerRadius=new CornerRadius(7)} };
                    Align(content,mark,Dock.Left,10);
                    var words = new StackPanel{ VerticalAlignment=VerticalAlignment.Center };
                    words.Children.Add(LabelText(MenuThemeLabels[i],selected ? accent : ink,14,true));
                    words.Children.Add(LabelText(details[i],muted,12));
                    content.Children.Add(words);
                    var option=Make("theme-"+id,MenuThemeLabels[i],content,selected?wash:Brushes.Transparent,delegate
                    {
                        bool saved=pet.SaveMenuTheme(id);
                        InitTheme();
                        var frame=(Border)Content;
                        frame.Background=sheet;
                        frame.BorderBrush=rule;
                        RenderPage("theme-"+(saved?id:pet._menuTheme));
                        if (!saved) Note("无法保存配色，已恢复原选项。");
                    });
                    option.Height=55;
                    option.Margin=new Thickness(0,1,0,1);
                    AutomationProperties.SetItemStatus(option,selected?"已选中":"未选中");
                    AutomationProperties.SetHelpText(option,details[i]);
                    body.Children.Add(option);
                }
                Note(SystemParameters.HighContrast ? "高对比度下优先使用 Windows 系统颜色。" : "选择后自动保存，不改变角色气泡和网页主题。");
            }
        }
    }
}
