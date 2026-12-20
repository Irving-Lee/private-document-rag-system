namespace PrivateRag.Api.Controllers;

using Microsoft.AspNetCore.Mvc;

public sealed class UploadDocumentRequest
{
    [FromForm(Name = "file")]
    public IFormFile? File { get; set; }

    /// <summary>Optional document type (Tax, Medical, Insurance, Lease, Contract, Manual, Other).</summary>
    [FromForm(Name = "docType")]
    public string? DocType { get; set; }

    /// <summary>Optional comma-separated tags.</summary>
    [FromForm(Name = "tags")]
    public string? Tags { get; set; }

    /// <summary>Optional document date in yyyy-MM-dd format.</summary>
    [FromForm(Name = "documentDate")]
    public string? DocumentDate { get; set; }
}
