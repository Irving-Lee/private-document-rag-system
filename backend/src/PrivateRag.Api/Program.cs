namespace PrivateRag.Api;

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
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
        builder.Services.AddSwaggerGen();
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddEmbedding(builder.Configuration);
        builder.Services.AddSearch(builder.Configuration);
        builder.Services.AddChat(builder.Configuration);

        builder.Services.Configure<DocumentStorageOptions>(
            builder.Configuration.GetSection(DocumentStorageOptions.SectionName));
        builder.Services.Configure<ChunkingOptions>(
            builder.Configuration.GetSection(ChunkingOptions.SectionName));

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

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseExceptionHandler();
        app.UseCors(FrontendCorsPolicy);

        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
        app.MapControllers();

        app.Run();
    }

    public const string FrontendCorsPolicy = "FrontendCorsPolicy";
}
