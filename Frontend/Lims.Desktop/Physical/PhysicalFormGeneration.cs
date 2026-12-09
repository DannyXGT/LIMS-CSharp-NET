using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Physical;

public sealed partial class PhysicalWorkWindow
{
    private readonly Dictionary<Guid,PhysicalSpecimen> _identifiedParts=[];private bool _partsLoaded;
    private readonly StackPanel _specimenChoices=new(){Spacing=6};private readonly Dictionary<Guid,CheckBox> _partChecks=[];
    private async Task LoadSpecimens()
    {
        _partsLoaded=false;var result=await _api.Physical<PhysicalSpecimenSet>(HttpMethod.Get,$"runs/{_viewRun}/specimens",null,_lifetime.Token);_specimenChoices.Children.Clear();_partChecks.Clear();_identifiedParts.Clear();
        if(!result.IsSuccess||result.Value is not {} set){_component.Visibility=Visibility.Collapsed;_specimenChoices.Children.Add(PlanningUi.Text("No se pudo consultar la identificación de Corte. Actualice el ensayo antes de generar hojas.",12,true));return;}
        _partsLoaded=true;if(set.Items.Count==0){_component.Visibility=Visibility.Visible;_specimenChoices.Children.Add(PlanningUi.Text("Sin partes identificadas en Corte. Indique la parte que corresponde a esta hoja.",12,true));return;}
        _component.Visibility=Visibility.Collapsed;_specimenChoices.Children.Add(PlanningUi.Text("Partes identificadas en Corte",14));
        foreach(var part in set.Items){_identifiedParts.Add(part.Id,part);var choice=new CheckBox{Content=part.Label+(part.Locked?" · ya tiene hojas":""),IsChecked=!part.Locked};_partChecks.Add(part.Id,choice);_specimenChoices.Children.Add(choice);}
    }
    private async Task Create()
    {
        if(!_partsLoaded){_message.Text="Actualice la identificación de Corte antes de generar hojas.";return;}
        if(_family.SelectedItem is not string family){_message.Text="Seleccione el método indicado en la worksheet.";return;}
        var template=_template.SelectedIndex>0?_templates[_template.SelectedIndex-1].Id:"";var parts=_partChecks.Where(p=>p.Value.IsChecked==true).Select(p=>p.Key).ToArray();
        if(_partChecks.Count>0&&parts.Length==0){_message.Text="Seleccione al menos una parte para generar sus hojas.";return;}
        var request=new PhysicalFormRequest(Guid.NewGuid(),_viewRun,family,_method.Text,template,_component.Text,(int)_quantity.Value,parts.Length>0?parts:null);
        var response=await _api.Physical<IReadOnlyList<PhysicalForm>>(HttpMethod.Post,"forms",request,_lifetime.Token);_message.Text=response.IsSuccess?$"{response.Value?.Count??0} hojas registradas para las partes seleccionadas.":response.Error??"No se guardó.";if(response.IsSuccess){_add.Flyout.Hide();await Load();}
    }
}
