using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.SystemStatus;

namespace PrivateRag.Api.Controllers;

[ApiController]
[Route("api/system")]
public sealed class SystemController : ControllerBase
{
    private readonly IDatabaseStatusService _databaseStatusService;
    private readonly IEmbeddingStatusService _embeddingStatusService;
    private readonly IOcrStatusService _ocrStatusService;
    private readonly ChatOptions _chatOptions;
    private readonly IPrivacyStatusService _privacyStatusService;
    private readonly IChatModel? _chatModel;
    private readonly IEncryptionStatusService _encryptionStatusService;
    private readonly IStorageCheckService _storageCheckService;

    public SystemController(
        IDatabaseStatusService databaseStatusService,
        IEmbeddingStatusService embeddingStatusService,
        IOcrStatusService ocrStatusService,
        ChatOptions chatOptions,
        IEnumerable<IChatModel> chatModels,
        IPrivacyStatusService privacyStatusService,
        IEncryptionStatusService encryptionStatusService,
        IStorageCheckService storageCheckService)
    {
        _databaseStatusService = databaseStatusService;
        _embeddingStatusService = embeddingStatusService;
        _ocrStatusService = ocrStatusService;
        _chatOptions = chatOptions;
        _chatModel = chatModels.SingleOrDefault();
        _privacyStatusService = privacyStatusService;
        _encryptionStatusService = encryptionStatusService;
        _storageCheckService = storageCheckService;
    }

    [HttpGet("database-status")]
    public async Task<ActionResult<DatabaseStatusResult>> GetDatabaseStatus(CancellationToken cancellationToken)
    {
        var result = await _databaseStatusService.GetStatusAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>Embedding configuration and a live provider probe. Never includes the API key.</summary>
    [HttpGet("embedding-status")]
    [ProducesResponseType(typeof(EmbeddingStatusDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<EmbeddingStatusDto>> GetEmbeddingStatus(CancellationToken cancellationToken)
    {
        var result = await _embeddingStatusService.GetStatusAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>OCR configuration and a live check of the Tesseract tool (ADR-0013). Never includes paths.</summary>
    [HttpGet("ocr-status")]
    [ProducesResponseType(typeof(OcrStatusDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OcrStatusDto>> GetOcrStatus(CancellationToken cancellationToken)
    {
        var result = await _ocrStatusService.GetStatusAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>Privacy mode and whether embedding and answers stay on this machine (ADR-0015).</summary>
    [HttpGet("privacy-status")]
    [ProducesResponseType(typeof(PrivacyStatusDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PrivacyStatusDto>> GetPrivacyStatus(CancellationToken cancellationToken)
    {
        var result = await _privacyStatusService.GetStatusAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>Encryption of stored files: counts only, never the key (ADR-0006).</summary>
    [HttpGet("encryption-status")]
    [ProducesResponseType(typeof(EncryptionStatusDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<EncryptionStatusDto>> GetEncryptionStatus(CancellationToken cancellationToken)
    {
        return Ok(await _encryptionStatusService.GetStatusAsync(cancellationToken));
    }

    /// <summary>FR-7 housekeeping: documents whose file is missing and stored files without a document.</summary>
    [HttpGet("storage-check")]
    [ProducesResponseType(typeof(StorageCheckDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<StorageCheckDto>> GetStorageCheck(CancellationToken cancellationToken)
    {
        return Ok(await _storageCheckService.CheckAsync(cancellationToken));
    }

    /// <summary>Answer model configuration and a live probe; reachable is null when disabled.</summary>
    [HttpGet("llm-status")]
    [ProducesResponseType(typeof(LlmStatusDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<LlmStatusDto>> GetLlmStatus(CancellationToken cancellationToken)
    {
        var reachable = _chatModel is null ? (bool?)null : await _chatModel.CheckHealthAsync(cancellationToken);
        return Ok(new LlmStatusDto(_chatOptions.Enabled, _chatOptions.Model, _chatOptions.ResolveEndpoint(), reachable));
    }
}

public sealed record LlmStatusDto(bool Enabled, string Model, string Endpoint, bool? Reachable);
