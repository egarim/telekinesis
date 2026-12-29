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
}
