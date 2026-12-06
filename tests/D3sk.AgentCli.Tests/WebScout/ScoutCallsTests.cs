using D3sk.AgentCli.WebScout;

namespace D3sk.AgentCli.Tests.WebScout;

public sealed class ScoutCallsTests
{
    private static readonly ScoutTool Short = ScoutToolTests.Build(command: "s", module: "s_cli");

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("s fetch https://example.com", true)]
    [InlineData("cd x && s fetch https://example.com", true)]
    [InlineData("x;s status", true)]
    [InlineData("x|s status", true)]
    [InlineData("/usr/local/bin/s search q", true)]
    [InlineData("(s status)", true)]
    [InlineData("s", true)]
    [InlineData("ls --all", false)]
    [InlineData("cat notes.txt", false)]
    [InlineData("ls -la && echo done", false)]
    [InlineData("grep -rn needle src", false)]
    public void A_short_scout_command_is_recognized_as_a_word_not_a_substring(string command, bool expected) =>
        Assert.Equal(expected, ScoutCalls.InvokesScout(command, Short));

    [Fact]
    [Trait("Security", "P24")]
    public void The_generic_word_and_the_risky_option_are_recognized_without_a_tool()
    {
        Assert.True(ScoutCalls.InvokesScout("webscout search q", null));
        Assert.True(ScoutCalls.InvokesScout("anything --allow-risky", null));
        Assert.False(ScoutCalls.InvokesScout("ls --all", null));
    }
}
