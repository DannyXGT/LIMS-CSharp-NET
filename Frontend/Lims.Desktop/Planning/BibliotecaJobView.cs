using Lims.Contracts.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

public sealed class BibliotecaJobView : Grid
{
    private readonly PlanningApiClient _api;private readonly string _job;private readonly StackPanel _body=PlanningUi.Stack();private bool _loaded;
    public BibliotecaJobView(PlanningApiClient api,string job)
    {_api=api;_job=job;Children.Add(new ScrollViewer{Content=_body});Loaded+=async(_,_)=>{if(!_loaded){_loaded=true;await Load();}};}
    private async Task Load()
    {
        var result=await _api.BibliotecaJob(_job,CancellationToken.None);
        if(!result.IsSuccess){_body.Children.Add(PlanningUi.Text(result.Error??"No se pudo consultar la resolución; vuelva a abrir el expediente.",13,true));return;}
        if(result.Value is not {Count:>0} snapshots){_body.Children.Add(PlanningUi.Text("Este JOB aún no tiene resolución de Biblioteca. Revise las diferencias desde Biblioteca Maestra / Actualizar JOB abiertos.",13,true));return;}
        foreach(var snapshot in snapshots)
        {
            _body.Children.Add(PlanningUi.Text($"{snapshot.Request.TestName} · muestra/línea {snapshot.Request.LineId}",18,true));
            _body.Children.Add(PlanningUi.Text($"{snapshot.ResolvedPlanning?.PlanningName??"Por revisar"} · {snapshot.ResolvedPlanning?.Laboratory} · {snapshot.DecisionStatus}\nBiblioteca: {snapshot.ResolvedPlanning?.Code} · versión {snapshot.ResolvedPlanning?.Version}\nMétodo: {snapshot.Request.TestMethod??"No informado"}",13,true));
            if(snapshot.ResolvedPlanning?.Laboratory=="PHYSICAL"&&snapshot.AnalitoCandidates.Count==0)_body.Children.Add(PlanningUi.Text("Ensayo físico: no requiere CAS para su clasificación o programación.",13,true));
            foreach(var warning in snapshot.Warnings)_body.Children.Add(PlanningUi.Text(warning,13,true));
            foreach(var cas in snapshot.AnalitoCandidates){var row=PlanningUi.Text($"{cas.Cas} · {cas.Name} · {cas.Category}\nFuente: {cas.Source}",13,true);row.IsTextSelectionEnabled=true;_body.Children.Add(row);}
            foreach(var panel in snapshot.PanelAlternatives)
            {
                var detail=PlanningUi.Stack(PlanningUi.Text($"{panel.IndependentReports} reportes independientes · meses {string.Join(", ",panel.Months)} · proporción observada {panel.ObservedShare:P1}\nReportes: {string.Join(", ",panel.Reports)}\nAgrega: {string.Join(", ",panel.Added)} · Falta: {string.Join(", ",panel.Missing)}",13,true));
                foreach(var cas in panel.Cas)detail.Children.Add(PlanningUi.Text($"{cas.Cas} · {cas.Name} · OBSERVADO",13,true));
                _body.Children.Add(new Expander{Header=$"Variante · {panel.Cas.Count} CAS · {panel.Method} · {panel.Matrix}",Content=detail});
            }
        }
    }
}
