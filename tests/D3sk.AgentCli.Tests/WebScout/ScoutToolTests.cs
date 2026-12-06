using D3sk.AgentCli.WebScout;

namespace D3sk.AgentCli.Tests.WebScout;

public sealed class ScoutToolTests
{
    /// <summary>The neutral scout the tests share: nothing here names a real tool.</summary>
    internal static ScoutTool Example { get; } = Build();

    /// <summary>A second scout whose command does not hold the generic word <c>webscout</c>.</summary>
    internal static ScoutTool Acme { get; } = Build(command: "acme-browse", mcpServer: "acme-mcp", module: "acme_browse");

    internal static ScoutTool Build(
        string command = "webscout-cli",
        string displayName = "Example Scout",
        string mcpServer = "webscout-mcp",
        string checkoutFolder = "EXAMPLE-SCOUT",
        string module = "webscout_cli",
        string folderEnv = "EXAMPLE_SCOUT_DIR",
        string socketEnv = "EXAMPLE_SCOUT_SOCKET",
        string keychainEntry = "example/example-scout") =>
        new(command, displayName, mcpServer, checkoutFolder, module, folderEnv, socketEnv, keychainEntry);

    [Fact]
    [Trait("Security", "P24")]
    public void The_example_names_build_a_tool_that_keeps_every_value()
    {
        var tool = Example;

        Assert.Equal("webscout-cli", tool.Command);
        Assert.Equal("Example Scout", tool.DisplayName);
        Assert.Equal("webscout-mcp", tool.McpServer);
        Assert.Equal("EXAMPLE-SCOUT", tool.CheckoutFolder);
        Assert.Equal("webscout_cli", tool.Module);
        Assert.Equal("EXAMPLE_SCOUT_DIR", tool.FolderEnv);
        Assert.Equal("EXAMPLE_SCOUT_SOCKET", tool.SocketEnv);
        Assert.Equal("example/example-scout", tool.KeychainEntry);
    }

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("a..b")]
    [InlineData("x.")]
    [InlineData("a.-b")]
    [InlineData("a._b")]
    [InlineData("a.")]
    public void A_command_with_an_empty_or_malformed_label_is_refused(string bad) =>
        Assert.Throws<ArgumentException>(() => Build(command: bad));

    [Fact]
    [Trait("Security", "P24")]
    public void A_command_longer_than_a_host_label_is_refused_and_every_accepted_one_forms_a_host()
    {
        Assert.Throws<ArgumentException>(() => Build(command: new string('a', 64)));
        foreach (var command in new[] { "abc", "a.b", "a-b_c.d9", new string('a', 63) })
        {
            Assert.True(Uri.TryCreate($"http://{Build(command: command).Command}.local", UriKind.Absolute, out _), command);
        }
    }

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("s")]
    [InlineData("go")]
    public void A_command_under_three_characters_is_refused_so_a_substring_match_spares_ordinary_commands(string bad) =>
        Assert.Throws<ArgumentException>(() => Build(command: bad));

    [Fact]
    public void A_three_character_command_is_accepted() => Assert.Equal("abc", Build(command: "abc").Command);

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("*")]
    [InlineData("a,b")]
    [InlineData("a)")]
    [InlineData("a\"b")]
    [InlineData("../x")]
    [InlineData("a b")]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("a\n")]
    public void A_command_module_or_mcp_server_outside_the_pattern_is_refused(string bad)
    {
        Assert.Throws<ArgumentException>(() => Build(command: bad));
        Assert.Throws<ArgumentException>(() => Build(module: bad));
        Assert.Throws<ArgumentException>(() => Build(mcpServer: bad));
    }

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("my.scout")]
    [InlineData("a b")]
    [InlineData("")]
    public void An_mcp_server_name_with_a_dot_or_another_character_claude_code_rewrites_is_refused(string bad) =>
        Assert.Throws<ArgumentException>(() => Build(mcpServer: bad));

    [Fact]
    [Trait("Security", "P24")]
    public void An_mcp_server_name_may_hold_underscores_and_dashes() => Assert.Equal("my_scout-2", Build(mcpServer: "my_scout-2").McpServer);

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("*")]
    [InlineData("a,b")]
    [InlineData("../x")]
    [InlineData("a b")]
    [InlineData(".hidden")]
    [InlineData("")]
    public void A_checkout_folder_outside_the_pattern_is_refused(string bad) =>
        Assert.Throws<ArgumentException>(() => Build(checkoutFolder: bad));

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("lower")]
    [InlineData("1ABC")]
    [InlineData("A-B")]
    [InlineData("A B")]
    [InlineData("")]
    [InlineData("A\n")]
    public void An_environment_variable_name_outside_the_pattern_is_refused(string bad)
    {
        Assert.Throws<ArgumentException>(() => Build(folderEnv: bad));
        Assert.Throws<ArgumentException>(() => Build(socketEnv: bad));
    }

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("Ex\"ample")]
    [InlineData("Ex'ample")]
    [InlineData("Ex`ample")]
    [InlineData("Ex\\ample")]
    [InlineData("Ex\u0001ample")]
    [InlineData("Ex\nample")]
    [InlineData("Ex\u2028ample")]
    [InlineData("Ex\u2029ample")]
    [InlineData("Ex\u202Eample")]
    [InlineData("Ex\u200Bample")]
    [InlineData("  ")]
    public void A_display_name_with_a_control_character_or_a_quote_is_refused(string bad)
    {
        Assert.Throws<ArgumentException>(() => Build(displayName: bad));
        Assert.Throws<ArgumentException>(() => Build(keychainEntry: bad));
    }

    [Fact]
    [Trait("Security", "P24")]
    public void A_null_value_is_refused_as_an_argument_exception()
    {
        Assert.Throws<ArgumentException>(() => Build(command: null!));
        Assert.Throws<ArgumentException>(() => Build(mcpServer: null!));
        Assert.Throws<ArgumentException>(() => Build(checkoutFolder: null!));
        Assert.Throws<ArgumentException>(() => Build(module: null!));
        Assert.Throws<ArgumentException>(() => Build(folderEnv: null!));
        Assert.Throws<ArgumentException>(() => Build(socketEnv: null!));
        Assert.Throws<ArgumentException>(() => Build(displayName: null!));
        Assert.Throws<ArgumentException>(() => Build(keychainEntry: null!));
    }
}
