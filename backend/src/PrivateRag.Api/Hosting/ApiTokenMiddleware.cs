namespace PrivateRag.Api.Hosting;

using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Vault §8.1 (Phase 13, ADR-0017): every <c>/api</c> request must carry the local API token as
/// <c>Authorization: Bearer &lt;token&gt;</c> (or <c>X-Api-Token: &lt;token&gt;</c>) when <c>Auth:ApiToken</c> is set.
/// Health checks, CORS preflight requests and the Swagger UI page stay open. The token is compared by
/// SHA-256 hash with a fixed-time comparison, so neither its length nor its first bytes leak through timing.
/// </summary>
public sealed class ApiTokenMiddleware
{
    public const string HeaderName = "X-Api-Token";
    public const string BearerPrefix = "Bearer ";
    public const string MissingTokenMessage =
        "An API token is required. Set Auth:ApiToken on the server and enter the same token in the Vault UI (or send 'Authorization: Bearer <token>').";

    private readonly RequestDelegate _next;
    private readonly IProblemDetailsService _problemDetails;
    private readonly byte[]? _expectedHash;

    public ApiTokenMiddleware(RequestDelegate next, Microsoft.Extensions.Options.IOptions<ApiTokenOptions> options, IProblemDetailsService problemDetails)
    {
        ArgumentNullException.ThrowIfNull(options);

        _next = next;
        _problemDetails = problemDetails;
        _expectedHash = options.Value.ResolveToken() is { } token ? Hash(token) : null;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (_expectedHash is null
            || !context.Request.Path.StartsWithSegments("/api")
            || HttpMethods.IsOptions(context.Request.Method))
        {
            await _next(context);
            return;
        }

        if (TryGetToken(context.Request, out var token) && CryptographicOperations.FixedTimeEquals(Hash(token), _expectedHash))
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Bearer realm=\"vault\"";
        await _problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthorized",
                Detail = MissingTokenMessage,
            },
        });
    }

    /// <summary>Reads the token from the Bearer header or <see cref="HeaderName"/>; never logs it.</summary>
    public static bool TryGetToken(HttpRequest request, out string token)
    {
        if (request.Headers[HeaderName].ToString() is { Length: > 0 } direct)
        {
            token = direct.Trim();
            return token.Length > 0;
        }

        var authorization = request.Headers.Authorization.ToString();
        if (authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            token = authorization[BearerPrefix.Length..].Trim();
            return token.Length > 0;
        }

        token = string.Empty;
        return false;
    }

    /// <summary>Hashing first makes the fixed-time comparison work for tokens of any length.</summary>
    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
