using Lims.DesignSystem.Controls;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

public sealed partial class BibliotecaView
{
    private static void ThemeDialog(ContentDialog dialog)
    {
        dialog.Style=(Style)Application.Current.Resources["LimsEditorDialogStyle"];
        dialog.PrimaryButtonStyle=(Style)Application.Current.Resources["LimsPrimaryButtonStyle"];
        dialog.CloseButtonStyle=(Style)Application.Current.Resources["LimsSecondaryButtonStyle"];
        dialog.SecondaryButtonStyle=(Style)Application.Current.Resources["LimsSecondaryButtonStyle"];
        dialog.DefaultButton=ContentDialogButton.None;
    }
    private static TextBlock Label(string text,int size=13,bool bold=false)
    {
        var block=PlanningUi.Text(text,size,!bold);if(bold)block.FontWeight=FontWeights.SemiBold;return block;
    }
    private static TextBlock Eyebrow(string text)=>new(){Text=text,FontSize=10,FontWeight=FontWeights.SemiBold,CharacterSpacing=70,Foreground=PlanningUi.Brush("LimsTextTertiaryBrush"),VerticalAlignment=VerticalAlignment.Center};
    private static TextBlock Cell(string text,int size=13,bool bold=false){var block=Label(text,size,bold);block.MaxLines=2;block.TextTrimming=TextTrimming.CharacterEllipsis;block.VerticalAlignment=VerticalAlignment.Center;ToolTipService.SetToolTip(block,text);return block;}
    private static Grid Columns(params GridLength[] widths){var grid=new Grid{ColumnSpacing=14};foreach(var width in widths)grid.ColumnDefinitions.Add(new(){Width=width});return grid;}
    private static readonly double[] CatalogueWidths=[100,290,175,120,300,300,185,250,280,140,160,80];
    private static Grid TableColumns()=>Columns(CatalogueWidths.Select(w=>new GridLength(w)).ToArray());
    private static void Put(Grid grid,FrameworkElement element,int column){Grid.SetColumn(element,column);grid.Children.Add(element);}
    private static Border Card(UIElement child)=>new(){Child=child,Background=PlanningUi.Brush("LimsSurfaceBrush"),BorderBrush=PlanningUi.Brush("LimsBorderBrush"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12)};
    private static StackPanel ButtonContent(string text,LimsIconKind icon)
    {
        var row=PlanningUi.Row(new LimsIcon{Icon=icon,Size=16,VerticalAlignment=VerticalAlignment.Center},new TextBlock{Text=text,VerticalAlignment=VerticalAlignment.Center});row.Spacing=8;return row;
    }
    private Button Action(string text,LimsIconKind icon,Func<Task> callback,bool primary=false)
    {
        var button=new Button{Content=ButtonContent(text,icon),Style=(Style)Application.Current.Resources[primary?"LimsPrimaryButtonStyle":"LimsSecondaryButtonStyle"],VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(button,text);button.Click+=async(_,_)=>{button.IsEnabled=false;try{await Run(callback);}finally{button.IsEnabled=true;UpdateCommands();}};return button;
    }
    private static StackPanel Empty(string title,string description,UIElement? action=null)
    {
        var icon=new Border{Width=64,Height=64,CornerRadius=new CornerRadius(18),Background=PlanningUi.Brush("LimsAccentSoftBrush"),HorizontalAlignment=HorizontalAlignment.Center,Child=new LimsIcon{Icon=LimsIconKind.Documentation,Size=28,Foreground=PlanningUi.Brush("LimsAccentBrush"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
        var heading=Label(title,22,true);heading.TextAlignment=TextAlignment.Center;var caption=Label(description,13);caption.TextAlignment=TextAlignment.Center;
        var panel=PlanningUi.Stack(icon,heading,caption);panel.Spacing=14;panel.MaxWidth=520;panel.Margin=new Thickness(28);panel.HorizontalAlignment=HorizontalAlignment.Center;panel.VerticalAlignment=VerticalAlignment.Center;
        if(action is FrameworkElement control){control.HorizontalAlignment=HorizontalAlignment.Center;control.Margin=new Thickness(0,8,0,0);panel.Children.Add(control);}return panel;
    }
    private Border Setup()
    {
        var intro=Empty("Publica tu Biblioteca Maestra","Carga el ZIP de Biblioteca para consultar los nombres operativos, métodos y CAS de tus ensayos.");intro.Margin=new Thickness(0);intro.MaxWidth=580;intro.Spacing=10;var introIcon=(Border)intro.Children[0];introIcon.Width=48;introIcon.Height=48;((LimsIcon)introIcon.Child).Size=22;
        var steps=Columns(new(1,GridUnitType.Star),new(1,GridUnitType.Star),new(1,GridUnitType.Star));steps.ColumnSpacing=12;
        void Step(int index,string title,string description)
        {
            var number=new Border{Width=28,Height=28,CornerRadius=new CornerRadius(8),Background=PlanningUi.Brush("LimsAccentSoftBrush"),Child=new TextBlock{Text=(index+1).ToString(System.Globalization.CultureInfo.InvariantCulture),FontSize=12,FontWeight=FontWeights.SemiBold,Foreground=PlanningUi.Brush("LimsAccentBrush"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
            var content=PlanningUi.Stack(number,Label(title,14,true),Label(description,12));content.Spacing=10;content.Margin=new Thickness(18);Put(steps,Card(content),index);
        }
        Step(0,"Publicar el catálogo","Selecciona el ZIP de Biblioteca y revisa sus nombres antes de publicarlos.");Step(1,"Activar la clasificación","Un administrador habilita la versión para Planificación y Report List.");Step(2,"Actualizar JOB abiertos","Revisa las diferencias y aplica los cambios. Los cerrados se conservan.");
        var upload=Action("Cargar paquete de Biblioteca",LimsIconKind.Import,ImportCatalog,true);upload.IsEnabled=CanImport&&CanEdit;upload.HorizontalAlignment=HorizontalAlignment.Center;
        var content=PlanningUi.Stack(intro,upload,steps);content.Spacing=18;content.MaxWidth=930;content.HorizontalAlignment=HorizontalAlignment.Center;content.VerticalAlignment=VerticalAlignment.Center;content.Margin=new Thickness(20);
        if(!CanImport||!CanEdit){var permission=Label("La publicación requiere permisos de importación y edición de equivalencias.",12);permission.TextAlignment=TextAlignment.Center;content.Children.Insert(2,permission);}
        return Card(new ScrollViewer{Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalContentAlignment=VerticalAlignment.Center});
    }
}
