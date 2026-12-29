using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Telekinesis.Abstractions;

namespace Telekinesis.Android;

/// <summary>
/// An Android device or emulator, through <c>adb</c>: the tree is what <c>uiautomator dump</c> reports (the same tree
/// TalkBack reads), and every action is input injection (<c>adb shell input</c>). Runs on any host that has adb; it is
/// chosen with <c>TELEKINESIS_ANDROID</c> (<c>1</c> for the only attached device, or a device serial).
/// </summary>
/// <remarks>
/// Limits, all of them uiautomator's: only the app in front is listed; an element's id is its path in the dump, so it
/// goes stale when the screen changes (re-query); there are no events; <c>input text</c> types ASCII only.
/// </remarks>
public sealed class AdbBackend(string? serial = null) : IAccessibilityBackend, IPointerInjectionBackend
{
    public string Name => "uiautomator over adb (Android)";

    private async Task<(int Code, string Out, string Error)> Adb(CancellationToken ct, params string[] arguments)
    {
        var start = new ProcessStartInfo("adb") { RedirectStandardOutput = true, RedirectStandardError = true };
        if (serial is not null) { start.ArgumentList.Add("-s"); start.ArgumentList.Add(serial); }
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("adb did not start.");
        var (output, error) = (process.StandardOutput.ReadToEndAsync(ct), process.StandardError.ReadToEndAsync(ct));
        await process.WaitForExitAsync(ct);
        return (process.ExitCode, await output, await error);
    }

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        var report = await DiagnoseAsync(ct);
        if (!report.Ready)
            throw new InvalidOperationException(string.Join(" ", report.Items.Where(i => !i.Ok).Select(i => $"{i.Check}: {i.Detail} {i.Remedy}")));
    }

    public async Task<DiagnosticReport> DiagnoseAsync(CancellationToken ct = default)
    {
        var items = new List<DiagnosticItem>();
        try
        {
            var state = await Adb(ct, "get-state");
            items.Add(new("adb", true, "adb runs."));
            items.Add(new("device", state.Out.Trim() == "device", state.Out.Trim() is { Length: > 0 } said ? said : state.Error.Trim(),
                "Attach one device with USB debugging on, or start an emulator; with several, set TELEKINESIS_ANDROID to a serial from `adb devices`."));
        }
        catch (Exception missing) when (missing is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            items.Add(new("adb", false, "adb is not on the PATH.", "Install Android platform-tools and put adb on the PATH."));
        }

        return new(items.All(i => i.Ok), items);
    }

    // ---- Perception ----

    /// <summary>The screen as uiautomator reports it. Throws with uiautomator's own words when it cannot dump.</summary>
    private async Task<XElement> Dump(CancellationToken ct)
    {
        var (_, output, error) = await Adb(ct, "exec-out", "uiautomator", "dump", "/dev/tty");
        var end = output.LastIndexOf("</hierarchy>", StringComparison.Ordinal);
        if (end < 0)
            throw new InvalidOperationException("uiautomator could not list the screen: " + (output + " " + error).Trim()
                + " (known causes: a text box with the focus (uiautomator waits for a screen that stops changing, and a blinking cursor never does; some report a NUL character); move the focus away and ask again).");
        return XElement.Parse(output[..(end + "</hierarchy>".Length)]);
    }

    public async Task<IReadOnlyList<ApplicationInfo>> ListApplicationsAsync(CancellationToken ct = default)
    {
        var packages = (await Dump(ct)).Elements("node").Select(n => (string?)n.Attribute("package")).OfType<string>().Distinct().ToList();
        var apps = new List<ApplicationInfo>();
        foreach (var package in packages)
        {
            var pid = (await Adb(ct, "shell", "pidof", package)).Out.Trim().Split(' ')[0];
            apps.Add(new(package, package, int.TryParse(pid, out var id) ? id : null));
        }

        return apps;
    }

    public async Task<AccessibleElement> GetTreeAsync(string applicationId, int maxDepth = 3, CancellationToken ct = default) =>
        AndroidTree.Root(await Dump(ct), applicationId, maxDepth);

    public async Task<AccessibleElement> GetSubtreeAsync(ElementRef element, int maxDepth = 3, CancellationToken ct = default) =>
        AndroidTree.At(await Dump(ct), element, maxDepth);

    public async Task<IReadOnlyList<AccessibleElement>> FindElementsAsync(ElementQuery query, CancellationToken ct = default) =>
        AndroidTree.Find(await Dump(ct), query);

    public async Task<AccessibleElement> ReadElementAsync(ElementRef element, CancellationToken ct = default) =>
        AndroidTree.At(await Dump(ct), element, 0);

    public async Task<AccessibleElement?> GetFocusedAsync(CancellationToken ct = default) =>
        AndroidTree.All(await Dump(ct), null).FirstOrDefault(e => e.States.HasFlag(ElementState.Focused));

    /// <summary>uiautomator has no event stream here: waits out the time and reports none, so a caller re-reads instead.</summary>
    public async Task<AccessibilityEvent?> WaitForEventAsync(string kind, TimeSpan timeout, CancellationToken ct = default)
    {
        await Task.Delay(timeout, ct);
        return null;
    }

    // ---- Action: always injection ----

    private async Task<ActionResult> Input(CancellationToken ct, params string[] arguments)
    {
        var (code, _, error) = await Adb(ct, ["shell", "input", .. arguments]);
        // `input` ends with 0 even for a command it does not know, and says so only in words.
        return code == 0 && error.Trim().Length == 0 ? ActionResult.Injected() : ActionResult.Failed(ActionPath.InputInjection, error.Trim());
    }

    public Task<ActionResult> InvokeAsync(ElementRef element, string? action = null, CancellationToken ct = default) => ClickAsync(element, PointerButton.Left, ct);

    public async Task<ActionResult> ClickAsync(ElementRef element, PointerButton button = PointerButton.Left, CancellationToken ct = default)
    {
        if ((await ReadElementAsync(element, ct)).Bounds is not { Width: > 0, Height: > 0 } at)
            return ActionResult.Failed(ActionPath.InputInjection, ActionResult.NotVisible);
        var (x, y) = ((at.X + at.Width / 2).ToString(), (at.Y + at.Height / 2).ToString());
        // A right click has no meaning on a touch screen: it is the long press, which is what opens a context menu there.
        return button == PointerButton.Left ? await Input(ct, "tap", x, y) : await Input(ct, "swipe", x, y, x, y, "700");
    }

    public Task<ActionResult> ClickAtAsync(int x, int y, PointerButton button = PointerButton.Left, CancellationToken ct = default) =>
        button == PointerButton.Left ? Input(ct, "tap", x.ToString(), y.ToString()) : Input(ct, "swipe", x.ToString(), y.ToString(), x.ToString(), y.ToString(), "700");

    public async Task<ActionResult> SetTextAsync(ElementRef element, string text, CancellationToken ct = default)
    {
        var tapped = await ClickAsync(element, PointerButton.Left, ct);
        if (!tapped.Success) return tapped;
        var typed = await Input(ct, "keycombination", "113", "29"); // ctrl+A (Android 13 and later); what is typed next replaces it
        if (typed.Success) typed = text.Length == 0 ? await Input(ct, "keyevent", Keys["backspace"]) : await TypeTextAsync(text, ct);
        if (!typed.Success) return typed;

        // Some toolkits ignore ctrl+A, and the text is then added to what was there: read it back before calling it done.
        try
        {
            await Task.Delay(300, ct);
            var now = await ReadElementAsync(element, ct);
            var said = now.Text ?? "";
            return now.States.HasFlag(ElementState.Protected) ? said.Length == text.Length ? typed : Wrong("a different number of characters")
                : said == text ? typed : Wrong($"'{said}'");
        }
        catch (Exception unread) when (unread is InvalidOperationException or StaleElementException or System.Xml.XmlException)
        {
            return ActionResult.Failed(ActionPath.InputInjection, "The text was typed, but the box could not be read back, so what it holds now is not known: " + unread.Message);
        }

        static ActionResult Wrong(string holds) => ActionResult.Failed(ActionPath.InputInjection, $"The text was typed, but the box now holds {holds}: what was there was not replaced, or the app changed it.");
    }

    public Task<ActionResult> SetValueAsync(ElementRef element, double value, CancellationToken ct = default) =>
        Task.FromResult(ActionResult.Failed(ActionPath.NativeAction, "A value cannot be set through adb; drag the control or type into it."));

    public Task<ActionResult> TypeTextAsync(string text, CancellationToken ct = default) =>
        text.Length == 0 ? Task.FromResult(ActionResult.Injected())
            : TextArgument(text) is { } argument ? Input(ct, "text", argument)
            : Task.FromResult(ActionResult.Failed(ActionPath.InputInjection, "`adb shell input text` types ASCII only, and cannot type a % followed by an s."));

    /// <summary>What to hand to `adb shell input text`; null for a text it cannot type as it is.</summary>
    // The device's shell reads it again, so it is quoted whole. To `input` a %s is a space, and every other % is itself.
    internal static string? TextArgument(string text) =>
        text.Any(c => c > 126 || c < 32) || text.Contains("%s") ? null : "'" + text.Replace("'", "'\\''").Replace(" ", "%s") + "'";

    private static readonly Dictionary<string, string> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["back"] = "4", ["escape"] = "111", ["esc"] = "111", ["home"] = "3", ["enter"] = "66", ["return"] = "66", ["tab"] = "61",
        ["backspace"] = "67", ["delete"] = "112", ["up"] = "19", ["down"] = "20", ["left"] = "21", ["right"] = "22", ["space"] = "62",
    };

    public Task<ActionResult> PressKeysAsync(string combination, CancellationToken ct = default) =>
        Keys.TryGetValue(combination.Trim(), out var code)
            ? Input(ct, "keyevent", code)
            : Task.FromResult(ActionResult.Failed(ActionPath.InputInjection, $"'{combination}' is not a key this backend sends: {string.Join(", ", Keys.Keys)}."));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>A uiautomator dump as Telekinesis elements. An element's id is its path of child indexes from the top ("0.2.1").</summary>
