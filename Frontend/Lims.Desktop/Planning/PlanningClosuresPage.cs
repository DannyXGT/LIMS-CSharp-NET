using Lims.Contracts.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Lims.Desktop.Planning;

internal sealed class PlanningClosuresPage : Grid,IDisposable
{
    private readonly PlanningClosuresView _view;
    public event Func<Task>? Changed;
    public PlanningClosuresPage(PlanningApiClient api,Func<Guid,Task> dossier,Func<IReadOnlyList<string>> permissions)
    {
        RowDefinitions.Add(new(){Height=GridLength.Auto});RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});RowSpacing=12;
        _view=new(api,dossier,()=>permissions().Contains(PlanningPermissions.ReportReview,StringComparer.Ordinal),actionsInHeader:true);
        var title=PlanningUi.Text("Cierres",25);title.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(title,Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var subtitle=PlanningUi.Text("JOBs con todas sus pruebas digitadas · revisión y seguimiento.",12,true);
        var captions=PlanningUi.Stack(title,subtitle);captions.Spacing=4;captions.VerticalAlignment=VerticalAlignment.Center;
        var fill=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,1)};fill.GradientStops.Add(new(){Color=PlanningSheetGrid.Color("#18598D").Color,Offset=0});fill.GradientStops.Add(new(){Color=PlanningSheetGrid.Color("#102E49").Color,Offset=1});
        var icon=new Border{Width=48,Height=48,CornerRadius=new(10),BorderBrush=PlanningSheetGrid.Color("#167AC8"),BorderThickness=new(1),Background=fill,Child=new LimsIcon{Icon=LimsIconKind.Check,Size=26,Foreground=PlanningSheetGrid.Color("#D9F1FF")},VerticalAlignment=VerticalAlignment.Center};
        var identity=new Grid{ColumnSpacing=14};identity.ColumnDefinitions.Add(new(){Width=GridLength.Auto});identity.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        identity.Children.Add(icon);Grid.SetColumn(captions,1);identity.Children.Add(captions);
        var actions=_view.HeaderActions;actions.VerticalAlignment=VerticalAlignment.Center;
        var heading=ConsultationVisuals.Split(identity,actions);heading.Padding=new(16);heading.MinHeight=82;
        heading.RowDefinitions.Add(new(){Height=GridLength.Auto});heading.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var hero=new Grid{Background=ConsultationVisuals.Panel(true),BorderBrush=ConsultationVisuals.Edge,BorderThickness=new(1),CornerRadius=new(12)};
        hero.Children.Add(heading);
        hero.SizeChanged+=(_,_)=>{var compact=hero.ActualWidth<720;title.FontSize=hero.ActualWidth<900?22:25;Grid.SetColumnSpan(identity,compact?2:1);Grid.SetRow(actions,compact?1:0);Grid.SetColumn(actions,compact?0:1);Grid.SetColumnSpan(actions,compact?2:1);actions.Margin=compact?new(0,12,0,0):new(0);};
        AutomationProperties.SetName(hero,"Encabezado de Cierres");PlanningUi.Place(this,hero,0);
        _view.Changed+=async()=>{if(Changed is {} changed)await changed();};PlanningUi.Place(this,_view,1);
    }
    public Task Load()=>_view.Load();
    public void Clear()=>_view.Clear();
    public void Dispose()=>_view.Dispose();
}
