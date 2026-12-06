using System.Text;
using Aria.Contracts.Security;
using Aria.Infrastructure;
using Aria.Infrastructure.Persistence;
using Aria.Infrastructure.Services;
using Aria.Server.Endpoints;
using Aria.Server.Middleware;
using Aria.Server.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService(options => options.ServiceName = "AriaServer");

Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .CreateLogger();
builder.Host.UseSerilog();

builder.Services.AddAriaInfrastructure(builder.Configuration);

var jwtOptions = new JwtOptions();
builder.Configuration.GetSection("Jwt").Bind(jwtOptions);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });

builder.Services.AddSignalR();
builder.Services.AddHostedService<Aria.Server.Workers.PrintQueueWorker>();
builder.Services.AddHostedService<Aria.Server.Workers.SmsDispatchWorker>();
builder.Services.AddHostedService<Aria.Server.Workers.CloudSyncWorker>();
builder.Services.AddHostedService<Aria.Server.Workers.ScheduledBackupWorker>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddAuthorization(options =>
{
    foreach (var perm in Permissions.All)
    {
        options.AddPolicy(perm, policy => policy.Requirements.Add(new PermissionRequirement(perm)));
    }
});

var app = builder.Build();

app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<LicenseEnforcementMiddleware>();

app.MapHub<Aria.Server.Hubs.PosHub>("/hubs/pos");
app.MapPhase1Endpoints();
app.MapPhase2Endpoints();
app.MapPhase3Endpoints();
app.MapPhase4And5Endpoints();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AriaDbContext>();
    await db.Database.EnsureCreatedAsync();
    var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
    await seeder.SeedAsync();
}

app.Run();

public partial class Program;
