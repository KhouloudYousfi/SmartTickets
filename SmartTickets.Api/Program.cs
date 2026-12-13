using System.Diagnostics;
using System.Text;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SmartTickets.Core.Interfaces;
using SmartTickets.Core.Narrative;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.ML;
using SmartTickets.Infrastructure.Services;
using SmartTickets.Infrastructure.RuleEngine;
using SmartTickets.Api.OpenApi;
using SmartTickets.Api.Configuration;
using SmartTickets.Api.DependencyInjection;
using SmartTickets.Api.Middleware;
using SmartTickets.ML.DependencyInjection;
using SmartTickets.ML.Hosting;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Training.Pipelines;
using Microsoft.ML;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using System.Text.Json;
using SmartTickets.ML.Interfaces;

var builder = WebApplication.CreateBuilder(args);
var developmentUserSecrets = builder.Environment.IsDevelopment()
    ? new ConfigurationBuilder()
        .AddUserSecrets<Program>(optional: true)
        .Build()
    : null;
var jwtSecret = JwtSecretConfiguration.Resolve(
    Environment.GetEnvironmentVariable(JwtSecretConfiguration.EnvironmentVariableName),
    developmentUserSecrets?["Jwt:SecretKey"],
    builder.Environment.IsDevelopment());
builder.Configuration["Jwt:SecretKey"] = jwtSecret;

var defaultConnectionString = LocalhostDbHelpdeskConnectionPolicy.Validate(
    builder.Configuration.GetConnectionString("DefaultConnection"));
// SERVICES
builder.Services.AddControllers();
builder.Services.AddMemoryCache();
builder.Services.AddSmartTicketsSwagger();

// EF Core - SQL Server
builder.Services.AddSingleton<DiagnosticSqlCommandInterceptor>();
builder.Services.AddDbContext<AppDbContext>((serviceProvider, options) =>
{
    options.UseSqlServer(defaultConnectionString, sqlOptions =>
    {
        // Increase command timeout to handle large training queries (seconds)
        sqlOptions.CommandTimeout(300);
        // Enable retry on failure for transient SQL errors
        sqlOptions.EnableRetryOnFailure(5, TimeSpan.FromSeconds(2), null);
    });

    if (builder.Environment.IsDevelopment())
    {
        options.AddInterceptors(serviceProvider.GetRequiredService<DiagnosticSqlCommandInterceptor>());
    }
});

// --- Configuration JWT ---
static string GetAppSettingOrEnvironment(IConfiguration configuration, string key, string environmentKey, string fallback)
{
    var environmentValue = Environment.GetEnvironmentVariable(environmentKey);
    if (!string.IsNullOrWhiteSpace(environmentValue))
    {
        return environmentValue;
    }

    var configValue = configuration[key];
    if (!string.IsNullOrWhiteSpace(configValue))
    {
        return configValue;
    }

    return fallback;
}

var jwtIssuer = GetAppSettingOrEnvironment(builder.Configuration, "Jwt:Issuer", "SMARTTICKETS_JWT_ISSUER", "SmartTicketsApi");
var jwtAudience = GetAppSettingOrEnvironment(builder.Configuration, "Jwt:Audience", "SMARTTICKETS_JWT_AUDIENCE", "SmartTicketsClient");
var azureAdClientId = GetAppSettingOrEnvironment(builder.Configuration, "AzureAd:ClientId", "SMARTTICKETS_AZUREAD_CLIENT_ID", string.Empty);
var azureAdTenantId = GetAppSettingOrEnvironment(builder.Configuration, "AzureAd:TenantId", "SMARTTICKETS_AZUREAD_TENANT_ID", string.Empty);
var microsoftLoginEnabled = builder.Configuration.GetValue<bool>("AzureAd:Enabled");

