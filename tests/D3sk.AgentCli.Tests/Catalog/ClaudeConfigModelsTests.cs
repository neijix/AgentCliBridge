using System.Text.Json.Nodes;
using D3sk.AgentCli.Catalog;

namespace D3sk.AgentCli.Tests.Catalog;

public sealed class ClaudeConfigModelsTests : IDisposable
{
    // The shape Claude Code 2.1.357 keeps in ~/.claude.json: a price per model it knows, refreshed by the CLI.
    private const string Config = """
        {
          "additionalModelOptionsCache": [],
          "additionalModelCostsCache": {
            "claude-fable-5": {"inputTokens": 10}, "claude-fable-5-1": {}, "claude-fable-5-2": {},
            "claude-haiku-4-5-20251001": {}, "claude-haiku-5-5": {},
            "claude-opus-4-8": {}, "claude-opus-5": {}, "claude-opus-5-5": {}, "claude-opus-5-6": {},
            "claude-sonnet-4-6": {}, "claude-sonnet-5": {}, "claude-sonnet-5-6": {}, "claude-sonnet-5-10": {},
            "claude-mythos-5": {}, "gpt-5": {}, "claude-opus-6-0-20270101": {}
          }
        }
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("claude-config").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void The_newest_id_of_each_family_is_offered_and_dated_snapshots_are_not()
    {
        Assert.Equal(
            ["claude-fable-5-2", "claude-haiku-5-5", "claude-mythos-5", "claude-opus-5-6", "claude-sonnet-5-10"],
            ClaudeConfigModels.Newest(JsonNode.Parse(Config)));
    }

    [Fact]
    public void A_model_option_the_cli_offers_counts_too()
    {
        var config = JsonNode.Parse("""{"additionalModelOptionsCache": [{"value": "claude-opus-5-7", "label": "Opus 5.7"}, {"value": 3}]}""");
        Assert.Equal(["claude-opus-5-7"], ClaudeConfigModels.Newest(config));
    }

    [Fact]
    public void Nothing_readable_offers_nothing()
    {
        Assert.Empty(ClaudeConfigModels.Newest(null));
        Assert.Empty(ClaudeConfigModels.Newest(JsonNode.Parse("[1]")));
        Assert.Empty(ClaudeConfigModels.Newest(JsonNode.Parse("""{"additionalModelCostsCache": ["claude-opus-5-6"]}""")));
        Assert.Empty(ClaudeConfigModels.Read(Path.Combine(_dir, "missing.json")));
        var broken = Path.Combine(_dir, "broken.json");
        File.WriteAllText(broken, "{ not json");
        Assert.Empty(ClaudeConfigModels.Read(broken));
    }

    [Fact]
    public void The_file_sits_in_claude_config_dir_when_set_else_in_the_home_folder()
    {
        var home = Path.Combine(_dir, "home");
        Assert.Equal(Path.Combine(home, ".claude.json"), ClaudeConfigModels.ConfigPath(new Dictionary<string, string>(), home));
        Assert.Equal(Path.Combine(home, ".claude.json"), ClaudeConfigModels.ConfigPath(new Dictionary<string, string> { ["CLAUDE_CONFIG_DIR"] = " " }, home));
        var moved = Path.Combine(_dir, "acct", ".claude");
        Assert.Equal(Path.Combine(moved, ".claude.json"), ClaudeConfigModels.ConfigPath(new Dictionary<string, string> { ["CLAUDE_CONFIG_DIR"] = moved }, home));
    }

    [Fact]
    public void Claude_code_offers_the_newest_models_its_config_names_after_its_curated_list()
    {
        var now = 1000.0;
        var config = Path.Combine(_dir, ".claude.json");
        void Names(params string[] ids) =>
            File.WriteAllText(config, new JsonObject { ["additionalModelCostsCache"] = new JsonObject(ids.Select(id => KeyValuePair.Create(id, (JsonNode?)new JsonObject()))) }.ToJsonString());
        var claude = new CatalogAgent("claude", "claude", ["sonnet", "fable", "claude-fable-5-2", "opus", "claude-opus-5-5"], true, "/bin/claude");
        var catalog = new ModelCatalog(Path.Combine(_dir, "known.json"), clock: () => now);

        Names("claude-opus-5-5", "claude-opus-5-6", "claude-fable-5-2");
        catalog.Refresh([claude], claudeConfig: config);
        var merged = catalog.Merge(claude);
        Assert.Equal(["sonnet", "fable", "claude-fable-5-2", "opus", "claude-opus-5-5", "claude-opus-5-6"], merged.Models);
        Assert.Equal(["claude-opus-5-6"], merged.NewModels);

        // Read again once the hour is over; a file that went away keeps the last read.
        Names("claude-opus-5-7", "claude-fable-5-2");
        catalog.Refresh([claude], claudeConfig: config);
        Assert.DoesNotContain("claude-opus-5-7", catalog.Merge(claude).Models);
        now += ModelCatalog.ListTtl + 1;
        catalog.Refresh([claude], claudeConfig: config);
        Assert.Equal(["claude-opus-5-7"], catalog.Merge(claude).NewModels);
        File.Delete(config);
        catalog.Refresh([claude], force: true, claudeConfig: config);
        Assert.Contains("claude-opus-5-7", catalog.Merge(claude).Models);

        // Forget (the CLI was just updated) reads it at once.
        Names("claude-opus-5-8");
        catalog.Forget("claude");
        catalog.Refresh([claude], claudeConfig: config);
        Assert.Equal(["claude-opus-5-8"], catalog.Merge(claude).NewModels);
    }

    [Fact]
    public void Without_a_config_path_or_behind_a_gateway_the_config_is_not_read()
    {
        var config = Path.Combine(_dir, ".claude.json");
        File.WriteAllText(config, Config);
        var claude = new CatalogAgent("claude", "claude", ["sonnet", "opus"], true, "/bin/claude");
        var catalog = new ModelCatalog(Path.Combine(_dir, "known.json"), fetch: _ => throw new IOException("down"));
        catalog.Refresh([claude]);
        Assert.Equal(["sonnet", "opus"], catalog.Merge(claude).Models);
        catalog.Refresh([claude], claudeGateway: "http://127.0.0.1:4000", claudeConfig: config);
        Assert.Equal(["sonnet", "opus"], catalog.Merge(claude).Models);
    }

    [Fact]
    public void Read_parses_the_file()
    {
        var path = Path.Combine(_dir, ".claude.json");
        File.WriteAllText(path, Config);
        Assert.Contains("claude-opus-5-6", ClaudeConfigModels.Read(path));
    }
}
