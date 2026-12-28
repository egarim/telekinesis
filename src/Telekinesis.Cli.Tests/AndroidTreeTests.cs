using System.Xml.Linq;
using Telekinesis.Abstractions;
using Telekinesis.Android;
using Xunit;

namespace Telekinesis.Cli.Tests;

public class AndroidTreeTests
{
    // The shape `uiautomator dump` writes: one top node per window, each node with its class, texts, flags and corners.
    private static readonly XElement Dump = XElement.Parse("""
        <hierarchy rotation="0">
          <node package="com.example.app" class="android.widget.FrameLayout" text="" content-desc="" enabled="true" bounds="[0,0][1080,2400]">
            <node package="com.example.app" class="android.widget.Button" text="" content-desc="Save" resource-id="save" clickable="true" enabled="true" bounds="[40,100][240,200]" />
            <node package="com.example.app" class="android.widget.EditText" text="Ana" content-desc="Name" focused="true" focusable="true" enabled="true" bounds="[40,300][1040,400]" />
            <node package="com.example.app" class="android.widget.TextView" text="3 records" content-desc="" enabled="false" bounds="[40,500][400,560]" />
          </node>
          <node package="com.android.systemui" class="android.widget.FrameLayout" text="" content-desc="" bounds="[0,0][1080,80]" />
        </hierarchy>
        """);

    [Fact]
    public void A_node_becomes_an_element_with_what_a_screen_reader_says_and_where_it_is()
    {
        var root = AndroidTree.Root(Dump, "com.example.app", 3);
        Assert.Equal(AccessibleRole.Window, root.Role);
        var save = root.Children![0];
        Assert.Equal((AccessibleRole.Button, "Save", "save", "0.0"), (save.Role, save.Name, save.AutomationId, save.Ref.Id));
        Assert.Equal(new Bounds(40, 100, 200, 100), save.Bounds);
        Assert.Contains("click", save.Actions);
        var name = root.Children[1];
        Assert.Equal((AccessibleRole.Edit, "Name", "Ana"), (name.Role, name.Name, name.Text)); // the description names it; the text is its value
        Assert.True(name.States.HasFlag(ElementState.Focused | ElementState.Editable | ElementState.Enabled));
        Assert.False(root.Children[2].States.HasFlag(ElementState.Enabled));
    }

    [Fact]
    public void Depth_is_bounded_and_says_how_many_children_were_left_out()
    {
        var root = AndroidTree.Root(Dump, "com.example.app", 0);
        Assert.Null(root.Children);
        Assert.Equal(3, root.ChildCount);
    }

    [Fact]
    public void Find_is_by_name_within_one_application()
    {
        var found = AndroidTree.Find(Dump, new ElementQuery { ApplicationId = "com.example.app", NameContains = "records" });
        Assert.Equal("0.2", Assert.Single(found).Ref.Id);
        Assert.Empty(AndroidTree.Find(Dump, new ElementQuery { ApplicationId = "com.android.systemui", NameContains = "Save" }));
    }

    [Fact]
    public void An_id_that_no_longer_leads_to_the_same_application_is_stale()
    {
        Assert.Equal("Save", AndroidTree.At(Dump, new ElementRef("0.0", "com.example.app"), 0).Name);
        Assert.Throws<StaleElementException>(() => AndroidTree.At(Dump, new ElementRef("0.7", "com.example.app"), 0));
        Assert.Throws<StaleElementException>(() => AndroidTree.At(Dump, new ElementRef("1", "com.example.app"), 0));
        Assert.Throws<InvalidOperationException>(() => AndroidTree.Root(Dump, "com.missing", 1));
    }
}
