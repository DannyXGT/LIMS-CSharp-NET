using Lims.Desktop.Http;
using Lims.Desktop.Services;
using Lims.Desktop.ViewModels;
using Lims.Desktop.Views;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;
using OpenTelemetry.Trace;
using Serilog;

namespace Lims.Desktop;

public partial class App : Application
{
    private readonly IHost _host;
    private Window? _window;

    public App()
    {
        Lims.Desktop.Planning.PlanningUi.Diagnostic=StartupDiagnostics.Write;
        UnhandledException += (_, args) =>
        {
            StartupDiagnostics.Write("Error XAML: "+args.Message);
            StartupDiagnostics.ReportFailure("Interfaz de LIMS", args.Exception);
        };
        StartupDiagnostics.Write("Configurando idioma e interfaz");
        var uiCulture = CultureInfo.GetCultureInfo("es-GT");
        CultureInfo.DefaultThreadCurrentCulture = uiCulture;
        CultureInfo.DefaultThreadCurrentUICulture = uiCulture;
        Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = uiCulture.Name;
        InitializeComponent();
        StartupDiagnostics.Write("Recursos XAML cargados; creando servicios");
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
        });
        var configuration = builder.Configuration.GetSection(DesktopOptions.ConfigurationSection);
        var timeoutValue = configuration[nameof(DesktopOptions.RequestTimeoutSeconds)];
        var options = new DesktopOptions
        {
            ApiBaseUrl = configuration[nameof(DesktopOptions.ApiBaseUrl)] ?? string.Empty,
            EnvironmentName = configuration[nameof(DesktopOptions.EnvironmentName)] ?? "Production",
            CorporateDomain = configuration[nameof(DesktopOptions.CorporateDomain)] ?? "intertek.com",
            RequestTimeoutSeconds = int.TryParse(
                timeoutValue,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var timeoutSeconds)
                ? timeoutSeconds
                : 30,
        };
        var baseAddress = options.GetValidatedBaseAddress();
        var timeout = TimeSpan.FromSeconds(options.RequestTimeoutSeconds);

        builder.Services.AddSerilog(new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.WithProperty("Application", "Lims.Desktop")
            .WriteTo.Debug(formatProvider: CultureInfo.InvariantCulture)
            .CreateLogger(), dispose: true);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<ISecureStorage, PasswordVaultSecureStorage>();
        builder.Services.AddSingleton<ISessionService, SessionService>();
        builder.Services.AddSingleton<Lims.Desktop.Planning.PlanningApiClient>();
        builder.Services.AddSingleton<INavigationService, Lims.Desktop.Planning.WorkspaceNavigationService>();
        builder.Services.AddSingleton<IAuthenticationGateway, AuthenticationGateway>();
        builder.Services.AddSingleton<IAuthenticationApiClient, AuthenticationApiClient>();
        builder.Services.AddSingleton<IReferenceMaterialsApiClient, ReferenceMaterialsApiClient>();
        builder.Services.AddSingleton<IDashboardApiClient, DashboardApiClient>();
        builder.Services.AddSingleton<DashboardViewModel>();
        builder.Services.AddSingleton<DashboardPage>();
        builder.Services.AddSingleton<IAlertsApiClient, AlertsApiClient>();
        builder.Services.AddSingleton<WindowsAlertNotifications>();
        builder.Services.AddSingleton<AlertsWorkspace>();
        builder.Services.AddSingleton<IPermissionsApiClient, PermissionsApiClient>();
        builder.Services.AddSingleton<PermissionsViewModel>();
        builder.Services.AddSingleton<PermissionsPage>();
        builder.Services.AddSingleton<IUserAdministrationApiClient, UserAdministrationApiClient>();
        builder.Services.AddSingleton<UsersPage>();
        builder.Services.AddSingleton<IStockApiClient, StockApiClient>();
        builder.Services.AddSingleton<PreparationManagementApiClient>();
        builder.Services.AddSingleton<PreparationManagementActions>();
        builder.Services.AddSingleton<IChemicalSuppliesApiClient, ChemicalSuppliesApiClient>();
        builder.Services.AddSingleton<ChemicalSuppliesPage>();
        builder.Services.AddSingleton<ICommercialPreparationApiClient, CommercialPreparationApiClient>();
        builder.Services.AddSingleton<IIntermediateApiClient, IntermediateApiClient>();
        builder.Services.AddSingleton<ISolutionGroupApiClient, SolutionGroupApiClient>();
        builder.Services.AddSingleton<SolutionGroupWorkspace>();
        builder.Services.AddSingleton<ITokenRefreshCoordinator, TokenRefreshCoordinator>();
        builder.Services.AddTransient<CorrelationIdHandler>();
        builder.Services.AddTransient<AuthorizedApiHandler>();
        builder.Services.AddHttpClient(ApiClientNames.Anonymous, client =>
        {
            client.BaseAddress = baseAddress;
            client.Timeout = timeout;
        }).AddHttpMessageHandler<CorrelationIdHandler>();
        builder.Services.AddHttpClient(ApiClientNames.Authorized, client =>
        {
            client.BaseAddress = baseAddress;
            client.Timeout = timeout;
        }).AddHttpMessageHandler<AuthorizedApiHandler>();
        builder.Services.AddHttpClient(ApiClientNames.PlanningImport, client =>
        {
            client.BaseAddress = baseAddress;
            client.Timeout = TimeSpan.FromMinutes(5);
        }).AddHttpMessageHandler<CorrelationIdHandler>().AddHttpMessageHandler<AuthorizedApiHandler>();
        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .AddSource("Lims.Desktop")
                .AddHttpClientInstrumentation());

        builder.Services.AddSingleton<LoginViewModel>();
        builder.Services.AddSingleton<ShellViewModel>();
        builder.Services.AddSingleton<ReferenceMaterialsViewModel>();
        builder.Services.AddSingleton<StockViewModel>();
        builder.Services.AddSingleton<IntermediateViewModel>();
        builder.Services.AddSingleton<LoginPage>();
        builder.Services.AddSingleton<ReferenceMaterialsPage>();
        builder.Services.AddSingleton<StockPage>();
        builder.Services.AddSingleton<IntermediatePage>();
        builder.Services.AddSingleton<ShellPage>();
        builder.Services.AddSingleton<MainWindow>();
        _host = builder.Build();
        StartupDiagnostics.Write("Servicios creados");
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        await _host.StartAsync().ConfigureAwait(true);
        _window = _host.Services.GetRequiredService<MainWindow>();
        _window.Activate();
        StartupDiagnostics.Write("Ventana LIMS activada");
    }
}
