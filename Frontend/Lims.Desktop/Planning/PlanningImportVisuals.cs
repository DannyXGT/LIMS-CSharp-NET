using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lims.Desktop.Planning;

internal static class PlanningImportVisuals
{
    public static LimsIconKind CategoryIcon(string category)=>category switch
    {
        "NewTests"=>LimsIconKind.Preparations,"NewJobs"=>LimsIconKind.Jobs,
        "ExistingTests" or "Reviewed"=>LimsIconKind.Traceability,"Emergency"=>LimsIconKind.Alerts,
        "SummaryWithoutReport" or "MissingTests"=>LimsIconKind.ReviewQueue,
        "MissingParty" or "MissingVendor"=>LimsIconKind.User,"MissingEquivalence"=>LimsIconKind.Equivalences,
        "RevisionJobs"=>LimsIconKind.Replace,"ImportError"=>LimsIconKind.Error,
        "ReportWithoutSummary"=>LimsIconKind.Reports,"IncompleteData"=>LimsIconKind.Edit,
        "Admission"=>LimsIconKind.Availability,_=>LimsIconKind.Summary
    };
    public static Brush Accent(string category)=>PlanningUi.Brush(category switch
    {
        "NewTests" or "Success"=>"LimsSuccessBrush","Emergency" or "ImportError"=>"LimsDangerBrush",
        "SummaryWithoutReport" or "MissingTests" or "MissingParty"=>"LimsWarningBrush",
        "MissingEquivalence"=>"LimsInformationBrush",_=>"LimsAccentBrush"
    });
    public static Border IconWell(LimsIconKind icon,Brush? accent=null,int size=38)
    {
        var brush=accent??PlanningUi.Brush("LimsAccentBrush");
        return new(){Width=size,Height=size,CornerRadius=new(10),Background=PlanningUi.Brush("LimsSurfaceSecondaryBrush"),
            Child=new LimsIcon{Icon=icon,Size=size>=48?25:19,Foreground=brush}};
    }
    public static Button Action(string label,LimsIconKind icon,Func<Task> action,bool primary=false,Func<bool>? enabled=null)
    {
        var button=PlanningUi.Button(label,action,primary,enabled);
        button.Style=(Style)Application.Current.Resources[primary?"LimsPrimaryActionStyle":"LimsActionButtonStyle"];
        button.BorderThickness=new(1);button.BorderBrush=PlanningUi.Brush(primary?"LimsAccentBrush":"LimsBorderBrush");
        LimsAction.SetIcon(button,icon);AutomationProperties.SetName(button,label);return button;
    }
    public static Grid Heading(LimsIconKind icon,string title,string description,Brush? accent=null,int size=19)
    {
        var name=PlanningUi.Text(title,size);name.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var detail=PlanningUi.Text(description,12,true);detail.MaxLines=2;detail.TextTrimming=TextTrimming.CharacterEllipsis;
        var captions=PlanningUi.Stack(name,detail);captions.Spacing=3;
        var grid=new Grid{ColumnSpacing=12,Tag=(Action<bool>)(compact=>detail.Visibility=compact?Visibility.Collapsed:Visibility.Visible)};grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});grid.ColumnDefinitions.Add(new());
        grid.Children.Add(IconWell(icon,accent));Grid.SetColumn(captions,1);grid.Children.Add(captions);return grid;
    }
    public static Border Metric(string label,int count,string detail,string category)
    {
        var value=PlanningUi.Text(count.ToString("N0",System.Globalization.CultureInfo.InvariantCulture),32);value.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var caption=PlanningUi.Text(label,12,true);caption.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var description=PlanningUi.Text(detail,11,true);description.MaxLines=1;description.TextTrimming=TextTrimming.CharacterEllipsis;
        var text=PlanningUi.Stack(caption,value,description);text.Spacing=3;
        var icon=IconWell(CategoryIcon(category),Accent(category),34);icon.VerticalAlignment=VerticalAlignment.Top;
        var content=PlanningUi.Split(text,icon);content.ColumnSpacing=8;
        var surface=PlanningUi.Surface(content);surface.Padding=new(14,10,14,12);surface.CornerRadius=new(12);
        surface.Tag=(Action<bool>)(compact=>{value.FontSize=compact?26:32;description.Visibility=compact?Visibility.Collapsed:Visibility.Visible;surface.Padding=compact?new(12,8,12,8):new(14,10,14,12);});
        AutomationProperties.SetName(surface,$"{label}: {count:N0}. {detail}");return surface;
    }
    public static Grid Metrics(params Border[] cards)
    {
        var grid=new Grid{ColumnSpacing=10,RowSpacing=10};
        for(var i=0;i<4;i++)grid.ColumnDefinitions.Add(new());
        grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        foreach(var card in cards)grid.Children.Add(card);
        grid.Tag=(Action<bool>)(compact=>{foreach(var card in cards)if(card.Tag is Action<bool> apply)apply(compact);});
        void Arrange(double width)
        {
            var compact=width>0&&width<760;
            for(var i=0;i<cards.Length;i++){Grid.SetColumn(cards[i],compact?(i%2)*2:i);Grid.SetRow(cards[i],compact?i/2:0);Grid.SetColumnSpan(cards[i],compact?2:1);}
        }
        Arrange(0);grid.SizeChanged+=(_,e)=>Arrange(e.NewSize.Width);return grid;
    }
    public static Border Badge(string text,Brush? accent=null)
    {
        var label=PlanningUi.Text(text,12);label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;label.Foreground=accent??PlanningUi.Brush("LimsTextSecondaryBrush");
        return new(){Child=label,Padding=new(9,5,9,5),CornerRadius=new(7),Background=PlanningUi.Brush("LimsSurfaceSecondaryBrush")};
    }
}
