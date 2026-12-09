using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Lims.Desktop.Physical;

/// <summary>Window-scoped, bounded notifications. Each operation owns its own lifetime.</summary>
internal sealed class PhysicalNotifications:StackPanel,IDisposable
{
    private readonly List<(Border Bubble,DispatcherTimer Timer,string Key)> _visible=[];
    private bool _disposed;
    public PhysicalNotifications()
    {
        Width=380;MaxWidth=420;Spacing=8;HorizontalAlignment=HorizontalAlignment.Right;VerticalAlignment=VerticalAlignment.Bottom;Margin=new Thickness(0,0,12,12);
        ChildrenTransitions=new TransitionCollection{new EntranceThemeTransition{FromHorizontalOffset=28,FromVerticalOffset=0,IsStaggeringEnabled=false},new RepositionThemeTransition()};
        Canvas.SetZIndex(this,100);
    }
    public void Show(string job,string context,string message,InfoBarSeverity severity=InfoBarSeverity.Success,Func<Task>? retry=null)
    {
        if(_disposed)return;
        var key=job+"\u001f"+context;
        var previous=_visible.FindIndex(entry=>entry.Key==key);if(previous>=0)Remove(_visible[previous].Bubble);
        while(_visible.Count>=3)Remove(_visible[0].Bubble);
        var tone=PlanningSheetGrid.Color(severity switch{InfoBarSeverity.Error=>"#ed8396",InfoBarSeverity.Warning=>"#e4b86b",InfoBarSeverity.Informational=>"#75bfff",_=>"#6dd4a4"});
        var heading=PlanningUi.Text(job,14);heading.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var label=PlanningUi.Text(context,11,true);label.Foreground=tone;var detail=PlanningUi.Text(message,12);detail.MaxLines=4;detail.TextTrimming=TextTrimming.CharacterEllipsis;ToolTipService.SetToolTip(detail,message);AutomationProperties.SetLiveSetting(detail,AutomationLiveSetting.Polite);
        var close=new Button{Content="×",Width=24,Height=24,MinWidth=24,Padding=new Thickness(0),Style=(Style)Application.Current.Resources["LimsIconButtonStyle"]};AutomationProperties.SetName(close,"Cerrar aviso de "+job);
        var text=PlanningUi.Stack(PlanningUi.Split(heading,close),label,detail);text.Spacing=5;
        if(retry is not null)text.Children.Add(PhysicalVisuals.Command("Reintentar lectura",retry));
        var bubble=new Border{Child=text,Padding=new Thickness(12),CornerRadius=new CornerRadius(9),Background=PlanningUi.Brush("LimsSurfaceElevatedBrush"),BorderBrush=tone,BorderThickness=new Thickness(3,1,1,1)};
        AutomationProperties.SetName(bubble,$"{job} · {context} · {message}");
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(severity is InfoBarSeverity.Error or InfoBarSeverity.Warning?8:5)};
        timer.Tick+=(_,_)=>Remove(bubble);close.Click+=(_,_)=>Remove(bubble);
        bubble.PointerEntered+=(_,_)=>timer.Stop();bubble.PointerExited+=(_,_)=>{if(!_disposed&&_visible.Any(entry=>ReferenceEquals(entry.Bubble,bubble)))timer.Start();};
        _visible.Add((bubble,timer,key));Children.Insert(0,bubble);timer.Start();
    }
    private void Remove(Border bubble)
    {
        var index=_visible.FindIndex(entry=>ReferenceEquals(entry.Bubble,bubble));if(index<0)return;
        _visible[index].Timer.Stop();_visible.RemoveAt(index);Children.Remove(bubble);
    }
    public void ClearMessages(){foreach(var entry in _visible)entry.Timer.Stop();_visible.Clear();Children.Clear();}
    public void Dispose(){if(_disposed)return;_disposed=true;ClearMessages();}
}
