using CallCenter.Contracts.Messaging;
using CallCenter.Contracts.Serialization;
using CallCenter.Core.Features.Auth;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Calls;
using CallCenter.Core.Features.Calls.Infrastructure;
using CallCenter.Core.Features.Calls.Infrastructure.Cdr;
using CallCenter.Core.Features.Carbodyshops;
using CallCenter.Core.Features.Carbodyshops.Infrastructure;
using CallCenter.Core.Features.Cases;
using CallCenter.Core.Features.Insurances;
using CallCenter.Core.Features.Prompts;
using CallCenter.Core.Features.Prompts.Infrastructure;
using CallCenter.Core.Features.Settings;
using CallCenter.Core.Features.Settings.Domain;
using CallCenter.Core.Features.Settings.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Shared.Infrastructure.Realtime;
using CallCenter.Core.Features.Shared.Infrastructure.Seed;
using CallCenter.Core.Features.Shared.Infrastructure.State;
using CallCenter.Core.Features.Telephony;
using CallCenter.Core.Features.Telephony.Infrastructure;
using CallCenter.PbxEdge;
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

var connectionString =
    builder.Configuration.GetConnectionString("MySql")
    ?? throw new InvalidOperationException("ConnectionStrings:MySql is required.");

var serverVersion =
    builder.Configuration["Database:ServerVersion"] ?? AppDefaults.MySqlServerVersion;
builder.Services.AddDbContext<CallCenterDbContext>(options =>
    options
        .UseMySql(connectionString, new MySqlServerVersion(Version.Parse(serverVersion)))
        .UseSnakeCaseNamingConvention()
);

builder.Services.Configure<TelephonyOptions>(
    builder.Configuration.GetSection(TelephonyOptions.SectionName)
);
builder.Services.Configure<PromptOptions>(
    builder.Configuration.GetSection(PromptOptions.SectionName)
);
builder.Services.Configure<CdrIngestionOptions>(
    builder.Configuration.GetSection(CdrIngestionOptions.SectionName)
);
builder.Services.Configure<GeocodingOptions>(
    builder.Configuration.GetSection(GeocodingOptions.SectionName)
);
builder.Services.Configure<RoutingOptions>(
    builder.Configuration.GetSection(RoutingOptions.SectionName)
);

var geocodingOptions =
    builder.Configuration.GetSection(GeocodingOptions.SectionName).Get<GeocodingOptions>()
    ?? new GeocodingOptions();
if (
    geocodingOptions.Provider.Equals("Disabled", StringComparison.OrdinalIgnoreCase)
    || geocodingOptions.Provider.Equals("None", StringComparison.OrdinalIgnoreCase)
)
{
    builder.Services.AddSingleton<IGeocodingProvider, DisabledGeocodingProvider>();
}
else if (geocodingOptions.Provider.Equals("Nominatim", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddHttpClient<NominatimGeocodingProvider>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(geocodingOptions.TimeoutSeconds, 1, 60));
    });
    builder.Services.AddTransient<IGeocodingProvider>(sp =>
        sp.GetRequiredService<NominatimGeocodingProvider>()
    );
}
else
{
    throw new InvalidOperationException(
        $"Unsupported Geocoding:Provider '{geocodingOptions.Provider}'. Use Nominatim or Disabled."
    );
}

var routingOptions =
    builder.Configuration.GetSection(RoutingOptions.SectionName).Get<RoutingOptions>()
    ?? new RoutingOptions();
if (
    routingOptions.Provider.Equals("Disabled", StringComparison.OrdinalIgnoreCase)
    || routingOptions.Provider.Equals("None", StringComparison.OrdinalIgnoreCase)
)
{
    builder.Services.AddSingleton<IRoutingProvider, DisabledRoutingProvider>();
}
else if (
    routingOptions.Provider.Equals("Demo", StringComparison.OrdinalIgnoreCase)
    || routingOptions.Provider.Equals("Synthetic", StringComparison.OrdinalIgnoreCase)
)
{
    builder.Services.AddSingleton<IRoutingProvider, DemoRoutingProvider>();
}
else if (routingOptions.Provider.Equals("Osrm", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddHttpClient<OsrmRoutingProvider>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(routingOptions.TimeoutSeconds, 1, 60));
    });
    builder.Services.AddTransient<IRoutingProvider>(sp =>
        sp.GetRequiredService<OsrmRoutingProvider>()
    );
}
else if (
    routingOptions.Provider.Equals("OpenRouteService", StringComparison.OrdinalIgnoreCase)
    || routingOptions.Provider.Equals("ORS", StringComparison.OrdinalIgnoreCase)
)
{
    builder.Services.AddHttpClient<OpenRouteServiceRoutingProvider>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(routingOptions.TimeoutSeconds, 1, 60));
    });
    builder.Services.AddTransient<IRoutingProvider>(sp =>
        sp.GetRequiredService<OpenRouteServiceRoutingProvider>()
    );
}
else
{
    throw new InvalidOperationException(
        $"Unsupported Routing:Provider '{routingOptions.Provider}'. Use Osrm, OpenRouteService, Demo or Disabled."
    );
}

