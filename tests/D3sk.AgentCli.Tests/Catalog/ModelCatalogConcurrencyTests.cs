using D3sk.AgentCli.Catalog;

namespace D3sk.AgentCli.Tests.Catalog;

/// <summary>A host lists agents on its request threads while a background refresh runs.</summary>
public sealed class ModelCatalogConcurrencyTests : IDisposable
{
    private const string Listing = "grok-4.7\ngrok-4.6\n";
    private readonly string _dir = Directory.CreateTempSubdirectory("catalog").FullName;

    private string Known => Path.Combine(_dir, "known.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static CatalogAgent Agent(int n) => new($"grok{n}", "grok", ["grok-4.6"], true, $"/bin/grok{n}");

    [Fact]
    public async Task Merge_refresh_and_forget_run_at_once()
    {
        var agents = Enumerable.Range(0, 200).Select(Agent).ToList();
        var kept = string.Join(',', agents.Select(a => "\"" + a.Command + "\": {\"ids\": [\"grok-4.7\", \"grok-4.6\"]}"));
        File.WriteAllText(Path.Combine(_dir, "known.listed.json"), "{" + kept + "}");

        for (var round = 0; round < 8; round++)
        {
            // A fresh catalog each round: the first listing of each CLI is what fills its state.
            var catalog = new ModelCatalog(Known, _ => Listing);
            var refresh = Task.Run(() => catalog.Refresh(agents.Take(3), force: true), TestContext.Current.CancellationToken);
            Parallel.ForEach(agents, new ParallelOptions { MaxDegreeOfParallelism = 8 }, agent =>
            {
                if (agent.Command.EndsWith('7'))
                {
                    catalog.Forget(agent.Command);
                }
                var merged = catalog.Merge(agent);
                Assert.Equal(["grok-4.6", "grok-4.7"], merged.Models);
                Assert.Equal(["grok-4.7"], merged.NewModels);
            });
            await refresh;
        }
    }

    [Fact]
    public async Task A_listing_does_not_wait_for_a_fetch_and_a_forget_during_it_drops_its_answer()
    {
        using var asked = new ManualResetEventSlim();
        using var answer = new ManualResetEventSlim();
        var token = TestContext.Current.CancellationToken;
        var catalog = new ModelCatalog(Known, _ =>
        {
            asked.Set();
            answer.Wait(token);
            return Listing;
        });
        var agent = Agent(0);
        var refresh = Task.Run(() => catalog.Refresh([agent]), token);
        Assert.True(asked.Wait(TimeSpan.FromSeconds(10), token));

        var listing = Task.Run(() => catalog.Merge(agent), token);
        Assert.Empty((await listing.WaitAsync(TimeSpan.FromSeconds(10), token)).Models);
        catalog.Forget(agent.Command);
        answer.Set();
        await refresh;

        Assert.Empty(catalog.Merge(agent).Models);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_blank_gateway_is_no_gateway(string blank)
    {
        var config = Path.Combine(_dir, "claude.json");
        void Name(string id) => File.WriteAllText(config, "{\"additionalModelCostsCache\": {\"" + id + "\": {}}}");
        var catalog = new ModelCatalog(Known, _ => Listing);
        var claude = new CatalogAgent("claude", "claude", ["opus"]);

        Name("claude-opus-5-6");
        catalog.Refresh([claude], claudeGateway: blank, claudeConfig: config);
        Name("claude-opus-5-7");
        catalog.Refresh([claude], claudeGateway: blank, claudeConfig: config);

        // The config was read less than an hour ago: what it named then is still offered.
        Assert.Equal(["opus", "claude-opus-5-6"], catalog.Merge(claude).Models);
    }
}
