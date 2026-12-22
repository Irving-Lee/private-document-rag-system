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
    private readonly ChatOptions _chatOptions;
    private readonly IChatModel? _chatModel;

    public SystemController(
        IDatabaseStatusService databaseStatusService,
        IEmbeddingStatusService embeddingStatusService,
        ChatOptions chatOptions,
        IEnumerable<IChatModel> chatModels)
    {
        _databaseStatusService = databaseStatusService;
        _embeddingStatusService = embeddingStatusService;
        _chatOptions = chatOptions;
        _chatModel = chatModels.SingleOrDefault();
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
