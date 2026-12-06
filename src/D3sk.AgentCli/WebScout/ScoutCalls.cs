using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace D3sk.AgentCli.WebScout;

/// <summary>
/// The one recognizer of a web-scout call among tool calls, shared by the turn policy and the security layer:
/// the shell command <c>&lt;command&gt; search|status|fetch</c> (or a leftover MCP server) of the host's <see cref="ScoutTool"/>.
/// With no tool nothing is recognized as a plain scout call; only the name-independent checks remain.
/// Recognition only; the scout client lives elsewhere.
/// </summary>
internal static partial class ScoutCalls
{
    private const string ShellTool = "Bash";
    private const string PunctuationChars = "();<>|&";
    private const string RiskyOption = "--allow-risky";
    private static readonly string[] FetchValueOptions = ["--offset", "--profile", "--human-action"];

    /// <summary>The command of a <c>Bash</c> tool call; null for another tool or a missing command.</summary>
    internal static string? ShellCommand(string name, JsonNode? arguments) =>
        name == ShellTool && arguments is JsonObject obj && obj["command"] is JsonValue v && v.TryGetValue<string>(out var c) ? c : null;

    /// <summary>
    /// True when the command text names a scout (the generic word <c>webscout</c> or the host's command) or the
    /// <c>--allow-risky</c> option, quotes and backslashes removed.
    /// </summary>
    internal static bool InvokesScout(string command, ScoutTool? tool)
    {
        var text = Quoting().Replace(command, "").ToLowerInvariant();
        return text.Contains("webscout", StringComparison.Ordinal) || text.Contains(RiskyOption[2..], StringComparison.Ordinal)
            || (tool is not null && CommandWord(tool.Command).IsMatch(text));
    }

    // The command as a word: at the start, or after whitespace, `/` or a separator; then whitespace, a separator or the end.
    // A short command (`s`) is not found inside `ls --all`.
    private static Regex CommandWord(string command) =>
        new($"(?:^|[\\s/;|&(]){Regex.Escape(command)}(?:$|[\\s;|&)<>])", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>A tool call that reads a page through the scout (shell form, or a leftover MCP server).</summary>
    internal static bool IsFetchCall(string name, JsonNode? arguments, ScoutTool? tool)
    {
        if (tool is null)
        {
            return false;
        }
        if (name == $"mcp__{tool.McpServer}__fetch")
        {
            return true;
        }
        var words = Words(ShellCommand(name, arguments) ?? "", tool);
        return words is { Count: >= 2 } && words[1] == "fetch";
    }

    /// <summary>A leftover MCP <c>fetch</c> tool of any server whose name holds <c>webscout</c>; needs no tool.</summary>
    internal static bool IsGenericMcpFetch(string name) =>
        name.StartsWith("mcp__", StringComparison.Ordinal) && name.EndsWith("__fetch", StringComparison.Ordinal)
        && name.Contains("webscout", StringComparison.OrdinalIgnoreCase);

    /// <summary>The subcommand of exactly one plain scout call; null when the command is not one.</summary>
    internal static string? PlainVerb(string command, ScoutTool? tool) => Words(command, tool) is { Count: >= 2 } words ? words[1] : null;

    /// <summary>Exactly one plain <c>&lt;command&gt; search …</c> without <c>--allow-risky</c>.</summary>
    internal static bool IsPlainSearch(string command, ScoutTool? tool) => IsPlain(command, tool, "search", 2);

    /// <summary>Exactly one plain <c>&lt;command&gt; status</c> without <c>--allow-risky</c>.</summary>
    internal static bool IsPlainStatus(string command, ScoutTool? tool) => IsPlain(command, tool, "status", 2);

    /// <summary>Exactly one plain <c>&lt;command&gt; fetch &lt;url&gt;</c> without <c>--allow-risky</c>.</summary>
    internal static bool IsPlainFetch(string command, ScoutTool? tool) => IsPlain(command, tool, "fetch", 3);

    private static bool IsPlain(string command, ScoutTool? tool, string verb, int minimum) =>
        Words(command, tool) is { } words && words.Count >= minimum && words[1] == verb && !words.Skip(2).Any(IsRiskyOption);

    // argparse takes any unambiguous prefix (--allow) and --allow-risky=...
    private static bool IsRiskyOption(string word)
    {
        var name = word.Split('=', 2)[0];
        return name.StartsWith("--a", StringComparison.Ordinal) && RiskyOption.StartsWith(name, StringComparison.Ordinal);
    }

    /// <summary>The url a plain scout fetch command reads; "" when it is not one.</summary>
    internal static string FetchUrl(string command, ScoutTool? tool)
    {
        var words = Words(command, tool);
        if (words is not { Count: >= 3 } || words[1] != "fetch")
        {
            return "";
        }
        var skip = false;
        foreach (var word in words.Skip(2))
        {
            if (skip)
            {
                skip = false;
            }
            else if (FetchValueOptions.Contains(word))
            {
                skip = true;
            }
            else if (!word.StartsWith('-'))
            {
                return word;
            }
        }
        return "";
    }

    /// <summary>The words of a command that is one plain scout call; null otherwise (no <c>$</c>, backtick, line break, shell operator).</summary>
    internal static List<string>? Words(string command, ScoutTool? tool)
    {
        if (tool is null || command.IndexOfAny(['$', '`', '\n', '\r']) >= 0)
        {
            return null;
        }
        var words = Split(command);
        if (words is null || words.Count == 0 || words[0] != tool.Command)
        {
            return null;
        }
        return words.Any(w => w.Length > 0 && w.All(PunctuationChars.Contains)) ? null : words;
    }

    /// <summary>A POSIX shell word split (quotes, backslashes), with an operator run split off as its own word; null when quotes are unbalanced.</summary>
    internal static List<string>? Split(string s)
    {
        var words = new List<string>();
        var cur = new StringBuilder();
        var inWord = false;
        void Flush()
        {
            if (inWord)
            {
                words.Add(cur.ToString());
            }
            cur.Clear();
            inWord = false;
        }
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (char.IsWhiteSpace(ch))
            {
                Flush();
            }
            else if (PunctuationChars.Contains(ch))
            {
                Flush();
                var j = i;
                while (j < s.Length && PunctuationChars.Contains(s[j]))
                {
                    j++;
                }
                words.Add(s[i..j]);
                i = j - 1;
            }
            else if (ch == '\\')
            {
                if (++i >= s.Length)
                {
                    return null;
                }
                cur.Append(s[i]);
                inWord = true;
            }
            else if (ch is '\'' or '"')
            {
                inWord = true;
                var end = Quoted(s, i, cur);
                if (end < 0)
                {
                    return null;
                }
                i = end;
            }
            else
            {
                cur.Append(ch);
                inWord = true;
            }
        }
        Flush();
        return words;
    }

    /// <summary>Appends the quoted text opening at <paramref name="open"/>; the index of the closing quote, or -1.</summary>
    private static int Quoted(string s, int open, StringBuilder cur)
    {
        var quote = s[open];
        for (var i = open + 1; i < s.Length; i++)
        {
            if (s[i] == quote)
            {
                return i;
            }
            if (quote == '"' && s[i] == '\\' && i + 1 < s.Length && s[i + 1] is '"' or '\\')
            {
                i++;
            }
            cur.Append(s[i]);
        }
        return -1;
    }

    [GeneratedRegex(@"[""'\\]")]
    private static partial Regex Quoting();
}
