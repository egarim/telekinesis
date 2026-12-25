using Telekinesis.Abstractions;
using Telekinesis.Cli;
using Xunit;

namespace Telekinesis.Cli.Tests;

public class WindowAndConfirmationTests
{
    private const ElementState Live = ElementState.Visible | ElementState.Enabled;

    private static AccessibleElement El(AccessibleRole role, string? name, ElementState states = Live, params AccessibleElement[] children) => new()
    {
        Ref = new ElementRef(name ?? role.ToString(), "app"), Role = role, NativeRole = role.ToString(), Name = name, States = states, Children = children,
    };

    [Fact]
    public void Window_gives_text_in_order_and_only_what_is_visible()
    {
        var view = WindowReader.Describe(El(AccessibleRole.Application, "Mail", ElementState.None,
            El(AccessibleRole.Window, "Mail - Inbox", Live,
                El(AccessibleRole.Label, "3 messages"),
                El(AccessibleRole.Button, "Reply", Live, El(AccessibleRole.Label, "Reply")),
                El(AccessibleRole.Edit, "To") with { Text = "Javier" },
                El(AccessibleRole.ScrollBar, "Vertical", Live, El(AccessibleRole.Button, "Vertical Small Increase")),
                El(AccessibleRole.Pane, "Compose", ElementState.Enabled, El(AccessibleRole.Button, "Confirm send")),
                El(AccessibleRole.Label, "No drafts yet."))));

        Assert.Equal("Mail - Inbox", view.Window);
        Assert.Equal(["3 messages", "No drafts yet."], view.Text);
        Assert.Equal(["Button:Reply", "Edit:To"], view.Controls.Select(c => c.Query));
        Assert.Equal("Javier", view.Controls[1].Text);
    }

    [Fact]
    public void Window_leaves_out_closed_menus_and_offers_an_unnamed_paragraph_to_write_in()
    {
        var view = WindowReader.Describe(El(AccessibleRole.Window, "Untitled 1", Live,
            El(AccessibleRole.Menu, "File", Live, El(AccessibleRole.MenuItem, "Save", Live | ElementState.Offscreen)),
            El(AccessibleRole.Document, "Untitled 1", Live, El(AccessibleRole.Text, null, Live | ElementState.Editable) with { Text = "Dear Javier" })));
        var only = Assert.Single(view.Controls);
        Assert.Equal(("Text:", "Dear Javier"), (only.Query, only.Text));
    }

    [Fact]
    public void An_action_that_needs_a_yes_is_refused_with_its_name_and_risk()
    {
        var send = El(AccessibleRole.Button, "Confirm send") with { RequiresConfirmation = true, Risk = "write" };
        var refused = Confirmation.Check(send);
        Assert.False(refused!.Success);
        Assert.Contains("Confirm send", refused.Error);
        Assert.Contains("write", refused.Error);
        Assert.Null(Confirmation.Check(send with { RequiresConfirmation = null }));
    }

    [Fact]
    public void PickBest_prefers_the_visible_one_of_two_same_names()
    {
        var hidden = El(AccessibleRole.Button, "Save", ElementState.Enabled);
        var shown = El(AccessibleRole.Button, "Save");
        Assert.Same(shown, OneShot.PickBest([hidden, shown], "Save"));
    }

    [Theory]
    [InlineData("dotnet App.dll --theme=light", "/opt/app", "/opt/app/App.dll")]
    [InlineData("dotnet /srv/App.dll", "/opt/app", "/srv/App.dll")]
    [InlineData("dotnet run", "/opt/app", null)]
    public void Finds_the_assembly_of_an_app_started_by_the_shared_host(string line, string cwd, string? expected)
    {
        if (OperatingSystem.IsWindows()) return; // Linux paths
        Assert.Equal(expected, MediumDiscovery.AssemblyOnCommandLine(line.Split(' '), cwd));
    }
}
