namespace PrivateRag.Infrastructure.SystemStatus;

using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.SystemStatus;

public sealed class OcrStatusService : IOcrStatusService
{
    private readonly OcrOptions _options;
    private readonly IOcrEngine _ocrEngine;

    public OcrStatusService(IOptions<OcrOptions> options, IOcrEngine ocrEngine)
    {
        _options = options.Value;
        _ocrEngine = ocrEngine;
    }

    public async Task<OcrStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return new OcrStatusDto(false, false, null, _options.Languages, "OCR is disabled (Ocr:Enabled).");
        }

        var info = await _ocrEngine.CheckAsync(cancellationToken);
        return new OcrStatusDto(true, info.Available, info.Version, _options.Languages, info.Message);
    }
}
