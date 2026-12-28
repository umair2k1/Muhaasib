using Muhaasib.Api.Jobs;
using Amazon.S3;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Muhaasib.Api.Middleware;
using Muhaasib.Infrastructure.Persistence;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using System.Text.Json;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Api.Serialization;
using Muhaasib.Api.Modules;
var builder = WebApplication.CreateBuilder(args);
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;


// Add services to the container.
builder.Services.AddControllers(options =>
{
    options.ModelBinderProviders.Insert(0, new DateOnlyModelBinderProvider());
})
.AddJsonOptions(options =>
{
    options.JsonSerializerOptions.Converters.Add(new FlexibleDateOnlyJsonConverter());
    options.JsonSerializerOptions.Converters.Add(new FlexibleNullableDateOnlyJsonConverter());
});

// Forwarded headers from reverse proxies (must run before rate limiting and HTTPS redirection).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = Math.Clamp(builder.Configuration.GetValue<int?>("ForwardedHeaders:ForwardLimit") ?? 1, 1, 10);
    var knownProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>();
    if (knownProxies is { Length: > 0 })
    {
        foreach (var proxy in knownProxies)
        {
            if (IPAddress.TryParse(proxy, out var ip))
            {
                options.KnownProxies.Add(ip);
            }
        }
    }
});

// Rate Limiting (P-312)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User?.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 200,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("refresh", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.OnRejected = async (context, ct) =>
    {
        var correlationId = context.HttpContext.Response.Headers["X-Correlation-Id"].FirstOrDefault()
            ?? context.HttpContext.RequestServices.GetService<ICorrelationContextAccessor>()?.CorrelationId
            ?? context.HttpContext.TraceIdentifier;

        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.ContentType = "application/problem+json";
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many requests. Please slow down.",
            Type = "https://muhaasib.io/errors/rate_limited"
        };
        problem.Extensions["code"] = "rate_limited";
        problem.Extensions["correlationId"] = correlationId;
        await context.HttpContext.Response.WriteAsJsonAsync(
            problem, (JsonSerializerOptions?)null, "application/problem+json", ct);
    };
});

// Database & EF Core (P-101, P-109)
builder.Services.AddScoped<Muhaasib.Infrastructure.Persistence.RlsSessionInterceptor>();
builder.Services.AddScoped<Muhaasib.Infrastructure.Realtime.RealtimeRefreshSaveChangesInterceptor>();
builder.Services.AddDbContext<MuhaasibDbContext>((sp, options) =>
{
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default"));
    options.AddInterceptors(
        sp.GetRequiredService<Muhaasib.Infrastructure.Persistence.RlsSessionInterceptor>(),
        sp.GetRequiredService<Muhaasib.Infrastructure.Realtime.RealtimeRefreshSaveChangesInterceptor>());
});
builder.Services.AddDbContext<Muhaasib.Infrastructure.Persistence.ReportingDbContext>((sp, options) =>
{
    options.UseNpgsql(builder.Configuration.GetConnectionString("Reporting"), npgsql => { });
    options.AddInterceptors(sp.GetRequiredService<Muhaasib.Infrastructure.Persistence.RlsSessionInterceptor>());
});
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IReportingDbContext>(
    sp => sp.GetRequiredService<Muhaasib.Infrastructure.Persistence.ReportingDbContext>());
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IAppDbContext>(
    sp => sp.GetRequiredService<MuhaasibDbContext>());
builder.Services.AddScoped<Muhaasib.Application.Abstractions.ITenantResolver, Muhaasib.Infrastructure.Tenancy.TenantResolver>();
builder.Services.AddScoped<Muhaasib.Application.Abstractions.ITenantJobRunner, Muhaasib.Infrastructure.Persistence.TenantJobRunner>();
builder.Services.AddScoped<Muhaasib.Application.Platform.IAuditWriter, Muhaasib.Infrastructure.Platform.AuditWriter>();
builder.Services.AddScoped<Muhaasib.Application.Inventory.IInventoryStockService, Muhaasib.Infrastructure.Inventory.InventoryStockService>();
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IInvoiceSequenceAllocator, Muhaasib.Infrastructure.Sales.InvoiceSequenceAllocator>();
builder.Services.AddScoped<Muhaasib.Application.Sales.Checkout.PricingResolver>();
builder.Services.AddScoped<Muhaasib.Application.Sales.Checkout.CreditLimitChecker>();
builder.Services.AddHostedService<RlsRoleGuard>();
builder.Services.AddScoped<Muhaasib.Application.Customers.ICustomerLedgerService, Muhaasib.Infrastructure.Customers.CustomerLedgerService>();
builder.Services.AddScoped<Muhaasib.Application.Suppliers.ISupplierLedgerService, Muhaasib.Infrastructure.Suppliers.SupplierLedgerService>();
builder.Services.AddScoped<Muhaasib.Application.FinanceOps.ILiabilityBalanceService, Muhaasib.Infrastructure.FinanceOps.LiabilityBalanceService>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Muhaasib.Application.Abstractions.IBusinessClock, Muhaasib.Infrastructure.Time.BusinessClock>();
builder.Services.AddSingleton<Muhaasib.Infrastructure.Printing.InvoicePdfRenderer>();
builder.Services.AddSingleton<Muhaasib.Infrastructure.Printing.GstDocumentPdfRenderer>();
builder.Services.AddSingleton<Muhaasib.Infrastructure.Printing.SupplierReturnPdfRenderer>();
builder.Services.AddSingleton<Muhaasib.Infrastructure.Printing.ReportPdfRenderer>();
builder.Services.AddSingleton<Muhaasib.Application.Catalog.Barcodes.IBarcodeLabelPdfRenderer, Muhaasib.Infrastructure.Printing.BarcodeLabelPdfRenderer>();

