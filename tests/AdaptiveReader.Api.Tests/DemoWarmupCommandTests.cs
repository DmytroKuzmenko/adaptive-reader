using System.Diagnostics;

namespace AdaptiveReader.Api.Tests;

/// <summary>
/// The <c>--demo-warmup</c> command itself (MVP_SPEC S17), run as a process. The database address is unreachable, so
/// these need no container, and a refusal proves that nothing was read or written.
/// </summary>
public sealed class DemoWarmupCommandTests
{
    [Theory]
    [InlineData("Fake", "Fake")]
    [InlineData("Fake", "Soniox")]
    [InlineData("OpenRouter", "Fake")]
    public async Task The_warm_up_refuses_fake_providers(string explanation, string speech)
    {
        var (exitCode, output) = await RunWarmUpAsync(explanation, speech);

        Assert.True(exitCode == 2, $"Exit code {exitCode}. Output:\n{output}");
        Assert.Contains("--allow-fake-providers", output);
    }

    [Fact]
    public async Task Fake_providers_can_be_allowed_explicitly()
    {
        var (exitCode, output) = await RunWarmUpAsync("Fake", "Fake", "--allow-fake-providers");

        // Past the check, it fails only because there is no database.
        Assert.NotEqual(0, exitCode);
        Assert.NotEqual(2, exitCode);
        Assert.Contains("127.0.0.1:1", output);
    }

    private static async Task<(int ExitCode, string Output)> RunWarmUpAsync(string explanation, string speech, params string[] extra)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string[] arguments =
        [
            Path.Combine(AppContext.BaseDirectory, "AdaptiveReader.Api.dll"),
            "--demo-warmup",
            "--environment=Production",
            "--ConnectionStrings:Default=Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused",
            "--Auth:Password=x",
            "--Demo:Enabled=false",
            $"--Providers:Explanation:Type={explanation}",
            "--Providers:Explanation:Model=vendor/model",
            "--Providers:Explanation:ApiKey=not-a-key",
            $"--Providers:Speech:Type={speech}",
            "--Providers:Speech:ApiKey=not-a-key",
            "--Providers:Speech:Voices:de=VoiceDe",
            "--Providers:Speech:Voices:en=VoiceEn",
            .. extra,
        ];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }

        return (process.ExitCode, await stdout + await stderr);
    }
}
