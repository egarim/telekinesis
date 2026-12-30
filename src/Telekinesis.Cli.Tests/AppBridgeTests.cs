using System.Text.Json.Nodes;
using Telekinesis.Abstractions;
using Telekinesis.Bridge;
using Xunit;

namespace Telekinesis.Cli.Tests;

public class AppBridgeTests
{
    [Fact]
    public void What_the_app_says_becomes_an_element()
    {
        var box = AppBridgeBackend.Element(JsonNode.Parse("""{ "id": 20, "role": "Edit", "name": "Name", "value": "Ana", "enabled": true, "x": 40.0, "y": 300.0, "w": 320.0, "h": 44.0 }""")!.AsObject());
        Assert.Equal((AccessibleRole.Edit, "Name", "Ana", "20", "app"), (box.Role, box.Name, box.Text, box.Ref.Id, box.Ref.ApplicationId));
        Assert.Equal(new Bounds(40, 300, 320, 44), box.Bounds);
        Assert.True(box.States.HasFlag(ElementState.Editable | ElementState.Enabled));

        var off = AppBridgeBackend.Element(JsonNode.Parse("""{ "id": 3, "role": "Gizmo", "name": "", "value": null, "enabled": false, "x": 0, "y": 0, "w": 22, "h": 22 }""")!.AsObject());
        Assert.Equal((AccessibleRole.Unknown, (string?)null), (off.Role, off.Name)); // an unknown role and no name are told as they are, for `check` to report
        Assert.False(off.States.HasFlag(ElementState.Enabled));
    }

    [Fact]
    public void Text_the_app_withholds_is_said_to_be_withheld_not_empty()
    {
        AccessibleElement Box(string withheld) => AppBridgeBackend.Element(JsonNode.Parse("""{ "id": 1, "role": "Edit", "name": "Pin", "value": null, "enabled": true, "x": 0, "y": 0, "w": 9, "h": 9, """ + withheld + " }")!.AsObject());
        var (secret, own) = (Box("\"withheld\": \"secret\""), Box("\"withheld\": \"private\", \"length\": 12"));
        Assert.True(secret.States.HasFlag(ElementState.Protected));
        Assert.False(own.States.HasFlag(ElementState.Protected));
        Assert.Equal(((string?)null, (string?)null), (secret.Text, own.Text));
        Assert.Contains("12", own.Description);
    }

    [Fact]
    public void What_happened_is_read_in_order_with_the_place_to_ask_from_next()
    {
        var page = AppBridgeBackend.Page("""
            { "next": "a1:8", "missed": true, "settled": false, "events": [
              { "seq": 7, "at": "2026-12-30T10:00:00.1+00:00", "kind": "appeared", "id": 5, "role": "Text", "name": "Saved", "enabled": true },
              { "seq": 8, "at": "2026-12-30T10:00:00.2+00:00", "kind": "changed", "id": 6, "role": "Edit", "what": ["value"], "name": null, "nameLength": 4, "valueLength": 42, "enabled": true } ] }
            """);
        Assert.Equal(("a1:8", true, false), (page.Next, page.Missed, page.Settled));
        Assert.Equal([("appeared", "Saved", null, "5"), ("changed", null, 42, "6")], page.Events.Select(e => (e.Kind, e.Name, e.ValueLength, e.Element.Id)));
        Assert.Throws<NotSupportedException>(() => AppBridgeBackend.Page("""{ "ok": false, "error": "stale" }""")); // an app from before the record
    }
}
