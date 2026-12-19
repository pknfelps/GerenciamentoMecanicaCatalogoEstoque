using GerenciamentoMecanica.Observability;
using GerenciamentoMecanica.OpenApi;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Authentication;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Configuration;
using GerenciamentoMecanicaCatalogoEstoque.Application;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Messaging;
using GerenciamentoMecanicaCatalogoEstoque.Application.Persistence;
using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.HealthChecks;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Repositories;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Transactions;
using GerenciamentoMecanicaCatalogoEstoque.Middleware;
using GerenciamentoMecanica.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System.Data;
using System.Text;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var resumeOutbox = args is ["--resume-outbox", ..];
var builder = WebApplication.CreateBuilder(resumeOutbox ? [] : args);
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
var configuration = builder.Configuration;
if (resumeOutbox)
{
    Environment.ExitCode = await OutboxRegistration.ResumeAsync(args, configuration);
    return;
}
builder.AddServiceObservability("mecanica-catalogo-estoque");
await AwsRuntimeSecrets.ConfigureAsync(configuration);
var connection = configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
var issuer = configuration["Jwt:Issuer"] ?? throw new InvalidOperationException("JWT issuer not configured.");
var audience = configuration["Jwt:Audience"] ?? throw new InvalidOperationException("JWT audience not configured.");
var key = configuration["Jwt:Key"];
if (key is null || key.Length < 32)
    throw new InvalidOperationException("JWT signing key must contain at least 32 characters.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.Events = new JwtBearerEvents { OnTokenValidated = GatewayUserIdentity.ApplyAsync };
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = issuer,
        ValidAudience = audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
        ClockSkew = TimeSpan.Zero
    };
});
builder.Services.AddWorkloadAuthorization();
builder.Services.AddControllers();
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connection));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOutbox(configuration);
builder.Services.AddInbox(configuration);
builder.Services.AddScoped<IDbConnection>(provider => provider.GetRequiredService<NpgsqlDataSource>().OpenConnection());
builder.Services.AddScoped<DbTransactionContext>();
builder.Services.AddScoped<ITransactionManager, TransactionManager>();
builder.Services.AddScoped<ICatalogRepository, CatalogRepository>();
builder.Services.AddScoped<IStockRepository, StockRepository>();
builder.Services.AddScoped<ICatalogService, CatalogService>();
builder.Services.AddScoped<IStockService, StockService>();
builder.Services.AddScoped<IReservationStore, ReservationRepository>();
builder.Services.AddScoped<IReservations, ReservationService>();
builder.Services.AddHealthChecks().AddCheck<PostgreSqlHealthCheck>("postgresql", tags: ["ready"], timeout: TimeSpan.FromSeconds(2));

builder.Services.AddPublicOpenApi();

var app = builder.Build();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health/startup", new HealthCheckOptions { Predicate = _ => false }).DisableHttpMetrics();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).DisableHttpMetrics();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).DisableHttpMetrics();
app.Run();

public partial class Program { }
