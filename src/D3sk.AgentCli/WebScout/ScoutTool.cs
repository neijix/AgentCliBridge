using System.Globalization;
using System.Text.RegularExpressions;

namespace D3sk.AgentCli.WebScout;

/// <summary>
/// The web scout a host brings: every name the library needs to find it, brief the agent about it and
/// recognize its calls. The library names no scout of its own; building one validates each value, since they
/// end up in permission rules, a launcher shim and a settings document. The command is matched as a substring of a
/// shell line (fail closed), so it must be at least 3 characters; even then it also matches inside a longer word of
/// another command, an accepted limitation.
/// </summary>
public sealed partial record ScoutTool
{
    /// <summary>A tool; every value is checked.</summary>
    /// <param name="command">The scout's shell command (also the shim name and the shim's Python module default); <c>^[a-z0-9][a-z0-9._-]*$</c> without empty dot-separated labels, 3 to 63 characters.</param>
    /// <param name="displayName">How prompts and messages name the scout; no control character and no quote.</param>
    /// <param name="mcpServer">The leftover MCP server name whose <c>search</c> and <c>fetch</c> tools are denied; <c>^[a-z0-9][a-z0-9_-]*$</c> (Claude Code turns any other character of a server name into an underscore, so a dot would never match).</param>
    /// <param name="checkoutFolder">The checkout's folder name under the code roots; <c>^[A-Za-z0-9][A-Za-z0-9._-]*$</c>.</param>
    /// <param name="module">The scout's Python module, a folder under the checkout's <c>src</c>; same shape as <paramref name="command"/>.</param>
    /// <param name="folderEnv">The environment variable that names the checkout folder; <c>^[A-Z][A-Z0-9_]*$</c>.</param>
    /// <param name="socketEnv">The environment variable that names the scout's user-only socket; same shape as <paramref name="folderEnv"/>.</param>
    /// <param name="keychainEntry">The keychain entry that holds the scout's key; no control character and no quote.</param>
    /// <exception cref="ArgumentException">A value is empty or has a shape its pattern refuses.</exception>
    public ScoutTool(
        string command,
        string displayName,
        string mcpServer,
        string checkoutFolder,
        string module,
        string folderEnv,
        string socketEnv,
        string keychainEntry)
    {
        Command = Check(command, CommandName(), nameof(command));
        DisplayName = CheckText(displayName, nameof(displayName));
        McpServer = Check(mcpServer, Mcp(), nameof(mcpServer));
        CheckoutFolder = Check(checkoutFolder, Folder(), nameof(checkoutFolder));
        Module = Check(module, Lower(), nameof(module));
        FolderEnv = Check(folderEnv, EnvName(), nameof(folderEnv));
        SocketEnv = Check(socketEnv, EnvName(), nameof(socketEnv));
        KeychainEntry = CheckText(keychainEntry, nameof(keychainEntry));
    }

    /// <summary>The scout's shell command; the shim is named after it.</summary>
    public string Command { get; }

    /// <summary>How prompts and messages name the scout.</summary>
    public string DisplayName { get; }

    /// <summary>The leftover MCP server name.</summary>
    public string McpServer { get; }

    /// <summary>The checkout's folder name.</summary>
    public string CheckoutFolder { get; }

    /// <summary>The scout's Python module.</summary>
    public string Module { get; }

    /// <summary>The environment variable that names the checkout folder.</summary>
    public string FolderEnv { get; }

    /// <summary>The environment variable that names the scout's user-only socket.</summary>
    public string SocketEnv { get; }

    /// <summary>The keychain entry that holds the scout's key.</summary>
    public string KeychainEntry { get; }

    private static string Check(string value, Regex pattern, string name) =>
        value is not null && pattern.IsMatch(value) ? value : throw new ArgumentException($"'{value}' is not an accepted {name}", name);

    // Control, format (bidi overrides, zero-width) and line or paragraph separator characters hide or break text.
    private static bool IsForbidden(char c) =>
        char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    internal static string CheckText(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(c => IsForbidden(c) || c is '"' or '\'' or '`' or (char)92))
        {
            throw new ArgumentException($"{name} must be text without control characters or quotes", name);
        }
        return value;
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9._-]*\z")]
    private static partial Regex Lower();

    // Dot-separated non-empty labels, at most 63 characters: the command also forms a URI host (`<command>.local`).
    [GeneratedRegex(@"^(?=.{3,63}\z)[a-z0-9][a-z0-9_-]*(\.[a-z0-9][a-z0-9_-]*)*\z")]
    private static partial Regex CommandName();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]*\z")]
    private static partial Regex Mcp();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*\z")]
    private static partial Regex Folder();

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]*\z")]
    private static partial Regex EnvName();
}
