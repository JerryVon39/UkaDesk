using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // Bind once, keeping search, scroll, selection and keyboard focus alive
        // while the palette changes. Other windows do not inherit this scope.
        static void BindPreferenceBrushes(DependencyObject element)
        {
            var text=element as TextBlock;
            if(text!=null)
            {
                string color=text.Foreground==ToolsAccent ? "UkaFocus" :
                    text.Foreground==ToolsDim || text.Foreground==ScheduleMuted ? "UkaMuted" : "UkaText";
                text.SetResourceReference(TextBlock.ForegroundProperty,color);
                return;
            }
            var frame=element as Border;
            if(frame!=null)
            {
                frame.SetResourceReference(Border.BackgroundProperty,"UkaField");
                frame.SetResourceReference(Border.BorderBrushProperty,"UkaLine");
            }
            var control=element as Control;
            if(control is Button || control is ComboBox || control is TextBox)
            {
                control.SetResourceReference(Control.ForegroundProperty,"UkaText");
                control.SetResourceReference(Control.BackgroundProperty,"UkaField");
                if (control is TextBox)
                {
                    ((TextBox)control).SetResourceReference(TextBoxBase.CaretBrushProperty,"UkaText");
                    control.SetResourceReference(Control.BorderBrushProperty,"UkaLine");
                    control.IsKeyboardFocusWithinChanged += delegate
                    {
                        control.SetResourceReference(Control.BorderBrushProperty,control.IsKeyboardFocusWithin ? "UkaFocus" : "UkaLine");
                    };
                }
                else control.SetResourceReference(Control.BorderBrushProperty,"UkaLine");
                if(control is ComboBox)
                {
                    if (!SystemParameters.HighContrast) ((ComboBox)control).ItemContainerStyle=PreferenceOptionStyle();
                    return;
                }
            }
            foreach(object child in LogicalTreeHelper.GetChildren(element))
            {
                var next=child as DependencyObject;
                if(next!=null) BindPreferenceBrushes(next);
            }
        }

        static Style _preferenceOptionStyle;
        static Style PreferenceOptionStyle()
        {
            if (_preferenceOptionStyle==null)
                _preferenceOptionStyle=(Style)XamlReader.Parse(@"
<Style TargetType='ComboBoxItem' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Setter Property='Foreground' Value='{DynamicResource UkaText}'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ComboBoxItem'>
        <Border x:Name='item' Background='{DynamicResource UkaField}' Padding='9,6' CornerRadius='5'>
          <ContentPresenter/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsSelected' Value='True'>
            <Setter TargetName='item' Property='Background' Value='{DynamicResource UkaSelected}'/>
            <Setter Property='Foreground' Value='{DynamicResource UkaFocus}'/>
            <Setter Property='FontWeight' Value='SemiBold'/>
          </Trigger>
          <Trigger Property='IsHighlighted' Value='True'>
            <Setter TargetName='item' Property='Background' Value='{DynamicResource UkaOptionHover}'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");
            return _preferenceOptionStyle;
        }

        void SetPreferencePalette(Window win, MenuPalette p)
        {
            var r=win.Resources;
            r["UkaCanvas"]=p.Sheet;
            r["UkaText"]=p.Text;
            r["UkaMuted"]=p.Muted;
            r["UkaField"]=p.Surface;
            r["UkaLine"]=p.Rule;
            r["UkaFocus"]=p.Accent;
            r["UkaArrow"]=p.Accent;
            r["UkaHover"]=p.Accent;
            r["UkaOutline"]=p.Accent;
            r["UkaSelected"]=p.Selected;
            r["UkaOptionHover"]=p.Hover;
            r["UkaPointer"]=Tint(p.Classic ? "#13248D71" : "#12FF679B");
            r["UkaPressed"]=Tint(p.Classic ? "#29248D71" : "#28FF679B");
            if (SystemParameters.HighContrast || p.Classic) r.Remove(typeof(ScrollBar));
            else r[typeof(ScrollBar)]=MenuRail(p);
        }
    }
}
