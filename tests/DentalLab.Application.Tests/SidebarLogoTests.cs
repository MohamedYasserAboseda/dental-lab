using DentalLab.Application.Documents;
using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>Guards step 6: the sidebar logo follows the lab logo saved in Settings, with a built-in default.</summary>
public sealed class SidebarLogoTests
{
    private static string RepoFile(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "DentalLab.slnx"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir! }.Concat(parts).ToArray()));
    }

    [Theory]
    [InlineData("C:\\logos\\mine.png", "pack://application:,,,/Assets/sidebar-logo.png", "C:\\logos\\mine.png")]
    [InlineData("  C:\\logos\\mine.png  ", "fallback", "C:\\logos\\mine.png")]
    [InlineData("", "fallback", "fallback")]
    [InlineData("   ", "fallback", "fallback")]
    [InlineData(null, "fallback", "fallback")]
    public void ResolveLogoPath_UsesSavedLogoOrBuiltInDefault(string? saved, string fallback, string expected)
        => Assert.Equal(expected, LabBranding.ResolveLogoPath(saved, fallback));

    [Fact]
    public void BuiltInSidebarLogo_IsAPngShippedAsAResource()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "DentalLab.slnx"))) dir = Path.GetDirectoryName(dir);
        var bytes = File.ReadAllBytes(Path.Combine(dir!, "src", "DentalLab.Desktop", "Assets", "sidebar-logo.png"));
        Assert.True(bytes.Length > 1000);
        Assert.Equal(0x89, bytes[0]); Assert.Equal((byte)'P', bytes[1]); // PNG signature
        var csproj = RepoFile("src", "DentalLab.Desktop", "DentalLab.Desktop.csproj");
        Assert.Contains("sidebar-logo.png", csproj);
    }

    [Fact]
    public void Sidebar_BindsToTheViewModelLogo_AndViewModelFallsBackToTheBuiltIn()
    {
        var xaml = RepoFile("src", "DentalLab.Desktop", "MainWindow.xaml");
        Assert.Contains("Source=\"{Binding SidebarLogoSource}\"", xaml);
        var vm = RepoFile("src", "DentalLab.Desktop", "ViewModels", "MainViewModel.cs");
        Assert.Contains("SidebarLogoSource", vm);
        Assert.Contains("pack://application:,,,/Assets/sidebar-logo.png", vm);
        Assert.Contains("SettingKeys.LabLogoPath", vm);
    }

    [Fact]
    public void LogoHintKeyExistsInBothLanguages()
    {
        Assert.Contains("name=\"Lab_LogoHint\"", RepoFile("src", "DentalLab.Shared", "Resources", "Strings.resx"));
        Assert.Contains("name=\"Lab_LogoHint\"", RepoFile("src", "DentalLab.Shared", "Resources", "Strings.ar.resx"));
    }
}
