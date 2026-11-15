using System.Text.RegularExpressions;
using System.Xml;
using Xunit;

namespace PaperClippy.Core.Tests.Project;

/// <summary>
/// Cheap, OS-independent guards for the WPF project's markup. They exist because XAML mistakes (like "--" inside a
/// comment, or a Click handler that was renamed in only one file) otherwise surface only when the app is built or run.
/// </summary>
public class XamlSanityTests
{
    private static readonly string[] EventAttributes =
    [
        "Click", "MouseLeftButtonDown", "MouseLeftButtonUp", "MouseRightButtonUp", "MouseMove", "MouseLeave", "MouseEnter",
        "LostFocus", "GotFocus", "Loaded", "Closing", "Closed", "SelectionChanged", "TextChanged", "KeyDown", "PreviewKeyDown",
        "MouseDoubleClick", "Checked", "Unchecked", "ValueChanged", "SizeChanged", "Drop", "DragOver", "PreviewMouseLeftButtonDown",
        "PreviewMouseMove", "Executed", "CanExecute", "Handler",
    ];

    private static string? FindRepoRoot()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("PAPERCLIPPY_REPO_ROOT");
        if (!string.IsNullOrEmpty(fromEnvironment) && File.Exists(Path.Combine(fromEnvironment, "PaperClippy.sln")))
            return fromEnvironment;

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "PaperClippy.sln")))
                    return dir.FullName;
            }
        }

        return null;
    }

    private static List<string> XamlFiles()
    {
        var root = FindRepoRoot();
        Assert.NotNull(root);
        var app = Path.Combine(root!, "src", "PaperClippy.App");
        return Directory.GetFiles(app, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();
    }

    [Fact]
    public void EveryXamlAndProjectFile_IsWellFormedXml()
    {
        var root = FindRepoRoot()!;
        Assert.NotNull(root);

        var files = XamlFiles()
            .Concat(Directory.GetFiles(root, "*.csproj", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(root, "*.manifest", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToList();
        Assert.True(files.Count >= 8, $"expected to find the project's XAML, found {files.Count} files");

        foreach (var file in files)
        {
            try
            {
                new XmlDocument().Load(file);
            }
            catch (XmlException ex)
            {
                Assert.True(false, $"{Path.GetRelativePath(root, file)} is not well-formed XML: {ex.Message}");
            }
        }
    }

    [Fact]
    public void EveryXamlFile_HasUniqueNames_AndItsHandlersExistInCode()
    {
        foreach (var xaml in XamlFiles())
        {
            var text = File.ReadAllText(xaml);
            var label = Path.GetFileName(xaml);

            var names = Regex.Matches(text, "x:Name=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToList();
            var duplicate = names.GroupBy(n => n).FirstOrDefault(g => g.Count() > 1);
            Assert.True(duplicate is null, $"{label}: x:Name '{duplicate?.Key}' is used more than once");

            var codeFile = xaml + ".cs";
            var handlers = EventAttributes
                .SelectMany(attr => Regex.Matches(text, $"\\b{attr}=\"(\\w+)\"").Select(m => m.Groups[1].Value))
                .Distinct()
                .ToList();

            if (handlers.Count == 0)
                continue;

            Assert.True(File.Exists(codeFile), $"{label}: names handlers but has no code-behind file");
            var code = File.ReadAllText(codeFile);
            foreach (var handler in handlers)
                Assert.True(Regex.IsMatch(code, $"\\bvoid\\s+{handler}\\s*\\("), $"{label}: handler '{handler}' is not defined in {Path.GetFileName(codeFile)}");
        }
    }

    [Fact]
    public void EveryResourceKeyReferencedInXaml_IsDefinedSomewhere()
    {
        var files = XamlFiles();
        var keys = files.SelectMany(f => Regex.Matches(File.ReadAllText(f), "x:Key=\"([\\w.]+)\"").Select(m => m.Groups[1].Value)).ToHashSet();

        foreach (var file in files)
            foreach (Match match in Regex.Matches(File.ReadAllText(file), "\\{(?:Static|Dynamic)Resource ([\\w.]+)\\}"))
                Assert.True(keys.Contains(match.Groups[1].Value), $"{Path.GetFileName(file)}: resource '{match.Groups[1].Value}' is not defined in any XAML file");
    }

    [Fact]
    public void EveryXClass_HasAMatchingPartialClassInCode()
    {
        foreach (var xaml in XamlFiles())
        {
            var match = Regex.Match(File.ReadAllText(xaml), "x:Class=\"([\\w.]+)\"");
            if (!match.Success)
                continue;

            var simple = match.Groups[1].Value.Split('.').Last();
            var codeFile = xaml + ".cs";
            Assert.True(File.Exists(codeFile), $"{Path.GetFileName(xaml)}: missing code-behind");
            Assert.True(Regex.IsMatch(File.ReadAllText(codeFile), $"partial\\s+class\\s+{simple}\\b"), $"{Path.GetFileName(xaml)}: no 'partial class {simple}' in code-behind");
        }
    }
}
