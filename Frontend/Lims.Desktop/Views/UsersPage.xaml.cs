using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Lims.Contracts.Users;
using Lims.Desktop.Http;
using Lims.Desktop.Services;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Lims.Desktop.Views;

public sealed record ManagedUserRow(ManagedUser User)
{
    public string Status => User.IsActive ? "Activo" : "Archivado";
    public string StatusTone => User.IsActive ? "Success" : "Warning";
    public string RoleTone => User.Role == "Administrador" ? "Information" : "Neutral";
    public string Initials => string.Concat(User.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => p[..1])).ToUpperInvariant();
    public string ActionName => "Acciones de " + User.Name;
    public override string ToString() => User.Name + ", " + User.Email + ", " + Status;
}

public sealed partial class UsersPage : Page
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IUserAdministrationApiClient _api;
    private readonly ISessionService _session;
    private UserAdministrationOptions? _options;
    private ContentDialog? _dialog;
    private bool _busy;
    private bool _ready;
    private bool _fresh;
    private int _revision;
    private int _page = 1;
    private int _total;
    private int _loadedPage;
    private ManagedUser? Selected => (UsersList.SelectedItem as ManagedUserRow)?.User;
    private bool IsAdmin => _session.Profile?.Role == "Administrador";

    public UsersPage(IUserAdministrationApiClient api, ISessionService session)
    {
        _api = api; _session = session; InitializeComponent(); _ready = true; UpdateProfile();
    }
    public async Task LoadAsync()
    {
        if (!IsAdmin) { RevokeAccess(); return; }
        if (_busy) return;
        var selectedId = Selected?.Id;
        var revision = _revision;
        SetBusy(true); _fresh = false; Feedback.IsOpen = false;
        try
        {
            var options = await _api.OptionsAsync();
            if (revision != _revision || !IsAdmin) return;
            if (!options.IsSuccess || options.Value is null) { Error(options); return; }
            _options = options.Value;
            var status = StatusFilter.SelectedIndex switch { 1 => "archived", 2 => "all", _ => "active" };
            var result = await _api.ListAsync(SearchBox.Text, status, _page);
            if (revision != _revision || !IsAdmin) return;
            if (!result.IsSuccess || result.Value is null) { Error(result); return; }
            _total = result.Value.Total; _page = result.Value.Page; _loadedPage = _page;
            var rows = result.Value.Items.Select(u => new ManagedUserRow(u)).ToArray();
            UsersList.ItemsSource = rows;
            UsersList.SelectedItem = rows.FirstOrDefault(r => r.User.Id == selectedId) ?? rows.FirstOrDefault();
            _fresh = true;
            EmptyLabel.Visibility = result.Value.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            CountLabel.Text = $"{_total} usuarios en esta búsqueda";
            RangeLabel.Text = _total == 0 ? "Sin resultados" : $"Mostrando {(_page - 1) * 50 + 1}–{(_page - 1) * 50 + rows.Length} de {_total}";
            PageLabel.Text = $"{_page} / {Math.Max(1, (int)Math.Ceiling(_total / 50d))}";
        }
        finally { SetBusy(false); }
    }
    public bool CanLeave() => !_busy && _dialog is null;
    public void RevokeAccess()
    {
        _revision++; _fresh = false; _options = null; _dialog?.Hide();
        UsersList.ItemsSource = null; CountLabel.Text = RangeLabel.Text = PageLabel.Text = string.Empty;
        EmptyLabel.Visibility = Visibility.Collapsed;
        Feedback.Message = "Acceso denegado. Solo un administrador puede gestionar usuarios.";
        Feedback.Severity = InfoBarSeverity.Error; Feedback.IsOpen = true; UpdateActions();
    }
    private void SetBusy(bool busy)
    {
        _busy = busy; LoadingRing.IsActive = busy; LoadingRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.IsEnabled = StatusFilter.IsEnabled = RefreshButton.IsEnabled = !busy;
        UpdateActions();
    }
    private void UpdateActions()
    {
        var enabled = IsAdmin && !_busy;
        CreateButton.IsEnabled = enabled && _options is not null;
        EditButton.IsEnabled = HistoryButton.IsEnabled = enabled && _fresh && Selected is not null;
        ArchiveButton.IsEnabled = enabled && _fresh && Selected is { IsActive: true } selected && selected.Id != _session.Profile?.Id;
        PreviousButton.IsEnabled = enabled && _fresh && _page > 1;
        NextButton.IsEnabled = enabled && _fresh && _page * 50 < _total;
    }
    private void OnLayoutChanged(object sender, SizeChangedEventArgs e)
    {
        var expanded = e.NewSize.Width >= 1180;
        ProfilePanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        ProfileColumn.Width = new GridLength(expanded ? 312 : 0);
        DirectoryLayout.ColumnSpacing = expanded ? 16 : 0;
    }
    private void UpdateProfile()
    {
        ProfileScroll.ChangeView(null, 0, null, true);
        var user = Selected;
        ProfileIdentity.Visibility = ProfileDetails.Visibility = user is null ? Visibility.Collapsed : Visibility.Visible;
        ProfilePlaceholder.Visibility = user is null ? Visibility.Visible : Visibility.Collapsed;
        if (user is null) { ProfileModules.ItemsSource = null; return; }
        var row = new ManagedUserRow(user);
        ProfileInitials.Text = row.Initials; ProfileName.Text = user.Name; ProfileEmail.Text = user.Email;
        ProfileRole.Text = user.Role; ProfileDepartment.Text = user.Department;
        ProfileCreated.Text = user.CreatedAt.ToString("dd MMM yyyy", CultureInfo.GetCultureInfo("es-GT"));
        ProfileStatus.Text = row.Status; ProfileStatus.Tone = row.StatusTone;
        var administrator = user.Role == "Administrador";
        ProfileAccess.Text = administrator ? "Acceso de administrador por rol. Los permisos individuales no limitan este acceso."
            : user.Permissions.Count == 0 ? "Sin permisos explícitos asignados. El acceso también depende de su rol y departamento."
            : user.Permissions.Count == 1 ? "1 permiso explícito. El acceso efectivo depende también de su rol y departamento."
            : $"{user.Permissions.Count} permisos explícitos. El acceso efectivo depende también de su rol y departamento.";
        var labels = (_options?.Permissions ?? UserModuleCatalog.All)
            .Where(p => user.Permissions.Contains(p.Code, StringComparer.Ordinal)).Select(p => p.Name).ToArray();
        ProfileModules.ItemsSource = administrator ? Array.Empty<string>() : labels.Take(6)
            .Concat(labels.Length > 6 ? [$"Y {labels.Length - 6} accesos más…"] : Array.Empty<string>()).ToArray();
    }
    private void OnRowMenu(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ManagedUserRow row }) UsersList.SelectedItem = row;
    }
    private void OnRowMenuOpening(object sender, object e)
    {
        if (sender is not MenuFlyout menu) return;
        if (menu.Target is FrameworkElement { DataContext: ManagedUserRow row }) UsersList.SelectedItem = row;
        foreach (var item in menu.Items.OfType<MenuFlyoutItem>())
            item.IsEnabled = IsAdmin && !_busy && _fresh && Selected is not null
                && (item.Tag as string != "archive" || Selected is { IsActive: true } user && user.Id != _session.Profile?.Id);
    }
    private void OnRowAction(object sender, RoutedEventArgs e)
    {
        if (!IsAdmin || _busy || !_fresh || Selected is null) return;
        switch ((sender as MenuFlyoutItem)?.Tag as string)
        {
            case "edit": OnEdit(sender, e); break;
            case "history": OnHistory(sender, e); break;
            case "archive": OnArchive(sender, e); break;
        }
    }
    private void Error<T>(ApiCallResult<T> result)
    {
        Feedback.Message = (result.Error?.Message ?? "No se pudo completar la operación. Reintente.")
            + (UsersList.Items.Count > 0 && !_fresh ? " La lista anterior se conserva; pulse Actualizar para comprobarla." : string.Empty)
            + (string.IsNullOrWhiteSpace(result.Error?.CorrelationId) ? string.Empty : " Referencia: " + result.Error.CorrelationId);
        Feedback.Severity = InfoBarSeverity.Error; Feedback.IsOpen = true;
        if (result.StatusCode is 401 or 403) RevokeAccess();
    }
    private ContentDialog Dialog(string title, object content, string primary = "", string close = "Cerrar") => new()
    {
        XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Style = (Style)Application.Current.Resources["LimsEditorDialogStyle"],
        Title = title, Content = content, PrimaryButtonText = primary, CloseButtonText = close,
        DefaultButton = ContentDialogButton.Close
    };
    private async void OnSearch(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) { _page = 1; await LoadAsync(); }
    private async void OnStatusChanged(object sender, SelectionChangedEventArgs e) { if (_ready && !_busy) { _page = 1; await LoadAsync(); } }
    private async void OnRefresh(object sender, RoutedEventArgs e) => await LoadAsync();
    private async void OnPrevious(object sender, RoutedEventArgs e) { _page--; await LoadAsync(); if (!_fresh) _page = _loadedPage; }
    private async void OnNext(object sender, RoutedEventArgs e) { _page++; await LoadAsync(); if (!_fresh) _page = _loadedPage; }
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) { UpdateActions(); UpdateProfile(); }
    private async void OnCreate(object sender, RoutedEventArgs e) => await EditAsync(null);
    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } selected || _busy) return;
        SetBusy(true); var result = await _api.GetAsync(selected.Id); SetBusy(false);
        if (!IsAdmin) { RevokeAccess(); return; }
        if (!result.IsSuccess || result.Value is null) { Error(result); return; }
        await EditAsync(result.Value);
    }
    private async Task EditAsync(ManagedUser? user)
    {
        if (_busy || _dialog is not null || !IsAdmin || _options is null) return;
        var name = new TextBox { Header = "Nombre", Text = user?.Name ?? string.Empty, MaxLength = 100 };
        var email = new TextBox { Header = "Correo corporativo", Text = user?.Email ?? string.Empty, MaxLength = 150 };
        var role = new ComboBox { Header = "Rol", ItemsSource = _options.Roles, DisplayMemberPath = nameof(UserOption.Name), HorizontalAlignment = HorizontalAlignment.Stretch };
        role.SelectedItem = _options.Roles.FirstOrDefault(r => r.Id == user?.RoleId);
        var department = new ComboBox { Header = "Departamento", ItemsSource = _options.Departments, DisplayMemberPath = nameof(UserOption.Name), HorizontalAlignment = HorizontalAlignment.Stretch };
        department.SelectedItem = _options.Departments.FirstOrDefault(d => d.Id == user?.DepartmentId);
        var active = new CheckBox { Content = "Cuenta activa", IsChecked = user?.IsActive ?? true };
        if (user?.Id == _session.Profile?.Id) { role.IsEnabled = false; active.IsEnabled = false; }
        var reset = new CheckBox { Content = "Cambiar contraseña", IsChecked = user is null, Visibility = user is null ? Visibility.Collapsed : Visibility.Visible };
        var password = new PasswordBox { Header = "Contraseña (10 a 128 caracteres)", MaxLength = 128 };
        var confirmation = new PasswordBox { Header = "Confirmar contraseña", MaxLength = 128 };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var generate = new Button { Content = "Generar contraseña" };
        var copy = new Button { Content = "Copiar contraseña" };
        generate.Click += (_, _) => { password.Password = "Lm!" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(15)) + "7a"; confirmation.Password = password.Password; };
        copy.Click += (_, _) => { if (password.Password.Length == 0) return; var data = new DataPackage(); data.SetText(password.Password); Clipboard.SetContent(data); copy.Content = "Copiada"; };
        tools.Children.Add(generate); tools.Children.Add(copy);
        void PasswordVisibility() { var visible = reset.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; password.Visibility = confirmation.Visibility = tools.Visibility = visible; }
        reset.Checked += (_, _) => PasswordVisibility(); reset.Unchecked += (_, _) => { password.Password = confirmation.Password = string.Empty; PasswordVisibility(); }; PasswordVisibility();
        TextBlock Heading(string text) => new() { Text = text, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        TextBlock Caption(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["LimsCaptionStyle"] };
        var account = new StackPanel { Spacing = 16 };
        account.Children.Add(Heading("Datos de la cuenta"));
        account.Children.Add(Caption("Identifica al usuario y define su ubicación dentro del laboratorio."));
        var fields = new Grid { ColumnSpacing = 16, RowSpacing = 16 };
        fields.ColumnDefinitions.Add(new ColumnDefinition()); fields.ColumnDefinitions.Add(new ColumnDefinition());
        fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        fields.Children.Add(name); Grid.SetColumn(email, 1); fields.Children.Add(email);
        Grid.SetRow(role, 1); fields.Children.Add(role); Grid.SetRow(department, 1); Grid.SetColumn(department, 1); fields.Children.Add(department);
        account.Children.Add(fields); account.Children.Add(active);
        if (user?.Id == _session.Profile?.Id) account.Children.Add(Caption("Tu rol y el estado de tu propia cuenta están protegidos."));
        var security = new StackPanel { Spacing = 14, Visibility = Visibility.Collapsed };
        security.Children.Add(Heading("Seguridad de la cuenta"));
        security.Children.Add(Caption(user is null ? "Establece una contraseña inicial de 10 a 128 caracteres." : "Puedes cambiar la contraseña sin modificar los datos del perfil."));
        foreach (var field in new FrameworkElement[] { reset, password, confirmation, tools }) security.Children.Add(field);
        var permissions = new StackPanel { Spacing = 12, Visibility = Visibility.Collapsed };
        permissions.Children.Add(Heading("Permisos por módulo"));
        permissions.Children.Add(Caption("Los administradores tienen acceso por rol. Los permisos de Suministros se administran en Gestión de permisos."));
        var choices = new List<(string Code, CheckBox Box)>();
        foreach (var group in _options.Permissions.GroupBy(p => p.Module))
        {
            var panel = new StackPanel { Spacing = 6 };
            var groupChoices = new List<CheckBox>();
            var all = new Button { Content = "Seleccionar / quitar todos" };
            panel.Children.Add(all);
            foreach (var definition in group)
            {
                var box = new CheckBox { Content = definition.Name, IsChecked = user?.Permissions.Contains(definition.Code, StringComparer.Ordinal) ?? false };
                choices.Add((definition.Code, box)); groupChoices.Add(box); panel.Children.Add(box);
            }
            all.Click += (_, _) => { var value = groupChoices.Any(b => b.IsChecked != true); foreach (var box in groupChoices) box.IsChecked = value; };
            permissions.Children.Add(new Expander { Header = $"{group.Key} · {group.Count()} permisos", Content = panel, HorizontalAlignment = HorizontalAlignment.Stretch });
        }
        var catalog = _options.Permissions.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
        var preserved = user?.Permissions.Where(p => !catalog.Contains(p)).ToArray() ?? [];
        if (preserved.Length > 0) permissions.Children.Add(Caption($"Se conservarán {preserved.Length} permisos administrados en otras pantallas."));
        var tabs = new LimsTabStrip();
        tabs.Items.Add(new LimsTabItem { Label = "Cuenta", Icon = LimsIconKind.User });
        tabs.Items.Add(new LimsTabItem { Label = "Permisos", Icon = LimsIconKind.Lock });
        tabs.Items.Add(new LimsTabItem { Label = "Seguridad", Icon = LimsIconKind.Administration });
        var form = new Grid { MinHeight = 300, Padding = new Thickness(0, 16, 8, 8) };
        form.Children.Add(account); form.Children.Add(permissions); form.Children.Add(security);
        tabs.SelectionChanged += (_, _) =>
        {
            account.Visibility = tabs.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            permissions.Visibility = tabs.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            security.Visibility = tabs.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var editor = new ContentControl { Content = form, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var content = new StackPanel { Spacing = 8, Width = Math.Min(640, Math.Max(420, XamlRoot.Size.Width - 128)) };
        content.Children.Add(error);
        content.Children.Add(tabs);
        content.Children.Add(new ScrollViewer { Content = editor, MaxHeight = Math.Clamp(XamlRoot.Size.Height - 300, 240, 460), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var dialog = Dialog(user is null ? "Agregar usuario" : "Editar usuario y permisos", content, "Guardar", "Cancelar");
        dialog.Resources["ContentDialogMaxWidth"] = 760d;
        dialog.DefaultButton = ContentDialogButton.Primary;
        _dialog = dialog; var saved = false; var saving = false;
        dialog.Closing += (_, args) => { if (saving && IsAdmin) args.Cancel = true; };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            if (saving) { args.Cancel = true; return; }
            if (role.SelectedItem is not UserOption selectedRole || department.SelectedItem is not UserOption selectedDepartment)
            { tabs.SelectedIndex = 0; error.Text = "Seleccione un rol y un departamento."; args.Cancel = true; return; }
            if (reset.IsChecked == true && (password.Password.Length is < 10 or > 128 || password.Password != confirmation.Password))
            { tabs.SelectedIndex = 2; error.Text = "Use una contraseña de 10 a 128 caracteres y confirme que coincidan."; args.Cancel = true; return; }
            var deferral = args.GetDeferral(); saving = true; editor.IsEnabled = false; dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = false;
            try
            {
                var request = new SaveUserRequest(name.Text, email.Text, selectedRole.Id, selectedDepartment.Id, active.IsChecked == true,
                    choices.Where(p => p.Box.IsChecked == true).Select(p => p.Code).Concat(preserved).ToArray(),
                    reset.IsChecked == true ? password.Password : null, user?.Version);
                var result = await _api.SaveAsync(user?.Id, request);
                if (!IsAdmin) { args.Cancel = false; return; }
                if (!result.IsSuccess || result.Value is null)
                {
                    error.Text = result.Error?.Message ?? "No se pudo guardar. Revise la conexión y reintente.";
                    args.Cancel = result.StatusCode is not (401 or 403);
                    if (!args.Cancel) RevokeAccess();
                }
                else saved = true;
            }
            finally { saving = false; editor.IsEnabled = true; dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = true; deferral.Complete(); }
        };
        try { await dialog.ShowAsync(); }
        finally { password.Password = confirmation.Password = string.Empty; _dialog = null; }
        if (saved)
        {
            await LoadAsync();
            if (_fresh) { Feedback.Message = "Usuario guardado y confirmado por el servidor."; Feedback.Severity = InfoBarSeverity.Success; Feedback.IsOpen = true; }
        }
    }
    private async void OnArchive(object sender, RoutedEventArgs e)
    {
        if (Selected is not { IsActive: true } user || _busy || _dialog is not null) return;
        var dialog = Dialog("Archivar usuario", $"Se desactivará la cuenta de {user.Name} y se cerrarán sus sesiones de LIMS C#. Sus datos e historial se conservarán.", "Archivar", "Cancelar");
        _dialog = dialog;
        ContentDialogResult confirmation;
        try { confirmation = await dialog.ShowAsync(); } finally { _dialog = null; }
        if (confirmation != ContentDialogResult.Primary || !IsAdmin) return;
        SetBusy(true);
        var result = await _api.ArchiveAsync(user.Id, user.Version); SetBusy(false);
        if (!result.IsSuccess) { Error(result); return; }
        await LoadAsync();
        if (_fresh) { Feedback.Message = "Usuario archivado. Puede reactivarlo desde Archivados → Editar."; Feedback.Severity = InfoBarSeverity.Success; Feedback.IsOpen = true; }
    }
    private async void OnHistory(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } user || _busy || _dialog is not null) return;
        var panel = new StackPanel { Spacing = 12, MinWidth = 420, MaxWidth = 620 };
        var entries = new StackPanel { Spacing = 16 };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var previous = new Button { Content = "Anterior" }; var next = new Button { Content = "Siguiente" };
        buttons.Children.Add(previous); buttons.Children.Add(next);
        panel.Children.Add(message); panel.Children.Add(entries); panel.Children.Add(buttons);
        var page = 1;
        async Task LoadHistory()
        {
            previous.IsEnabled = next.IsEnabled = false; message.Text = "Consultando historial…";
            var result = await _api.HistoryAsync(user.Id, page);
            if (!IsAdmin) { RevokeAccess(); return; }
            if (!result.IsSuccess || result.Value is null) { message.Text = result.Error?.Message ?? "No se pudo consultar el historial. Cierre y vuelva a abrir para reintentar."; return; }
            entries.Children.Clear();
            foreach (var item in result.Value.Items)
            {
                var text = $"{item.Action} · {item.Actor} · {item.At.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}\n{Describe(item)}";
                entries.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            }
            message.Text = result.Value.Total == 0 ? "Sin cambios registrados desde la incorporación de este módulo." : $"{result.Value.Total} cambios · Página {page}";
            previous.IsEnabled = page > 1; next.IsEnabled = page * 30 < result.Value.Total;
        }
        previous.Click += async (_, _) => { page--; await LoadHistory(); }; next.Click += async (_, _) => { page++; await LoadHistory(); };
        var dialog = Dialog("Historial de " + user.Name, new ScrollViewer { Content = panel, MaxHeight = 600 }); _dialog = dialog;
        dialog.Opened += async (_, _) => await LoadHistory();
        try { await dialog.ShowAsync(); } finally { _dialog = null; }
    }
    private static string Describe(UserAdministrationHistory item)
    {
        try
        {
            var after = JsonSerializer.Deserialize<ManagedUser>(item.After, Json)!;
            var before = item.Before is null ? null : JsonSerializer.Deserialize<ManagedUser>(item.Before, Json);
            var changes = new List<string>();
            if (before is null || before.Name != after.Name) changes.Add("Nombre: " + after.Name);
            if (before is null || before.Email != after.Email) changes.Add("Correo: " + after.Email);
            if (before is null || before.RoleId != after.RoleId) changes.Add("Rol: " + after.Role);
            if (before is null || before.DepartmentId != after.DepartmentId) changes.Add("Departamento: " + after.Department);
            if (before is null || before.IsActive != after.IsActive) changes.Add("Estado: " + (after.IsActive ? "Activo" : "Archivado"));
            foreach (var key in after.Permissions.Except(before?.Permissions ?? [], StringComparer.Ordinal)) changes.Add("Otorgado: " + PermissionName(key));
            foreach (var key in (before?.Permissions ?? []).Except(after.Permissions, StringComparer.Ordinal)) changes.Add("Revocado: " + PermissionName(key));
            if (item.PasswordChanged) changes.Add("Contraseña establecida o cambiada");
            return changes.Count == 0 ? "Sin cambios en los datos de la cuenta." : string.Join("\n", changes);
        }
        catch (JsonException) { return "El detalle de este registro no se pudo interpretar."; }
    }
    private static string PermissionName(string code) => UserModuleCatalog.All.FirstOrDefault(p => p.Code == code)?.Name ?? code;
}
