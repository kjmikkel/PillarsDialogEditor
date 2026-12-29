using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DialogEditor.Tests.Helpers;

/// <summary>
/// The app's markup and string files read as plain XML, for tests that check a rule over every
/// window at once (dialog button order, label casing, spelling).
/// </summary>
internal static partial class UiMarkup
{
    private static readonly string[] AppProjects =
        ["DialogEditor.Avalonia", "DialogEditor.Avalonia.Shared", "DialogEditor.PatchManager"];

    public static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DialogEditor.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    /// Every view and window of the two apps, as (file name, document). String files are left out.
    public static IEnumerable<(string File, XDocument Doc)> Views()
    {
        var root = SolutionRoot();
        return AppProjects
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, p), "*.axaml", SearchOption.AllDirectories))
            .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar)
                .Any(s => s is "bin" or "obj" or "Resources"))
            .Select(f => (Path.GetFileName(f), XDocument.Load(f)));
    }

    /// Every (key, text) pair. A key both apps define appears once per file, so neither copy is skipped.
    public static List<(string Key, string Text)> Strings()
    {
        var root = SolutionRoot();
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return new[]
            {
                Path.Combine(root, "DialogEditor.Avalonia", "Resources", "Strings.axaml"),
                Path.Combine(root, "DialogEditor.Avalonia.Shared", "Resources", "SharedStrings.axaml"),
                Path.Combine(root, "DialogEditor.PatchManager", "Resources", "Strings.axaml"),
            }
            .SelectMany(f => XDocument.Load(f).Root!.Elements()
                .Where(e => e.Name.LocalName == "String" && e.Attribute(x + "Key") is not null)
                .Select(e => (e.Attribute(x + "Key")!.Value, e.Value)))
            .ToList();
    }

    /// The key in <c>{DynamicResource Key}</c>, or null for a binding, a literal or a missing attribute.
    public static string? ResourceKey(XElement element, string attribute) =>
        DynamicResource().Match(element.Attribute(attribute)?.Value ?? "") is { Success: true } m
            ? m.Groups[1].Value
            : null;

    [GeneratedRegex(@"^\{DynamicResource (\w+)\}$")]
    private static partial Regex DynamicResource();
}