// Object Storage (P-901, §16.1 provider-agnostic S3-compatible config)
builder.Services.Configure<Muhaasib.Application.Abstractions.ObjectStorageOptions>(
    builder.Configuration.GetSection(Muhaasib.Application.Abstractions.ObjectStorageOptions.SectionName));
var objectStorageOptions = builder.Configuration
    .GetSection(Muhaasib.Application.Abstractions.ObjectStorageOptions.SectionName)
    .Get<Muhaasib.Application.Abstractions.ObjectStorageOptions>() ?? new();
var s3Config = new AmazonS3Config
{
    ForcePathStyle = objectStorageOptions.ForcePathStyle,
    Timeout = TimeSpan.FromSeconds(Math.Clamp(objectStorageOptions.TimeoutSeconds, 1, 120)),
    MaxErrorRetry = Math.Clamp(objectStorageOptions.MaxErrorRetry, 0, 5)
};
if (!string.IsNullOrWhiteSpace(objectStorageOptions.ServiceUrl))
{
    s3Config.ServiceURL = objectStorageOptions.ServiceUrl;
    if (!string.IsNullOrWhiteSpace(objectStorageOptions.Region))
    {
        // Setting RegionEndpoint clears ServiceURL in AWS SDK; use AuthenticationRegion for custom S3 endpoints.
        s3Config.AuthenticationRegion = objectStorageOptions.Region.Trim();
    }
}
else if (!string.IsNullOrWhiteSpace(objectStorageOptions.Region))
{
    s3Config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(objectStorageOptions.Region.Trim());
}
var s3Client = new AmazonS3Client(
    objectStorageOptions.AccessKey,
    objectStorageOptions.SecretKey,
    s3Config);
builder.Services.AddSingleton<IAmazonS3>(s3Client);
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IObjectStorageService, Muhaasib.Infrastructure.Platform.MinioObjectStorageService>();
builder.Services.AddHostedService<Muhaasib.Infrastructure.Platform.ObjectStorageBucketInitializer>();

// Automated Encrypted Backups & Restore Drills (§19)
builder.Services.Configure<Muhaasib.Application.Platform.Backups.BackupOptions>(
    builder.Configuration.GetSection(Muhaasib.Application.Platform.Backups.BackupOptions.SectionName));
builder.Services.AddSingleton<Muhaasib.Application.Platform.Backups.IBackupFailureNotifier, Muhaasib.Infrastructure.Platform.WebhookBackupFailureNotifier>();
builder.Services.AddScoped<Muhaasib.Application.Platform.Backups.IBackupArtifactService, Muhaasib.Infrastructure.Platform.BackupArtifactService>();

// Optional OCR/AI Invoice Extraction module (§21 — enabled by default in appsettings.json; override via OcrExtraction:Enabled)
builder.Services.AddInvoiceOcrModule(builder.Configuration);

// External open-API barcode lookup chain (tenant-cached in PostgreSQL)
builder.Services.Configure<Muhaasib.Application.Catalog.Barcodes.BarcodeLookupOptions>(
    builder.Configuration.GetSection(Muhaasib.Application.Catalog.Barcodes.BarcodeLookupOptions.SectionName));
var barcodeLookupOpts = builder.Configuration
    .GetSection(Muhaasib.Application.Catalog.Barcodes.BarcodeLookupOptions.SectionName)
    .Get<Muhaasib.Application.Catalog.Barcodes.BarcodeLookupOptions>() ?? new();
var barcodeTimeout = TimeSpan.FromSeconds(Math.Clamp(barcodeLookupOpts.TimeoutSeconds, 1, 15));
var barcodeUa = string.IsNullOrWhiteSpace(barcodeLookupOpts.UserAgent) ? "Muhaasib/1.0" : barcodeLookupOpts.UserAgent.Trim();

