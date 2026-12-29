using System.Xml.Linq;
using DialogEditor.Tests.Helpers;

namespace DialogEditor.Tests.Accessibility;

/// <summary>
/// One button order in every dialog: the action first, the way out last. Half the dialogs had it
/// the other way round, so the same spot meant "do it" in one and "don't" in the next. Order is
/// separate from the safe default: a dialog that deletes something still gives Enter and Esc to
/// its way-out button, wherever that button stands.
/// </summary>
public class DialogButtonOrderTests
{
    // Ways out that are not named "Cancel" and, being inline confirm rows, can't be IsCancel.
    private static readonly HashSet<string> OtherWaysOut =
        ["AutosaveRestore_Keep", "RecentMissing_Keep", "Button_CancelCleanUp"];

    private static bool IsWayOut(XElement button) =>
        button.Attribute("IsCancel")?.Value == "True"
        || UiMarkup.ResourceKey(button, "Content") is { } key
           && (key.EndsWith("_Cancel") || key.EndsWith("_CancelButton") || OtherWaysOut.Contains(key));

    [Fact]
    public void TheWayOutIsTheLastButtonOfItsRow()
    {
        var checkedRows = 0;
        var offenders = new List<string>();

        foreach (var (file, doc) in UiMarkup.Views())
            foreach (var row in doc.Descendants().Where(e =>
                         e.Name.LocalName == "StackPanel" && e.Attribute("Orientation")?.Value == "Horizontal"))
            {
                var buttons = row.Elements().Where(e => e.Name.LocalName == "Button").ToList();
                if (buttons.Count < 2 || !buttons.Any(IsWayOut)) continue;
                checkedRows++;
                if (!IsWayOut(buttons[^1]))
                    offenders.Add($"{file}: {string.Join(", ", buttons.Select(b => UiMarkup.ResourceKey(b, "Content")))}");
            }

        Assert.True(checkedRows >= 15, $"Only {checkedRows} button rows found: the scan no longer sees the dialogs.");
        Assert.True(offenders.Count == 0,
            "The way out must be the last button of its row. Offenders:\n" + string.Join("\n", offenders));
    }
}
