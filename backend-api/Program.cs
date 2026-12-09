using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Threading.Channels;
using System.Threading.RateLimiting;
using BackendApi;
using BackendApi.Data;
using BackendApi.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// ---------- Data (JSON files; see Data/EfRecordRepository.cs for the EF Core / database version) ----------
builder.Services.AddSingleton<IRecordRepository, JsonRecordRepository>();
// builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("AppDb")));
// builder.Services.AddScoped<IRecordRepository, EfRecordRepository>();

// ---------- Auth & access security layer: JWT + RBAC + rate limiting ----------
builder.Services.AddSingleton<RbacService>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<TokenService>((o, tokens) =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = TokenService.Issuer,
            ValidAudience = TokenService.Audience,
            IssuerSigningKey = tokens.SigningKey,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
});

// ---------- Async task workers (in-memory queue for the sample) ----------
builder.Services.AddSingleton<ConcurrentDictionary<string, WorkflowInstance>>();
builder.Services.AddSingleton(Channel.CreateUnbounded<string>());
builder.Services.AddHostedService<WorkflowWorker>();

// ---------- OpenAPI / Swagger: the single source of truth for the API contract ----------
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Sample Backend API", Version = "v1" });
    var scheme = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
    };
    c.AddSecurityDefinition("Bearer", scheme);
    c.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = [] });
});

var app = builder.Build();

app.UseSwagger();       // /swagger/v1/swagger.json
app.UseSwaggerUI();     // /swagger
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).WithTags("System");

// ---------- Auth ----------
// DEMO ONLY: username-only login. Replace with your identity provider (OAuth2 / OIDC).
app.MapPost("/auth/token", (TokenRequest req, RbacService rbac, TokenService tokens) =>
    {
        var user = rbac.FindUser(req.Username);
        return user is null
            ? Results.Problem(statusCode: 401, title: "Unknown user")
            : Results.Ok(tokens.Issue(user, rbac.GetPermissions(user.Username)));
    })
    .Validate<TokenRequest>()
    .Produces<TokenResponse>()
    .WithTags("Auth");

app.MapGet("/me", (HttpContext http, RbacService rbac) =>
    {
        var username = http.User.FindFirst(JwtRegisteredClaimNames.Sub)!.Value;
        var user = rbac.FindUser(username);
        return Results.Ok(new { username, user?.DisplayName, user?.Groups, permissions = rbac.GetPermissions(username) });
    })
    .RequireAuthorization()
    .WithTags("Auth");

app.MapGet("/admin/rbac", (RbacService rbac) => Results.Ok(new
    {
        users = rbac.Users.Select(u => new { u.Username, u.DisplayName, u.Groups, permissions = rbac.GetPermissions(u.Username) }),
        groups = rbac.Groups,
        permissions = rbac.Permissions,
    }))
    .RequirePermission("admin.rbac.read")
    .WithTags("Auth");

// ---------- Domain: records ----------
app.MapGet("/records", async (string? category, string? search, IRecordRepository repo, CancellationToken ct) =>
        Results.Ok(await repo.ListAsync(category, search, ct)))
    .RequirePermission("records.read")
    .Produces<List<RecordItem>>()
    .WithTags("Records");

app.MapGet("/records/{id}", async (string id, IRecordRepository repo, CancellationToken ct) =>
        await repo.GetAsync(id, ct) is { } r ? Results.Ok(r) : Results.NotFound())
    .RequirePermission("records.read")
    .Produces<RecordItem>()
    .WithTags("Records");

// ---------- Domain: computation engine ----------
app.MapPost("/compute/quote", async (QuoteRequest req, IRecordRepository repo, CancellationToken ct) =>
    {
        var item = await repo.GetAsync(req.ProductId, ct);
        if (item is null) return Results.Problem(statusCode: 404, title: $"Product {req.ProductId} not found");

        var rules = new List<string>();
        var discountPct = req.DiscountPercent;
        if (req.Quantity >= 10)
        {
            discountPct += 5;
            rules.Add("Volume rule: +5% for quantity >= 10");
        }
        discountPct = Math.Min(discountPct, 50);

        var subtotal = item.UnitPrice * req.Quantity;
        var discount = Math.Round(subtotal * discountPct / 100, 2);
        var tax = Math.Round((subtotal - discount) * 0.08m, 2);
        rules.Add("Tax rule: 8% on discounted subtotal");
        if (item.InStock < req.Quantity) rules.Add($"Warning: only {item.InStock} in stock");

        return Results.Ok(new QuoteResponse(item.Id, item.Name, req.Quantity, item.UnitPrice, subtotal,
            discountPct, discount, tax, subtotal - discount + tax, item.Currency, rules));
    })
    .RequirePermission("quote.compute")
    .Validate<QuoteRequest>()
    .Produces<QuoteResponse>()
    .WithTags("Compute");

// ---------- Domain: workflow (async workers) ----------
app.MapPost("/workflow", async (WorkflowRequest req, HttpContext http,
        ConcurrentDictionary<string, WorkflowInstance> store, Channel<string> queue) =>
    {
        var wf = new WorkflowInstance($"WF-{Guid.NewGuid().ToString("N")[..8]}", req.Type, req.RecordId, req.Note,
            http.User.FindFirst(JwtRegisteredClaimNames.Sub)!.Value, DateTimeOffset.UtcNow);
        store[wf.Id] = wf;
        await queue.Writer.WriteAsync(wf.Id);
        return Results.Accepted($"/workflow/{wf.Id}", wf);
    })
    .RequirePermission("workflow.start")
    .Validate<WorkflowRequest>()
    .Produces<WorkflowInstance>(StatusCodes.Status202Accepted)
    .WithTags("Workflow");

app.MapGet("/workflow/{id}", (string id, ConcurrentDictionary<string, WorkflowInstance> store) =>
        store.TryGetValue(id, out var wf) ? Results.Ok(wf) : Results.NotFound())
    .RequirePermission("workflow.read")
    .Produces<WorkflowInstance>()
    .WithTags("Workflow");

app.Run();

/// <summary>Simulated async worker: picks workflows off the queue and completes them.</summary>
internal sealed class WorkflowWorker(Channel<string> queue, ConcurrentDictionary<string, WorkflowInstance> store,
    ILogger<WorkflowWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var id in queue.Reader.ReadAllAsync(stoppingToken))
        {
            if (!store.TryGetValue(id, out var wf)) continue;
            wf.Status = "InProgress";
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); // stands in for real work
            wf.Status = "Completed";
            wf.CompletedAt = DateTimeOffset.UtcNow;
            log.LogInformation("Workflow {Id} completed", id);
        }
    }
}
