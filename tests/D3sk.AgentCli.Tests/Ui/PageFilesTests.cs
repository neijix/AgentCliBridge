namespace D3sk.AgentCli.Tests.Ui;

/// <summary>
/// The package ships the 19 page files the consuming hub serves at /acb. Each is byte-identical
/// to the file at AgentCliBridge rev a379df29 (branch python-d3skhand, agent_cli_bridge/ui/), except
/// composer.js and composer_menu.js, which differ from it only by one wording: "the web scout"
/// where the original named the tool.
/// </summary>
public class PageFilesTests
{
    private static readonly (string Name, string Sha256)[] Expected =
    [
        ("chatbox.css", "e416822d353ae093ae841926bc3c6a57a47980d678458605d2f0a433c38f4935"),
        ("components.js", "082a58dbd2ae7133fb6fbaeb91dba5c981872bccbd1f9ca4a15aa06eb6e0f132"),
        ("composer.js", "16f60ef6fcd305493db2059f8559b8de40ede2c64505d3e845f0d9b1ef75f0ad"),
        ("composer_menu.js", "35c28acc31cee9ef3c9faecf00bf9cac08b20b818f1f8b22a5df2369d44726f3"),
        ("icons.js", "4122b8c538707fad5ec86e2798478160de9bff48c40ff3f77f61d2ff00c72183"),
        ("model_agents.js", "047b3f76c2d2ae333a555c17002efc25ec0a8f1ff3916bb5fc8cd04610ecadab"),
        ("model_catalog.js", "c4a6a9b55ec4ccc77c2bc6fbdd475b11ac0dbe49c76ec706e3234d40047d1e52"),
        ("model_effort.js", "443df43b18f8248aba5e8dc2678d9dfdeadfdecb3f465379a1f1815a9c687bea"),
        ("model_names.js", "96c342c5503b6b4c1f831c5b5f37215bcd737fab91dbee2e4ec255241cd86755"),
        ("model_picker.js", "5d2fdb85292e5cee9fb0ee5bcffdbe4e78e512f3ed435ee30d9bd68a371c16ca"),
        ("model_ranking.js", "2626c9aa780662346d7a1b1a8e5730a8c46e52ba1c1a5bba42f68c55d16db480"),
        ("model_tags.js", "279ca1842d60ec6d7df76a000e1e033ff58396743eb326bdc2f8451672f48a27"),
        ("models.js", "5279d3534264120debea1c8229d092db4fb621416fafb6d4315edd9421d5510d"),
        ("palette.css", "7ef0b27b5ab22c8a70cd718deeb85e9269454af5e36e20a4859abe5a1cd11f3b"),
        ("permission_modes.js", "b40069932a740719e768e49c3580eaa02fe13dee2501a4cc4ad03c85daeaf24f"),
        ("settings.css", "9fc9c605939ac65c2a5754fdc0319ed975b73e275429a0e90516fdae120dddda"),
        ("settings_agents.js", "17f486c0319cf0d9f9635905f1f0e20db9f9371f4c6f4b0089e74bbc90a49ec2"),
        ("settings_models.js", "973adef476d5f6060b83cea1a923994b7d7279525a4f732c9b6db870034dd7b0"),
        ("stream.js", "1fd07ba3d6ab1fa3d89235b0122845695e76a9b9ac4093eaafd309a6b2478bbb"),
    ];

    private static string UiDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "D3sk.AgentCli.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "D3sk.AgentCli", "ui");
    }

    [Fact]
    public void ShipsExactlyTheNineteenPageFiles()
    {
        var actual = Directory.GetFiles(UiDir()).Select(Path.GetFileName).Order(StringComparer.Ordinal);
        Assert.Equal(Expected.Select(e => e.Name).Order(StringComparer.Ordinal), actual);
        Assert.Equal(19, Expected.Length);
    }

    [Fact]
    public void EveryPageFileIsByteIdenticalToThePinnedRev()
    {
        foreach (var (name, sha) in Expected)
        {
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(UiDir(), name))));
            Assert.True(sha == hash, $"{name} differs from rev a379df2");
        }
    }
}
