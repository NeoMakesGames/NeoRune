using System.Diagnostics;
using Xunit;

namespace NeoRune.Tests;
public class WebTransportTests
{
    [Fact]
    public async Task BrowserTransportProtocolPasses()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var start = new ProcessStartInfo("node") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(Path.Combine(root, "tests", "web-transport.cjs"));
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("Browser protocol test timed out"); }
        var output = await stdout; var error = await stderr;
        Assert.True(process.ExitCode == 0, output + error);
        Assert.Contains("PASS web transport", output);
    }
}
