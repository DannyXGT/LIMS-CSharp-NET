using Lims.Contracts.Planning;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

public sealed partial class PlanningJobsView
{
    public event Func<Task>? WorkflowChanged;
    private void ConfigureWorkflowMenu()
    {
        _sheet.CellMenu.Items.Add(new MenuFlyoutSeparator());
        foreach(var wholeJob in new[]{false,true})
        {
            var group=new MenuFlyoutSubItem{Text=wholeJob?"Gestionar JOBs completos…":"Gestionar pruebas seleccionadas"};
            foreach(var kind in PlanningWorkflowKinds.All)
            {
                var item=new MenuFlyoutItem{Text=PlanningWorkflowKinds.Label(kind)};
                item.Click+=async(_,_)=>await ManageSelection(kind,wholeJob);group.Items.Add(item);
            }
            _sheet.CellMenu.Items.Add(group);
            _sheet.CellMenu.Opening+=(_,_)=>group.IsEnabled=CanEdit&&!_editing&&!_saving&&_sheet.Model.Rows.Count>0;
        }
    }
    private async Task ManageSelection(string kind,bool wholeJob)
    {
        if(!CanEdit||_editing||_saving||_sheet.Model.Rows.Count==0)return;
        var range=_sheet.Model.Range;var rows=_sheet.Model.Rows.Skip(range.Top).Take(range.Bottom-range.Top+1).ToArray();
        if(rows.Any(r=>r.ConsultationConflict)){Notify("Hay identidades de distintas fechas en la selección. Revise el expediente antes de gestionar estas pruebas.");return;}
        var ids=rows.SelectMany(r=>r.ConsultationSources?.Where(s=>s.ExecutionId is not null).Select(s=>s.ExecutionId!.Value)??(r.ExecutionId is{} id?[id]:Array.Empty<Guid>())).Distinct().ToArray();
        if(!wholeJob&&rows.Any(r=>r.ExecutionId is null&&(r.ConsultationSources is null||!r.ConsultationSources.Any(s=>s.ExecutionId is not null))))
        {Notify("Alguna prueba no tiene una ejecución conciliada en LIMS. Revise sus fuentes antes de gestionarla.");return;}
        _editing=true;bool saved;
        try{saved=await PlanningWorkflowDialog.Show(_api,XamlRoot,kind,new(wholeJob?[]:ids,wholeJob?rows.Select(r=>r.Job).Distinct(StringComparer.Ordinal).ToArray():[]));}
        finally{_editing=false;_sheet.FocusTable();}
        if(!saved)return;
        await RefreshPreservingSelection();Notify(PlanningWorkflowKinds.Label(kind)+" registrado. Consulte Gestiones de pruebas para su seguimiento.");
        if(WorkflowChanged is{} changed)await changed();
    }
}