// Persist environment overrides and configuration fallbacks so other services read the resolved runtime values.
builder.Configuration["AzureAd:ClientId"] = azureAdClientId;
builder.Configuration["AzureAd:TenantId"] = azureAdTenantId;
builder.Configuration["AzureAd:Enabled"] = microsoftLoginEnabled.ToString();
builder.Configuration["Jwt:Issuer"] = jwtIssuer;
builder.Configuration["Jwt:Audience"] = jwtAudience;

var accessTokenExpirationMinutes = GetAppSettingOrEnvironment(
    builder.Configuration,
    "Jwt:AccessTokenExpirationMinutes",
    "SMARTTICKETS_JWT_ACCESS_MINUTES",
    "60");
if (!int.TryParse(accessTokenExpirationMinutes, out var accessTokenMinutes)
    || accessTokenMinutes < 1
    || accessTokenMinutes > 60)
{
    throw new InvalidOperationException("Jwt:AccessTokenExpirationMinutes must be between 1 and 60.");
}

var refreshTokenExpirationDays = builder.Configuration["Jwt:RefreshTokenExpirationDays"] ?? "7";
if (!int.TryParse(refreshTokenExpirationDays, out var refreshTokenDays)
    || refreshTokenDays < 1
    || refreshTokenDays > 30)
{
    throw new InvalidOperationException("Jwt:RefreshTokenExpirationDays must be between 1 and 30.");
}

builder.Configuration["Jwt:AccessTokenExpirationMinutes"] = accessTokenExpirationMinutes;
builder.Configuration["Jwt:RefreshTokenExpirationDays"] = refreshTokenExpirationDays;

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret))
            {
                KeyId = "SmartTickets.Jwt"
            },
            ClockSkew = TimeSpan.FromMinutes(5)
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userIdValue = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                if (!int.TryParse(userIdValue, out var userId))
                {
                    context.Fail("The access token does not identify a valid account.");
                    return;
                }

                var dbContext = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var requestAborted = context.HttpContext.RequestAborted;
                var traceId = context.HttpContext.TraceIdentifier;
                var logger = context.HttpContext.RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("AccountAccessTokenValidation");
                var validationStartedAt = Stopwatch.GetTimestamp();
                bool isEligible;
                try
                {
                    isEligible = await AccountAccessTokenValidation.IsAccountEligibleAsync(
                        dbContext,
                        userId,
                        requestAborted);
                }
                catch (OperationCanceledException)
                {
                    logger.LogInformation(
                        "JWT account eligibility check canceled. TraceId={TraceId} RequestAborted={RequestAborted} ElapsedMs={ElapsedMs}",
                        traceId,
                        requestAborted.IsCancellationRequested,
                        Stopwatch.GetElapsedTime(validationStartedAt).TotalMilliseconds);
                    throw;
                }
                catch (SqlException exception)
                {
                    logger.LogError(
                        "JWT account eligibility SQL check failed. TraceId={TraceId} SqlErrorNumber={SqlErrorNumber} SqlState={SqlState} SqlClass={SqlClass} ClientConnectionId={ClientConnectionId} RequestAborted={RequestAborted} ElapsedMs={ElapsedMs}",
                        traceId,
                        exception.Number,
                        exception.State,
                        exception.Class,
                        exception.ClientConnectionId,
                        requestAborted.IsCancellationRequested,
                        Stopwatch.GetElapsedTime(validationStartedAt).TotalMilliseconds);
                    throw;
                }

                logger.LogDebug(
                    "JWT account eligibility check completed. TraceId={TraceId} ElapsedMs={ElapsedMs}",
                    traceId,
                    Stopwatch.GetElapsedTime(validationStartedAt).TotalMilliseconds);

                if (!isEligible)
                {
                    context.Fail("The account is inactive or is not eligible to authenticate.");
                }
            }
        };
    });

builder.Services.AddAuthorization();

