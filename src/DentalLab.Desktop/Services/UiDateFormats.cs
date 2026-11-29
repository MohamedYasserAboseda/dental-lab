using System.Globalization;

namespace DentalLab.Desktop.Services;

/// <summary>
/// The date format the user picked in Settings (Numbering and dates). Numeric-only patterns rendered
/// with the invariant culture, so digits stay ASCII exactly like the previous hard-coded "yyyy-MM-dd".
/// Lists already on screen keep their text until they reload; new formatting uses the new format.
/// </summary>
public static class UiDateFormats
{
    public const string Default = "yyyy-MM-dd";

    private static readonly string[] Patterns = [Default, "dd/MM/yyyy", "dd-MM-yyyy", "dd.MM.yyyy"];

    /// <summary>(pattern, example) pairs for the settings dropdown.</summary>
    public static IReadOnlyList<(string Id, string Label)> Options { get; } = BuildOptions();

    public static string Date { get; private set; } = Default;
    public static string DateTimeFormat { get; private set; } = Default + " HH:mm";

    /// <summary>Applies a stored format; unknown or empty values fall back to the default.</summary>
    public static void Apply(string? format)
    {
        Date = IsSupported(format) ? format! : Default;
        DateTimeFormat = Date + " HH:mm";
    }

    public static bool IsSupported(string? format)
        => !string.IsNullOrWhiteSpace(format) && Patterns.Contains(format);

    public static string Fmt(DateTime value) => value.ToString(Date, CultureInfo.InvariantCulture);

    public static string FmtDateTime(DateTime value) => value.ToString(DateTimeFormat, CultureInfo.InvariantCulture);

    private static IReadOnlyList<(string, string)> BuildOptions()
    {
        var sample = new DateTime(2026, 11, 5);
        return Patterns.Select(p => (p, sample.ToString(p, CultureInfo.InvariantCulture))).ToList();
    }
}