builder.Services.AddHttpClient("threecx");

// --- PBX edge (3CX transport) ---------------------------------------------
builder.Services.AddSingleton<ThreeCxTokenProvider>();
builder.Services.AddSingleton<TelephonyGateway>();
builder.Services.AddSingleton<ITelephonyGateway>(sp => sp.GetRequiredService<TelephonyGateway>());
builder.Services.AddSingleton<CallControlParticipantService>();
builder.Services.AddSingleton<ActiveCallsService>();
builder.Services.AddSingleton<ActiveCallsMonitor>();
builder.Services.AddSingleton<ThreeCxCdrReportSource>();
builder.Services.AddSingleton<QueueDirectoryService>();
builder.Services.AddSingleton<QueueStatusService>();
builder.Services.AddSingleton<InboundCallTracker>();
builder.Services.AddSingleton<OutboundCallService>();
builder.Services.AddSingleton<CallDropService>();

// --- PBX edge <-> core messaging (in-memory queue for local host) ----------
builder.Services.AddSingleton<PbxEdgeRequestDispatcher>();
builder.Services.AddSingleton<IPbxCommandHandler>(sp =>
    sp.GetRequiredService<PbxEdgeRequestDispatcher>()
);
builder.Services.AddSingleton<IPbxQueryHandler>(sp =>
    sp.GetRequiredService<PbxEdgeRequestDispatcher>()
);
builder.Services.AddInMemoryPbxMessaging();

// --- Core state, realtime and command/query adapters -----------------------
builder.Services.AddSingleton<ISharedStateStore, MySqlSharedStateStore>();
builder.Services.AddSingleton<IOperatorPresence, SharedOperatorPresence>();
builder.Services.AddSingleton<OperatorWorkState>();
builder.Services.AddSingleton<RuntimeSettings>();
builder.Services.AddSingleton<PbxCallStore>();
builder.Services.AddSingleton<CoreTelephonyStatusStore>();
builder.Services.AddSingleton<ITelephonyStatusSource>(sp =>
    sp.GetRequiredService<CoreTelephonyStatusStore>()
);
builder.Services.AddSingleton<RoutingResolver>();
builder.Services.AddSingleton<RealtimeConnections>();
builder.Services.AddSingleton<IRealtimePublisher>(sp =>
    sp.GetRequiredService<RealtimeConnections>()
);
builder.Services.AddSingleton<OperatorRealtimeCommands>();
builder.Services.AddSingleton<IRealtimeCommandHandler, RealtimeCommandHandler>();
builder.Services.AddScoped<IRealtimeSessionSource, RealtimeSessionSource>();
builder.Services.AddSingleton<IncomingCallRegistry>();
builder.Services.AddSingleton<CallWaitingRegistry>();
builder.Services.AddSingleton<IncomingCallRouter>();
builder.Services.AddSingleton<IOutboundCallService, OutboundCallCoordinator>();
builder.Services.AddSingleton<ICallHangupService, CallHangupService>();
builder.Services.AddSingleton<IInboundCallTracker, BusInboundCallTracker>();
builder.Services.AddSingleton<IActiveCallsQuery, BusActiveCallsQuery>();
builder.Services.AddSingleton<IQueueDirectoryService, BusQueueDirectoryService>();
builder.Services.AddSingleton<IQueueStatusService, BusQueueStatusService>();
builder.Services.AddSingleton<ICdrReportSource, BusCdrReportSource>();
var hostEdgeInProcess = builder.Configuration.GetValue("Telephony:HostEdgeInProcess", true);
if (hostEdgeInProcess)
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ActiveCallsMonitor>());
    builder.Services.AddHostedService<ThreeCxConnector>();
}
builder.Services.AddSingleton<IPromptCompletionHandler, CaseSelectionPromptHandler>();
builder.Services.AddSingleton<PromptManager>();
if (builder.Configuration.GetValue("Prompt:RunExpirySweepInHost", true))
{
    builder.Services.AddHostedService<PromptExpiryService>();
}
builder.Services.AddSingleton<RealtimeHub>();
builder.Services.AddSingleton<CdrIngestionService>();
if (builder.Configuration.GetValue("CdrIngestion:RunInHost", true))
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<CdrIngestionService>());
}

var authMode = builder.Configuration["Auth:Mode"] ?? "Dev";
var useCognito = authMode.Equals("Cognito", StringComparison.OrdinalIgnoreCase);

var authBuilder = builder
    .Services.AddAuthentication(options =>
    {
        options.DefaultScheme = useCognito
            ? JwtBearerDefaults.AuthenticationScheme
            : DevAuthenticationHandler.SchemeName;
        options.DefaultChallengeScheme = options.DefaultScheme;
        options.DefaultAuthenticateScheme = options.DefaultScheme;
    })
    .AddScheme<AuthenticationSchemeOptions, DevAuthenticationHandler>(
        DevAuthenticationHandler.SchemeName,
        _ => { }
    );

