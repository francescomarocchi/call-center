using CallCenter.Api.Features.Auth;
using CallCenter.Api.Features.Cases;
using CallCenter.Api.Features.Calls;
using CallCenter.Api.Features.Insurances;
using CallCenter.Api.Features.Prompts;
using CallCenter.Api.Features.Settings;
using CallCenter.Api.Features.Settings.Domain;
using CallCenter.Api.Features.Settings.Infrastructure;
using CallCenter.Api.Features.Telephony;
using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Shared.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Prompts.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using CallCenter.Api.Features.Telephony.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Seed;
using CallCenter.Api.Features.Shared.Infrastructure.Serialization;
using CallCenter.Api.Features.Calls.Infrastructure;
using CallCenter.Api.Features.Calls.Infrastructure.Cdr;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
});
builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();

var connectionString = builder.Configuration.GetConnectionString("MySql")
    ?? throw new InvalidOperationException("ConnectionStrings:MySql is required.");

var serverVersion = builder.Configuration["Database:ServerVersion"]
    ?? AppDefaults.MySqlServerVersion;
builder.Services.AddDbContext<CallCenterDbContext>(options =>
    options.UseMySql(connectionString, new MySqlServerVersion(Version.Parse(serverVersion)))
        .UseSnakeCaseNamingConvention());

builder.Services.Configure<TelephonyOptions>(
    builder.Configuration.GetSection(TelephonyOptions.SectionName));
builder.Services.Configure<PromptOptions>(
    builder.Configuration.GetSection(PromptOptions.SectionName));
builder.Services.Configure<CdrIngestionOptions>(
    builder.Configuration.GetSection(CdrIngestionOptions.SectionName));
builder.Services.AddHttpClient("threecx");
builder.Services.AddSingleton<ThreeCxTokenProvider>();
builder.Services.AddSingleton<IQueueStatusService, QueueStatusService>();
builder.Services.AddSingleton<TelephonyGateway>();
builder.Services.AddSingleton<ITelephonyGateway>(sp => sp.GetRequiredService<TelephonyGateway>());
builder.Services.AddSingleton<RoutingResolver>();
builder.Services.AddSingleton<OperatorWorkState>();
builder.Services.AddSingleton<RuntimeSettings>();
builder.Services.AddSingleton<RealtimeConnections>();
builder.Services.AddSingleton<IncomingCallRegistry>();
builder.Services.AddSingleton<CallWaitingRegistry>();
builder.Services.AddSingleton<IncomingCallRouter>();
builder.Services.AddSingleton<OutboundCallService>();
builder.Services.AddSingleton<ActiveCallHangupService>();
builder.Services.AddSingleton<InboundCallTracker>();
builder.Services.AddSingleton<ActiveCallsService>();
builder.Services.AddSingleton<ActiveCallsMonitor>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ActiveCallsMonitor>());
builder.Services.AddSingleton<PromptManager>();
builder.Services.AddSingleton<RealtimeHub>();
builder.Services.AddHostedService<ThreeCxConnector>();
builder.Services.AddHostedService<CdrIngestionService>();

var authMode = builder.Configuration["Auth:Mode"] ?? "Dev";
var useCognito = authMode.Equals("Cognito", StringComparison.OrdinalIgnoreCase);

var authBuilder = builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultScheme = useCognito
            ? JwtBearerDefaults.AuthenticationScheme
            : DevAuthenticationHandler.SchemeName;
        options.DefaultChallengeScheme = options.DefaultScheme;
        options.DefaultAuthenticateScheme = options.DefaultScheme;
    })
    .AddScheme<AuthenticationSchemeOptions, DevAuthenticationHandler>(
        DevAuthenticationHandler.SchemeName,
        _ => { });

if (useCognito)
{
    var authority = builder.Configuration["Cognito:Authority"];
    if (string.IsNullOrWhiteSpace(authority))
    {
        throw new InvalidOperationException("Cognito:Authority is required when Auth:Mode=Cognito.");
    }

    authBuilder.AddJwtBearer(options =>
    {
        options.Authority = authority;
        options.RequireHttpsMetadata = builder.Configuration.GetValue("Cognito:RequireHttpsMetadata", true);
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = authority,
            ValidateAudience = false,
            ValidateIssuerSigningKey = true,
            NameClaimType = "username",
            RoleClaimType = "cognito:groups"
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                // The browser cannot set an Authorization header on a WebSocket.
                if (context.HttpContext.Request.Path.StartsWithSegments("/ws"))
                {
                    var token = context.Request.Query["access_token"].FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(token))
                    {
                        context.Token = token;
                    }
                }

                return Task.CompletedTask;
            }
        };
    });
}

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

var allowedOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()
            .WithOrigins(allowedOrigins);
    });
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseWebSockets();

app.MapOpenApi();
app.MapGet("/health", () => Results.Ok(new { status = "ok", timeUtc = DateTime.UtcNow })).AllowAnonymous();

app.Map("/ws", branch =>
{
    branch.Run(context => context.RequestServices.GetRequiredService<RealtimeHub>().HandleAsync(context));
});

var api = app.MapGroup("/api");
api.MapGet("/me", GetMe.Handle);
api.MapPost("/me/activate", ActivateMe.Handle);
api.MapPut("/me/company", SetMyCompany.Handle);
api.MapPut("/me/extension", SetMyExtension.Handle);
api.MapPut("/me/pause", PauseMe.Handle);

api.MapGet("/insurances", ListInsurances.Handle);

api.MapGet("/settings", SettingsEndpoints.Get);
api.MapPut("/settings", SettingsEndpoints.Update);

api.MapGet("/cases", ListCases.Handle);
api.MapGet("/cases/{id:int}", GetCase.Handle);
api.MapPost("/cases", CreateCase.Handle);
api.MapGet("/cases/callbacks", ListCallbacks.Handle);
api.MapGet("/cases/agenda", ListAgenda.Handle);
api.MapGet("/cases/lookup", SearchCases.Handle);
api.MapPost("/cases/next", NextCase.Handle);
api.MapPost("/cases/{id:int}/assignment", AssignCase.Handle);
api.MapPost("/cases/{id:int}/open", OpenCase.Handle);
api.MapPost("/cases/{id:int}/release", ReleaseCase.Handle);
api.MapPost("/cases/{id:int}/wrap-up", WrapUpCase.Handle);
api.MapPut("/cases/{id:int}/callbacks/{callbackId:long}", ManageCaseCallback.Update);
api.MapDelete("/cases/{id:int}/callbacks/{callbackId:long}", ManageCaseCallback.Delete);
api.MapPost("/cases/{id:int}/claim-number", SetClaimNumber.Handle);
api.MapGet("/cases/{id:int}/notes", ListCaseNotes.Handle);
api.MapPost("/cases/{id:int}/notes", CreateCaseNote.Handle);

api.MapGet("/telephony/status", GetTelephonyStatus.Handle);
api.MapGet("/telephony/resolve", ResolveRouting.Handle);
api.MapGet("/telephony/participants", GetParticipants.Handle);
api.MapGet("/telephony/active-calls", GetActiveCalls.Handle);

api.MapGet("/calls", ListCalls.Handle);
api.MapPost("/calls/outbound", StartOutboundCall.Handle);
api.MapPost("/calls/hangup", HangupCall.Handle);
api.MapPut("/calls/{id:long}/case", LinkCallCase.Handle);

// PBX-facing prompt endpoint (same path/contract as the old BFF).
api.MapPost("/prompts", PostPrompt.Handle).AllowAnonymous();

await InitializeDatabaseAsync(app);

app.Run();

static async Task InitializeDatabaseAsync(WebApplication app)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");

    var maxAttempts = app.Configuration.GetValue(
        "Database:MigrationMaxAttempts",
        AppLimits.DefaultMigrationMaxAttempts);
    var retrySeconds = app.Configuration.GetValue(
        "Database:MigrationRetrySeconds",
        AppLimits.DefaultMigrationRetrySeconds);
    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
        try
        {
            await db.Database.MigrateAsync();
            break;
        }
        catch (Exception ex) when (attempt < maxAttempts)
        {
            logger.LogWarning(
                ex,
                "Database not ready (attempt {Attempt}/{Max}). Retrying in {Seconds}s.",
                attempt,
                maxAttempts,
                retrySeconds);
            await Task.Delay(TimeSpan.FromSeconds(retrySeconds));
        }
    }

    if (app.Configuration.GetValue("Seed:Enabled", false))
    {
        await DbSeeder.SeedAsync(db, app.Configuration);
        logger.LogInformation("Seed completed.");
    }

    var runtime = scope.ServiceProvider.GetRequiredService<RuntimeSettings>();
    var saved = await db.AppSettings
        .AsNoTracking()
        .FirstOrDefaultAsync(x => x.Id == AppSettings.SingletonId);
    runtime.WrapUpSeconds = saved?.WrapUpSeconds
        ?? app.Configuration.GetValue("WrapUp:Seconds", AppDefaults.WrapUpSeconds);
}
