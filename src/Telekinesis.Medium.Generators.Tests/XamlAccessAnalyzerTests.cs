using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Telekinesis.Medium.Generators;
using Xunit;

namespace Telekinesis.Medium.Generators.Tests;

public class XamlAccessAnalyzerTests
{
    private sealed class File(string path, string text) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private static async Task<ImmutableArray<Diagnostic>> Check(string body, string? other = null)
    {
        static string Page(string inner) => $"""
            <Page xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                  xmlns:uen="using:Uno.Extensions.Navigation.UI" xmlns:muxc="using:Microsoft.UI.Xaml.Controls">
            {inner}
            </Page>
            """;
        var files = new List<AdditionalText> { new File("Home.xaml", Page(body)) };
        if (other is not null) files.Add(new File("Templates.xaml", Page(other)));
        return await CSharpCompilation.Create("app").WithAnalyzers([new XamlAccessAnalyzer()], new AnalyzerOptions([.. files])).GetAnalyzerDiagnosticsAsync();
    }

    [Theory]
    [InlineData("<AppBarButton uen:Navigation.Request=\"!Profile\"><AppBarButton.Icon><PathIcon /></AppBarButton.Icon></AppBarButton>", "\"Profile\"")]
    [InlineData("<Button Command=\"{Binding ShareRecipeCommand}\"><PathIcon /></Button>", "\"Share recipe\"")]
    [InlineData("<Button><PathIcon /></Button>", "by name")]
    [InlineData("<Button Click=\"OnCart\"><PathIcon /></Button>", "\"Cart\"")]
    public async Task An_icon_button_without_a_name_is_reported_on_its_line_with_a_suggestion(string xaml, string said)
    {
        var only = Assert.Single(await Check(xaml));
        Assert.Equal("ACCESS001", only.Id);
        Assert.Contains(said, only.GetMessage());
        Assert.Equal(("Home.xaml", 2), (only.Location.GetLineSpan().Path, only.Location.GetLineSpan().StartLinePosition.Line));
    }

    [Theory]
    [InlineData("<Button Content=\"Save\" />")]
    [InlineData("<Button>Save</Button>")]
    [InlineData("<Button x:Uid=\"Save\"><PathIcon /></Button>")]
    [InlineData("<Button AutomationProperties.Name=\"Save\"><Image Source=\"a.png\" /></Button>")]
    [InlineData("<Button><StackPanel><PathIcon /><TextBlock Text=\"Save\" /></StackPanel></Button>")]
    [InlineData("<ControlTemplate><Button><PathIcon /></Button></ControlTemplate>")]
    [InlineData("<Image Source=\"a.png\" AutomationProperties.AccessibilityView=\"Raw\" />")]
    [InlineData("<Button")]
    public async Task What_has_a_name_or_cannot_be_judged_is_left_alone(string xaml) => Assert.Empty(await Check(xaml));

    private const string List = "<muxc:ItemsRepeater uen:Navigation.Request=\"Recipe\" ItemTemplate=\"{StaticResource Card}\" />";

    [Fact]
    public async Task Cards_that_only_a_pointer_can_press_are_reported_wherever_their_template_is()
    {
        Assert.Equal("ACCESS002", Assert.Single(await Check("<Border Tapped=\"Open\" />")).Id);
        Assert.Equal("ACCESS002", Assert.Single(await Check(List, "<DataTemplate x:Key=\"Card\"><Grid /></DataTemplate>")).Id);
        Assert.Empty(await Check(List, "<DataTemplate x:Key=\"Card\"><Button AutomationProperties.Name=\"{Binding Name}\" /></DataTemplate>"));
    }
}
