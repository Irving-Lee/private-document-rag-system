namespace PrivateRag.Api.Controllers;

using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Documents;

[ApiController]
[Route("api/documents")]
public sealed class DocumentsController : ControllerBase
{
    private const int MaxUploadBytes = 10 * 1024 * 1024;
    private const long MultipartLimitBytes = MaxUploadBytes + (2L * 1024 * 1024);

    private readonly IDocumentService _documentService;

    public DocumentsController(IDocumentService documentService)
    {
        _documentService = documentService;
    }

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestFormLimits(MultipartBodyLengthLimit = MultipartLimitBytes)]
    [ProducesResponseType(typeof(DocumentSummaryDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(DocumentSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Upload([FromForm] UploadDocumentRequest request, CancellationToken cancellationToken)
    {
        var file = request.File;

        if (file is null || file.Length == 0)
        {
            throw new DocumentValidationException("A non-empty file is required.");
        }

        var options = ParseUploadOptions(request);
        await using var stream = file.OpenReadStream();

        var result = await _documentService.UploadAsync(stream, file.FileName, file.Length, options, cancellationToken);

        // 200 means the identical file was already stored and was not re-ingested.
        if (result.IsDuplicate)
        {
            return Ok(result.Document);
        }

        return AcceptedAtAction(nameof(GetById), new { id = result.Document.Id }, result.Document);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DocumentSummaryDto>>> GetAll(CancellationToken cancellationToken)
    {
        return Ok(await _documentService.GetAllAsync(cancellationToken));
    }

    [HttpGet("config")]
    public ActionResult<DocumentConfigurationDto> GetConfiguration()
    {
        return Ok(_documentService.GetConfiguration());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<DocumentSummaryDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var document = await _documentService.GetByIdAsync(id, cancellationToken);
        return document is null ? NotFound() : Ok(document);
    }

    [HttpGet("{id:guid}/content")]
    public async Task<ActionResult<DocumentContentDto>> GetContent(Guid id, CancellationToken cancellationToken)
    {
        var content = await _documentService.GetContentAsync(id, cancellationToken);
        return content is null ? NotFound() : Ok(content);
    }

    [HttpPost("{id:guid}/reindex")]
    [ProducesResponseType(typeof(DocumentSummaryDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reindex(Guid id, CancellationToken cancellationToken)
    {
        var document = await _documentService.RequestReindexAsync(id, cancellationToken);
        return AcceptedAtAction(nameof(GetById), new { id = document.Id }, document);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await _documentService.DeleteAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    private static UploadDocumentOptions ParseUploadOptions(UploadDocumentRequest request)
    {
        DateOnly? documentDate = null;

        if (!string.IsNullOrWhiteSpace(request.DocumentDate))
        {
            if (!DateOnly.TryParse(request.DocumentDate, out var parsed))
            {
                throw new DocumentValidationException("Document date must use the format yyyy-MM-dd.");
            }

            documentDate = parsed;
        }

        var tags = string.IsNullOrWhiteSpace(request.Tags)
            ? []
            : request.Tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new UploadDocumentOptions(request.DocType, tags, documentDate, request.CloudAllowed);
    }
}