// --- CORS ---
var allowedOrigins = CsrfOriginProtectionMiddleware.GetAllowedOrigins(builder.Configuration);
DeploymentStartupPolicy.Validate(builder.Environment.IsDevelopment(), allowedOrigins);
builder.Services.AddCors(options =>
{
    options.AddPolicy("SmartTicketsCors", policy =>
    {
        policy.WithOrigins(CsrfOriginProtectionMiddleware.GetAllowedOrigins(builder.Configuration))
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();  //pour les cookies
    });
});

// --- Services ---
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();
builder.Services.AddScoped<ISlaRiskTrendService, SlaRiskTrendService>();
builder.Services.AddScoped<ISlaPredictionDashboardService, SlaPredictionDashboardService>();
builder.Services.AddScoped<ISatisfactionDashboardService, SatisfactionDashboardService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IReportDataQueryService, ReportDataQueryService>();
builder.Services.AddScoped<ReportKpiService>();
builder.Services.AddScoped<ReportPredictiveAggregationService>();
builder.Services.AddScoped<ReportInsightService>();
builder.Services.AddScoped<ReportRecommendationService>();
builder.Services.AddScoped<ReportActionPlanService>();
builder.Services.AddScoped<IRuleRegistry, RuleRegistry>();
builder.Services.AddScoped<IRuleEngine, SmartTickets.Infrastructure.RuleEngine.RuleEngine>();
builder.Services.AddScoped<INarrativePolicyRegistry, ProjectPolicyRegistry>();
builder.Services.AddScoped<ReportFindingGateService>();
builder.Services.AddScoped<ReportAlertService>();
builder.Services.AddScoped<ReportNarrativeContextService>();
builder.Services.AddScoped<IReportNarrativeCoverageValidator, ReportNarrativeCoverageValidator>();
builder.Services.AddScoped<IReportNarrativeContextValidator, ReportNarrativeContextValidator>();
builder.Services.AddScoped<ReportNarrativeContextValidator>();
builder.Services.AddScoped<IReportNarrativeService, ReportNarrativeService>();
builder.Services.AddScoped<PredictiveDashboardService>();
builder.Services.AddSingleton<PredictiveDashboardAggregationService>();
builder.Services.AddHttpContextAccessor();

// --- SmartTickets.ML ---
builder.Services.AddSmartTicketsML(builder.Configuration);
builder.Services.AddSmartTicketsMLAutoTraining();
builder.Services.AddScoped<ITrainingDataProvider, TrainingDataProvider>();
builder.Services.AddSlaRiskTrainingDbContextFactory();
builder.Services.AddScoped<IAgentMetricsProvider, AgentMetricsProvider>();
builder.Services.AddScoped<ISatisfactionHistoricalMetricsProvider, SatisfactionHistoricalMetricsProvider>();
builder.Services.AddScoped<ICollaboratorMetricsProvider, CollaboratorMetricsProvider>();

builder.Services.AddHealthChecks()
    .AddCheck<MlHealthCheck>("ml_models_health");

// --- Exception Handling ---
builder.Services.AddExceptionHandler<SmartTickets.Api.Middleware.MlExceptionHandler>();
builder.Services.AddProblemDetails();

var replayCacheRegistration = builder.Services.LastOrDefault(
    registration => registration.ServiceType == typeof(Microsoft.IdentityModel.Tokens.ITokenReplayCache));
var hasSharedReplayCache = replayCacheRegistration is not null
    && replayCacheRegistration.ImplementationType != typeof(SmartTickets.Infrastructure.Services.InMemoryTokenReplayCache);
var microsoftLoginInstanceMode = MicrosoftLoginStartupPolicy.ResolveInstanceMode(
    builder.Configuration,
    builder.Environment.IsDevelopment(),
    hasSharedReplayCache);
if (microsoftLoginEnabled
    && microsoftLoginInstanceMode == "SingleInstance"
    && replayCacheRegistration is null)
{
    builder.Services.AddSingleton<Microsoft.IdentityModel.Tokens.ITokenReplayCache>(
        serviceProvider => new SmartTickets.Infrastructure.Services.InMemoryTokenReplayCache(
            serviceProvider.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
            TimeSpan.FromMinutes(5)));
}