internal static partial class AndroidTree
{
    [GeneratedRegex(@"\[(-?\d+),(-?\d+)\]\[(-?\d+),(-?\d+)\]")]
    private static partial Regex Corners();

    private static AccessibleRole Role(string type, XElement node) => type[(type.LastIndexOf('.') + 1)..] switch
    {
        "Button" or "ImageButton" => AccessibleRole.Button,
        "EditText" => (string?)node.Attribute("password") == "true" ? AccessibleRole.PasswordEdit : AccessibleRole.Edit,
        "TextView" => AccessibleRole.Text,
        "CheckBox" or "Switch" or "ToggleButton" => AccessibleRole.CheckBox,
        "RadioButton" => AccessibleRole.RadioButton,
        "ImageView" => AccessibleRole.Image,
        "Spinner" => AccessibleRole.ComboBox,
        "SeekBar" => AccessibleRole.Slider,
        "ProgressBar" => AccessibleRole.ProgressBar,
        "ListView" or "RecyclerView" => AccessibleRole.List,
        "WebView" => AccessibleRole.Document,
        _ => node.Parent?.Name == "hierarchy" ? AccessibleRole.Window : AccessibleRole.Group,
    };

    private static AccessibleElement Element(XElement node, string id, int depth)
    {
        bool Is(string name) => (string?)node.Attribute(name) == "true";
        string? Said(string name) => (string?)node.Attribute(name) is { Length: > 0 } text ? text : null;
        var type = Said("class") ?? "";
        var corners = Corners().Match(Said("bounds") ?? "");
        int At(int group) => int.Parse(corners.Groups[group].Value);
        var children = node.Elements("node").ToList();
        return new()
        {
            Ref = new(id, Said("package") ?? ""),
            Role = Role(type, node),
            NativeRole = type,
            Name = Said("content-desc") ?? Said("text"), // what TalkBack says: the description, else the text
            // An empty box reports its hint as its text. ponytail: a person who typed exactly the hint reads as empty too.
            Text = Said("text") is { } text && text != Said("hint") ? text : null,
            AutomationId = Said("resource-id"),
            States = ElementState.Visible
                | (Is("enabled") ? ElementState.Enabled : 0) | (Is("focusable") ? ElementState.Focusable : 0) | (Is("focused") ? ElementState.Focused : 0)
                | (Is("selected") ? ElementState.Selected : 0) | (Is("checked") ? ElementState.Checked : 0) | (Is("checkable") ? ElementState.Selectable : 0)
                | (type.EndsWith("EditText", StringComparison.Ordinal) ? ElementState.Editable : 0) | (Is("password") ? ElementState.Protected : 0),
            Bounds = corners.Success ? new(At(1), At(2), At(3) - At(1), At(4) - At(2)) : null,
            Actions = [.. new[] { ("clickable", "click"), ("long-clickable", "long-click"), ("scrollable", "scroll") }.Where(a => Is(a.Item1)).Select(a => a.Item2)],
            ChildCount = children.Count,
            Children = depth > 0 ? [.. children.Select((child, at) => Element(child, $"{id}.{at}", depth - 1))] : null,
        };
    }

