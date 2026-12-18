using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Lims.Contracts.Planning;
using Lims.Desktop.Planning;
using Lims.Desktop.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private WorkspaceNavigationService? _recoveryNavigation;
    private DateTimeOffset _recoveryIdleStarted;
    private PlanningWorkspacePage? _recoveryPage;
    private object? _recoveryContent;
    private async Task ValidateWindowRecoveryAsync()
    {
        var window=_window!;var shell=_shell!;
        ((Grid)window.Content).Children.Remove(shell);
        var host=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        window.Content=host;
        var http=new RecoveryHttp();
        var navigation=new WorkspaceNavigationService(new(http),new FixtureSession(),new FixtureAuthentication());
        _recoveryNavigation=navigation;
        navigation.Initialize(host,new Grid(),shell);navigation.AppWindowForHost=window;
        var planning=(PlanningWorkspacePage)Read(navigation,"_planning");
        var planningHost=(ContentControl)Read(shell,"_planningHost");
        var menu=(NavigationView)shell.FindName("MainNavigation");
        navigation.ShowAuthenticatedShell();
        await EnterPlanning();
        await Wait(()=>planning.Sections.Count>0&&((ContentControl)Read(planning,"_content")).Content is not null);
        var content=(ContentControl)Read(planning,"_content");var selected=content.Content;
        var refresh=typeof(PlanningWorkspacePage).GetMethod("RefreshAccess",BindingFlags.Instance|BindingFlags.NonPublic)!;
        async Task Refresh()=>await (Task)refresh.Invoke(planning,null)!;
        http.Status=HttpStatusCode.ServiceUnavailable;
        for(var i=0;i<24;i++)await Refresh(); // Six minutes' worth of 15-second access checks.
        if(!ReferenceEquals(content.Content,selected)||planning.Sections.Count==0||planningHost.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("A transient access failure erased the workspace.");
        if(((TextBlock)Read(planning,"_message")).Visibility!=Visibility.Visible)
            throw new InvalidOperationException("A failed permission check had no visible feedback.");
        await CaptureImportWindow(window,"workspace-connection-recovery.png");
        http.Status=HttpStatusCode.OK;await Refresh();
        if(!ReferenceEquals(content.Content,selected)||((TextBlock)Read(planning,"_message")).Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Access recovery did not preserve the current view.");

        var constructed=0;var editor=new TextBox{Text="Resultado pendiente de guardar"};
        Window Create(){constructed++;return new Window{Title="Validación local de ventanas",Content=editor};}
        var child=PlanningUi.ShowWindow("validation:editor",Create);
        await Task.Delay(100);
        ((OverlappedPresenter)child.AppWindow.Presenter).Minimize();
        var repeated=PlanningUi.ShowWindow("validation:editor",Create);
        await Task.Delay(100);
        var childHandle=WinRT.Interop.WindowNative.GetWindowHandle(child);
        if(constructed!=1||!ReferenceEquals(child,repeated)||editor.Text!="Resultado pendiente de guardar")
            throw new InvalidOperationException("Reopening duplicated the editor or lost its pending input.");
        var ownerHandle=GetWindowOwner(childHandle,4);var foreground=GetForegroundWindow();
        var minimized=((OverlappedPresenter)child.AppWindow.Presenter).State==OverlappedPresenterState.Minimized;
        File.WriteAllText(Path.Combine(_directory,"window-native-state.json"),JsonSerializer.Serialize(new{Child=childHandle.ToInt64(),Owner=ownerHandle.ToInt64(),Main=WinRT.Interop.WindowNative.GetWindowHandle(window).ToInt64(),Foreground=foreground.ToInt64(),Minimized=minimized}));
        if(ownerHandle!=WinRT.Interop.WindowNative.GetWindowHandle(window)||minimized)
            throw new InvalidOperationException("The existing child was not restored above its LIMS owner. See window-native-state.json.");
        if(foreground!=0&&foreground!=childHandle)
            throw new InvalidOperationException("The existing child did not receive foreground activation.");
        child.Close();await Task.Delay(50);
        var reopened=PlanningUi.ShowWindow("validation:editor",()=>{constructed++;return new Window{Content=new TextBlock{Text="Nueva ventana después del cierre"}};});
        if(constructed!=2)throw new InvalidOperationException("Closed window identity was not released.");
        reopened.Close();

        for(var i=0;i<12;i++)
        {
            var footer=menu.FooterMenuItems.OfType<NavigationViewItem>().Single();
            PlanningUi.Activate(window);await Task.Delay(60);
            var position=footer.TransformToVisual(host).TransformPoint(new(footer.ActualWidth/2,footer.ActualHeight/2));
            var point=new NativeClickPoint{X=(int)(position.X*host.XamlRoot.RasterizationScale),Y=(int)(position.Y*host.XamlRoot.RasterizationScale)};
            if(!ClientToScreen(WinRT.Interop.WindowNative.GetWindowHandle(window),ref point)||!SetCursorPos(point.X,point.Y))
                throw new InvalidOperationException("The isolated desktop does not allow pointer input.");
            MouseEvent(0x0002,0,0,0,0);MouseEvent(0x0004,0,0,0,0);
            await Wait(()=>host.Content is WorkspaceSelectorPage);
            await EnterPlanning();
            await Wait(()=>planningHost.Visibility==Visibility.Visible);
            if(!ReferenceEquals(content.Content,selected))throw new InvalidOperationException("Workspace switching discarded the loaded view.");
        }
        http.Status=HttpStatusCode.Forbidden;await Refresh();
        if(content.Content is not null||planning.Sections.Count!=0||planningHost.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Explicit access revocation did not clear data with an explanation.");
        http.Status=HttpStatusCode.OK;await Refresh();
        await Wait(()=>content.Content is not null&&planning.Sections.Count>0);
        await CaptureImportWindow(window,"workspace-recovered.png");
        _recoveryIdleStarted=DateTimeOffset.UtcNow;_recoveryPage=planning;_recoveryContent=content.Content;
        File.WriteAllText(Path.Combine(_directory,"window-recovery-acceptance.json"),JsonSerializer.Serialize(new
        {
            Passed=true,RepeatedSwitches=12,TransientChecks=24,SingleInstance=true,PendingInputPreserved=true,
            OwnerVerified=true,ForegroundObservable=foreground!=0,ForegroundVerified=foreground==childHandle,MinimizedWindowRestored=true,ClosedIdentityReleased=true,
            RevocationClearsData=true,AccessRecovery=true,
            Boundary="Real WinUI shell, workspace navigation and windows. Synthetic HTTP and permissions; accelerated access checks, not a six-minute idle test."
        },ReportOptions));

        async Task EnterPlanning()
        {
            await Wait(()=>host.Content is WorkspaceSelectorPage selector&&VisualDescendants<Button>(selector).Any(b=>AutomationProperties.GetAutomationId(b)=="WorkspacePlanning"));
            var card=VisualDescendants<Button>((WorkspaceSelectorPage)host.Content).Single(b=>AutomationProperties.GetAutomationId(b)=="WorkspacePlanning");
            ((IInvokeProvider)new ButtonAutomationPeer(card).GetPattern(PatternInterface.Invoke)).Invoke();
            await Wait(()=>ReferenceEquals(host.Content,shell));
        }
        static async Task Wait(Func<bool> done)
        {
            for(var i=0;i<150&&!done();i++)await Task.Delay(25);
            if(!done())throw new InvalidOperationException("Workspace recovery timed out.");
            await Task.Delay(80);
        }
        static object Read(object target,string name)=>target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(target)!;
    }

    private async Task ValidateWindowRecoveryIdleAsync()
    {
        var elapsed=DateTimeOffset.UtcNow-_recoveryIdleStarted;
        if(elapsed<TimeSpan.FromMinutes(6)||_recoveryPage is not {} planning)
            throw new InvalidOperationException("Leave the recovered workspace idle for at least six minutes before checking it.");
        var content=(ContentControl)typeof(PlanningWorkspacePage).GetField("_content",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(planning)!;
        if(!ReferenceEquals(content.Content,_recoveryContent)||!planning.IsLoaded||planning.Sections.Count==0)
            throw new InvalidOperationException("The workspace became empty during the idle period.");
        await CaptureImportWindow(_window!,"workspace-after-six-minutes.png");
        File.WriteAllText(Path.Combine(_directory,"window-idle-acceptance.json"),JsonSerializer.Serialize(new
        {
            Passed=true,ElapsedSeconds=elapsed.TotalSeconds,ViewPreserved=true,
            Boundary="Real WinUI workspace left idle for six minutes with real dispatcher timers; synthetic HTTP, no production connection."
        },ReportOptions));
    }

    [LibraryImport("user32.dll",EntryPoint="GetWindow")]
    private static partial nint GetWindowOwner(nint window,uint command);
    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeClickPoint {public int X;public int Y;}
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreen(nint window,ref NativeClickPoint point);
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x,int y);
    [LibraryImport("user32.dll",EntryPoint="mouse_event")]
    private static partial void MouseEvent(uint flags,uint x,uint y,uint data,nuint extra);

    private sealed class RecoveryHttp:HttpMessageHandler,IHttpClientFactory
    {
        public HttpStatusCode Status {get;set;}=HttpStatusCode.OK;
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("http://fixture.invalid/")};
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path=request.RequestUri!.AbsolutePath;
            if(path=="/api/workspaces")return Task.FromResult(Status==HttpStatusCode.OK?
                Reply(new WorkspaceAccess(true,true,true,PlanningPermissions.All)):new(Status){Content=JsonContent.Create(new{message="Interrupción simulada"})});
            if(path=="/api/planning/jobs")return Task.FromResult(Reply(new PlanningPage([],0,1,100,new(0,0,0,0,0,0),Projection:"Jobs")));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound){Content=JsonContent.Create(new{message="Ruta no incluida en esta validación local"})});
        }
        private static HttpResponseMessage Reply<T>(T value)=>new(HttpStatusCode.OK){Content=JsonContent.Create(value)};
    }
}
