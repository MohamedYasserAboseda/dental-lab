using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>Guards the step-4 polish pass: themed CheckBox and tooltips on glyph-only row buttons.</summary>
public sealed class UiPolishTests
{
    private static string RepoFile(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "DentalLab.slnx"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir! }.Concat(parts).ToArray()));
    }

    [Fact]
    public void CheckBoxHasAnImplicitThemedStyle()
    {
        var styles = RepoFile("src", "DentalLab.Desktop", "Themes", "Styles.xaml");
        Assert.Contains("<Style TargetType=\"CheckBox\">", styles);
        Assert.Contains("x:Name=\"Mark\"", styles);
    }

    [Fact]
    public void ViewTooltipKeyExistsInBothLanguages()
    {
        Assert.Contains("name=\"Common_View\"", RepoFile("src", "DentalLab.Shared", "Resources", "Strings.resx"));
        Assert.Contains("name=\"Common_View\"", RepoFile("src", "DentalLab.Shared", "Resources", "Strings.ar.resx"));
    }

    [Theory]
    [InlineData("CasesView.xaml")]
    [InlineData("DoctorsView.xaml")]
    [InlineData("InvoicesView.xaml")]
    [InlineData("ExpensesView.xaml")]
    [InlineData("SuppliersView.xaml")]
    [InlineData("PatientsView.xaml")]
    [InlineData("WorkflowView.xaml")]
    public void GlyphOnlyRowButtonsHaveTooltips(string view)
    {
        var xaml = RepoFile("src", "DentalLab.Desktop", "Views", view);
        var buttons = System.Text.RegularExpressions.Regex.Matches(xaml, "<Button [^>]*>");
        var glyphOnly = buttons.Where(b => b.Value.Contains("&#x") && !b.Value.Contains("PrevGlyph") && !b.Value.Contains("NextGlyph"));
        Assert.NotEmpty(glyphOnly);
        foreach (var b in glyphOnly)
            Assert.Contains("ToolTip=", b.Value);
    }
}
