using System.Text;
using D3sk.AgentCli.Control;
using D3sk.AgentCli.Host;
using D3sk.AgentCli.Runner;

namespace D3sk.AgentCli.Tests.Runner;

/// <summary>
/// A CLI that writes more than a pipe holds before it reads its stdin, given a prompt longer than a pipe holds. Claude Code
/// 2.1.340 does both: its SessionStart hook events (5.5 KB) come before it reads the first message, and a resumed chat's
/// prompt carries the messages the CLI has not seen. The runner wrote the prompt on the path that drains stdout, so the two
/// waited on each other forever, and every later message or Stop waited behind them. These run on all three OSes (a
/// batch file on Windows, a shell script elsewhere).
/// </summary>
public sealed class StdinBeforeStdoutTests : IDisposable
{
    private const int Size = 200_000; // past any OS's pipe buffer (Linux 64 KiB, Windows 4 KiB)
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly string _folder = Directory.CreateTempSubdirectory("d3sk-stdin-").FullName;

    public StdinBeforeStdoutTests() =>
        File.WriteAllText(Path.Combine(_folder, "big.txt"), new string('x', Size) + "\n", new UTF8Encoding(false));

    public void Dispose()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(_folder, true);
                return;
            }
            catch (IOException) when (attempt < 60)
            {
                Thread.Sleep(100); // a fake CLI that just ended may hold its folder a moment (Windows)
            }
        }
    }

    [Fact]
    public async Task A_live_prompt_longer_than_the_pipe_reaches_a_cli_that_writes_first()
    {
        var input = new TurnInput();
        var live = LiveTurn.For(input, "claude")!;
        live.Start(new string('p', Size));
        var events = await Run(Fake(
            "cat big.txt; read L; echo got:${#L}",
            "type big.txt\r\nset /p L=\r\necho got"), live.Stdin);

        var lines = events.OfType<ChildLine>().Select(l => l.Text.Trim()).ToList();
        Assert.Equal(Size, lines[0].Length);
        Assert.StartsWith("got", lines[1]);
        Assert.Equal(0, Assert.IsType<ChildExited>(events[^1]).ExitCode);
    }

    [Fact]
    public async Task A_message_said_while_the_prompt_waits_does_not_block_the_turn()
    {
        var input = new TurnInput();
        var live = LiveTurn.For(input, "claude")!;
        live.Start(new string('p', Size));
        var command = Fake("cat big.txt; read L; echo got", "type big.txt\r\nset /p L=\r\necho got");
        var events = new List<ChildEvent>();
        var said = Task.CompletedTask;
        var run = async () =>
        {
            await foreach (var e in ChildTurn.RunAsync(command with { LiveInput = live.Stdin }, Options(), Token()))
            {
                events.Add(e);
                if (events.Count == 1)
                {
                    said = Task.Run(() => input.Say("a later message"), Token()); // the host's Say, from its own thread
                }
            }
        };
        await Task.Run(run, Token()).WaitAsync(Bound, Token());
        await said.WaitAsync(Bound, Token());
        Assert.Equal(0, Assert.IsType<ChildExited>(events[^1]).ExitCode);
    }

    [Fact]
    public async Task Stdin_text_longer_than_the_pipe_reaches_a_cli_that_writes_first()
    {
        var command = Fake("cat big.txt; cat >/dev/null; echo done", "type big.txt\r\nmore >nul\r\necho done") with
        {
            StdinText = new string('p', Size),
        };
        var events = await Run(command, null);

        var lines = events.OfType<ChildLine>().Select(l => l.Text.Trim()).ToList();
        Assert.Equal(["done"], lines.Skip(1));
        Assert.Equal(0, Assert.IsType<ChildExited>(events[^1]).ExitCode);
    }

    [Fact]
    public async Task Stop_ends_a_turn_whose_prompt_the_cli_never_reads()
    {
        var input = new TurnInput();
        var live = LiveTurn.For(input, "claude")!;
        live.Start(new string('p', Size));
        var command = Fake("echo up; sleep 60", "echo up\r\nping -n 61 127.0.0.1 >nul") with { LiveInput = live.Stdin };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token());
        var run = async () =>
        {
            await foreach (var e in ChildTurn.RunAsync(command, Options(), stop.Token))
            {
                await stop.CancelAsync(); // the CLI is up and has not read a byte of its prompt
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(run, Token()).WaitAsync(Bound, Token()));
        Assert.False(live.Stdin.WriteLine("after the stop")); // the runner closed the child's stdin with the turn

        // What AgentTurn does when the turn ends: it returns even while the prompt's hook may still be on its way.
        await Task.Run(live.Dispose, Token()).WaitAsync(Bound, Token());
        Assert.False(input.Say("after the stop"));
    }

    private static CancellationToken Token() => TestContext.Current.CancellationToken;

    private static ChildRunOptions Options() => new()
    {
        ExitGrace = TimeSpan.FromMilliseconds(300),
        ExitPoll = TimeSpan.FromMilliseconds(50),
    };

    private async Task<List<ChildEvent>> Run(ChildCommand command, ChildInput? live)
    {
        var events = new List<ChildEvent>();
        var run = async () =>
        {
            await foreach (var e in ChildTurn.RunAsync(command with { LiveInput = live }, Options(), Token()))
            {
                events.Add(e);
            }
        };
        await Task.Run(run, Token()).WaitAsync(Bound, Token()); // off this thread: a deadlock fails here instead of hanging the run
        return events;
    }

    private ChildCommand Fake(string posix, string windows)
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(Path.Combine(_folder, "fake.cmd"), "@echo off\r\n" + windows + "\r\n");
            var system = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
            return new ChildCommand
            {
                FileName = Environment.GetEnvironmentVariable("ComSpec") ?? Path.Combine(system, "System32", "cmd.exe"),
                Arguments = ["/d", "/c", "fake.cmd"],
                WorkingDirectory = _folder,
                Environment = new Dictionary<string, string> { ["SystemRoot"] = system, ["PATH"] = Path.Combine(system, "System32") },
            };
        }
        File.WriteAllText(Path.Combine(_folder, "fake.sh"), posix + "\n");
        return new ChildCommand
        {
            FileName = "/bin/sh",
            Arguments = ["fake.sh"],
            WorkingDirectory = _folder,
            Environment = new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" },
        };
    }
}
