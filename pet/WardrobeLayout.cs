using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        static Brush WardrobeAccent { get { return SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Tint("#186755"); } }
        static Brush WardrobePaper { get { return SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.White; } }

        static TextBlock WardrobeLabel(Panel panel, string value, bool heading = false)
        {
            var label = ScheduleText(value, heading ? 15 : 12, heading ? ScheduleInk : ScheduleMuted, heading);
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = new Thickness(0, 0, 0, heading ? 11 : 5);
            panel.Children.Add(label);
            return label;
        }

        static void WardrobeRule(Panel panel)
        {
            panel.Children.Add(new Border { Height = 1, Background = ScheduleLine, Margin = new Thickness(0, 8, 0, 13) });
        }

        static ScrollViewer WardrobeCard(StackPanel content)
        {
            var viewer = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = content, PanningMode = PanningMode.VerticalOnly, Focusable = false
            };
            content.Margin = new Thickness(16);
            return viewer;
        }

        static Border WardrobeFrame(ScrollViewer viewer)
        {
            return new Border
            {
                Child = viewer, Background = WardrobePaper, CornerRadius = new CornerRadius(10),
                BorderBrush = ScheduleLine, BorderThickness = new Thickness(1), Padding = new Thickness(1,4,1,4)
            };
        }

        // Independent columns keep the preview in view when editing long lists.
        // In a narrow window use one scroll surface, leaving tabs and actions fixed.
        static StackPanel WardrobeTab(TabControl tabs, string title, string id, out StackPanel aside)
        {
            var left = new StackPanel();
            aside = new StackPanel();
            var controls = WardrobeCard(left);
            var preview = WardrobeCard(aside);
            var primary = WardrobeFrame(controls);
            var secondary = WardrobeFrame(preview);
            var split = new Grid();
            split.ColumnDefinitions.Add(new ColumnDefinition());
            split.ColumnDefinitions.Add(new ColumnDefinition());
            split.RowDefinitions.Add(new RowDefinition());
            split.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            split.Children.Add(primary);
            split.Children.Add(secondary);
            var page = new ScrollViewer
            {
                Content = split, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false, PanningMode = PanningMode.VerticalOnly
            };
            AutomationProperties.SetAutomationId(page, id + "-page");
            var tab = new TabItem { Header = title, Content = page, Padding = new Thickness(14,8,14,8),
                FontWeight = FontWeights.Medium, FontSize = 13, Foreground = ScheduleInk };
            AutomationProperties.SetAutomationId(tab, id);
            bool? compact = null;
            Action<double> layout = width =>
            {
                bool narrow = width > 0 && width < 728;
                if (compact == narrow) return;
                compact = narrow;
                Grid.SetColumn(secondary, narrow ? 0 : 1);
                Grid.SetRow(secondary, narrow ? 1 : 0);
                split.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
                primary.Margin = narrow ? new Thickness(0,0,0,12) : new Thickness(0,0,6,0);
                secondary.Margin = narrow ? new Thickness() : new Thickness(6,0,0,0);
                controls.VerticalScrollBarVisibility = preview.VerticalScrollBarVisibility =
                    narrow ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
                page.VerticalScrollBarVisibility = narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            };
            layout(tabs.ActualWidth);
            page.SizeChanged += delegate { layout(page.ActualWidth); };
            tabs.SelectionChanged += (sender,e) =>
            {
                if (e.OriginalSource != tabs || tabs.SelectedItem != tab) return;
                page.ScrollToHome(); controls.ScrollToHome(); preview.ScrollToHome();
            };
            tabs.Items.Add(tab);
            return left;
        }

        static TabControl WardrobeTabs()
        {
            var tabs = new TabControl { Padding = new Thickness(0,12,0,0), Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : ToolsCanvas,
                BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch };
            if (!SystemParameters.HighContrast)
            {
                var header = new Style(typeof(TabItem));
                header.Setters.Add(new Setter(Control.TemplateProperty, (ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TabItem'>
  <Border x:Name='Tile' CornerRadius='7' Background='Transparent' Padding='{TemplateBinding Padding}' Margin='0,0,4,0' BorderThickness='1' BorderBrush='Transparent'>
    <ContentPresenter x:Name='Label' ContentSource='Header' TextElement.Foreground='#435D5A' VerticalAlignment='Center'/>
  </Border>
  <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Tile' Property='Background' Value='#EAF3EF'/></Trigger>
    <Trigger Property='IsSelected' Value='True'>
      <Setter TargetName='Tile' Property='Background' Value='#DCEFE7'/>
      <Setter TargetName='Label' Property='TextElement.Foreground' Value='#125844'/>
      <Setter TargetName='Label' Property='TextElement.FontWeight' Value='SemiBold'/>
    </Trigger>
    <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Tile' Property='BorderBrush' Value='#176551'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Tile' Property='Opacity' Value='0.55'/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>")));
                tabs.ItemContainerStyle = header;
            }
            return tabs;
        }

        // Guard user dismissals without blocking explicit discard, shutdown or an
        // external profile import that must invalidate the old editing session.
        static void ProtectWardrobeEdits(Window window, Func<bool> dirty, Action warn)
        {
            window.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape || !dirty()) return;
                var combo = e.OriginalSource as ComboBox;
                if (combo != null && combo.IsDropDownOpen) return;
                e.Handled = true;
                warn();
            };
            window.SourceInitialized += delegate
            {
                var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
                if (source == null) return;
                source.AddHook(delegate(IntPtr hwnd, int message, IntPtr command, IntPtr arg, ref bool handled)
                {
                    const int SystemCommand = 0x0112, CloseCommand = 0xF060;
                    if (message == SystemCommand && (command.ToInt64() & 0xFFF0) == CloseCommand && dirty())
                    {
                        handled = true;
                        warn();
                    }
                    return IntPtr.Zero;
                });
            };
        }
    }
}
