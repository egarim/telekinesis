using System.Text.Json.Nodes;
using Telekinesis.Abstractions;
using Telekinesis.Cli;
using Xunit;

public class ScenarioStepTests
{
    static JsonObject Step(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public async Task A_step_without_within_fails_at_once()
    {
        var tries = 0;
        Assert.Equal("gone", await ScenarioRunner.RunStepAsync(Step("""{"tool":"invoke"}"""), _ => { tries++; throw new Exception("gone"); }, []));
        Assert.Equal(1, tries);
    }

    [Fact]
    public async Task Within_tries_again_until_it_works()
    {
        var tries = 0;
        Assert.Null(await ScenarioRunner.RunStepAsync(Step("""{"tool":"invoke","within":5000}"""),
            _ => ++tries < 3 ? throw new StaleElementException(new("1", "app")) : Task.CompletedTask, []));
        Assert.Equal(3, tries);
    }

    [Fact]
    public async Task An_action_that_may_have_happened_is_never_repeated()
    {
        var tries = 0;
        Assert.Equal("timed out", await ScenarioRunner.RunStepAsync(Step("""{"tool":"invoke","within":2000}"""), _ => { tries++; throw new TaskCanceledException("timed out"); }, []));
        Assert.Equal(1, tries);
    }

    [Fact]
    public async Task Looking_is_tried_again_whatever_went_wrong()
    {
        var tries = 0;
        Assert.Null(await ScenarioRunner.RunStepAsync(Step("""{"tool":"invoke","within":5000,"pre":[{"tool":"find_elements"}]}"""),
            part => (string?)part["tool"] == "find_elements" && ++tries < 3 ? throw new Exception("matched nothing") : Task.CompletedTask, []));
        Assert.Equal(3, tries);
    }

    [Fact]
    public async Task An_action_that_succeeded_is_never_repeated()
    {
        var tries = 0;
        var said = new Dictionary<string, JsonNode?> { ["box"] = JsonNode.Parse("""{"Text":"1"}""") };
        Assert.NotNull(await ScenarioRunner.RunStepAsync(Step("""{"tool":"set_text","within":2000,"assert":"box.Text == '2'"}"""),
            _ => { tries++; return Task.CompletedTask; }, said));
        Assert.Equal(1, tries);
    }
}