builder.Services.AddHttpClient<Muhaasib.Infrastructure.Catalog.BarcodeLookup.OpenProductsFactsProvider>(c =>
{
    c.Timeout = barcodeTimeout;
    c.DefaultRequestHeaders.UserAgent.ParseAdd(barcodeUa);
});
builder.Services.AddHttpClient<Muhaasib.Infrastructure.Catalog.BarcodeLookup.OpenFoodFactsProvider>(c =>
{
    c.Timeout = barcodeTimeout;
    c.DefaultRequestHeaders.UserAgent.ParseAdd(barcodeUa);
});
builder.Services.AddHttpClient<Muhaasib.Infrastructure.Catalog.BarcodeLookup.OpenBeautyFactsProvider>(c =>
{
    c.Timeout = barcodeTimeout;
    c.DefaultRequestHeaders.UserAgent.ParseAdd(barcodeUa);
});
builder.Services.AddHttpClient<Muhaasib.Infrastructure.Catalog.BarcodeLookup.UpcItemDbProvider>(c =>
{
    c.Timeout = barcodeTimeout;
    c.DefaultRequestHeaders.UserAgent.ParseAdd(barcodeUa);
});
builder.Services.AddHttpClient<Muhaasib.Infrastructure.Catalog.BarcodeLookup.SmartConsumerProductProvider>(c =>
{
    c.Timeout = barcodeTimeout;
    c.DefaultRequestHeaders.UserAgent.ParseAdd(barcodeUa);
});
builder.Services.AddScoped<Muhaasib.Application.Catalog.Barcodes.IBarcodeLookupProvider>(sp =>
    sp.GetRequiredService<Muhaasib.Infrastructure.Catalog.BarcodeLookup.SmartConsumerProductProvider>());
builder.Services.AddScoped<Muhaasib.Application.Catalog.Barcodes.IBarcodeLookupProvider>(sp =>
    sp.GetRequiredService<Muhaasib.Infrastructure.Catalog.BarcodeLookup.OpenProductsFactsProvider>());
builder.Services.AddScoped<Muhaasib.Application.Catalog.Barcodes.IBarcodeLookupProvider>(sp =>
    sp.GetRequiredService<Muhaasib.Infrastructure.Catalog.BarcodeLookup.OpenFoodFactsProvider>());
builder.Services.AddScoped<Muhaasib.Application.Catalog.Barcodes.IBarcodeLookupProvider>(sp =>
    sp.GetRequiredService<Muhaasib.Infrastructure.Catalog.BarcodeLookup.OpenBeautyFactsProvider>());
builder.Services.AddScoped<Muhaasib.Application.Catalog.Barcodes.IBarcodeLookupProvider>(sp =>
    sp.GetRequiredService<Muhaasib.Infrastructure.Catalog.BarcodeLookup.UpcItemDbProvider>());

// Hangfire Background Jobs (P-905, P-906)
builder.Services.AddHangfireConfiguration(builder.Configuration);
// MediatR Pipeline & Behaviors (P-109, P-114, P-307)
builder.Services.AddMemoryCache();
// Real-time SSE Push Refresh Hub (§16.1, §24, invariant 22)
builder.Services.AddSingleton<Muhaasib.Infrastructure.Realtime.RealtimeEventHub>();
builder.Services.AddSingleton<Muhaasib.Application.Realtime.IRealtimeEventPublisher>(
    sp => sp.GetRequiredService<Muhaasib.Infrastructure.Realtime.RealtimeEventHub>());
builder.Services.AddSingleton<Muhaasib.Application.Realtime.IRealtimeEventStream>(
    sp => sp.GetRequiredService<Muhaasib.Infrastructure.Realtime.RealtimeEventHub>());
builder.Services.AddSingleton(sp =>
{
    var coordinator = new Muhaasib.Application.Behaviors.TokenVersionCacheCoordinator();
    var publisher = sp.GetRequiredService<Muhaasib.Application.Realtime.IRealtimeEventPublisher>();
    coordinator.SetInvalidationListener(publisher.DisconnectUser);
    return coordinator;
});
builder.Services.AddSingleton(sp =>
{
    var coordinator = new Muhaasib.Application.Behaviors.DeviceStatusCacheCoordinator();
    var publisher = sp.GetRequiredService<Muhaasib.Application.Realtime.IRealtimeEventPublisher>();
    coordinator.SetInvalidationListener(publisher.DisconnectDevice);
    return coordinator;
});
builder.Services.AddScoped<Muhaasib.Application.Behaviors.TransactionPostCommitContext>();
builder.Services.AddMediatR(cfg =>
{
    cfg.RegisterServicesFromAssembly(typeof(Muhaasib.Application.AssemblyMarker).Assembly);
    cfg.AddOpenBehavior(typeof(Muhaasib.Application.Behaviors.ValidationBehavior<,>));
    cfg.AddOpenBehavior(typeof(Muhaasib.Infrastructure.Persistence.SerializationRetryBehavior<,>));
    cfg.AddOpenBehavior(typeof(Muhaasib.Application.Behaviors.AuthorizationBehavior<,>));
    cfg.AddOpenBehavior(typeof(Muhaasib.Infrastructure.Persistence.TransactionBehavior<,>));
    cfg.AddOpenBehavior(typeof(Muhaasib.Application.Behaviors.TokenVersionBehavior<,>));
    cfg.AddOpenBehavior(typeof(Muhaasib.Application.Behaviors.LiveDbPermissionBehavior<,>));
    cfg.AddOpenBehavior(typeof(Muhaasib.Application.Behaviors.IdempotencyBehavior<,>));
});
builder.Services.AddScoped<Muhaasib.Application.Behaviors.IdempotencyReplayFlag>();
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IIdempotencyStore, Muhaasib.Infrastructure.Persistence.IdempotencyStore>();
builder.Services.AddValidatorsFromAssembly(typeof(Muhaasib.Application.AssemblyMarker).Assembly);

