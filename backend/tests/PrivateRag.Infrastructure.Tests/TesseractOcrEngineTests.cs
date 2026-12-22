namespace PrivateRag.Infrastructure.Tests;

using System.Diagnostics;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Infrastructure.Ocr;

public sealed class TesseractTsvParserTests
{
    // Real Tesseract 5 TSV layout: header, one row per structural level, words at level 5.
    private const string Tsv =
        "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n" +
        "1\t1\t0\t0\t0\t0\t0\t0\t1000\t500\t-1\t\n" +
        "2\t1\t1\t0\t0\t0\t100\t50\t800\t100\t-1\t\n" +
        "4\t1\t1\t1\t0\t0\t100\t50\t800\t30\t-1\t\n" +
        "5\t1\t1\t1\t1\t1\t100\t50\t60\t20\t96.5\tPolicy\n" +
        "5\t1\t1\t1\t1\t2\t500\t50\t60\t20\t95.0\tExcess\n" +
        "4\t1\t1\t1\t0\t0\t100\t100\t800\t30\t-1\t\n" +
        "5\t1\t1\t1\t2\t1\t100\t100\t40\t20\t88\tHome\n" +
        "5\t1\t1\t1\t2\t2\t500\t100\t40\t20\t-1\t\n";

    [Fact]
    public void Parse_ReadsWordsBoxesAndConfidence()
    {
        var result = TesseractTsvParser.Parse(Tsv);

        Assert.Equal(["Policy", "Excess", "Home"], result.Words.Select(word => word.Text));
        var policy = result.Words[0];
        Assert.Equal((100, 50, 60, 20), (policy.Left, policy.Top, policy.Width, policy.Height));
        Assert.Equal(96.5, policy.Confidence);
        Assert.Equal(93.2, result.Confidence!.Value, precision: 1);
        Assert.Equal("Policy Excess\nHome", result.Text);
    }

    [Fact]
    public void Parse_EmptyOrHeaderOnly_ReturnsNoWords()
    {
        var result = TesseractTsvParser.Parse("level\tpage_num\n");

        Assert.Empty(result.Words);
        Assert.Null(result.Confidence);
        Assert.Equal(string.Empty, result.Text);
    }

    [Fact]
    public void Parse_WordTextWithSpaces_IsKept()
    {
        var tsv = "5\t1\t1\t1\t1\t1\t0\t0\t10\t10\t90\t12.50 euro\n";

        Assert.Equal("12.50 euro", Assert.Single(TesseractTsvParser.Parse(tsv).Words).Text);
    }
}

public sealed class TesseractOcrEngineTests
{
    private sealed class FakeRunner : IProcessRunner
    {
        public ProcessStartInfo? StartInfo { get; private set; }

        public ProcessResult Result { get; set; } = new(0, string.Empty, string.Empty);

        public Exception? Throws { get; set; }

        public Task<ProcessResult> RunAsync(ProcessStartInfo startInfo, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            StartInfo = startInfo;
            return Throws is null ? Task.FromResult(Result) : Task.FromException<ProcessResult>(Throws);
        }
    }

    private static TesseractOcrEngine Engine(FakeRunner runner, OcrOptions? options = null) =>
        new(Options.Create(options ?? new OcrOptions()), runner);

    [Fact]
    public async Task ReadAsync_CallsTesseractWithTsvOutputAndParsesIt()
    {
        var runner = new FakeRunner { Result = new ProcessResult(0, "5\t1\t1\t1\t1\t1\t0\t0\t10\t10\t91\tHello\n", string.Empty) };

        var result = await Engine(runner).ReadAsync("/tmp/image.png");

        var arguments = runner.StartInfo!.ArgumentList.ToArray();
        Assert.Equal("tesseract", runner.StartInfo.FileName);
        Assert.Equal(["/tmp/image.png", "-", "-l", "eng", "--psm", "6", "tsv"], arguments);
        Assert.False(runner.StartInfo.UseShellExecute);
        Assert.Equal("Hello", Assert.Single(result.Words).Text);
    }

    [Fact]
    public async Task ReadAsync_NonZeroExit_ThrowsWithFirstErrorLineOnly()
    {
        var runner = new FakeRunner { Result = new ProcessResult(1, string.Empty, "Error opening data file /usr/share/tessdata/xxx.traineddata\nmore\n") };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Engine(runner).ReadAsync("/tmp/image.png"));

        Assert.Contains("exit code 1", exception.Message);
        Assert.Contains("Error opening data file", exception.Message);
        Assert.DoesNotContain("more", exception.Message);
        Assert.DoesNotContain("/tmp/image.png", exception.Message);
    }

    [Fact]
    public async Task ReadAsync_MissingToolAndTimeout_Propagate()
    {
        await Assert.ThrowsAsync<OcrUnavailableException>(() => Engine(new FakeRunner { Throws = new OcrUnavailableException("x") }).ReadAsync("/tmp/a.png"));
        await Assert.ThrowsAsync<OcrTimeoutException>(() => Engine(new FakeRunner { Throws = new OcrTimeoutException("y") }).ReadAsync("/tmp/a.png"));
    }

    [Fact]
    public async Task ReadAsync_UsesConfiguredLanguageAndPsm()
    {
        var runner = new FakeRunner();
        var options = new OcrOptions { Languages = "eng+deu", PageSegmentationMode = 4 };

        await Engine(runner, options).ReadAsync("/tmp/a.png");

        Assert.Equal(["-l", "eng+deu", "--psm", "4"], runner.StartInfo!.ArgumentList.Skip(2).Take(4));
    }

    [Fact]
    public async Task CheckAsync_AvailableAndMissing()
    {
        var available = await Engine(new FakeRunner { Result = new ProcessResult(0, "tesseract 5.3.4\n leptonica-1.82.0\n", string.Empty) }).CheckAsync();
        var missing = await Engine(new FakeRunner { Throws = new OcrUnavailableException("not found") }).CheckAsync();
        var failing = await Engine(new FakeRunner { Result = new ProcessResult(2, string.Empty, "boom") }).CheckAsync();

        Assert.True(available.Available);
        Assert.Equal("tesseract 5.3.4", available.Version);
        Assert.False(missing.Available);
        Assert.Contains("not installed", missing.Message);
        Assert.False(failing.Available);
    }
}

/// <summary>Runs real short-lived processes (Linux/macOS only, as the test runner).</summary>
public sealed class ProcessRunnerTests
{
    private static ProcessStartInfo Sh(string arguments) =>
        new(OperatingSystem.IsWindows() ? "cmd" : "sh") { ArgumentList = { OperatingSystem.IsWindows() ? "/c" : "-c", arguments } };

    [Fact]
    public async Task RunAsync_ReturnsOutputAndExitCode()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await new ProcessRunner().RunAsync(Sh("echo out; echo err 1>&2; exit 3"), TimeSpan.FromSeconds(10));

        Assert.Equal((3, "out", "err"), (result.ExitCode, result.StandardOutput.Trim(), result.StandardError.Trim()));
    }

    [Fact]
    public async Task RunAsync_Timeout_KillsProcessAndThrows()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<OcrTimeoutException>(() =>
            new ProcessRunner().RunAsync(Sh("sleep 30"), TimeSpan.FromSeconds(1)));

        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task RunAsync_MissingExecutable_ThrowsOcrUnavailable()
    {
        var startInfo = new ProcessStartInfo("privaterag-missing-tool-" + Guid.NewGuid().ToString("N"));

        await Assert.ThrowsAsync<OcrUnavailableException>(() =>
            new ProcessRunner().RunAsync(startInfo, TimeSpan.FromSeconds(5)));
    }
}
