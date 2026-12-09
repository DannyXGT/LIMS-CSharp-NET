using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Physical;

public sealed class PhysicalSpecimensWindow:Window,IDisposable
{
    private readonly PlanningApiClient _api;private PhysicalRow _row;private readonly Action<PhysicalRow> _updated;private readonly Func<IReadOnlyList<string>> _permissions;
    private readonly List<PartEditor> _parts=[];private readonly StackPanel _list=new(){Spacing=8};private readonly InfoBar _notice=new(){IsClosable=false};private readonly PhysicalNotifications _notifications=new();
    private readonly Button _save;private readonly CancellationTokenSource _lifetime=new();private bool _ready,_dirty,_disposed;private PhysicalSpecimenSave? _pending;
    public PhysicalSpecimensWindow(PlanningApiClient api,PhysicalRow row,Func<IReadOnlyList<string>> permissions,Action<PhysicalRow> updated)
    {
        _api=api;_row=row;_permissions=permissions;_updated=updated;Title=$"Corte · {row.Job}";ConsultationVisuals.FitWindow(this,960,650);
        var root=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);root.Padding=new Thickness(16);root.Background=PlanningUi.Brush("LimsBackgroundBrush");
        var heading=PlanningUi.Stack(PhysicalVisuals.Identity(row.Job+" · Identificación de corte",LimsIconKind.Edit),PlanningUi.Text("Una fila por parte enviada al ensayo. Registre las letras y Fabric / Print por separado.",12,true));heading.Spacing=6;PlanningUi.Place(root,PhysicalVisuals.Panel(heading),0);
        _save=PhysicalVisuals.Command("Guardar identificación",()=>Safe(Save),true,()=>_ready&&_permissions().Contains(PhysicalPermissions.Cut,StringComparer.Ordinal));_save.IsEnabled=false;
        PlanningUi.Place(root,PlanningUi.Split(PlanningUi.Text("Partes del ensayo",17),PlanningUi.Row(PhysicalVisuals.Command("Añadir parte",()=>{Add(new(Guid.NewGuid(),"","",""));Changed();return Task.CompletedTask;}),_save)),1);
        PlanningUi.Place(root,new ScrollViewer{Content=_list,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},2);
        PlanningUi.Place(root,PlanningUi.Stack(PlanningUi.Text("Una parte con hojas vinculadas conserva su identificación y sus resultados. Para otra parte, añada una fila nueva.",12,true),_notice),3);var overlay=new Grid();overlay.Children.Add(root);overlay.Children.Add(_notifications);Content=overlay;
        root.Loaded+=async(_,_)=>await Safe(Load);Closed+=(_,_)=>Dispose();AppWindow.Closing+=(sender,e)=>{if(_dirty){e.Cancel=true;_ = ConfirmClose();}};
    }
    private async Task ConfirmClose(){if(Content.XamlRoot is {} root&&await PlanningUi.Confirm(root,"Cerrar identificación","Hay partes sin guardar. ¿Descartar los cambios?")){_dirty=false;Close();}}
    private void Changed(){_dirty=true;_pending=null;}
    private async Task Safe(Func<Task> operation){try{await operation();}catch(OperationCanceledException)when(_disposed){ }catch(ObjectDisposedException)when(_disposed){ }}
    private void Add(PhysicalSpecimen part)
    {
        var identifier=PlanningUi.Field("Letra / identificación",part.Identifier,100);identifier.MinWidth=70;
        var surface=new ComboBox{Header="Parte",ItemsSource=new[]{"Fabric","Print","Otra parte"},SelectedItem=part.Surface=="Other"?"Otra parte":part.Surface,PlaceholderText="Seleccione",HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=100};
        var description=PlanningUi.Field("Descripción",part.Description,150);description.MinWidth=100;
        var remove=PhysicalVisuals.IconButton(LimsIconKind.Delete,"Quitar parte",()=>Task.CompletedTask);
        var grid=new Grid{ColumnSpacing=10};foreach(var width in new[]{new GridLength(1,GridUnitType.Star),new GridLength(140),new GridLength(2,GridUnitType.Star),GridLength.Auto})grid.ColumnDefinitions.Add(new(){Width=width});
        UIElement[] inputs=[identifier,surface,description,remove];for(var i=0;i<inputs.Length;i++){Grid.SetColumn((FrameworkElement)inputs[i],i);grid.Children.Add(inputs[i]);}
        var panel=PhysicalVisuals.Panel(grid);var editor=new PartEditor(part.Id,identifier,surface,description,panel,part.Locked);_parts.Add(editor);_list.Children.Add(panel);
        identifier.IsEnabled=surface.IsEnabled=description.IsEnabled=remove.IsEnabled=!part.Locked&&_permissions().Contains(PhysicalPermissions.Cut,StringComparer.Ordinal);
        if(part.Locked)ToolTipService.SetToolTip(panel,"Identificación conservada: esta parte ya tiene hojas vinculadas.");
        identifier.TextChanged+=(_,_)=>Changed();description.TextChanged+=(_,_)=>Changed();surface.SelectionChanged+=(_,_)=>Changed();remove.Click+=(_,_)=>{_parts.Remove(editor);_list.Children.Remove(panel);Changed();};
    }
    private async Task Load()
    {
        var result=await _api.Physical<PhysicalSpecimenSet>(HttpMethod.Get,$"runs/{_row.RunId}/specimens",null,_lifetime.Token);if(_disposed)return;
        if(!result.IsSuccess||result.Value is not {} set){_notice.Severity=InfoBarSeverity.Error;_notice.Message=result.Error??"No se pudo cargar la identificación.";_notice.IsOpen=true;return;}
        _row=_row with{Version=set.Version};foreach(var part in set.Items)Add(part);if(set.Items.Count==0)Add(new(Guid.NewGuid(),"","",""));_dirty=false;_ready=true;_save.IsEnabled=_permissions().Contains(PhysicalPermissions.Cut,StringComparer.Ordinal);
    }
    private async Task Save()
    {
        if(!_ready||!_permissions().Contains(PhysicalPermissions.Cut,StringComparer.Ordinal))return;
        var items=_parts.Select(p=>new PhysicalSpecimen(p.Id,p.Identifier.Text,p.Surface.SelectedItem as string=="Otra parte"?"Other":p.Surface.SelectedItem as string??"",p.Description.Text,p.Locked)).ToArray();
        if(items.Length==0||items.Any(p=>p.Surface.Length==0)){_notifications.Show(_row.Job,"Identificación de corte","Añada una parte y seleccione Fabric, Print u Otra parte en cada fila.",InfoBarSeverity.Warning);return;}
        _pending??=new(Guid.NewGuid(),_row.RunId!.Value,_row.Version,items);
        var result=await _api.Physical<PhysicalSpecimenSet>(HttpMethod.Put,"specimens",_pending,_lifetime.Token);if(_disposed)return;
        if(result.IsSuccess&&result.Value is {} saved){_row=_row with{Version=saved.Version};_updated(_row);_dirty=false;_pending=null;_notifications.Show(_row.Job,"Identificación de corte",$"{saved.Items.Count} partes guardadas. Se usarán al generar las hojas del ensayo.");}
        else _notifications.Show(_row.Job,"Identificación de corte",result.Error??"No se guardó la identificación.",InfoBarSeverity.Error);
    }
    public void Dispose(){if(_disposed)return;_disposed=true;_lifetime.Cancel();_lifetime.Dispose();_notifications.Dispose();GC.SuppressFinalize(this);}
    private sealed record PartEditor(Guid Id,TextBox Identifier,ComboBox Surface,TextBox Description,Border Panel,bool Locked);
}
