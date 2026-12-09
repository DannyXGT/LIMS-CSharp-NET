using Lims.Desktop.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Physical;

internal static class PhysicalVisuals
{
    public static Button Command(string text,Func<Task> action,bool primary=false,Func<bool>? enabledAfter=null)
    {var b=PlanningUi.Button(text,action,primary,enabledAfter);b.MinHeight=32;b.Padding=new Thickness(12,5,12,5);b.FontSize=12;return b;}
    public static Button IconButton(LimsIconKind icon,string label,Func<Task> action,Func<bool>? enabledAfter=null)
    {
        var b=Command(label,action,enabledAfter:enabledAfter);b.Style=(Style)Application.Current.Resources["LimsIconButtonStyle"];b.Content=new LimsIcon{Icon=icon,Size=16};b.Width=34;b.MinWidth=34;b.Padding=new Thickness(7);
        AutomationProperties.SetName(b,label);ToolTipService.SetToolTip(b,label);return b;
    }
    public static Border Panel(UIElement content,Thickness? padding=null)=>new(){Child=content,Padding=padding??new Thickness(12),Background=PlanningUi.Brush("LimsSurfaceBrush"),BorderBrush=PlanningUi.Brush("LimsBorderBrush"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8)};
    public static StackPanel Identity(string title,LimsIconKind icon=LimsIconKind.Jobs)
    {
        var row=PlanningUi.Row(new Border{Child=new LimsIcon{Icon=icon,Size=20,Foreground=PlanningUi.Brush("LimsAccentBrush")},Width=34,Height=34,CornerRadius=new CornerRadius(6),Background=PlanningUi.Brush("LimsSurfaceSecondaryBrush")},PlanningUi.Text(title,20));
        row.Spacing=10;row.VerticalAlignment=VerticalAlignment.Center;return row;
    }
}
