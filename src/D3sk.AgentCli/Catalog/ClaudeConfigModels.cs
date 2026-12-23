using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace D3sk.AgentCli.Catalog;

/// <summary>
/// The Claude models Claude Code itself knows, read from its own config file (<c>.claude.json</c>):
/// Claude Code has no listing command, but it keeps a price for every model its service offers
/// (<c>additionalModelCostsCache</c>) and the extra entries of its <c>/model</c> menu
/// (<c>additionalModelOptionsCache</c>), both refreshed by the CLI. Only the newest id of each family
/// (<c>claude-opus-5-6</c>, <c>claude-fable-5-2</c>, …) is offered; dated snapshots are not.
/// The file is read only, never written.
/// </summary>
public static partial class ClaudeConfigModels
{
    /// <summary>The file's name, in <c>CLAUDE_CONFIG_DIR</c> or the home folder.</summary>
    public const string FileName = ".claude.json";

    // claude-<family>-<major>[-<minor>]; a minor of one or two digits, so a date (20251001) is not one.
    [GeneratedRegex(@"^claude-([a-z]+)-(\d{1,3})(?:-(\d{1,2}))?\z")]
    private static partial Regex IdRx();

    /// <summary>
    /// Where Claude Code keeps its config for <paramref name="env"/>: <c>CLAUDE_CONFIG_DIR</c> when it
    /// is set there (else in the process environment), else the home folder.
    /// </summary>
    /// <param name="env">The variables the CLI runs with (an account's), or null for the process's.</param>
    /// <param name="home">The home folder; null reads the profile folder.</param>
    public static string ConfigPath(IReadOnlyDictionary<string, string>? env = null, string? home = null)
    {
        var dir = env is null
            ? Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")
            : env.GetValueOrDefault("CLAUDE_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(dir))
        {
            return Path.Combine(dir.Trim(), FileName);
        }
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, FileName);
    }

    /// <summary>The newest model of each family in the file at <paramref name="path"/>; empty when it is missing or unreadable.</summary>
    public static IReadOnlyList<string> Read(string path)
    {
        try
        {
            return Newest(JsonNode.Parse(File.ReadAllText(path)));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>The newest model of each family Claude Code's config names, families in alphabetical order.</summary>
    public static IReadOnlyList<string> Newest(JsonNode? config)
    {
        var newest = new SortedDictionary<string, (int Major, int Minor, string Id)>(StringComparer.Ordinal);
        foreach (var id in Named(config))
        {
            var match = IdRx().Match(id);
            if (!match.Success)
            {
                continue;
            }
            var family = match.Groups[1].Value;
            var major = int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            var minor = match.Groups[3].Success ? int.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture) : -1;
            if (!newest.TryGetValue(family, out var best) || (major, minor).CompareTo((best.Major, best.Minor)) > 0)
            {
                newest[family] = (major, minor, id);
            }
        }
        return newest.Values.Select(v => v.Id).ToList();
    }

    private static IEnumerable<string> Named(JsonNode? config)
    {
        if (config is not JsonObject root)
        {
            yield break;
        }
        if (root["additionalModelCostsCache"] is JsonObject costs)
        {
            foreach (var (id, _) in costs)
            {
                yield return id;
            }
        }
        if (root["additionalModelOptionsCache"] is JsonArray options)
        {
            foreach (var option in options)
            {
                if (option is JsonObject entry && entry["value"] is JsonValue value && value.TryGetValue<string>(out var id))
                {
                    yield return id;
                }
            }
        }
    }
}
