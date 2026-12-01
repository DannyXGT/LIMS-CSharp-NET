using System.Globalization;
using Lims.Contracts.ChemicalSupplies;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lims.Desktop.Views;

internal static class ChemicalSupplyPresentation
{
    public static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "America/Guatemala").DateTime);
    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
    public static TextBlock Text(string value, double size = 13, bool muted = false) => new()
    {
        Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap,
        Foreground = Brush(muted ? "LimsTextSecondaryBrush" : "LimsTextPrimaryBrush"),
    };
    public static Border Surface(UIElement child, double padding = 16) => new()
    {
        Child = child, Padding = new Thickness(padding), Background = Brush("LimsSurfaceBrush"), BorderBrush = Brush("LimsBorderBrush"),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
    };
    public static string Tone(string status) => status switch
    { ChemicalSupplyStatuses.Available => "Success", ChemicalSupplyStatuses.Expired => "Danger", ChemicalSupplyStatuses.Quarantine => "Warning", ChemicalSupplyStatuses.Depleted => "Warning", _ => "Neutral" };
    public static string ToneBrush(string tone) => tone switch
    { "Success" => "LimsSuccessBrush", "Danger" => "LimsDangerBrush", "Warning" => "LimsWarningBrush", _ => "LimsTextSecondaryBrush" };
    public static DateOnly? EffectiveExpiry(ChemicalSupplyData data) => data.ManufacturerExpiryDate is not { } manufacturer
        ? data.AfterOpeningExpiryDate : data.AfterOpeningExpiryDate is { } opened && opened < manufacturer ? opened : manufacturer;
    public static string Date(DateOnly? date) => date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "Sin fecha registrada";
    public static string Quantity(decimal value, string unit) => value.ToString("0.######", CultureInfo.CurrentCulture) + " " + unit;
    public static LimsIcon Icon(LimsIconKind kind, string brush = "LimsTextSecondaryBrush", double size = 20) => new() { Icon = kind, Size = size, Foreground = Brush(brush) };
}

public sealed record ChemicalSupplyTableRow(ChemicalSupply Supply, DateOnly AssessmentDate)
{
    public ChemicalSupplyData Data => Supply.Data;
    public string EffectiveStatus => Supply.IsDeleted ? "Eliminado" : Supply.ReplacedById is not null ? "Reemplazado" : Supply.EffectiveStatus;
    public string StatusTone => Supply.IsDeleted || Supply.ReplacedById is not null ? "Neutral" : ChemicalSupplyPresentation.Tone(Supply.EffectiveStatus);
    public string Identity => $"{Data.Manufacturer} · CAS {Data.CasNumber ?? "sin registrar"}";
    public string Quantity => ChemicalSupplyPresentation.Quantity(Data.AvailableQuantity, Data.Unit);
    public string Received => "de " + ChemicalSupplyPresentation.Quantity(Data.ReceivedQuantity, Data.Unit);
    public double Percentage => Data.ReceivedQuantity <= 0 ? 0 : (double)Math.Clamp(Data.AvailableQuantity / Data.ReceivedQuantity * 100, 0, 100);
    public string PercentLabel => Percentage.ToString("0.#", CultureInfo.CurrentCulture) + " % disponible";
    public string Expiry => ChemicalSupplyPresentation.Date(ChemicalSupplyPresentation.EffectiveExpiry(Data));
    public string ExpiryOrigin => ChemicalSupplyPresentation.EffectiveExpiry(Data) is null ? "Sin información" : Data.AfterOpeningExpiryDate is { } opening && opening == ChemicalSupplyPresentation.EffectiveExpiry(Data) ? "Después de apertura" : "Fabricante";
    public string ExpiryDistance => ChemicalSupplyPresentation.EffectiveExpiry(Data) is not { } expiry ? "Sin vencimiento registrado" :
        expiry.DayNumber - AssessmentDate.DayNumber is var days && days < 0 ? $"Venció hace {-days} días" : days == 0 ? "Vence hoy" : $"Vence en {days} días";
    public Brush ExpiryBrush => ChemicalSupplyPresentation.Brush(ChemicalSupplyPresentation.EffectiveExpiry(Data) is { } expiry && expiry < AssessmentDate ? "LimsDangerBrush" :
        ChemicalSupplyPresentation.EffectiveExpiry(Data) is { } soon && soon <= AssessmentDate.AddDays(30) ? "LimsWarningBrush" : "LimsTextSecondaryBrush");
    public string Lifecycle => Supply.IsDeleted ? "Eliminado" : Supply.ReplacedById is not null ? "Reemplazado" : Data.PurityGrade ?? "Grado sin registrar";
    public override string ToString() => $"{Data.ReagentName}, lote {Data.LotNumber}, {EffectiveStatus}, {Quantity}, {Expiry}";
}
