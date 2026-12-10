using BistQuant.API.Extensions;
using BistQuant.API.Middleware;
using BistQuant.Application;
using BistQuant.Infrastructure;
using BistQuant.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Serilog;
using Microsoft.EntityFrameworkCore;

var bootstrapAdmin = args.Contains("--bootstrap-admin", StringComparer.Ordinal);
var migrateOnly = args.Contains("--migrate-only", StringComparer.Ordinal);
var reconcileData = args.Contains("--reconcile-market-data", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--bootstrap-admin" && a != "--migrate-only" && a != "--reconcile-market-data").ToArray());

// Configure Serilog structured logging
Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File("Logs/bistquant-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
    .CreateLogger();

builder.Host.UseSerilog();

// Add services to the container
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    });

// Add Application & Infrastructure layers
builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);
if (!bootstrapAdmin && !migrateOnly && !reconcileData) builder.Services.AddHostedService<BistQuant.Infrastructure.Services.MarketData.BackfillDispatcher>();

// Add Health Checks
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy("BIST Quant API is active."))
    .AddCheck<BistQuant.API.Health.DatabaseHealthCheck>("database")
    .AddCheck<BistQuant.API.Health.RedisHealthCheck>("redis")
    .AddCheck<BistQuant.API.Health.MarketDataFreshnessHealthCheck>("market_data")
    .AddCheck<BistQuant.API.Health.WorkerScanHealthCheck>("worker_scan")
    .AddCheck<BistQuant.API.Health.HolidayCalendarHealthCheck>("holiday_calendar");

// Add CORS: No AllowAnyOrigin in production
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? new[] { "http://localhost:3000", "https://localhost:3000" };

builder.Services.AddCors(options =>
{
    options.AddPolicy("DefaultCors", policy =>
    {
        if (builder.Environment.IsDevelopment())
        {
            policy.WithOrigins(allowedOrigins)
                  .SetIsOriginAllowed(origin => new Uri(origin).Host == "localhost" || new Uri(origin).Host == "127.0.0.1")
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        }
        else
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        }
    });
});

// Add Authentication & JWT Bearer: Fail startup in production if secret missing
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey))
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException("CRITICAL SECURITY ERROR: 'Jwt:Key' is missing in production environment. Startup aborted.");
    }
    jwtKey = "DEV_ONLY_INSECURE_SIGNING_KEY_DO_NOT_USE_IN_PRODUCTION_BistQuant2026!";
    builder.Configuration["Jwt:Key"] = jwtKey;
}

if (!builder.Environment.IsDevelopment() &&
    (System.Text.Encoding.UTF8.GetByteCount(jwtKey) < 32 || jwtKey.Contains("DEV_ONLY", StringComparison.OrdinalIgnoreCase)))
    throw new InvalidOperationException("Production requires a unique JWT key of at least 32 bytes.");

var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "BistQuantApi";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "BistQuantClient";

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.Events = new Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (!context.Request.Headers.ContainsKey("Authorization") &&
                context.Request.Cookies.TryGetValue("bistquant_session", out var token))
            {
                // Custom header + explicit CORS origins prevent cross-site cookie requests.
                if (context.Request.Headers["X-Bist-Browser"] != "1") context.Fail("Browser request header required.");
                else context.Token = token;
            }
            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var principal = context.Principal!;
            if (!long.TryParse(principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var id) ||
                !int.TryParse(principal.FindFirst("ver")?.Value, out var version))
            { context.Fail("Invalid session."); return; }
            var db = context.HttpContext.RequestServices.GetRequiredService<BistQuantDbContext>();
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, context.HttpContext.RequestAborted);
            if (user == null || !user.IsActive || user.TokenVersion != version ||
                user.Role != principal.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value)
                context.Fail("Session revoked.");
        }
    };
    options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtIssuer,
        ValidAudience = jwtAudience,
        IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(jwtKey)),
        ClockSkew = TimeSpan.Zero
    };
});

builder.Services.AddAuthorization();

// Add Rate Limiting
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value is string userId
                ? $"user:{userId}" : $"ip:{httpContext.Connection.RemoteIpAddress}",
            factory: partition => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 120,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(1)
            }));
});

// Add Swagger
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSwaggerDocumentation();
}

var app = builder.Build();

// Initialize Database schema and seed data
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<BistQuantDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    await DatabaseInitializer.InitializeDatabaseAsync(dbContext, logger, app.Environment.IsDevelopment() && !migrateOnly,
        migrateOnly || builder.Configuration.GetValue("Database:ApplyMigrations", app.Environment.IsDevelopment()));
    if (migrateOnly)
    {
        await RuntimeDatabaseAccount.ProvisionAsync(dbContext, builder.Configuration["Database:RuntimePassword"]);
        Log.CloseAndFlush();
        return;
    }
    if (reconcileData)
    {
        await MarketDataMaintenance.ReconcileAsync(dbContext,
            scope.ServiceProvider.GetRequiredService<BistQuant.Application.Common.Interfaces.ICorporateActionAdjustmentService>());
        Log.CloseAndFlush();
        return;
    }
    if (bootstrapAdmin)
    {
        await BistQuant.API.Extensions.AdminBootstrap.CreateAsync(scope.ServiceProvider, builder.Configuration);
        Log.CloseAndFlush();
        return;
    }
}

// Global Exception Handling Middleware
app.UseMiddleware<GlobalExceptionHandlingMiddleware>();

// Configure HTTP request pipeline
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "BIST Quant Scanner API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseCors("DefaultCors");

app.UseRouting();

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// Health Check Endpoints
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = r => r.Name == "self"
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = _ => true,
    ResultStatusCodes =
    {
        [HealthStatus.Healthy] = StatusCodes.Status200OK,
        [HealthStatus.Degraded] = StatusCodes.Status503ServiceUnavailable,
        [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
    }
});

app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = _ => true,
    ResultStatusCodes =
    {
        [HealthStatus.Healthy] = StatusCodes.Status200OK,
        [HealthStatus.Degraded] = StatusCodes.Status200OK,
        [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
    }
});

app.MapControllers();

try
{
    Log.Information("Starting BIST Quant Scanner API host...");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Host terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program { }
