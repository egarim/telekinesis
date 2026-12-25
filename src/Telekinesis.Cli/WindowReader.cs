using Telekinesis.Abstractions;

namespace Telekinesis.Cli;

/// <summary>
/// One look at an application, the way a person takes in a window: what it says, in order, and what can be done.
/// Only what is on screen. Works on any accessible app; read_page is the richer view for browsers.
/// </summary>
internal static class WindowReader
{
    internal sealed record Control(string Id, string Query, string Role, string Name, bool Enabled,
        string? Text = null, bool? Selected = null, bool? Checked = null, string? Risk = null, bool? RequiresConfirmation = null);

    internal sealed record View(string? Window, IReadOnlyList<string> Text, IReadOnlyList<Control> Controls);

    public static async Task<View> ReadAsync(IAccessibilityBackend backend, string applicationId, CancellationToken ct = default) =>
        Describe(await backend.GetTreeAsync(applicationId, maxDepth: 60, ct));

    internal static View Describe(AccessibleElement root)
    {
        var text = new List<string>();
        var controls = new List<Control>();
        string? window = null;

        void Walk(AccessibleElement e, bool insideControl)
        {
            if (e.Role == AccessibleRole.Window) window ??= e.Name;
            // A hidden container can only hold hidden things; the application root has no visibility of its own.
            if (e.Role != AccessibleRole.Application && (e.States & ElementState.Visible) == 0) return;
            if (e.Role == AccessibleRole.ScrollBar) return;

            // A paragraph of an open document is a place to write, and has no name to go by.
            var writable = e.Role == AccessibleRole.Text && (e.States & ElementState.Editable) != 0;
            var interactive = writable || BrowserPages.IsInteractive(e.Role);
            // The entries of a closed menu call themselves visible, but are not on the screen.
            var showing = (e.States & ElementState.Offscreen) == 0;
            if (interactive && showing && (writable || !string.IsNullOrWhiteSpace(e.Name)))
                controls.Add(new Control(e.Ref.Id, $"{e.Role}:{e.Name}", e.Role.ToString(), e.Name ?? "",
                    (e.States & ElementState.Enabled) != 0, e.Text,
                    (e.States & ElementState.Selected) != 0 ? true : null, (e.States & ElementState.Checked) != 0 ? true : null,
                    e.Risk, e.RequiresConfirmation));
            else if (!interactive && showing && !insideControl && e.Children is not { Count: > 0 })
            {
                var said = string.IsNullOrWhiteSpace(e.Text) ? e.Role is AccessibleRole.Pane or AccessibleRole.Group ? null : e.Name : e.Text;
                if (!string.IsNullOrWhiteSpace(said)) text.Add(said);
            }
            // The label inside a button repeats the button, but a row may hold buttons of its own.
            foreach (var child in e.Children ?? []) Walk(child, insideControl || interactive);
        }

        Walk(root, insideControl: false);
        return new View(window ?? root.Name, text, controls);
    }
}