if (useCognito)
{
    var authority = builder.Configuration["Cognito:Authority"];
    if (string.IsNullOrWhiteSpace(authority))
    {
        throw new InvalidOperationException(
            "Cognito:Authority is required when Auth:Mode=Cognito."
        );
    }

    authBuilder.AddJwtBearer(options =>
    {
        options.Authority = authority;
        options.RequireHttpsMetadata = builder.Configuration.GetValue(
            "Cognito:RequireHttpsMetadata",
            true
        );
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = authority,
            ValidateAudience = false,
            ValidateIssuerSigningKey = true,
            NameClaimType = "username",
            RoleClaimType = "cognito:groups",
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
            },
        };
    });
}

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

var allowedOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyHeader().AllowAnyMethod().AllowCredentials().WithOrigins(allowedOrigins);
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
app.MapGet("/health", () => Results.Ok(new { status = "ok", timeUtc = DateTime.UtcNow }))
    .AllowAnonymous();

if (builder.Configuration.GetValue("Realtime:EnableLocalWebSocket", true))
{
    app.Map(
        "/ws",
        branch =>
        {
            branch.Run(context =>
                context.RequestServices.GetRequiredService<RealtimeHub>().HandleAsync(context)
            );
        }
    );
}

var api = app.MapGroup("/api");
api.MapGet("/me", GetMe.Handle);
api.MapGet("/me/realtime-snapshot", GetRealtimeSnapshot.Handle);
api.MapPost("/me/activate", ActivateMe.Handle);
api.MapPut("/me/company", SetMyCompany.Handle);
api.MapPut("/me/extension", SetMyExtension.Handle);
api.MapPut("/me/pause", PauseMe.Handle);
api.MapPost("/me/call-waiting/{id}/dismiss", DismissCallWaiting.Handle);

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
api.MapPut("/cases/{id:int}/address", UpdateCaseAddress.Handle);
api.MapGet("/cases/{id:int}/carbodyshops", ListCaseCarbodyshops.Handle);
api.MapPut("/cases/{id:int}/carbodyshop-selection", StageCaseCarbodyshop.Stage);
api.MapDelete("/cases/{id:int}/carbodyshop-selection", StageCaseCarbodyshop.Clear);

api.MapGet("/carbodyshops", ManageCarbodyshops.List);
api.MapGet("/carbodyshops/{id:int}", ManageCarbodyshops.Get);
api.MapPost("/carbodyshops", ManageCarbodyshops.Create);
api.MapPut("/carbodyshops/{id:int}", ManageCarbodyshops.Update);
api.MapDelete("/carbodyshops/{id:int}", ManageCarbodyshops.Delete);
api.MapGet("/carbodyshops/{id:int}/availability", ManageCarbodyshops.Availability);

api.MapGet("/telephony/status", GetTelephonyStatus.Handle);
api.MapGet("/telephony/resolve", ResolveRouting.Handle);
api.MapGet("/telephony/participants", GetParticipants.Handle);
api.MapGet("/telephony/active-calls", GetActiveCalls.Handle);
api.MapGet("/telephony/queues", ManageQueues.List);
api.MapPut("/telephony/queues/{number}/agents", ManageQueues.UpdateAgents);

api.MapGet("/calls", ListCalls.Handle);
api.MapPost("/calls/outbound", StartOutboundCall.Handle);
api.MapPost("/calls/hangup", HangupCall.Handle);
api.MapPut("/calls/{id:long}/case", LinkCallCase.Handle);

api.MapPost("/prompts/{requestId}/answer", AnswerPrompt.Handle);
api.MapPost("/prompts/expire", ExpirePrompts.Handle).AllowAnonymous();
api.MapPost("/cdr/ingest", RunCdrIngestion.Handle).AllowAnonymous();

// PBX-facing prompt endpoint (same path/contract as the old BFF).
api.MapPost("/prompts", PostPrompt.Handle).AllowAnonymous();

await InitializeDatabaseAsync(app);

app.Run();

static async Task InitializeDatabaseAsync(WebApplication app)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");

    if (app.Configuration.GetValue("Database:ApplyMigrationsOnStartup", true))
    {
        var maxAttempts = app.Configuration.GetValue(
            "Database:MigrationMaxAttempts",
            AppLimits.DefaultMigrationMaxAttempts
        );
        var retrySeconds = app.Configuration.GetValue(
            "Database:MigrationRetrySeconds",
            AppLimits.DefaultMigrationRetrySeconds
        );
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
                    retrySeconds
                );
                await Task.Delay(TimeSpan.FromSeconds(retrySeconds));
            }
        }
    }

    if (app.Configuration.GetValue("Seed:Enabled", false))
    {
        await DbSeeder.SeedAsync(db, app.Configuration);
        logger.LogInformation("Seed completed.");
    }

    var runtime = scope.ServiceProvider.GetRequiredService<RuntimeSettings>();
    var saved = await db
        .AppSettings.AsNoTracking()
        .FirstOrDefaultAsync(x => x.Id == AppSettings.SingletonId);
    await runtime.SetWrapUpSecondsAsync(
        saved?.WrapUpSeconds
            ?? app.Configuration.GetValue("WrapUp:Seconds", AppDefaults.WrapUpSeconds),
        CancellationToken.None
    );
}

public partial class Program;
