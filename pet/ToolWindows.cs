using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        static readonly Brush ToolsAccent = Tint("#166653");
        static readonly Brush ToolsTint = Tint("#E5F3EE");
        static readonly Brush ToolsDim = Tint("#52645F");
        static readonly Brush ToolsLine = Tint("#D7E2DD");
        static readonly Brush ToolsCanvas = Tint("#F4F7F6");

        // The desktop tools are independent windows. A hidden character must not
        // be shown merely to open a notebook, a timer, or the settings directory.
        Window UtilityWindow(string title, out StackPanel content)
        {
            var panel = new StackPanel { Margin = new Thickness(18) };
            var win = new Window
            {
                Title = title, Width = 434, MinWidth = 340, MaxHeight = Math.Max(230, CurrentWorkAreaDip().Height - 40),
                SizeToContent = SizeToContent.Height, ShowInTaskbar = true, WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : ToolsCanvas,
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 13,
                UseLayoutRounding = true, SnapsToDevicePixels = true,
                Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }
            };
            TextOptions.SetTextFormattingMode(win, TextFormattingMode.Display);
            if (!SystemParameters.HighContrast)
            {
                // Named brushes let the preferences window override its own
                // chrome without changing unrelated tools, the pet or balloons.
                var defaults=Application.Current == null ? win.Resources : Application.Current.Resources;
                if (!defaults.Contains("UkaField"))
                {
                    defaults["UkaField"]=Brushes.White;
                    defaults["UkaArrow"]=Tint("#316554");
                    defaults["UkaLine"]=Tint("#CBDAD3");
                    defaults["UkaFocus"]=ToolsAccent;
                    defaults["UkaHover"]=Tint("#348B73");
                    defaults["UkaPointer"]=Tint("#13248D71");
                    defaults["UkaPressed"]=Tint("#29248D71");
                    defaults["UkaOutline"]=Tint("#AA64B99F");
                }
                var style = new Style(typeof(TextBox));
                style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,5,8,5)));
                style.Setters.Add(new Setter(Control.MinHeightProperty,32.0));
                style.Setters.Add(new Setter(Control.ForegroundProperty,ScheduleInk));
                style.Setters.Add(new Setter(Control.BorderBrushProperty,ToolsLine));
                style.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.White));
                style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center));
                style.Setters.Add(new Setter(Control.TemplateProperty,ToolTextTemplate()));
                var focus = new Trigger { Property=UIElement.IsKeyboardFocusWithinProperty,Value=true };
                focus.Setters.Add(new Setter(Control.BorderBrushProperty,new DynamicResourceExtension("UkaFocus")));
                style.Triggers.Add(focus);
                win.Resources[typeof(TextBox)] = style;
                var combo = new Style(typeof(ComboBox));
                combo.Setters.Add(new Setter(Control.MinHeightProperty,32.0));
                combo.Setters.Add(new Setter(Control.ForegroundProperty,ScheduleInk));
                combo.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(7,4,5,4)));
                combo.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center));
                var normal = new Trigger { Property=ComboBox.IsEditableProperty, Value=false };
                normal.Setters.Add(new Setter(Control.TemplateProperty,ToolSelectTemplate()));
                combo.Triggers.Add(normal);
                win.Resources[typeof(ComboBox)] = combo;
            }
            // Let an open list or an editor consume Escape before closing its parent.
            win.KeyDown += delegate(object sender,KeyEventArgs e) {
                if (!e.Handled && e.Key == Key.Escape && !e.IsRepeat) { e.Handled = true; win.Close(); }
            };
            content = panel;
            return win;
        }

        static ControlTemplate _toolTemplate, _toolText, _toolSelect;
        static ControlTemplate ToolTextTemplate()
        {
            if (_toolText==null) _toolText=(ControlTemplate)XamlReader.Parse(@"
<ControlTemplate TargetType='TextBox' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Border x:Name='frame' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='6'>
    <ScrollViewer x:Name='PART_ContentHost' Focusable='False'/>
  </Border>
  <ControlTemplate.Triggers>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='frame' Property='Opacity' Value='0.62'/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>");
            return _toolText;
        }

        // Editable rehearsal text keeps the system ComboBox with its IME and caret.
        static ControlTemplate ToolSelectTemplate()
        {
            if (_toolSelect==null) _toolSelect=(ControlTemplate)XamlReader.Parse(@"
<ControlTemplate TargetType='ComboBox' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Grid x:Name='base'>
    <Border x:Name='frame' BorderThickness='1' BorderBrush='{DynamicResource UkaLine}' Background='{DynamicResource UkaField}' CornerRadius='6'/>
    <ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
      <ToggleButton.Template>
        <ControlTemplate TargetType='ToggleButton'>
          <Grid Background='Transparent'><Path Data='M0,0 L4,4 L8,0' Stroke='{DynamicResource UkaArrow}' StrokeThickness='1.5' Margin='0,0,11,0' HorizontalAlignment='Right' VerticalAlignment='Center'/></Grid>
        </ControlTemplate>
      </ToggleButton.Template>
    </ToggleButton>
    <ContentPresenter IsHitTestVisible='False' VerticalAlignment='Center' Margin='10,3,28,3'
        HorizontalAlignment='Stretch' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' ClipToBounds='True'/>
    <Popup x:Name='PART_Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False'>
      <Border MinWidth='{Binding ActualWidth, ElementName=base}' MaxHeight='{TemplateBinding MaxDropDownHeight}' Background='{DynamicResource UkaField}' BorderThickness='1' BorderBrush='{DynamicResource UkaLine}' CornerRadius='6' Padding='3'>
        <ScrollViewer CanContentScroll='True' HorizontalScrollBarVisibility='Disabled' VerticalScrollBarVisibility='Auto'>
          <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/>
        </ScrollViewer>
      </Border>
    </Popup>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='frame' Property='BorderBrush' Value='{DynamicResource UkaFocus}'/></Trigger>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='frame' Property='BorderBrush' Value='{DynamicResource UkaHover}'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='base' Property='Opacity' Value='0.55'/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>");
            return _toolSelect;
        }
        static ControlTemplate ToolTemplate()
        {
            if (_toolTemplate == null) _toolTemplate = (ControlTemplate)XamlReader.Parse(@"
<ControlTemplate TargetType='Button' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Border x:Name='face' CornerRadius='6' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
    <Grid>
      <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center' RecognizesAccessKey='False'/>
      <Border x:Name='glow' IsHitTestVisible='False' Margin='-4,-2' CornerRadius='4'/>
    </Grid>
  </Border>
  <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='face' Property='BorderBrush' Value='{DynamicResource UkaHover}'/><Setter TargetName='glow' Property='Background' Value='{DynamicResource UkaPointer}'/></Trigger>
    <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='face' Property='BorderBrush' Value='{DynamicResource UkaFocus}'/><Setter TargetName='glow' Property='BorderThickness' Value='1'/><Setter TargetName='glow' Property='BorderBrush' Value='{DynamicResource UkaOutline}'/></Trigger>
    <Trigger Property='IsPressed' Value='True'><Setter TargetName='glow' Property='Background' Value='{DynamicResource UkaPressed}'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='face' Property='Opacity' Value='0.54'/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>");
            return _toolTemplate;
        }

        static void EmphasizeToolButton(Button button)
        {
            button.FontWeight = FontWeights.SemiBold;
            if (SystemParameters.HighContrast) return;
            button.Background = ToolsAccent;
            button.BorderBrush = ToolsAccent;
            button.Foreground = Brushes.White;
        }

        Button UtilityButton(Panel panel, string text, string id, Action action)
        {
            var button = new Button { Content = text, FontSize = 13, MinHeight = 32, Padding = new Thickness(10,4,10,4),
                Margin = new Thickness(0,0,6,6), Cursor=Cursors.Hand, HorizontalContentAlignment=HorizontalAlignment.Center };
            if (!SystemParameters.HighContrast)
            {
                button.Background = Brushes.White;
                button.Foreground = ScheduleInk;
                button.BorderBrush = ToolsLine;
                button.BorderThickness = new Thickness(1);
                button.Template = ToolTemplate();
            }
            AutomationProperties.SetName(button,text);
            AutomationProperties.SetAutomationId(button,id);
            button.Click += delegate { action(); };
            panel.Children.Add(button);
            return button;
        }

        void UtilityText(Panel panel, string text, bool title = false)
        {
            var label = ScheduleText(text, title ? 19 : 13, SystemParameters.HighContrast ?
                SystemColors.WindowTextBrush : title ? ScheduleInk : ToolsDim, title);
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = new Thickness(0,0,0,9);
            panel.Children.Add(label);
        }
    }
}
