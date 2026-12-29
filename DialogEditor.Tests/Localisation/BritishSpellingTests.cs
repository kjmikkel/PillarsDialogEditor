using System.Text.RegularExpressions;
using DialogEditor.Tests.Helpers;

namespace DialogEditor.Tests.Localisation;

/// <summary>
/// The English text is British throughout; "Analyze" and "color" had slipped in between
/// "colour" and "localise". Only what a user reads counts: resource keys and code keep their
/// names. "Dialog" stays for the product, its files ("Dialog Project") and dialog windows, but
/// what characters say is "dialogue".
/// </summary>
public partial class BritishSpellingTests
{
    [GeneratedRegex(@"\b(?!(?:re)?siz|(?:cap|down|over)siz|seiz|priz)\w+(?:iz(?:e[ds]?|er|ing|ations?)|yz(?:e[ds]?|er|ing))\b", RegexOptions.IgnoreCase)]
    private static partial Regex IzeOrYze();

    [GeneratedRegex(@"\b(?:colors?|colored|coloring|gr[a]y|centers?|centered|behaviors?|favorites?|honor|neighbors?|catalogs?|canceled|canceling|labeled|labeling|modeled|traveled|fulfill|defense|artifacts?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex American();

    [GeneratedRegex(@"\bdialog (?:text|lines?|edits?)\b|\bshipped dialog\b|\b(?:CSV|JSON) dialog\b", RegexOptions.IgnoreCase)]
    private static partial Regex DialogForDialogue();

    // <color="red"> is one of the games' own text tags.
    private static string WithoutTags(string text) => Regex.Replace(text, "<[^>]*>", "");

    private static IEnumerable<string> AmericanIn(string text) =>
        new[] { IzeOrYze(), American(), DialogForDialogue() }
            .SelectMany(r => r.Matches(WithoutTags(text)).Select(m => m.Value));

    [Fact]
    public void NoStringUsesAnAmericanSpelling()
    {
        var offenders = UiMarkup.Strings()
            .SelectMany(s => AmericanIn(s.Text).Select(w => $"{s.Key}: \"{w}\"")).ToList();
        Assert.True(offenders.Count == 0, "Use the British spelling. Offenders:\n" + string.Join("\n", offenders));
    }

    [Theory]
    [InlineData("Analyze the color", 2)]
    [InlineData("Default localization format", 1)]
    [InlineData("Edit dialog text", 1)]
    [InlineData("Resize the text to a larger size", 0)]
    [InlineData("Open the import dialog; it uses <color=\"red\">", 0)]
    public void TheRuleKnowsTheDifference(string text, int expected) =>
        Assert.Equal(expected, AmericanIn(text).Count());
}
