namespace PrivateRag.Api;

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using PrivateRag.Api.Errors;
using PrivateRag.Api.Hosting;
using PrivateRag.Application.Chunks;
using PrivateRag.Application.Configuration;
using PrivateRag.Infrastructure;
using PrivateRag.Infrastructure.Chat;
using PrivateRag.Infrastructure.Embeddings;
using PrivateRag.Infrastructure.Search;

public partial class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
            ?? ["http://localhost:3000"];

        var maxUploadBytes = builder.Configuration.GetValue("DocumentStorage:MaxFileSizeBytes", 10 * 1024 * 1024);

        builder.Services.AddControllers();
        builder.Services.AddOptions<ApiTokenOptions>()
            .Bind(builder.Configuration.GetSection(ApiTokenOptions.SectionName))
            .Validate(options => { options.Validate(); return true; })
            .ValidateOnStart();
        builder.Services.AddSwaggerGen(options =>
            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                Description = "Auth:ApiToken (leave empty when the server has no token)",
            }));
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddEmbedding(builder.Configuration);
        builder.Services.AddSearch(builder.Configuration);
        builder.Services.AddChat(builder.Configuration);

        builder.Services.AddCors(options =>
        {
            options.AddPolicy(FrontendCorsPolicy, policy =>
                policy.WithOrigins(allowedOrigins)
                      .AllowAnyHeader()
                      .AllowAnyMethod());
        });

        // Fail oversized uploads before the whole body is buffered.
        builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
            options.MultipartBodyLengthLimit = maxUploadBytes + (2L * 1024 * 1024));
        builder.WebHost.ConfigureKestrel(options =>
            options.Limits.MaxRequestBodySize = maxUploadBytes + (2L * 1024 * 1024));

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

        builder.Services.AddHostedService<IngestionWorker>();

        var app = builder.Build();

        // ADR-0017: say whether the API is protected, never the token itself.
        var tokenEnabled = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiTokenOptions>>().Value.ResolveToken() is not null;
        app.Logger.Log(tokenEnabled ? LogLevel.Information : LogLevel.Warning,
            tokenEnabled
                ? "API token authentication is enabled"
                : $"API token authentication is disabled (Auth:ApiToken is empty); the API binds to {app.Configuration["Urls"] ?? "the default URLs"}. Bind to localhost only, or set a token.");

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseExceptionHandler();
        app.UseCors(FrontendCorsPolicy);
        app.UseMiddleware<ApiTokenMiddleware>();

        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
        app.MapControllers();

        app.Run();
    }

    public const string FrontendCorsPolicy = "FrontendCorsPolicy";
}
