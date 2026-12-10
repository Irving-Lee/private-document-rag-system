using Microsoft.AspNetCore.Mvc;

namespace PrivateRag.Api.Controllers;

public sealed class UploadDocumentRequest
{
    [FromForm(Name = "file")]
    public IFormFile? File { get; set; }
}
