using System.Text.RegularExpressions;
using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>
/// Guard for the WPF page mapping. MainViewModel resolves a page view model per navigation
/// item and MainWindow shows it in a ContentControl; the view is chosen by the
/// DataTemplate whose DataType is that view model type. A page view model without a
/// template renders as its own type name ("DentalLab.Desktop.ViewModels.SomethingViewModel")
/// instead of a screen, which is exactly what happened to inventory, suppliers and expenses.
/// The Desktop project is WPF and only builds on Windows, so this test reads its sources
/// rather than referencing the assembly.
/// </summary>
public sealed class DesktopPageTemplateTests
{
    [Fact]
    public void EveryPageViewModelHasADataTemplatePointingAtAnExistingView()
    {
        var root = FindRepoRoot();
        var desktop = Path.Combine(root, "src", "DentalLab.Desktop");
        var mainViewModel = File.ReadAllText(Path.Combine(desktop, "ViewModels", "MainViewModel.cs"));
        var mainWindow = File.ReadAllText(Path.Combine(desktop, "MainWindow.xaml"));

        // Every view model MainViewModel resolves for a page.
        var pageViewModels = Regex.Matches(mainViewModel, @"GetRequiredService<(\w+ViewModel)>\(\)")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(pageViewModels);

        // Every page mapped by a DataTemplate in MainWindow.xaml.
        var templates = Regex.Matches(mainWindow, @"<DataTemplate\s+DataType=""\{x:Type\s+vm:(\w+)\}"">\s*<views:(\w+)")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);

        var missing = pageViewModels.Where(vm => !templates.ContainsKey(vm)).ToList();
        Assert.True(
            missing.Count == 0,
            "MainWindow.xaml has no DataTemplate for: " + string.Join(", ", missing) +
            ". Add <DataTemplate DataType=\"{x:Type vm:XViewModel}\"><views:XView /></DataTemplate> inside <Window.Resources>.");

        foreach (var (viewModel, view) in templates)
        {
            var viewFile = Path.Combine(desktop, "Views", view + ".xaml");
            Assert.True(File.Exists(viewFile), $"MainWindow.xaml maps {viewModel} to {view}, but {view}.xaml does not exist.");
        }
    }

    private static string FindRepoRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "DentalLab.slnx"))) return dir.FullName;
                dir = dir.Parent;
            }
        }

        throw new InvalidOperationException(
            $"Could not find DentalLab.slnx above {AppContext.BaseDirectory} or {Directory.GetCurrentDirectory()}.");
    }
}
