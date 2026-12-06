using D3sk.AgentCli.WebScout;

namespace D3sk.AgentCli.Tests.WebScout;

public sealed class ScoutCallsTests
{
    [Theory]
    [Trait("Security", "P24")]
    [InlineData("acme-browse fetch --allow u")]
    [InlineData("echo $(acme-browse fetch --allow u)")]
    [InlineData("echo `acme-browse fetch --allow u`")]
    [InlineData("bash -c \"acme-browse fetch --allow u\"")]
    [InlineData("bash -c 'acme-browse fetch --allow u'")]
    [InlineData("x;acme-browse fetch u")]
    [InlineData("x\tacme-browse fetch u")]
    [InlineData("x\nacme-browse fetch u")]
    [InlineData("/usr/local/bin/acme-browse search q")]
    [InlineData("ACME-BROWSE status")]
    public void The_hosts_command_is_recognized_anywhere_in_the_line(string command) =>
        Assert.True(ScoutCalls.InvokesScout(command, ScoutToolTests.Acme));

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("ls --all")]
    [InlineData("cat notes.txt")]
    [InlineData("grep -rn needle src")]
    public void An_ordinary_command_is_not_a_scout_call(string command) =>
        Assert.False(ScoutCalls.InvokesScout(command, ScoutToolTests.Acme));

    [Fact]
    [Trait("Security", "P24")]
    public void The_generic_word_and_the_risky_option_are_recognized_without_a_tool()
    {
        Assert.True(ScoutCalls.InvokesScout("webscout search q", null));
        Assert.True(ScoutCalls.InvokesScout("anything --allow-risky", null));
        Assert.False(ScoutCalls.InvokesScout("ls --all", null));
    }
}