    public static AccessibleElement Root(XElement dump, string applicationId, int maxDepth)
    {
        var windows = dump.Elements("node").ToList();
        var at = windows.FindIndex(n => (string?)n.Attribute("package") == applicationId);
        return at >= 0 ? Element(windows[at], at.ToString(), maxDepth)
            : throw new InvalidOperationException($"'{applicationId}' is not on the screen; in front: {string.Join(", ", windows.Select(n => (string?)n.Attribute("package")).Distinct())}.");
    }

    public static AccessibleElement At(XElement dump, ElementRef element, int maxDepth)
    {
        var node = dump;
        foreach (var step in element.Id.Split('.'))
        {
            node = int.TryParse(step, out var at) ? node.Elements("node").ElementAtOrDefault(at) : null;
            if (node is null) throw new StaleElementException(element);
        }

        return (string?)node.Attribute("package") == element.ApplicationId ? Element(node, element.Id, maxDepth) : throw new StaleElementException(element);
    }

    /// <summary>Every element of one application (or of the whole screen), parents before children, without their children.</summary>
    public static IEnumerable<AccessibleElement> All(XElement dump, string? applicationId, string? under = null)
    {
        IEnumerable<AccessibleElement> Walk(XElement node, string id) =>
            node.Elements("node").SelectMany((child, at) => Walk(child, $"{id}.{at}")).Prepend(Element(node, id, 0));
        return dump.Elements("node").SelectMany((window, at) => Walk(window, at.ToString()))
            .Where(e => (applicationId is null || e.Ref.ApplicationId == applicationId) && (under is null || e.Ref.Id == under || e.Ref.Id.StartsWith(under + ".", StringComparison.Ordinal)));
    }

    public static IReadOnlyList<AccessibleElement> Find(XElement dump, ElementQuery query) =>
        [.. All(dump, query.ApplicationId ?? query.Within?.ApplicationId, query.Within?.Id)
            .Where(e => (query.Role is null || e.Role == query.Role)
                && (query.NameContains is null || (e.Name ?? "").Contains(query.NameContains, StringComparison.OrdinalIgnoreCase))
                && (query.WithStates is not { } states || e.States.HasFlag(states)))
            .Take(query.MaxResults)];
}
