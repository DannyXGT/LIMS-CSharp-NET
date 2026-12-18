using Lims.Contracts.Permissions;
using Lims.Contracts.ReferenceMaterials;
using Lims.Contracts.ReferencePreparations;
using Lims.Desktop.Http;
using Lims.Desktop.Presentation;
using Lims.Desktop.Services;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Views;

public sealed class PreparationManagementActions(PreparationManagementApiClient api, IReferenceMaterialsApiClient materials, ISessionService session)
{
    public bool CanManage(string kind, bool archive, bool commercial) => (!commercial || Has(ReferenceMaterialPermissions.View)) && Has(commercial
        ? archive ? ReferenceMaterialPermissions.Archive : ReferenceMaterialPermissions.Edit
        : archive ? PermissionCatalog.PreparationArchive(kind) : PermissionCatalog.PreparationEdit(kind));
    private bool Has(string permission) => session.Profile?.Role == "Administrador" || session.Profile?.Permissions.Contains(permission, StringComparer.Ordinal) == true;

    public async Task ShowHistoryAsync(FrameworkElement owner, string kind, Guid id)
    {
        try
        {
            var response = await api.GetAsync(kind, id, CancellationToken.None);
            if (!response.IsSuccess || response.Value is null) { await ErrorAsync(owner, ReferenceMaterialErrors.PreparationMessage(response.Error)); return; }
            var body = new StackPanel { Spacing = 14, Width = 510, MaxWidth = Math.Max(260, owner.XamlRoot.Size.Width - 130) };
            body.Children.Add(new TextBlock { Text = response.Value.Code + " · " + (response.Value.Status == "Archived" ? "Archivado" : "Activo"), TextWrapping = TextWrapping.Wrap });
            if (response.Value.History.Count == 0) body.Children.Add(new TextBlock { Text = "No hay correcciones ni archivos registrados." });
            foreach (var change in response.Value.History)
                body.Children.Add(new TextBlock { Text = $"{(change.Action == "Archived" ? "Archivado" : "Editado")} · {change.Actor} · {ReferenceMaterialPresentation.LocalTimestamp(change.At)}\nMotivo: {change.Reason}\nAntes: {Describe(change.Before)}\nDespués: {Describe(change.After)}", TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            await new ContentDialog { XamlRoot = owner.XamlRoot, RequestedTheme = owner.ActualTheme, Title = "Historial de " + kind,
                Content = new ScrollViewer { Content = body, MaxHeight = Math.Max(200, owner.XamlRoot.Size.Height - 230), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, CloseButtonText = "Cerrar" }.ShowAsync();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        { await ErrorAsync(owner, "No se pudo consultar el historial. Reintente la consulta."); }
    }
    private static string Describe(PreparationMetadata value) => $"{value.Name} · {ReferenceMaterialPresentation.Date(value.PreparationDate)} / {ReferenceMaterialPresentation.Date(value.ExpirationDate)}\nTemperatura: {value.StorageTemperature ?? "Sin registrar"}\nObservaciones: {value.Notes ?? "Sin observaciones"}";

    public async Task<bool> ShowAsync(FrameworkElement owner, string kind, Guid id, bool archive, bool commercial)
    {
        if (!CanManage(kind, archive, commercial)) return false;
        try
        {
            if (commercial)
            {
                var result = await materials.GetAsync(id, CancellationToken.None);
                if (!result.IsSuccess || result.Value is null) { await ErrorAsync(owner, ReferenceMaterialErrors.PreparationMessage(result.Error)); return false; }
                var material = result.Value;
                return await EditAsync(owner, kind, material.Name, material.Status, new(material.Name, material.ReceivedDate,
                    material.ExpirationDate, null, material.StorageTemperature), [], archive, true, async (metadata, reason) =>
                {
                    var response = archive
                        ? await materials.ArchiveAsync(id, new(reason, material.Version), CancellationToken.None)
                        : await materials.UpdateAsync(id, new(metadata.Name, material.CasNumber, material.CatalogNumber, material.MethodId,
                            material.PurityPercent, material.Lot, material.Brand, metadata.PreparationDate, metadata.ExpirationDate,
                            material.PresentationQuantity, material.UnitId, material.PackageCount, metadata.StorageTemperature ?? string.Empty,
                            material.LocationId, material.Version, material.Presentation, material.Commercial, material.Manufacturer,
                            material.CertifyingBody, material.AccreditationNumber), CancellationToken.None);
                    return response.IsSuccess ? null : ReferenceMaterialErrors.PreparationMessage(response.Error);
                });
            }
            else
            {
                var result = await api.GetAsync(kind, id, CancellationToken.None);
                if (!result.IsSuccess || result.Value is null) { await ErrorAsync(owner, ReferenceMaterialErrors.PreparationMessage(result.Error)); return false; }
                var detail = result.Value;
                return await EditAsync(owner, kind, detail.Code, detail.Status, detail.Metadata, detail.History, archive, false, async (metadata, reason) =>
                {
                    var response = archive
                        ? await api.ArchiveAsync(kind, id, new(reason, detail.Version), CancellationToken.None)
                        : await api.UpdateAsync(kind, id, new(metadata, reason, detail.Version), CancellationToken.None);
                    return response.IsSuccess ? null : ReferenceMaterialErrors.PreparationMessage(response.Error);
                });
            }
        }
        catch (HttpRequestException) { await ErrorAsync(owner, "No se pudo conectar con LIMS. Actualice la lista antes de reintentar."); return false; }
        catch (OperationCanceledException) { await ErrorAsync(owner, "No se confirmó la operación. Actualice la lista antes de reintentar."); return false; }
    }

    private static async Task<bool> EditAsync(FrameworkElement owner, string kind, string code, string status, PreparationMetadata current,
        IReadOnlyList<PreparationChange> history, bool archive, bool commercial, Func<PreparationMetadata, string, Task<string?>> save)
    {
        if (status is "Archived" or "Replaced" or "Blocked") { await ErrorAsync(owner, "Este registro no admite cambios porque está archivado, bloqueado o reemplazado."); return false; }
        var body = new StackPanel { Spacing = 10, Width = 510, MaxWidth = Math.Max(260, owner.XamlRoot.Size.Width - 130) };
        body.Children.Add(new TextBlock { Text = code, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = archive
            ? "El registro quedará archivado y no podrá seleccionarse para nuevas preparaciones. Se conservan el historial, los consumos y las preparaciones derivadas."
            : "Edite los datos generales. Los orígenes, concentraciones, alícuotas y consumos registrados se conservan en la ficha de preparación.", TextWrapping = TextWrapping.Wrap });
        TextBox Field(string label, string value, int max) => new() { Header = label, Text = value, MaxLength = max, Style = (Style)Application.Current.Resources["LimsCompactTextBoxStyle"] };
        var name = Field("Nombre", current.Name, 200);
        var date = new LimsDatePicker { Date = At(current.PreparationDate) };
        var expiration = new LimsDatePicker { Date = At(current.ExpirationDate) };
        var temperature = Field("Temperatura de almacenamiento", current.StorageTemperature ?? string.Empty, 200);
        var notes = Field("Observaciones", current.Notes ?? string.Empty, 2000); notes.AcceptsReturn = true; notes.TextWrapping = TextWrapping.Wrap;
        if (!archive)
        {
            body.Children.Add(name);
            body.Children.Add(new TextBlock { Text = commercial ? "Fecha de recepción" : "Fecha de preparación" }); body.Children.Add(date);
            body.Children.Add(new TextBlock { Text = "Fecha de vencimiento" }); body.Children.Add(expiration);
            body.Children.Add(temperature); if (!commercial) body.Children.Add(notes);
        }
        var reason = Field(archive ? "Motivo del borrado" : "Motivo del cambio", string.Empty, 500);
        var requiresReason = archive || !commercial;
        if (requiresReason) body.Children.Add(reason);
        if (history.Count > 0)
        {
            var changes = new StackPanel { Spacing = 10 };
            foreach (var change in history)
                changes.Children.Add(new TextBlock { Text = $"{(change.Action == "Archived" ? "Archivado" : "Editado")} · {change.Actor} · {ReferenceMaterialPresentation.LocalTimestamp(change.At)}\n{change.Reason}\nAntes: {change.Before.Name} · {ReferenceMaterialPresentation.Date(change.Before.PreparationDate)} / {ReferenceMaterialPresentation.Date(change.Before.ExpirationDate)}\nDespués: {change.After.Name} · {ReferenceMaterialPresentation.Date(change.After.PreparationDate)} / {ReferenceMaterialPresentation.Date(change.After.ExpirationDate)}", TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            body.Children.Add(new Expander { Header = "Historial de cambios", Content = changes, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        }
        var error = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Error };
        body.Children.Add(error);
        var scroll = new ScrollViewer { Content = body, MaxHeight = Math.Max(200, owner.XamlRoot.Size.Height - 230), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        date.PopupBoundary = scroll; expiration.PopupBoundary = scroll;
        scroll.ViewChanged += (_, _) => LimsPopupField.CloseForRootAfterLayout(owner);
        var dialog = new ContentDialog { XamlRoot = owner.XamlRoot, RequestedTheme = owner.ActualTheme,
            Title = (archive ? "Borrar " : "Editar ") + kind, Content = scroll,
            PrimaryButtonText = archive ? "Borrar (archivar)" : "Guardar cambios", CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.None, Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
            PrimaryButtonStyle = (Style)Application.Current.Resources[archive ? "LimsDangerButtonStyle" : "LimsPrimaryButtonStyle"] };
        var saving = false; var saved = false;
        dialog.Closing += (_, args) => { args.Cancel = saving; if (!saving) LimsPopupField.CloseForRoot(owner.XamlRoot); };
        dialog.PrimaryButtonClick += async (sender, args) =>
        {
            args.Cancel = true; error.IsOpen = false;
            if ((requiresReason && string.IsNullOrWhiteSpace(reason.Text)) || (!archive && (string.IsNullOrWhiteSpace(name.Text) || date.Date is null || expiration.Date is null)))
            { error.Message = "Complete nombre, fechas y motivo antes de continuar."; error.IsOpen = true; return; }
            var deferral = args.GetDeferral(); saving = true; sender.IsPrimaryButtonEnabled = false; scroll.IsEnabled = false;
            try
            {
                var message = await save(archive ? current : new(name.Text.Trim(), DateOnly.FromDateTime(date.Date!.Value.Date),
                    DateOnly.FromDateTime(expiration.Date!.Value.Date), notes.Text, temperature.Text), reason.Text.Trim());
                saved = message is null; args.Cancel = !saved;
                if (message is not null) { error.Message = message; error.IsOpen = true; }
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
            { error.Message = "No se confirmó la operación. Cierre y actualice la lista antes de reintentar."; error.IsOpen = true; }
            finally { saving = false; sender.IsPrimaryButtonEnabled = true; scroll.IsEnabled = true; deferral.Complete(); }
        };
        LimsPopupField.CloseForRoot(owner.XamlRoot); await dialog.ShowAsync(); return saved;
    }
    private static DateTimeOffset At(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(-6));
    private static Task<ContentDialogResult> ErrorAsync(FrameworkElement owner, string message) => new ContentDialog
    { XamlRoot = owner.XamlRoot, RequestedTheme = owner.ActualTheme, Title = "No se pudo completar la operación", Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, CloseButtonText = "Cerrar" }.ShowAsync().AsTask();
}
