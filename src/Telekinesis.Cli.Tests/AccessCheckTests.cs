using System.Text.Json;
using Telekinesis.Abstractions;
using Telekinesis.Cli;
using Xunit;

namespace Telekinesis.Cli.Tests;

public class AccessCheckTests
{
    private const ElementState Live = ElementState.Visible | ElementState.Enabled;

    private static AccessibleElement El(AccessibleRole role, string? name, params AccessibleElement[] children) => new()
    {
        Ref = new ElementRef("x", "app"), Role = role, NativeRole = role.ToString(), Name = name, States = Live,
        Bounds = new Bounds(0, 0, 60, 60), Children = children,
    };

    private static AccessibleElement Card(string name) => El(AccessibleRole.Pane, null, El(AccessibleRole.Image, "photo"), El(AccessibleRole.Label, name));

    [Fact]
    public void A_control_without_a_name_is_an_error_and_says_what_is_next_to_it()
    {
        var report = AccessCheck.Describe(El(AccessibleRole.Window, "Chefs",
            El(AccessibleRole.Pane, null, El(AccessibleRole.Label, "Avocado Toast"), El(AccessibleRole.Button, null, El(AccessibleRole.Image, null)))));
        var only = Assert.Single(report.Findings);
        Assert.Equal(("no-name", "error", "Avocado Toast"), (only.Rule, only.Severity, only.Near));
        Assert.Equal((1, 0), (report.Controls, report.Named));
    }

    [Fact]
    public void Cards_that_are_not_controls_are_reported_once_and_buttons_are_not()
    {
        var bad = AccessCheck.Describe(El(AccessibleRole.Window, "Chefs", El(AccessibleRole.Pane, null, El(AccessibleRole.List, null, Card("Lunch"), Card("Dinner"), Card("Snack")))));
        Assert.Equal(("card-not-a-control", 3), (Assert.Single(bad.Findings).Rule, bad.Findings[0].Count));

        var good = AccessCheck.Describe(El(AccessibleRole.Window, "Chefs", El(AccessibleRole.List, null,
            El(AccessibleRole.Button, "Lunch", Card("Lunch")), El(AccessibleRole.Button, "Dinner", Card("Dinner")), El(AccessibleRole.Button, "Snack", Card("Snack")))));
        Assert.Empty(good.Findings);
    }

    [Fact]
    public void Names_used_twice_are_a_warning_and_hidden_things_do_not_count()
    {
        var report = AccessCheck.Describe(El(AccessibleRole.Window, "Chefs", El(AccessibleRole.Button, "View all"), El(AccessibleRole.Button, "View all"),
            El(AccessibleRole.Button, null) with { States = ElementState.Enabled }, El(AccessibleRole.ScrollBar, null, El(AccessibleRole.Button, null))));
        Assert.Equal(("same-name", 2), (Assert.Single(report.Findings).Rule, report.Findings[0].Count));
        Assert.Equal(0, report.Errors);
    }

    [Fact]
    public void A_tree_deeper_than_64_levels_can_be_written()
    {
        var deep = El(AccessibleRole.Label, "bottom");
        for (var i = 0; i < 100; i++) deep = El(AccessibleRole.Pane, null, deep);
        Assert.Contains("bottom", JsonSerializer.Serialize(deep, PerceptionTools.Json));
    }
}
