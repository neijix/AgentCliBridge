using System.Text.Json.Nodes;
using D3sk.AgentCli.Events;
using D3sk.AgentCli.WebScout;

namespace D3sk.AgentCli.Tests.WebScout;

public sealed class ScoutPolicyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("scoutpolicy").FullName;

    private static ScoutTool Tool => ScoutToolTests.Example;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Checkout(ScoutTool? tool = null)
    {
        tool ??= Tool;
        var folder = Path.Combine(_dir, tool.CheckoutFolder);
        var python = ScoutLocator.VenvPython(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(python)!);
        File.WriteAllText(python, "");
        Directory.CreateDirectory(Path.Combine(folder, "src", tool.Module));
        return folder;
    }

    private static string Value(List<string> args, string flag) => args[args.IndexOf(flag) + 1];

    [Fact]
    [Trait("Security", "P24")]
    public void A_non_live_turn_denies_the_native_tools_and_allows_the_scouts_search_status_and_plain_fetch()
    {
        var args = new ScoutPolicy(Tool, candidates: [Checkout()]).CliArgs("claude", isLive: false);

        Assert.Contains("WebSearch", Value(args, "--disallowedTools").Split(','));
        Assert.Contains("WebFetch", Value(args, "--disallowedTools").Split(','));
        Assert.Contains("Bash(*allow-risky*)", Value(args, "--disallowedTools"));
        Assert.Equal(["Bash(webscout-cli search:*)", "Bash(webscout-cli status:*)", "Bash(webscout-cli fetch:*)"], Value(args, "--allowedTools").Split(','));
        Assert.DoesNotContain("--settings", args);
    }

    [Fact]
    [Trait("Security", "P24")]
    public void A_live_turn_asks_before_the_scouts_commands_through_settings_never_an_allow_rule()
    {
        var args = new ScoutPolicy(Tool).CliArgs("claude", isLive: true);

        Assert.DoesNotContain("--allowedTools", args);
        var ask = JsonNode.Parse(Value(args, "--settings"))!["permissions"]!["ask"]!.AsArray().Select(n => (string)n!).ToList();
        Assert.Equal(["Bash(webscout-cli search:*)", "Bash(webscout-cli status:*)", "Bash(webscout-cli fetch:*)"], ask);
        Assert.Equal("WebSearch,WebFetch", Value(args, "--disallowedTools"));
    }

    [Fact]
    [Trait("Security", "P24")]
    public void A_live_turn_without_allowed_tools_adds_no_scout_rule_at_all()
    {
        var args = new ScoutPolicy(Tool).CliArgs("claude", isLive: true, allowScoutCommands: false);

        Assert.Equal(["--disallowedTools", "WebSearch,WebFetch"], args);
    }

    [Fact]
    public void Combined_keeps_the_built_in_search_and_off_denies_every_way_onto_the_web()
    {
        var combined = new ScoutPolicy(Tool, WebMode.Combined, candidates: [Checkout()]).CliArgs("claude", isLive: false);
        Assert.Contains("WebSearch", Value(combined, "--allowedTools").Split(','));
        Assert.StartsWith("WebFetch", Value(combined, "--disallowedTools"), StringComparison.Ordinal);

        var off = new ScoutPolicy(Tool, WebMode.Off).CliArgs("claude", isLive: false);
        Assert.Equal(2, off.Count);
        Assert.Contains("mcp__webscout-mcp__fetch", off[1]);
        Assert.Contains("WebSearch", off[1]);
    }

    [Fact]
    [Trait("Security", "P24")]
    public void The_risky_fetch_denials_also_match_the_hosts_own_command()
    {
        var args = new ScoutPolicy(ScoutToolTests.Acme, candidates: [Checkout(ScoutToolTests.Acme)]).CliArgs("claude", isLive: false);

        var denied = Value(args, "--disallowedTools").Split(',');
        Assert.Contains("Bash(*acme-browse *--a*)", denied);
        Assert.Equal(["Bash(acme-browse search:*)", "Bash(acme-browse status:*)", "Bash(acme-browse fetch:*)"], Value(args, "--allowedTools").Split(','));
        Assert.DoesNotContain("Bash(*acme-browse *--a*)", Value(new ScoutPolicy(Tool).CliArgs("claude", isLive: false), "--disallowedTools"));
    }

    [Fact]
    [Trait("Security", "P24")]
    public void A_command_that_names_a_real_program_gets_no_allow_rule_without_a_checkout()
    {
        var python = ScoutToolTests.Build(command: "python", module: "python_cli");
        var none = new ScoutPolicy(python, candidates: [Path.Combine(_dir, "nowhere")]).CliArgs("claude", isLive: false);

        Assert.DoesNotContain("--allowedTools", none);
        Assert.DoesNotContain("Bash(python search", Value(none, "--disallowedTools"));
        Assert.DoesNotContain("--settings", none);

        var installed = new ScoutPolicy(python, candidates: [Checkout(python)]).CliArgs("claude", isLive: false);
        Assert.Contains("Bash(python search:*)", Value(installed, "--allowedTools"));
    }

    [Theory]
    [Trait("Security", "P24")]
    [InlineData("acme-browse fetch --allow u")]
    [InlineData("echo $(acme-browse fetch --allow u)")]
    [InlineData("echo `acme-browse fetch --allow u`")]
    [InlineData("bash -c \"acme-browse fetch --allow u\"")]
    [InlineData("x\tacme-browse fetch --allow u")]
    [InlineData("x\nacme-browse fetch --allow u")]
    [InlineData("cd x&&/opt/acme-browse fetch --a u")]
    public void The_hosts_risky_fetch_denial_matches_the_command_anywhere_in_the_line(string line)
    {
        var args = new ScoutPolicy(ScoutToolTests.Acme, candidates: []).CliArgs("claude", isLive: false);
        var rules = Value(args, "--disallowedTools").Split(',').Where(r => r.StartsWith("Bash(", StringComparison.Ordinal)).Select(r => r[5..^1]);

        Assert.Contains(rules, rule => GlobMatches(rule, line));
    }

    // A Bash rule's `*` matches any run of characters, line breaks included.
    private static bool GlobMatches(string pattern, string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(
            text, "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$", System.Text.RegularExpressions.RegexOptions.Singleline);

    [Fact]
    public void The_briefings_carry_the_tools_command_and_display_name_in_every_mode()
    {
        foreach (var mode in new[] { WebMode.Scout, WebMode.Combined })
        {
            var text = new ScoutPolicy(ScoutToolTests.Acme, mode).SystemText("claude", "");

            Assert.Contains("`acme-browse search", text);
            Assert.Contains("`acme-browse fetch <url>`", text);
            Assert.Contains("Example Scout", text);
        }
        Assert.Contains("start Example Scout", new ScoutPolicy(Tool).SystemText("claude", ""));
    }

    [Fact]
    public void The_policy_exposes_its_tool_and_refuses_none()
    {
        Assert.Same(Tool, new ScoutPolicy(Tool).Tool);
        Assert.Throws<ArgumentNullException>(() => new ScoutPolicy(null!));
    }

    [Fact]
    public void Another_CLI_is_left_alone()
    {
        var policy = new ScoutPolicy(Tool);

        Assert.Empty(policy.CliArgs("cursor", isLive: false));
        Assert.Equal("host text", policy.SystemText("gemini", "host text"));
        var env = new Dictionary<string, string> { ["A"] = "1" };
        Assert.Same(env, policy.MergeEnv("gemini", new Dictionary<string, string>(), env));
    }

    [Fact]
    public void The_briefing_and_the_search_budget_join_the_system_text()
    {
        var text = new ScoutPolicy(Tool, maxSearches: 3).SystemText("claude", "host text");

        Assert.StartsWith("host text\n\n", text, StringComparison.Ordinal);
        Assert.Contains("Example Scout only", text);
        Assert.Contains("at most 3 web searches", text);
        Assert.Equal("host text\n\nmine", new ScoutPolicy(Tool, briefing: "mine").SystemText("claude", "host text"));
        Assert.DoesNotContain("budget", new ScoutPolicy(Tool, WebMode.Off, maxSearches: 3).SystemText("claude", ""), StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_engine_or_a_budget_below_one_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new ScoutPolicy(Tool, engine: "altavista"));
        Assert.Throws<ArgumentException>(() => new ScoutPolicy(Tool, maxSearches: 0));
    }

    [Fact]
    [Trait("Security", "P24")]
    public void The_scouts_shim_folder_goes_first_on_the_path_and_the_caller_and_engine_are_passed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the shim is a POSIX launcher here");
        var shims = Path.Combine(_dir, "shims");
        var policy = new ScoutPolicy(Tool, candidates: [Checkout()], caller: "t", engine: "bing", shimFolder: shims);

        var env = policy.MergeEnv("claude", new Dictionary<string, string> { ["PATH"] = "/usr/bin" }, new Dictionary<string, string> { ["KEEP"] = "x" })!;

        Assert.StartsWith(Path.GetFullPath(shims) + Path.PathSeparator, env["PATH"], StringComparison.Ordinal);
        Assert.EndsWith("/usr/bin", env["PATH"], StringComparison.Ordinal);
        Assert.Equal("t", env["WEBSCOUT_CALLER"]);
        Assert.Equal("bing", env["WEBSCOUT_ENGINE"]);
        Assert.Equal("x", env["KEEP"]);
        Assert.True(File.Exists(Path.Combine(shims, Tool.Command)));
    }

    [Fact]
    [Trait("Security", "P24")]
    public void Without_a_checkout_nothing_is_added_to_the_environment_and_the_web_stays_denied()
    {
        var policy = new ScoutPolicy(Tool, candidates: [Path.Combine(_dir, "nowhere")]);
        var extra = new Dictionary<string, string> { ["KEEP"] = "x" };

        Assert.Same(extra, policy.MergeEnv("claude", new Dictionary<string, string> { ["PATH"] = "/usr/bin" }, extra));
        Assert.Contains("WebSearch", Value(policy.CliArgs("claude", isLive: false), "--disallowedTools"));
    }

    [Fact]
    public void Only_a_plain_scout_fetch_is_approved_by_the_runner_and_never_while_the_web_is_off()
    {
        static ApprovalRequest Ask(string command) => new("r", "c", "Bash", new JsonObject { ["command"] = command });

        var policy = new ScoutPolicy(Tool);
        Assert.True(policy.IsScoutFetchApproval(Ask("webscout-cli fetch https://example.com")));
        Assert.False(policy.IsScoutFetchApproval(Ask("webscout-cli fetch https://example.com --allow-risky")));
        Assert.False(policy.IsScoutFetchApproval(Ask("webscout-cli fetch https://example.com --allow")));
        Assert.False(policy.IsScoutFetchApproval(Ask("webscout-cli fetch https://example.com; id")));
        Assert.False(new ScoutPolicy(Tool, WebMode.Off).IsScoutFetchApproval(Ask("webscout-cli fetch https://example.com")));
    }

    [Theory]
    [InlineData("webscout-cli fetch https://example.com", "https://example.com")]
    [InlineData("webscout-cli fetch --offset 4000 \"https://example.com/a b\"", "https://example.com/a b")]
    [InlineData("webscout-cli fetch --profile work https://example.com --allow-risky", "https://example.com")]
    [InlineData("webscout-cli search \"x\"", "")]
    [InlineData("webscout-cli fetch", "")]
    [InlineData("webscout-cli fetch https://example.com; id", "")]
    [InlineData("curl https://example.com", "")]
    public void A_host_reads_the_url_of_a_plain_scout_fetch_command(string command, string expected) =>
        Assert.Equal(expected, new ScoutPolicy(Tool).FetchUrl(command));

    [Fact]
    [Trait("Security", "P24")]
    public void The_policy_recognizes_only_its_own_tools_command()
    {
        static ApprovalRequest Ask(string command) => new("r", "c", "Bash", new JsonObject { ["command"] = command });

        var policy = new ScoutPolicy(ScoutToolTests.Acme);
        Assert.True(policy.IsScoutFetchApproval(Ask("acme-browse fetch https://example.com")));
        Assert.False(policy.IsScoutFetchApproval(Ask("webscout-cli fetch https://example.com")));
        Assert.Equal("https://example.com", policy.FetchUrl("acme-browse fetch https://example.com"));
        Assert.Equal("", policy.FetchUrl("webscout-cli fetch https://example.com"));
    }
}
