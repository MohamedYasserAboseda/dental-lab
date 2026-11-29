using DentalLab.Application;
using DentalLab.Application.Abstractions;
using DentalLab.Application.Documents;
using DentalLab.Infrastructure.Documents;
using Xunit;

namespace DentalLab.Application.Tests;

[Collection("LabSettingsSavedEvent")]
public sealed class LabNameBrandingTests
{
    private sealed class MemorySettings : ISettingsService
    {
        private readonly Dictionary<string, string> _d = [];
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(_d.TryGetValue(key, out var v) ? v : null);
        public Task SetAsync(string key, string value, CancellationToken ct = default) { _d[key] = value; return Task.CompletedTask; }
    }

    [Theory]
    [InlineData("kayan lab", "fallback", "kayan lab")]
    [InlineData("  kayan lab  ", "fallback", "kayan lab")]
    [InlineData("", "fallback", "fallback")]
    [InlineData("   ", "fallback", "fallback")]
    [InlineData(null, "fallback", "fallback")]
    public void ResolveUsesSavedNameOrFallback(string? saved, string fallback, string expected)
        => Assert.Equal(expected, LabBranding.Resolve(saved, fallback));

    [Fact]
    public async Task SavingLabSettingsRaisesSavedEvent()
    {
        var count = 0;
        void Handler() => count++;
        LabSettingsService.Saved += Handler;
        try
        {
            var svc = new LabSettingsService(new MemorySettings(), Path.Combine(Path.GetTempPath(), "lab-brand-" + Guid.NewGuid()));
            await svc.SaveAsync(new LabSettings(new LabProfile("kayan lab", "", "", "", null, "EGP"), PrintFormat.A4, DocLanguageMode.FollowApp));
            Assert.Equal(1, count);
        }
        finally { LabSettingsService.Saved -= Handler; }
    }

    [Fact]
    public void SidebarAndWindowTitleAreBoundToTheSavedLabName()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "DentalLab.slnx"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var xaml = File.ReadAllText(Path.Combine(dir!, "src", "DentalLab.Desktop", "MainWindow.xaml"));
        Assert.Contains("Title=\"{Binding WindowTitle}\"", xaml);
        Assert.Contains("Text=\"{Binding LabDisplayName}\"", xaml);
        var vm = File.ReadAllText(Path.Combine(dir!, "src", "DentalLab.Desktop", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("public string LabDisplayName", vm);
        Assert.Contains("public string WindowTitle", vm);
    }
}
