using System.Text.Json.Nodes;
using Telekinesis.Abstractions;

namespace Telekinesis.Bridge;

/// <summary>
/// Drives an app that describes itself: the app answers <c>GET /tree</c>, <c>POST /invoke?id=</c> and
/// <c>POST /text?id=</c> on a local port (see docs/APP-BRIDGE.md). For UI kits that draw their own pixels and tell the
/// platform's accessibility little or nothing (Uno on iOS), and for a machine whose screen is locked.
/// </summary>
// One app, a flat list under one window; an id is good only while its element is on screen.
// No keys or pointer: the app's bridge has none.
public sealed class AppBridgeBackend(string address) : IAccessibilityBackend, IEventRecordBackend
{
    private const string App = "app";
    private readonly HttpClient _http = new() { BaseAddress = new Uri(address.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) };

    // Its own client: the app holds this answer back until something happened, for up to LongestWait.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(60);
    private readonly HttpClient _patient = new() { BaseAddress = new Uri(address.TrimEnd('/') + "/"), Timeout = LongestWait + TimeSpan.FromSeconds(10) };

    public string Name => $"app bridge ({address})";

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        var report = await DiagnoseAsync(ct);
        if (!report.Ready)
            throw new InvalidOperationException(string.Join(" ", report.Items.Where(i => !i.Ok).Select(i => $"{i.Check}: {i.Detail} {i.Remedy}")));
    }

    public async Task<DiagnosticReport> DiagnoseAsync(CancellationToken ct = default)
    {
        try
        {
            return new(true, [new("bridge", true, $"The app answers at {address} with {(await Tree(ct)).Count} element(s).")]);
        }
        catch (Exception down) when (down is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new(false, [new("bridge", false, $"No app answers at {address}: {down.Message}", "Start the app with its bridge on (for the Uno kit: TELEKINESIS_BRIDGE=<port>), and for a phone forward the port (adb forward tcp:<port> tcp:<port>).")]);
        }
    }

    private async Task<List<AccessibleElement>> Tree(CancellationToken ct) =>
        [.. JsonNode.Parse(await _http.GetStringAsync("tree", ct))!.AsArray().Select(e => Element(e!.AsObject()))];

    internal static AccessibleElement Element(JsonObject e)
    {
        var role = Enum.TryParse<AccessibleRole>((string?)e["role"], out var known) ? known : AccessibleRole.Unknown;
        var enabled = (bool?)e["enabled"] != false;
        var withheld = (string?)e["withheld"]; // the app holds text here that it does not tell
        return new()
        {
            Ref = new(((int)e["id"]!).ToString(), App),
            Role = role,
            NativeRole = (string?)e["role"] ?? "",
            Name = (string?)e["name"] is { Length: > 0 } name ? name : null,
            Text = withheld is null ? (string?)e["value"] : null,
            Description = withheld is null ? null : $"The app withholds this text ({withheld})" + ((int?)e["length"] is { } length ? $", {length} character(s)." : "."),
            States = ElementState.Visible | (enabled ? ElementState.Enabled : 0) | (role == AccessibleRole.Edit ? ElementState.Editable : 0) | ((string?)e["value"] == "on" ? ElementState.Checked : 0) | (withheld == "secret" ? ElementState.Protected : 0),
            Bounds = new((int)(double)e["x"]!, (int)(double)e["y"]!, (int)(double)e["w"]!, (int)(double)e["h"]!),
            Actions = role is AccessibleRole.Text ? [] : ["invoke"],
            ChildCount = 0,
        };
    }

    public Task<IReadOnlyList<ApplicationInfo>> ListApplicationsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ApplicationInfo>>([new(App, address, null)]);

    public async Task<AccessibleElement> GetTreeAsync(string applicationId, int maxDepth = 3, CancellationToken ct = default)
    {
        var all = await Tree(ct);
        return new() { Ref = new("window", App), Role = AccessibleRole.Window, NativeRole = "Window", Name = address, States = ElementState.Visible | ElementState.Enabled, ChildCount = all.Count, Children = maxDepth > 0 ? all : null };
    }

    public async Task<AccessibleElement> GetSubtreeAsync(ElementRef element, int maxDepth = 3, CancellationToken ct = default) =>
        element.Id == "window" ? await GetTreeAsync(App, maxDepth, ct) : await ReadElementAsync(element, ct);

    public async Task<IReadOnlyList<AccessibleElement>> FindElementsAsync(ElementQuery query, CancellationToken ct = default) =>
        [.. (await Tree(ct)).Where(e => (query.Role is null || e.Role == query.Role)
                && (query.NameContains is null || (e.Name ?? "").Contains(query.NameContains, StringComparison.OrdinalIgnoreCase))
                && (query.WithStates is not { } states || e.States.HasFlag(states)))
            .Take(query.MaxResults)];

    public async Task<AccessibleElement> ReadElementAsync(ElementRef element, CancellationToken ct = default) =>
        (await Tree(ct)).FirstOrDefault(e => e.Ref.Id == element.Id) ?? throw new StaleElementException(element);

    public Task<AccessibleElement?> GetFocusedAsync(CancellationToken ct = default) => Task.FromResult<AccessibleElement?>(null);

    public async Task<AccessibilityEvent?> WaitForEventAsync(string kind, TimeSpan timeout, CancellationToken ct = default)
    {
        var until = DateTimeOffset.UtcNow + timeout;
        string? place = null;
        while (true)
        {
            EventPage page;
            try
            {
                page = await EventsSinceAsync(place, place is null ? TimeSpan.Zero : until - DateTimeOffset.UtcNow, TimeSpan.Zero, ct);
            }
            catch (NotSupportedException)
            {
                await Task.Delay(timeout, ct); // an app without a record: it cannot say, and the caller reads again
                return null;
            }

            if (page.Events.FirstOrDefault(e => kind.Length == 0 || e.Kind == kind || $"{e.Kind}:{e.Name}" == kind) is { } found)
                return new(found.Kind, found.Element, found.At);
            if (DateTimeOffset.UtcNow >= until) return null;
            place = page.Next;
        }
    }

    public async Task<EventPage> EventsSinceAsync(string? since, TimeSpan wait, TimeSpan quiet, CancellationToken ct = default)
    {
        static int Ms(TimeSpan time) => (int)Math.Clamp(time.TotalMilliseconds, 0, LongestWait.TotalMilliseconds);
        return Page(await _patient.GetStringAsync($"events?since={Uri.EscapeDataString(since ?? "")}&wait={Ms(wait)}&quiet={Ms(quiet)}", ct));
    }

    internal static EventPage Page(string answer)
    {
        if (JsonNode.Parse(answer) is not JsonObject page || page["events"] is not JsonArray events)
            throw new NotSupportedException("This app keeps no record of events (its bridge does not answer GET /events).");
        return new((string)page["next"]!, (bool?)page["missed"] == true, (bool?)page["settled"] == true,
            [.. events.Select(e => new RecordedEvent((long)e!["seq"]!, DateTimeOffset.Parse((string)e["at"]!, System.Globalization.CultureInfo.InvariantCulture), (string)e["kind"]!, new(((int)e["id"]!).ToString(), App), (string)e["role"]!,
                (e["what"] as JsonArray)?.Select(w => (string)w!).ToList(), (string?)e["name"], (int?)e["nameLength"], (string?)e["value"], (int?)e["valueLength"], (bool?)e["enabled"], (bool?)e["secret"]))]);
    }

    private async Task<ActionResult> Ask(string path, ElementRef element, string body, CancellationToken ct)
    {
        using var answer = await _http.PostAsync($"{path}?id={Uri.EscapeDataString(element.Id)}", new StringContent(body), ct);
        var said = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct));
        if ((bool?)said?["ok"] == true) return ActionResult.Native();
        return (string?)said?["error"] == "stale" ? throw new StaleElementException(element) : ActionResult.Failed(ActionPath.NativeAction, (string?)said?["error"] ?? "The app refused.");
    }

    public Task<ActionResult> InvokeAsync(ElementRef element, string? action = null, CancellationToken ct = default) => Ask("invoke", element, "", ct);

    public Task<ActionResult> ClickAsync(ElementRef element, PointerButton button = PointerButton.Left, CancellationToken ct = default) =>
        button == PointerButton.Left ? Ask("invoke", element, "", ct) : Task.FromResult(ActionResult.Failed(ActionPath.NativeAction, "The app bridge presses; it has no other mouse button."));

    public Task<ActionResult> SetTextAsync(ElementRef element, string text, CancellationToken ct = default) => Ask("text", element, text, ct);

    public Task<ActionResult> SetValueAsync(ElementRef element, double value, CancellationToken ct = default) =>
        Task.FromResult(ActionResult.Failed(ActionPath.NativeAction, "The app bridge sets text and presses; it sets no numeric value."));

    public Task<ActionResult> TypeTextAsync(string text, CancellationToken ct = default) =>
        Task.FromResult(ActionResult.Failed(ActionPath.InputInjection, "The app bridge has no keyboard; use set-text on an element."));

    public Task<ActionResult> PressKeysAsync(string combination, CancellationToken ct = default) =>
        Task.FromResult(ActionResult.Failed(ActionPath.InputInjection, "The app bridge has no keyboard."));

    public ValueTask DisposeAsync()
    {
        _http.Dispose();
        _patient.Dispose();
        return ValueTask.CompletedTask;
    }
}
