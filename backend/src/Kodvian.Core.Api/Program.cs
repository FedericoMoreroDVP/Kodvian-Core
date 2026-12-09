using System.Text;
using Kodvian.Core.Api.Auth;
using Kodvian.Core.Api.Configuration;
using Kodvian.Core.Api.Middleware;
using Kodvian.Core.Application.Common.Security;
using Kodvian.Core.Infrastructure.Extensions;
using Kodvian.Core.Infrastructure.Health;
using Kodvian.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var isDevelopment = builder.Environment.IsDevelopment();
RuntimeConfigurationValidator.Validate(builder.Configuration, isDevelopment);

var jwtKey = builder.Configuration["Jwt:Key"]!;
var jwtIssuer = builder.Configuration["Jwt:Issuer"];
var jwtAudience = builder.Configuration["Jwt:Audience"];

builder.Services.AddControllers();
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 15 * 1024 * 1024;
});
builder.Services
    .AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("postgres", tags: new[] { "ready" })
    .AddCheck<StorageHealthCheck>("storage", tags: new[] { "ready" });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Kodvian Core API", Version = "v1" });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Ingresa el token JWT: Bearer {token}"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddInfrastructure(builder.Configuration, isDevelopment);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.Request.Cookies.TryGetValue("auth_token", out var token) && !string.IsNullOrWhiteSpace(token))
                {
                    context.Token = token;
                }

                return Task.CompletedTask;
            },
            OnTokenValidated = SessionTokenValidation.ValidateAsync
        };

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdministrationRead", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.AdministrationRead));

    options.AddPolicy("DashboardRead", policy =>
        policy.RequireRole(RoleNames.Administrator).RequireClaim(CustomClaimTypes.Permission, PermissionCodes.DashboardRead));

    options.AddPolicy("ClientsRead", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.ClientsRead));

    options.AddPolicy("ClientsWrite", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.ClientsWrite));

    options.AddPolicy("ProjectsRead", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.ProjectsRead));

    options.AddPolicy("ProjectsWrite", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.ProjectsWrite));

    options.AddPolicy("TasksRead", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.TasksRead));

    options.AddPolicy("TasksWrite", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.TasksWrite));

    options.AddPolicy("MeetingsRead", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.MeetingsRead));

    options.AddPolicy("MeetingsWrite", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.MeetingsWrite));

    options.AddPolicy("MeetingsCancel", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.MeetingsCancel));

    options.AddPolicy("TeamRead", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.TeamRead));

    options.AddPolicy("TeamWrite", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.TeamWrite));

    options.AddPolicy("AdministratorOnly", policy =>
        policy.RequireRole(RoleNames.Administrator));

    options.AddPolicy("AiOfficeUse", policy =>
        // Cualquier rol con ai.office.use; cada herramienta revalida sus propios permisos de dominio.
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.AiOfficeUse));

    options.AddPolicy("FinancesRead", policy =>
        policy.RequireRole(RoleNames.Administrator).RequireClaim(CustomClaimTypes.Permission, PermissionCodes.FinancesRead));

    options.AddPolicy("FinancesWrite", policy =>
        policy.RequireRole(RoleNames.Administrator).RequireClaim(CustomClaimTypes.Permission, PermissionCodes.FinancesWrite));

    options.AddPolicy("ProjectsDocumentsRead", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.ProjectsDocumentsRead));

    options.AddPolicy("ProjectsDocumentsWrite", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.ProjectsDocumentsWrite));

    options.AddPolicy("ProjectsDocumentsDelete", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.ProjectsDocumentsDelete));

    options.AddPolicy("DeveloperWorkRead", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.DeveloperWorkRead));

    options.AddPolicy("DeveloperTasksStatusWrite", policy =>
        policy.RequireClaim(CustomClaimTypes.Permission, PermissionCodes.DeveloperTasksStatusWrite));
});

var allowedOrigins = builder.Configuration["Cors:AllowedOrigins"];
if (!string.IsNullOrWhiteSpace(allowedOrigins))
{
    var origins = allowedOrigins
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    builder.Services.AddCors(options =>
    {
        options.AddPolicy("FrontendCors", policy =>
        {
            policy.WithOrigins(origins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        });
    });
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("AuthLogin", context => RateLimitPartition.GetFixedWindowLimiter(
        GetRateLimitPartitionKey(context, "login"),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        }));
    options.AddPolicy("AiProviderConnectionTest", context => RateLimitPartition.GetFixedWindowLimiter(
        GetRateLimitPartitionKey(context, "ai-provider-test"),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 3,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        }));
    options.AddPolicy("AiConversationMessages", context => RateLimitPartition.GetFixedWindowLimiter(
        GetRateLimitPartitionKey(context, "ai-conversation"),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        }));
});

var knownProxyAddresses = RuntimeConfigurationValidator.ParseKnownProxies(builder.Configuration);
var forwardedHeadersEnabled = builder.Configuration.GetValue<bool>("ForwardedHeaders:Enabled");
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
    foreach (var address in knownProxyAddresses)
    {
        options.KnownProxies.Add(address);
    }
});

var app = builder.Build();

if (forwardedHeadersEnabled && knownProxyAddresses.Count > 0)
{
    app.UseForwardedHeaders();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// TLS terminates at Railway's proxy; do not redirect HTTP->HTTPS inside the container.
if (app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

if (!string.IsNullOrWhiteSpace(allowedOrigins))
{
    app.UseCors("FrontendCors");
}

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
        "font-src 'self' https://fonts.gstatic.com data:; " +
        "img-src 'self' data: blob:; " +
        "connect-src 'self'; " +
        "frame-ancestors 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseMiddleware<ErrorHandlingMiddleware>();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/healthz", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/healthz/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/healthz/ready", new HealthCheckOptions
{
    Predicate = healthCheck => healthCheck.Tags.Contains("ready")
});
app.MapFallbackToFile("index.html");

var applyMigrationsOnStartup = builder.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
var seedOnStartup = builder.Configuration.GetValue<bool>("Database:SeedOnStartup");

if (applyMigrationsOnStartup)
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<KodvianDbContext>();
    await dbContext.Database.MigrateAsync();
}

if (seedOnStartup)
{
    await DbSeeder.SeedAdminUserAsync(app.Services, app.Configuration);
    await DbSeeder.SeedFinancialCategoriesAsync(app.Services);
}

app.Run();

static string GetRateLimitPartitionKey(HttpContext context, string policy)
{
    var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
    var clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    return string.IsNullOrWhiteSpace(userId)
        ? $"{policy}:ip:{clientIp}"
        : $"{policy}:user:{userId}";
}
