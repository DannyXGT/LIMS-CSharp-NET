using Lims.Desktop.Http;
using Lims.Desktop.Services;
using Lims.Desktop.ViewModels;

namespace Lims.Desktop.Views;

public sealed class SolutionGroupWorkspace(ISolutionGroupApiClient api, ISessionService session, PreparationManagementActions? management = null)
{
    public SolutionGroupPage Curve { get; } = new(new SolutionGroupViewModel("Curva", api, session), management);
    public SolutionGroupPage Aqs { get; } = new(new SolutionGroupViewModel("AQS", api, session), management);
}