// Authentication & Authorization (P-106, P-114, P-302)
var allowInsecureJwtDevKey = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing");
var jwtSigningKey = Muhaasib.Infrastructure.Identity.JwtTokenService.ValidateSigningKey(
    builder.Configuration["Jwt:SigningKey"],
    allowInsecureJwtDevKey);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtSigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "sub"
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});
builder.Services.AddSingleton<Muhaasib.Application.Identity.IPermissionChecker, Muhaasib.Infrastructure.Identity.PermissionChecker>();
builder.Services.AddSingleton<Muhaasib.Application.Identity.IPasswordHasher, Muhaasib.Infrastructure.Identity.Argon2PasswordHasher>();
builder.Services.AddSingleton<Muhaasib.Application.Abstractions.IHybridEncryptionService, Muhaasib.Infrastructure.Security.HybridEncryptionService>();
builder.Services.AddSingleton<Muhaasib.Application.Abstractions.IJwtTokenService, Muhaasib.Infrastructure.Identity.JwtTokenService>();
builder.Services.AddSingleton<Muhaasib.Infrastructure.Identity.JwtTokenService>(sp => (Muhaasib.Infrastructure.Identity.JwtTokenService)sp.GetRequiredService<Muhaasib.Application.Abstractions.IJwtTokenService>());
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IRefreshTokenService, Muhaasib.Infrastructure.Identity.RefreshTokenService>();
// Access Scope & HttpContext (P-106)
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IAccessScope, Muhaasib.Infrastructure.Security.HttpAccessScope>();
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IClientRequestContext, Muhaasib.Infrastructure.Security.HttpClientRequestContext>();
builder.Services.AddScoped<Muhaasib.Infrastructure.Security.MutableBranchContext>();
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IBranchContext>(
    sp => sp.GetRequiredService<Muhaasib.Infrastructure.Security.MutableBranchContext>());

// Correlation Context Accessor (P-112), Operation Context (#41) & Diagnostic Log Pipeline (#33)
builder.Services.AddScoped<Muhaasib.Application.Abstractions.ICorrelationContextAccessor, Muhaasib.Infrastructure.Observability.CorrelationContextAccessor>();
builder.Services.AddScoped<Muhaasib.Application.Abstractions.IOperationContext, Muhaasib.Infrastructure.Observability.OperationContext>();
builder.Services.AddSingleton<Muhaasib.Infrastructure.Observability.DiagnosticLogQueue>();
builder.Services.AddSingleton<Muhaasib.Application.Abstractions.IDiagnosticLogQueue>(
    sp => sp.GetRequiredService<Muhaasib.Infrastructure.Observability.DiagnosticLogQueue>());
builder.Services.AddSingleton<Serilog.Core.ILogEventSink, Muhaasib.Infrastructure.Observability.DiagnosticLogSink>();
builder.Services.AddHostedService<Muhaasib.Infrastructure.Observability.DiagnosticLogWriterService>();

// CORS Scaffolding (Plan §13.1: localhost:4200 and 127.0.0.1:4200 for local frontend dev)
builder.Services.AddCors(options =>
{
    options.AddPolicy("Default", policy =>
    {
        policy.WithOrigins("http://localhost:4200", "http://127.0.0.1:4200")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

// Health Checks (Plan §15)
builder.Services.AddHealthChecks()
    .AddNpgSql(
        connectionString: builder.Configuration.GetConnectionString("Default")!,
        name: "database",
        tags: ["ready"]);

// Swagger / OpenAPI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "Muhaasib API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Description = "JWT Authorization header using the Bearer scheme. Enter 'Bearer' [space] and then your token.",
        Name = "Authorization",
        In = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });
    c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});
builder.Services.AddResponseCaching();
builder.Services.AddOpenApiDocument(doc =>
{
    doc.Title = "Muhaasib API";
    doc.Version = "v1";
    doc.OperationProcessors.Add(new Muhaasib.Api.OpenApi.RequiredIdempotencyKeyOperationProcessor());
});

// Serilog Configuration (P-112, #41 §20.2 structured JSON logs)
builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console(new Muhaasib.Infrastructure.Observability.StructuredJsonLogFormatter());

    foreach (var extraSink in services.GetServices<Serilog.Core.ILogEventSink>())
    {
        configuration.WriteTo.Sink(extraSink);
    }
});

var app = builder.Build();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseForwardedHeaders();
app.UseHttpsRedirection();
app.UseCors("Default");
app.UseResponseCaching();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Muhaasib API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseAuthentication();
app.UseMiddleware<ObservabilityEnrichmentMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();
app.UseMiddleware<BranchContextMiddleware>();
app.MapControllers();

// Health check endpoints: /health/live (always 200), /health/ready (verifies DB)
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous();

// Export OpenAPI spec without touching PostgreSQL/Hangfire/background services.
if (args.Contains("--export-openapi-and-exit"))
{
    Environment.ExitCode = await Program.ExportOpenApiAsync(args, app.Services);
    return;
}

// Recurring Jobs (P-905, P-906)
app.UseHangfireConfiguration();

