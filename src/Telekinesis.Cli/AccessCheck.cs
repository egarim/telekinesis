using Telekinesis.Abstractions;

namespace Telekinesis.Cli;

/// <summary>
/// What keeps a person with a screen reader, a person using voice, and an agent out of a window, read from the
/// tree they all get. Rules only, no model: the same screen always gives the same answer, so a build can rely on it.
/// </summary>
internal static class AccessCheck
{
    /// <param name="Rule">no-name | picture-no-name | card-not-a-control | same-name</param>
    /// <param name="Near">Words on screen next to it: how to find it, and often what it should be called.</param>
    internal sealed record Finding(string Rule, string Severity, string What, string? Near, string Fix, int Count, Bounds? Bounds, string? AutomationId);

    internal sealed record Report(string? Window, int Controls, int Named, int Errors, int Warnings, IReadOnlyList<Finding> Findings);

    internal static Report Describe(AccessibleElement root)
    {
        var findings = new List<Finding>();
        var controls = new List<AccessibleElement>();
        var window = default(string);

        // True when a group of cards was reported here or further down, so that the page around it is not reported too.
        bool Walk(AccessibleElement e, IReadOnlyList<AccessibleElement> above, bool insideControl)
        {
            if (e.Role == AccessibleRole.Window) window ??= e.Name;
            if (Hidden(e)) return false;
            var control = IsControl(e);
            if (control)
            {
                controls.Add(e);
                if (Nameless(e))
                    findings.Add(new("no-name", "error", Kind(e), Near(e, above),
                        "Give it an accessible name that says what it does (XAML: AutomationProperties.Name).", 1, e.Bounds, e.AutomationId));
            }
            else if (e.Role == AccessibleRole.Image && !insideControl && Nameless(e) && e.Bounds is { Width: >= 24, Height: >= 24 })
                findings.Add(new("picture-no-name", "warning", "picture", Near(e, above),
                    "Name what it shows, or take it out of the tree if it is only decoration (XAML: AutomationProperties.Name, or AccessibilityView=\"Raw\").", 1, e.Bounds, e.AutomationId));

            var path = above.Append(e).ToList();
            var below = false;
            foreach (var child in e.Children ?? []) below |= Walk(child, path, insideControl || control);
            if (below || control || insideControl) return below;

            var cards = (e.Children ?? []).Where(c => !Hidden(c) && IsCard(c)).ToList();
            if (cards.Count < 3) return false;
            findings.Add(new("card-not-a-control", "warning", "cards", string.Join(", ", cards.Take(3).Select(c => Words(c).First())),
                "If a tap on one does something, only a pointer can do it: make each card a button or a list item with a name.", cards.Count, e.Bounds, e.AutomationId));
            return true;
        }

        Walk(root, [], insideControl: false);

        foreach (var same in controls.Where(c => !Nameless(c)).GroupBy(c => (c.Role, Name: c.Name!.Trim())).Where(g => g.Count() > 1))
            findings.Add(new("same-name", "warning", $"{Kind(same.First())} \"{same.Key.Name}\"", null,
                "Several have this name, so asking for it by name is a guess: say which one (\"View all recipes\").", same.Count(), same.First().Bounds, null));

        var ordered = findings.OrderBy(f => f.Severity == "error" ? 0 : 1).ToList();
        return new(window ?? root.Name, controls.Count, controls.Count(c => !Nameless(c)),
            ordered.Count(f => f.Severity == "error"), ordered.Count(f => f.Severity == "warning"), ordered);
    }

    internal static string Text(Report r)
    {
        var lines = new List<string> { $"{r.Window}: {r.Named} of {r.Controls} controls have a name. {r.Errors} errors, {r.Warnings} warnings." };
        lines.AddRange(r.Findings.Select(f =>
            $"  {f.Severity,-7} {f.Rule,-18} {(f.Count > 1 ? f.Count + " x " : "")}{f.What}{(f.Near is null ? "" : $" near \"{f.Near}\"")}"));
        if (r.Findings.Count > 0) lines.Add("");
        lines.AddRange(r.Findings.DistinctBy(f => f.Rule).Select(f => $"  {f.Rule}: {f.Fix}"));
        return string.Join(Environment.NewLine, lines);
    }

    // The application root has no visibility of its own; a scroll bar's parts are the toolkit's business.
    private static bool Hidden(AccessibleElement e) => e.Role == AccessibleRole.ScrollBar || e.Role != AccessibleRole.Application &&
        ((e.States & ElementState.Visible) == 0 || (e.States & ElementState.Offscreen) != 0);

    private static bool IsControl(AccessibleElement e) => BrowserPages.IsInteractive(e.Role) || e.Role == AccessibleRole.TreeItem;

    private static bool Nameless(AccessibleElement e) => string.IsNullOrWhiteSpace(e.Name);

    private static string Kind(AccessibleElement e) => e.NativeRole.Length > 0 ? e.NativeRole : e.Role.ToString();

    private static bool IsCard(AccessibleElement e) => !IsControl(e) && Pictures(e) is 1 or 2 && Words(e).Any();

    private static int Pictures(AccessibleElement e) =>
        (e.Role == AccessibleRole.Image && !Hidden(e) ? 1 : 0) + (e.Children ?? []).Where(c => !IsControl(c)).Sum(Pictures);

    private static IEnumerable<string> Words(AccessibleElement e)
    {
        if (Hidden(e)) yield break;
        if (e.Role is AccessibleRole.Label or AccessibleRole.Text && (string.IsNullOrWhiteSpace(e.Name) ? e.Text : e.Name) is { } said && !string.IsNullOrWhiteSpace(said))
            yield return said.Trim();
        foreach (var child in e.Children ?? [])
            foreach (var word in Words(child)) yield return word;
    }

    /// <summary>The first words in the smallest container that has any; none when that is already most of the page.</summary>
    private static string? Near(AccessibleElement e, IReadOnlyList<AccessibleElement> above)
    {
        foreach (var container in above.Reverse().Prepend(e))
            if (Words(container).Take(9).ToList() is { Count: > 0 } words) return words.Count > 8 ? null : words[0];
        return null;
    }
}
