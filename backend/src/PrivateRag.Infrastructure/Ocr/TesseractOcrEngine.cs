namespace PrivateRag.Infrastructure.Ocr;

using System.Diagnostics;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;

/// <summary>
/// Runs the local Tesseract command-line tool (ADR-0013): <c>tesseract IMAGE - -l LANG --psm N tsv</c>.
/// The NuGet package ships Windows-only natives, so the tool is called as a process, which works
/// the same on Windows, macOS and Linux. Arguments are passed as a list, never through a shell.
/// </summary>
public sealed class TesseractOcrEngine : IOcrEngine
{
    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(10);

    private readonly OcrOptions _options;
    private readonly IProcessRunner _runner;

    public TesseractOcrEngine(IOptions<OcrOptions> options, IProcessRunner runner)
    {
        _options = options.Value;
        _options.Validate();
        _runner = runner;
    }

    public async Task<OcrResult> ReadAsync(string absoluteImagePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absoluteImagePath);

        var startInfo = new ProcessStartInfo(_options.ExecutablePath);
        startInfo.ArgumentList.Add(absoluteImagePath);
        startInfo.ArgumentList.Add("-");
        startInfo.ArgumentList.Add("-l");
        startInfo.ArgumentList.Add(_options.Languages);
        startInfo.ArgumentList.Add("--psm");
        startInfo.ArgumentList.Add(_options.PageSegmentationMode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("tsv");

        var result = await _runner.RunAsync(startInfo, TimeSpan.FromSeconds(_options.TimeoutSecondsPerPage), cancellationToken);
        if (result.ExitCode != 0)
        {
            // Tesseract reports problems on stderr; keep only the first line and never the image path.
            var reason = result.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            throw new InvalidOperationException($"OCR failed with exit code {result.ExitCode}{(string.IsNullOrEmpty(reason) ? "." : ": " + reason)}");
        }

        return TesseractTsvParser.Parse(result.StandardOutput);
    }

    public async Task<OcrEngineInfo> CheckAsync(CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo(_options.ExecutablePath);
        startInfo.ArgumentList.Add("--version");

        try
        {
            var result = await _runner.RunAsync(startInfo, VersionTimeout, cancellationToken);
            if (result.ExitCode != 0)
            {
                return new OcrEngineInfo(false, null, "The OCR tool did not answer its version check.");
            }

            var version = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .FirstOrDefault(line => line.StartsWith("tesseract", StringComparison.OrdinalIgnoreCase));
            return new OcrEngineInfo(true, version, null);
        }
        catch (OcrUnavailableException)
        {
            return new OcrEngineInfo(false, null, "The OCR tool is not installed or not on PATH.");
        }
        catch (OcrTimeoutException)
        {
            return new OcrEngineInfo(false, null, "The OCR tool did not answer its version check in time.");
        }
    }
}