if (args.Contains("--export-backup-and-exit")
    || args.Contains("--export-encrypted-backup-and-exit")
    || args.Contains("--verify-backup-and-exit")
    || args.Contains("--import-backup-and-exit")
    || args.Contains("--decrypt-envelope-and-exit")
    || args.Contains("--rewrap-master-key-and-exit"))
{
    Environment.ExitCode = await Program.ExecuteCliModeAsync(args, app.Services);
    return;
}

app.Run();

public partial class Program
{
    public static async Task<int> ExportOpenApiAsync(string[] args, IServiceProvider services)
    {
        string? outputPath = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--output-path" && i + 1 < args.Length)
                outputPath = args[++i];
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            Console.Error.WriteLine("--output-path is required.");
            return 1;
        }

        using var scope = services.CreateScope();
        var generator = scope.ServiceProvider.GetRequiredService<NSwag.Generation.IOpenApiDocumentGenerator>();
        var document = await generator.GenerateAsync("v1");
        var json = document.ToJson().Replace("\r\n", "\n", StringComparison.Ordinal);

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        await File.WriteAllTextAsync(outputPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"Exported OpenAPI specification to {outputPath}");
        return 0;
    }

    public static async Task<int> ExecuteCliModeAsync(string[] args, IServiceProvider services)
    {
        string backupPath = "restore-drill-backup.json";
        string backupCadence = Muhaasib.Domain.Platform.BackupCadence.Manual;
        string? envelopePath = null;
        string? outputPath = null;
        string? connectionString = null;
        Guid? targetTenantId = null;
        string? targetSubdomain = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--backup-path" && i + 1 < args.Length)
                backupPath = args[++i];
            else if (args[i] == "--cadence" && i + 1 < args.Length)
                backupCadence = args[++i];
            else if (args[i] == "--envelope-path" && i + 1 < args.Length)
                envelopePath = args[++i];
            else if (args[i] == "--output-path" && i + 1 < args.Length)
                outputPath = args[++i];
            else if (args[i] is "--connection" or "-c" && i + 1 < args.Length)
                connectionString = args[++i];
            else if (args[i] == "--tenant-id")
            {
                if (i + 1 >= args.Length || !Guid.TryParse(args[i + 1], out var parsedId) || parsedId == Guid.Empty)
                {
                    Console.Error.WriteLine("--tenant-id requires a valid non-empty UUID.");
                    return 1;
                }
                targetTenantId = parsedId;
                i++;
            }
            else if (args[i] == "--subdomain" && i + 1 < args.Length)
                targetSubdomain = args[++i];
        }

        using var scope = services.CreateScope();

        if (args.Contains("--decrypt-envelope-and-exit"))
        {
            if (string.IsNullOrWhiteSpace(envelopePath) || !File.Exists(envelopePath))
            {
                Console.Error.WriteLine("An existing --envelope-path is required.");
                return 1;
            }
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                Console.Error.WriteLine("--output-path is required.");
                return 1;
            }

            var passphrase = Environment.GetEnvironmentVariable("MUHAASIB_RECOVERY_PASSPHRASE");
            if (string.IsNullOrWhiteSpace(passphrase))
            {
                passphrase = await Console.In.ReadLineAsync();
            }
            if (string.IsNullOrWhiteSpace(passphrase))
            {
                Console.Error.WriteLine("Recovery passphrase must be provided via MUHAASIB_RECOVERY_PASSPHRASE or standard input.");
                return 1;
            }

            var envJson = await File.ReadAllTextAsync(envelopePath);
            var envelope = JsonSerializer.Deserialize<EncryptedEnvelope>(
                envJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (envelope is null)
            {
                Console.Error.WriteLine("Failed to deserialize encrypted envelope.");
                return 1;
            }

            var crypto = scope.ServiceProvider.GetRequiredService<IHybridEncryptionService>();
            var plaintext = crypto.DecryptPayloadWithRecoveryPassphrase(envelope, passphrase);
            await File.WriteAllBytesAsync(outputPath, plaintext);
            Console.WriteLine($"Decrypted envelope for tenant {envelope.TenantId} (key v{envelope.KeyVersion}) to {outputPath}");
            return 0;
        }

        var cs = connectionString
            ?? Environment.GetEnvironmentVariable("STOREOS_MIGRATIONS_CONNECTION");

        MuhaasibDbContext db;
        bool disposeDb = false;

        if (!string.IsNullOrWhiteSpace(cs))
        {
            var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
                .UseNpgsql(cs)
                .Options;
            db = new MuhaasibDbContext(opts, new NullAccessScope());
            disposeDb = true;
        }
        else
        {
            db = scope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
        }

        try
        {
            if (args.Contains("--rewrap-master-key-and-exit"))
            {
                if (string.IsNullOrWhiteSpace(cs))
                {
                    Console.Error.WriteLine("--rewrap-master-key-and-exit requires --connection or STOREOS_MIGRATIONS_CONNECTION.");
                    return 1;
                }

                var crypto = scope.ServiceProvider.GetRequiredService<IHybridEncryptionService>();
                var clock = scope.ServiceProvider.GetRequiredService<IBusinessClock>();

                var tenantIds = targetTenantId.HasValue
                    ? new List<Guid> { targetTenantId.Value }
                    : await db.Tenants.IgnoreQueryFilters().Select(t => t.Id).ToListAsync();

                var totalRewrapped = 0;
                foreach (var tid in tenantIds)
                {
                    await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
                    await db.ExecuteRawSqlAsync("SELECT set_config('app.tenant_id', {0}, true)", new object[] { tid.ToString() }, CancellationToken.None);

                    var keys = await db.TenantEncryptionKeys.IgnoreQueryFilters()
                        .Where(k => k.TenantId == tid && k.Status != Muhaasib.Domain.Security.EncryptionKeyStatus.Revoked)
                        .OrderBy(k => k.KeyVersion)
                        .ToListAsync();

                    var tenantRewrapped = 0;
                    foreach (var key in keys)
                    {
                        var keyBytes = crypto.UnwrapWithServerMasterKey(key.TenantId, key.KeyVersion, key.MasterKeyId, key.ServerWrappedKey);
                        try
                        {
                            var rewrapped = crypto.WrapWithServerMasterKey(key.TenantId, key.KeyVersion, keyBytes);
                            if (!string.Equals(key.MasterKeyId, rewrapped.MasterKeyId, StringComparison.Ordinal))
                            {
                                key.RewrapServerKey(rewrapped.MasterKeyId, rewrapped.WrappedKey);
                                tenantRewrapped++;
                            }
                        }
                        finally
                        {
                            Array.Clear(keyBytes);
                        }
                    }

                    if (tenantRewrapped > 0)
                    {
                        await db.AuditLogEntries.AddAsync(Muhaasib.Domain.Platform.AuditLogEntry.Create(
                            tid,
                            branchId: null,
                            correlationId: Guid.NewGuid().ToString("D"),
                            userId: null,
                            action: "encryption_key.master_rewrapped",
                            entityType: nameof(Muhaasib.Domain.Security.TenantEncryptionKey),
                            entityId: tid.ToString(),
                            changesJson: JsonSerializer.Serialize(new { RewrappedCount = tenantRewrapped }),
                            occurredAt: clock.UtcNow));
                        await db.SaveChangesAsync();
                    }

                    await tx.CommitAsync();
                    totalRewrapped += tenantRewrapped;
                }

                Console.WriteLine($"Re-wrapped {totalRewrapped} tenant encryption key(s) under active master key.");
                return 0;
            }
            if (args.Contains("--export-encrypted-backup-and-exit"))
            {
                var tenant = await ResolveCliTenantAsync(db, targetTenantId, targetSubdomain);
                if (tenant == null)
                {
                    Console.Error.WriteLine("No tenant found to export.");
                    return 1;
                }

                var cadence = Muhaasib.Domain.Platform.BackupCadence.Normalize(backupCadence);
                var accessScope = new DrillAccessScope(tenant.Id);
                var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
                var clock = scope.ServiceProvider.GetRequiredService<IBusinessClock>();
                var crypto = scope.ServiceProvider.GetRequiredService<IHybridEncryptionService>();
                var storageOpts = scope.ServiceProvider.GetService<Microsoft.Extensions.Options.IOptions<ObjectStorageOptions>>();
                var exportHandler = new ExportTenantDataHandler(db, accessScope, storage, clock, storageOpts);

                await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
                await db.ExecuteRawSqlAsync("SELECT set_config('app.tenant_id', {0}, true)", new object[] { tenant.Id.ToString() }, CancellationToken.None);
                await db.ExecuteRawSqlAsync("SET LOCAL app.all_branches = 'true'", Array.Empty<object>(), CancellationToken.None);

                var branchCount = await db.Branches.IgnoreQueryFilters()
                    .AsNoTracking()
                    .CountAsync(b => b.TenantId == tenant.Id);
                var migrationVersion = db.Database.GetMigrations().LastOrDefault() ?? "unknown";

                var backup = await exportHandler.Handle(new ExportTenantDataCommand(UploadPlaintextToStorage: false), CancellationToken.None);
                var bodyBytes = Muhaasib.Application.Platform.Backups.BackupPackageHelper.SerializeBackupDto(backup);
                var plaintextSha256 = Muhaasib.Application.Platform.Backups.BackupPackageHelper.ComputeSha256Hex(bodyBytes);
                var metadata = new Muhaasib.Domain.Platform.BackupIntegrityMetadata(
                    backup.SchemaVersion,
                    migrationVersion,
                    tenant.Id,
                    tenant.Name,
                    branchCount,
                    backup.ExportedAt,
                    cadence,
                    plaintextSha256);

                var package = new Muhaasib.Application.Platform.Backups.BackupPackageDto(
                    Muhaasib.Application.Platform.Backups.BackupConstants.PackageFormatVersion,
                    metadata,
                    backup);
                var packageBytes = Muhaasib.Application.Platform.Backups.BackupPackageHelper.SerializePackage(package);

                var envRecoveryPassphrase = Environment.GetEnvironmentVariable("MUHAASIB_RECOVERY_PASSPHRASE");
                var activeKey = await db.TenantEncryptionKeys.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(k => k.TenantId == tenant.Id && k.Status == Muhaasib.Domain.Security.EncryptionKeyStatus.Active);
                if (activeKey is null)
                {
                    var ownerUserId = await (
                        from ura in db.UserRoleAssignments.AsNoTracking()
                        join r in db.Roles.IgnoreQueryFilters().AsNoTracking() on ura.RoleId equals r.Id
                        join u in db.Users.IgnoreQueryFilters().AsNoTracking() on ura.UserId equals u.Id
                        where u.TenantId == tenant.Id && r.TenantId == tenant.Id && u.IsActive && r.Name == "Owner"
                        select (Guid?)u.Id).FirstOrDefaultAsync()
                        ?? await db.Users.IgnoreQueryFilters().AsNoTracking()
                            .Where(u => u.TenantId == tenant.Id)
                            .OrderBy(u => u.CreatedAt)
                            .Select(u => (Guid?)u.Id)
                            .FirstOrDefaultAsync();
                    if (!ownerUserId.HasValue)
                    {
                        Console.Error.WriteLine("Cannot initialize encryption key: no user exists for tenant.");
                        return 1;
                    }

                    var nextVersion = (await db.TenantEncryptionKeys.IgnoreQueryFilters()
                        .Where(k => k.TenantId == tenant.Id)
                        .Select(k => (int?)k.KeyVersion)
                        .MaxAsync() ?? 0) + 1;
                    var keyBytes = crypto.GenerateKeyBytes();
                    try
                    {
                        var wrapped = crypto.WrapWithServerMasterKey(tenant.Id, nextVersion, keyBytes);
                        RecoveryWrappingBundle? initRecovery = !string.IsNullOrWhiteSpace(envRecoveryPassphrase)
                            ? crypto.WrapWithRecoveryPassphrase(tenant.Id, nextVersion, keyBytes, envRecoveryPassphrase)
                            : null;
                        activeKey = Muhaasib.Domain.Security.TenantEncryptionKey.CreateActive(
                            tenant.Id, nextVersion, wrapped.MasterKeyId, wrapped.KeyFingerprint,
                            wrapped.WrappedKey, ownerUserId.Value, createdByDeviceId: null, clock.UtcNow,
                            initRecovery?.WrappedKey, initRecovery?.SaltBase64, initRecovery?.KdfParamsJson);
                        await db.TenantEncryptionKeys.AddAsync(activeKey);
                        await db.SaveChangesAsync();
                    }
                    finally
                    {
                        Array.Clear(keyBytes);
                    }
                }

                var tenantKeyBytes = crypto.UnwrapWithServerMasterKey(
                    tenant.Id, activeKey.KeyVersion, activeKey.MasterKeyId, activeKey.ServerWrappedKey);
                byte[] envelopeBytes;
                try
                {
                    RecoveryWrappingBundle? recoveryBundle = activeKey.HasRecoveryWrapping
                        ? new RecoveryWrappingBundle(activeKey.RecoveryWrappedKey!, activeKey.RecoveryKdfSalt!, activeKey.RecoveryKdfParams!)
                        : (!string.IsNullOrWhiteSpace(envRecoveryPassphrase)
                            ? crypto.WrapWithRecoveryPassphrase(tenant.Id, activeKey.KeyVersion, tenantKeyBytes, envRecoveryPassphrase)
                            : null);
                    var envelope = crypto.EncryptPayload(
                        packageBytes,
                        tenant.Id,
                        activeKey.KeyVersion,
                        tenantKeyBytes,
                        activeKey.KeyFingerprint,
                        Muhaasib.Application.Platform.Backups.BackupConstants.PayloadKind,
                        backup.ExportedAt,
                        recoveryBundle);
                    envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, new JsonSerializerOptions
                    {
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                        WriteIndented = true
                    });
                }
                finally
                {
                    Array.Clear(tenantKeyBytes);
                }

                await tx.CommitAsync();
                await File.WriteAllBytesAsync(backupPath, envelopeBytes);
                Console.WriteLine($"Exported encrypted backup for tenant {tenant.Id} (key v{activeKey.KeyVersion}, migration {migrationVersion}, sha256 {plaintextSha256}) to {backupPath}");
                return 0;
            }

            if (args.Contains("--verify-backup-and-exit"))
            {
                if (!File.Exists(backupPath))
                {
                    Console.Error.WriteLine($"Backup file '{backupPath}' not found.");
                    return 1;
                }

                var rawBytes = await File.ReadAllBytesAsync(backupPath);
                var (backup, metadata, rawBackupBytes, parseErrorCode, parseErrorMessage) =
                    Muhaasib.Application.Platform.Backups.BackupPackageHelper.TryParseBackupJson(rawBytes);
                if (backup is null)
                {
                    Console.Error.WriteLine($"Backup verification failed ({parseErrorCode}): {parseErrorMessage}");
                    return 1;
                }

                var knownMigrations = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
                var validation = Muhaasib.Application.Platform.Backups.BackupPackageHelper.ValidatePackage(
                    backup, metadata, knownMigrations, expectedTenantId: targetTenantId, rawBackupBytes: rawBackupBytes);
                if (!validation.IsValid)
                {
                    Console.Error.WriteLine($"Backup verification failed ({validation.ErrorCode}): {validation.ErrorMessage}");
                    return 1;
                }

                Console.WriteLine($"Backup verified OK (tenant={backup.TenantId}, schema={backup.SchemaVersion}, migration={metadata?.DbMigrationVersion ?? "legacy-raw"}).");
                return 0;
            }

            if (args.Contains("--export-backup-and-exit"))
            {
                var tenant = await ResolveCliTenantAsync(db, targetTenantId, targetSubdomain);
                if (tenant == null)
                {
                    Console.Error.WriteLine("No tenant found to export.");
                    return 1;
                }

                var accessScope = new DrillAccessScope(tenant.Id);
                var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
                var clock = scope.ServiceProvider.GetRequiredService<IBusinessClock>();
                var storageOpts = scope.ServiceProvider.GetService<Microsoft.Extensions.Options.IOptions<ObjectStorageOptions>>();
                var handler = new ExportTenantDataHandler(db, accessScope, storage, clock, storageOpts);

                await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
                await db.ExecuteRawSqlAsync("SELECT set_config('app.tenant_id', {0}, true)", new object[] { tenant.Id.ToString() }, CancellationToken.None);
                await db.ExecuteRawSqlAsync("SET LOCAL app.all_branches = 'true'", Array.Empty<object>(), CancellationToken.None);
                var backup = await handler.Handle(new ExportTenantDataCommand(), CancellationToken.None);
                await tx.CommitAsync();

                var json = JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(backupPath, json);
                Console.WriteLine($"Exported backup for tenant {tenant.Id} to {backupPath}");
                return 0;
            }

            if (args.Contains("--import-backup-and-exit"))
            {
                if (!File.Exists(backupPath))
                {
                    Console.Error.WriteLine($"Backup file '{backupPath}' not found.");
                    return 1;
                }

                var rawBytes = await File.ReadAllBytesAsync(backupPath);
                var (backup, metadata, rawBackupBytes, parseErrorCode, parseErrorMessage) =
                    Muhaasib.Application.Platform.Backups.BackupPackageHelper.TryParseBackupJson(rawBytes);
                if (backup == null)
                {
                    Console.Error.WriteLine($"Restore aborted ({parseErrorCode}): {parseErrorMessage}");
                    return 1;
                }

                var knownMigrations = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
                var validation = Muhaasib.Application.Platform.Backups.BackupPackageHelper.ValidatePackage(
                    backup, metadata, knownMigrations, expectedTenantId: targetTenantId, rawBackupBytes: rawBackupBytes);
                if (!validation.IsValid)
                {
                    Console.Error.WriteLine($"Restore aborted before modifying database ({validation.ErrorCode}): {validation.ErrorMessage}");
                    return 1;
                }

                var accessScope = new DrillAccessScope(backup.TenantId);
                var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
                var handler = new ImportTenantDataHandler(db, accessScope, objectStorage: storage);

                await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
                await db.ExecuteRawSqlAsync("SELECT set_config('app.tenant_id', {0}, true)", new object[] { backup.TenantId.ToString() }, CancellationToken.None);
                await db.ExecuteRawSqlAsync("SET LOCAL app.all_branches = 'true'", Array.Empty<object>(), CancellationToken.None);
                var result = await handler.Handle(new ImportTenantDataCommand(backup), CancellationToken.None);
                if (!result.Success)
                {
                    await tx.RollbackAsync();
                    Console.Error.WriteLine($"Restore failed: {result.ErrorMessage}");
                    return 1;
                }
                await tx.CommitAsync();

                Console.WriteLine($"Restored backup for tenant {backup.TenantId}. Tables restored: {result.RecordCounts.Count}");
                return 0;
            }

            return 0;
        }
        finally
        {
            if (disposeDb)
            {
                await db.DisposeAsync();
            }
        }
    }

    private static async Task<Muhaasib.Domain.Tenancy.Tenant?> ResolveCliTenantAsync(
        MuhaasibDbContext db,
        Guid? targetTenantId,
        string? targetSubdomain)
    {
        if (targetTenantId.HasValue)
            return await db.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == targetTenantId.Value);
        if (!string.IsNullOrWhiteSpace(targetSubdomain))
            return await db.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Subdomain == targetSubdomain);
        return await db.Tenants.IgnoreQueryFilters()
            .OrderByDescending(t => t.IsActive)
            .FirstOrDefaultAsync();
    }
}

internal sealed class DrillAccessScope : IAccessScope
{
    public DrillAccessScope(Guid tenantId) => TenantId = tenantId;
    public Guid TenantId { get; }
    public bool HasTenantContext => true;
    public Guid UserId { get; } = Guid.NewGuid();
    public IReadOnlySet<Guid> BranchIds { get; } = new HashSet<Guid>();
    public bool AllBranches => true;
    public IReadOnlySet<string> Permissions { get; } = new HashSet<string> { "settings:manage" };
    public int TokenVersion => 1;
    public bool IsOwner => true;
    public bool IsAuthenticated => true;
    public bool HasBranchAccess(Guid branchId) => true;
    public bool HasPermission(string permissionCode) => true;
    public void UseAnonymousTenant(Guid tenantId) { }
    public void UseSystemContext(Guid tenantId) { }
}