var app = builder.Build();

app.UseExceptionHandler();

// Log MachineLearning configuration and hyperparameters at startup
using (var scopeForMl = app.Services.CreateScope())
{
    var mlOptions = scopeForMl.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<SmartTickets.ML.Configuration.MlOptions>>().Value;
    var startupLogger = scopeForMl.ServiceProvider.GetRequiredService<ILogger<Program>>();
    startupLogger.LogInformation("MachineLearning: ModelsBasePath={ModelsBasePath}, TrainImmediatelyOnStartup={TrainImmediatelyOnStartup}",
        mlOptions.ModelsBasePath, mlOptions.TrainImmediatelyOnStartup);

    void LogModel(string modelName, object? modelConfig)
    {
        if (modelConfig == null)
        {
            startupLogger.LogInformation("{Model} not configured in appsettings.", modelName);
            return;
        }

        // If it's a ModelConfig, log Hyperparameters explicitly for clarity
        if (modelConfig is SmartTickets.ML.Configuration.ModelConfig mc)
        {
            if (mc.Hyperparameters != null && mc.Hyperparameters.Count > 0)
            {
                startupLogger.LogInformation("Model {ModelName} config: ModelFileName={ModelFileName}, Algorithm={Algorithm}, AutoTrain={AutoTrain}",
                    modelName, mc.ModelFileName, mc.Algorithm, mc.AutoTrain);
                startupLogger.LogInformation("Model {ModelName} hyperparameters: {@Hyperparameters}", modelName, mc.Hyperparameters);
            }
            else
            {
                startupLogger.LogInformation("Model {ModelName} config: ModelFileName={ModelFileName}, Algorithm={Algorithm}, AutoTrain={AutoTrain} (no hyperparameters)",
                    modelName, mc.ModelFileName, mc.Algorithm, mc.AutoTrain);
            }
            return;
        }

        // Fallback: log the object
        startupLogger.LogInformation("Model {ModelName} config: {@Config}", modelName, modelConfig);
    }

    LogModel("SlaRisk", mlOptions.SlaRisk);
    LogModel("Satisfaction", mlOptions.Satisfaction);

    // Preload active model metadata on startup for health checks and diagnostics.
    var modelProvider = scopeForMl.ServiceProvider.GetRequiredService<IModelProvider>();
    foreach (var modelName in new[] { "SlaRisk", "Satisfaction" })
    {
        try
        {
            var metadata = modelProvider.GetMetadata(modelName);
            if (metadata is null)
            {
                startupLogger.LogWarning("Metadata preload for model {ModelName} returned null. The file or metadata may be missing.", modelName);
            }
            else
            {
                startupLogger.LogInformation("Metadata preloaded for model {ModelName} (version {Version}, trained on {TrainedOn:o}).", modelName, metadata.Version, metadata.TrainedOn);
            }
        }
        catch (Exception ex)
        {
            startupLogger.LogWarning(ex, "Failed to preload metadata for model {ModelName}.", modelName);
        }
    }
}

// MIDDLEWARE
// Keep API documentation available for local development without exposing it
// by default in deployed environments.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "SmartTickets API V1");
        c.RoutePrefix = "swagger";
    });
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}
app.UseMiddleware<CsrfOriginProtectionMiddleware>();
app.UseCors("SmartTicketsCors");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.MapHealthChecks("/api/health/ml", new HealthCheckOptions
{
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        var result = JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            entries = report.Entries.ToDictionary(
                e => e.Key,
                e => new
                {
                    status = e.Value.Status.ToString(),
                    description = e.Value.Description ?? string.Empty,
                    duration = e.Value.Duration.TotalMilliseconds.ToString("F0") + " ms"
                })
        });
        await context.Response.WriteAsync(result);
    }
});

app.Run();