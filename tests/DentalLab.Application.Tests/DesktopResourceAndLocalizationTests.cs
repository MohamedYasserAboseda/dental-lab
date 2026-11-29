using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>
/// Guards the two things a WPF screen can get wrong without the compiler noticing, because the Desktop
/// project only builds on Windows: a resource key that does not exist (a crash or an unstyled control at
/// runtime) and a localization key that is missing from one of the two .resx files (the UI shows "[Key]").
/// Every XAML file must also be well-formed XML, which catches a broken tag before the app is run.
/// </summary>
public sealed class DesktopResourceAndLocalizationTests
{
    /// <summary>Keys the WPF framework itself provides, which are never declared in this project.</summary>
    private static readonly HashSet<string> FrameworkKeys = new(StringComparer.Ordinal)
    {
        "SystemColors.ControlBrushKey"
    };

    [Fact]
    public void EveryXamlFileIsWellFormed()
    {
        foreach (var file in XamlFiles())
        {
            var error = Record.Exception(() => XDocument.Load(file));
            Assert.True(error is null, $"{Rel(file)} is not well-formed XML: {error?.Message}");
        }
    }

    [Fact]
    public void EveryResourceKeyUsedInXamlIsDefined()
    {
        var defined = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in XamlFiles())
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"x:Key=""([^""]+)"""))
                defined.Add(m.Groups[1].Value);

        var problems = new List<string>();
        foreach (var file in XamlFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"\{(?:Static|Dynamic)Resource\s+([A-Za-z0-9_.]+)\s*\}"))
            {
                var key = m.Groups[1].Value;
                if (!defined.Contains(key) && !FrameworkKeys.Contains(key))
                    problems.Add($"{Rel(file)}: {key}");
            }
        }

        Assert.True(problems.Count == 0,
            "These resource keys are used in XAML but never defined in Themes/*.xaml or App.xaml:" +
            Environment.NewLine + string.Join(Environment.NewLine, problems.Distinct()));
    }

    [Fact]
    public void EveryLocalizationKeyUsedInXamlAndCodeExistsInBothLanguages()
    {
        var english = ResourceKeys("Strings.resx");
        var arabic = ResourceKeys("Strings.ar.resx");
        var desktop = Path.Combine(FindRepoRoot(), "src", "DentalLab.Desktop");

        var used = new List<(string Key, string Where)>();
        foreach (var file in XamlFiles())
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"Loc\[([A-Za-z0-9_]+)\]"))
                used.Add((m.Groups[1].Value, Rel(file)));

        foreach (var file in Directory.EnumerateFiles(desktop, "*.cs", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"Loc\[""([A-Za-z0-9_]+)""\]"))
                used.Add((m.Groups[1].Value, Rel(file)));

        Assert.NotEmpty(used);

        var problems = used
            .Where(u => !english.Contains(u.Key) || !arabic.Contains(u.Key))
            .Select(u => $"{u.Key} ({u.Where})")
            .Distinct()
            .ToList();

        Assert.True(problems.Count == 0,
            "These localization keys are used but missing from Strings.resx and/or Strings.ar.resx:" +
            Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void EveryDocumentTextKeyUsedInCodeExistsInBothLanguages()
    {
        var english = ResourceKeys("Strings.resx");
        var arabic = ResourceKeys("Strings.ar.resx");
        var documents = Path.Combine(FindRepoRoot(), "src", "DentalLab.Infrastructure", "Documents");

        var problems = new List<string>();
        foreach (var file in Directory.EnumerateFiles(documents, "*.cs", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\b[tT]\[""([A-Za-z0-9_]+)""\]"))
            {
                var key = m.Groups[1].Value;
                if (!english.Contains(key) || !arabic.Contains(key)) problems.Add($"{key} ({Rel(file)})");
            }

        Assert.True(problems.Count == 0,
            "These document text keys are used but missing from the .resx files:" + Environment.NewLine +
            string.Join(Environment.NewLine, problems.Distinct()));
    }

    [Fact]
    public void BothLanguagesDefineTheSameKeys()
    {
        var english = ResourceKeys("Strings.resx");
        var arabic = ResourceKeys("Strings.ar.resx");

        var onlyEnglish = english.Except(arabic).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var onlyArabic = arabic.Except(english).OrderBy(k => k, StringComparer.Ordinal).ToList();

        Assert.True(onlyEnglish.Count == 0, "Missing from Strings.ar.resx: " + string.Join(", ", onlyEnglish));
        Assert.True(onlyArabic.Count == 0, "Missing from Strings.resx: " + string.Join(", ", onlyArabic));
    }

    private static HashSet<string> ResourceKeys(string fileName)
    {
        var path = Path.Combine(FindRepoRoot(), "src", "DentalLab.Shared", "Resources", fileName);
        return XDocument.Load(path).Root!.Elements("data")
            .Select(d => d.Attribute("name")!.Value)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<string> XamlFiles()
        => Directory.EnumerateFiles(Path.Combine(FindRepoRoot(), "src", "DentalLab.Desktop"), "*.xaml", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.Ordinal);

    private static string Rel(string path) => Path.GetRelativePath(FindRepoRoot(), path);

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
