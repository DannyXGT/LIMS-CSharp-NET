using Lims.Contracts.Physical;

namespace Lims.Desktop.Physical;

public sealed partial class PhysicalWorkWindow
{
    private readonly Dictionary<Guid,PhysicalSpecimen> _identifiedParts=[];
    private async Task LoadSpecimens()
    {
        var result=await _api.Physical<PhysicalSpecimenSet>(HttpMethod.Get,$"runs/{_viewRun}/specimens",null,_lifetime.Token);
        _identifiedParts.Clear();
        if(result.IsSuccess&&result.Value is {} set)foreach(var part in set.Items)_identifiedParts.Add(part.Id,part);
    }
}
