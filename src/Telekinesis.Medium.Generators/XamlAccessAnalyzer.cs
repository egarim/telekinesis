using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Telekinesis.Medium.Generators;

/// <summary>
/// Reads the XAML of a WinUI or Uno app while it builds and points at the line that will leave a screen reader,
/// a voice or an agent without a name to use. <c>telekinesis check</c> finds the same gaps in the running app;
/// this says where they come from. Deterministic, no model.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class XamlAccessAnalyzer : DiagnosticAnalyzer
{
    private const string Help = "https://github.com/egarim/telekinesis/blob/main/docs/MEDIUM.md";

    internal static readonly DiagnosticDescriptor NoName = new("ACCESS001", "Control without an accessible name",
        "{0} has no accessible name: nobody can ask for it by name{1}", "Accessibility", DiagnosticSeverity.Warning, true, helpLinkUri: Help);

    internal static readonly DiagnosticDescriptor PointerOnly = new("ACCESS002", "Only a pointer can press this",
        "{0} reacts to a tap but is not a control: no keyboard, screen reader or agent can press it: {1}", "Accessibility", DiagnosticSeverity.Warning, true, helpLinkUri: Help);

    internal static readonly DiagnosticDescriptor Picture = new("ACCESS003", "Picture without a name",
        "Image has no accessible name: say what it shows, or set AutomationProperties.AccessibilityView=\"Raw\" if it is decoration", "Accessibility", DiagnosticSeverity.Info, true, helpLinkUri: Help);

    private static readonly HashSet<string> Buttons = new(StringComparer.Ordinal)
        { "Button", "AppBarButton", "AppBarToggleButton", "ToggleButton", "RepeatButton", "HyperlinkButton", "DropDownButton", "SplitButton" };

    // Things that show and do not act. A control of the app's own may well be a button, so unknown types are left alone.
    private static readonly HashSet<string> Passive = new(StringComparer.Ordinal)
        { "Border", "Grid", "StackPanel", "RelativePanel", "Canvas", "AutoLayout", "Image", "TextBlock", "PathIcon", "FontIcon", "SymbolIcon", "Card", "CardContentControl", "ContentControl", "ContentPresenter", "Ellipse", "Rectangle" };

    private static readonly string[] Words = { "Content", "Label", "Header", "AutomationProperties.Name", "AutomationProperties.LabeledBy", "Uid" };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(NoName, PointerOnly, Picture);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterAdditionalFileAction(static c =>
        {
            if (c.AdditionalFile.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) && c.AdditionalFile.GetText(c.CancellationToken) is { } text)
                foreach (var found in Read(c.AdditionalFile.Path, text, key => c.Options.AdditionalFiles
                    .Where(f => f.Path != c.AdditionalFile.Path && f.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                    .Select(f => f.GetText(c.CancellationToken)?.ToString())
                    .Where(t => t?.Contains("\"" + key + "\"") == true)
                    .Select(t => Keyed(Parse(t!), key)).FirstOrDefault(t => t is not null))) c.ReportDiagnostic(found);
        });
    }

    internal static IEnumerable<Diagnostic> Read(string path, SourceText text, Func<string, XElement?> elsewhere)
    {
        if (Parse(text.ToString()) is not { } page) yield break;

        foreach (var e in page.Descendants())
        {
            var type = e.Name.LocalName;
            if (e.Ancestors().Any(a => a.Name.LocalName == "ControlTemplate") || Has(e, "AutomationProperties.AccessibilityView")) continue;

            if (Buttons.Contains(type))
            {
                if (!Named(e)) yield return At(NoName, e, path, text, type, Suggest(e));
            }
            else if (type == "Image")
            {
                if (!Has(e, "AutomationProperties.Name") && !Has(e, "Uid") && !e.Ancestors().Any(a => Buttons.Contains(a.Name.LocalName)))
                    yield return At(Picture, e, path, text);
            }

            if (Passive.Contains(type) && (Has(e, "Tapped") || Has(e, "PointerPressed") || Has(e, "Navigation.Request") || Has(e, "CommandExtensions.Command")))
                yield return At(PointerOnly, e, path, text, type, "put it in a Button with an accessible name");
            else if (type == "ItemsRepeater" && (Has(e, "Navigation.Request") || Has(e, "CommandExtensions.Command")) && Template(e, page, elsewhere) is { } card && !Buttons.Contains(card.Name.LocalName))
                yield return At(PointerOnly, e, path, text, "Each item of this ItemsRepeater", "make the root of its template a Button with an accessible name, and move the command or navigation to it");
        }
    }

    // XAML writes an attached property as local:Owner.Name, so the local name is enough to know it by.
    private static string? Get(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value
        ?? e.Elements().FirstOrDefault(c => c.Name.LocalName == e.Name.LocalName + "." + name)?.Value;

    private static bool Has(XElement e, string name) => !string.IsNullOrWhiteSpace(Get(e, name));

    private static bool Named(XElement e) => Words.Any(w => Has(e, w)) || e.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value))
        || e.Descendants().Any(d => d.Name.LocalName is "TextBlock" or "Run" && (Has(d, "Text") || Has(d, "Uid") || !string.IsNullOrWhiteSpace(d.Value)))
        || e.Descendants().Any(d => d.Name.LocalName == "String" && !string.IsNullOrWhiteSpace(d.Value));

    private static XDocument? Parse(string xaml)
    {
        try { return XDocument.Parse(xaml, LoadOptions.SetLineInfo); }
        catch (XmlException) { return null; } // the XAML compiler reports that better
    }

    private static XElement? Keyed(XDocument? page, string key) => page?.Descendants().FirstOrDefault(d =>
        d.Name.LocalName == "DataTemplate" && d.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == key));

    private static XElement? Template(XElement list, XDocument page, Func<string, XElement?> elsewhere)
    {
        var template = list.Elements().FirstOrDefault(c => c.Name.LocalName.EndsWith(".ItemTemplate", StringComparison.Ordinal))?.Elements().FirstOrDefault();
        if (template is null && Get(list, "ItemTemplate") is { } value && value.StartsWith("{StaticResource ", StringComparison.Ordinal))
        {
            var key = value.Substring(16).TrimEnd('}').Trim();
            template = Keyed(page, key) ?? elsewhere(key);
        }
        return template?.Elements().FirstOrDefault(c => c.Name.LocalName.IndexOf('.') < 0);
    }

    /// <summary>What it does is often written next to it already: the command, the page it opens, or its own x:Name.</summary>
    private static string Suggest(XElement e)
    {
        var word = Get(e, "Navigation.Request")?.TrimStart('!', '/', '.', '-') ?? Binding(Get(e, "Command")) ?? Get(e, "Name") ?? Get(e, "Click");
        if (word is null || word.Length == 0 || !word.All(c => char.IsLetterOrDigit(c) || c == '_')) return "";
        foreach (var end in new[] { "Command", "Button", "_Click", "Clicked" })
            if (word.Length > end.Length && word.EndsWith(end, StringComparison.Ordinal)) word = word.Substring(0, word.Length - end.Length);
        if (word.Length > 2 && word.StartsWith("On", StringComparison.Ordinal) && char.IsUpper(word[2])) word = word.Substring(2); // OnCart, an event handler
        var said = new StringBuilder();
        for (var i = 0; i < word.Length; i++)
        {
            if (i > 0 && char.IsUpper(word[i]) && !char.IsUpper(word[i - 1])) said.Append(' ').Append(char.ToLowerInvariant(word[i]));
            else said.Append(word[i]);
        }
        var repeated = e.Ancestors().Any(a => a.Name.LocalName == "DataTemplate") ? " (with the name of its item, if it is repeated)" : "";
        return $"; it looks like \"{said}\"{repeated}";
    }

    private static string? Binding(string? value)
    {
        if (value is null || value.Length < 3 || value[0] != '{') return null;
        var body = value.Trim('{', '}', ' ');
        var path = body.IndexOf("Path=", StringComparison.Ordinal);
        body = path >= 0 ? body.Substring(path + 5) : body.Substring(Math.Max(0, body.IndexOf(' ') + 1));
        return body.Split(',', '}')[0].Trim().Split('.').Last();
    }

    private static Diagnostic At(DiagnosticDescriptor rule, XElement e, string path, SourceText text, params object[] args)
    {
        var info = (IXmlLineInfo)e;
        var start = new LinePosition(Math.Max(0, info.LineNumber - 1), Math.Max(0, info.LinePosition - 1));
        var at = Math.Min(text.Lines[Math.Min(start.Line, text.Lines.Count - 1)].Start + start.Character, text.Length);
        return Diagnostic.Create(rule, Location.Create(path, new TextSpan(at, 0), new LinePositionSpan(start, start)), args);
    }
}
