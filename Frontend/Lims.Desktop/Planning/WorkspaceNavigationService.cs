using Lims.Desktop.Services;
using Lims.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

public sealed class WorkspaceNavigationService(PlanningApiClient api,ISessionService session,IAuthenticationGateway authentication) : INavigationService, IDisposable
{
    private ContentControl? _host;
    private FrameworkElement? _login;
    private FrameworkElement? _laboratory;
    private WorkspaceSelectorPage? _selector;
    private PlanningWorkspacePage? _planning;
    public void Initialize(ContentControl host,FrameworkElement loginView,FrameworkElement shellView)
    {
        _host=host;_login=loginView;_laboratory=shellView;
        _selector=new WorkspaceSelectorPage(api,session,Open,async()=>{await authentication.LogoutAsync(CancellationToken.None);ShowLogin();});
        _planning=new PlanningWorkspacePage(api,()=>ShowAuthenticatedShell(),()=>session.Profile?.Id,()=>session.Profile);
        if(shellView is ShellPage shell)shell.AttachWorkspaceSelector(ShowAuthenticatedShell);
        if(shellView is ShellPage planningShell)
        {
            planningShell.AttachPlanningWorkspace(_planning);
            planningShell.WorkspaceChanged+=()=>LaboratoryVisibilityChanged?.Invoke(ReferenceEquals(_host?.Content,_laboratory)&&planningShell.SelectedWorkspace=="laboratory");
        }
    }
    private Window? _appWindow;
    public Window? AppWindowForHost { get=>_appWindow; set{_appWindow=value;if(value is not null)PlanningUi.RegisterMainWindow(value);} }
    public event Action<bool>? LaboratoryVisibilityChanged;
    public void ShowLogin(){_planning?.Clear();Navigate(_login);}
    public void ShowAuthenticatedShell()=>Navigate(_selector);
    private void Navigate(FrameworkElement? page)
    {if(_host is null||page is null)throw new InvalidOperationException("La navegación no se ha inicializado.");PlanningUi.Diagnostic?.Invoke("Navegando a "+page.GetType().Name);_host.Content=page;LaboratoryVisibilityChanged?.Invoke(ReferenceEquals(page,_laboratory)&&page is ShellPage{SelectedWorkspace:"laboratory"});}
    private void Open(string workspace)
    {
        if(_laboratory is not ShellPage shell)return;
        shell.SelectWorkspace(workspace);
        Navigate(_laboratory);
        switch(workspace)
        {
            case "planning":shell.OpenPlanningWorkspace();break;
            case "administration":shell.OpenAdministrationWorkspace();break;
            case "laboratory":shell.OpenLaboratoryWorkspace();break;
        }
    }
    public void Dispose(){_planning?.Dispose();_selector?.Dispose();}
}
