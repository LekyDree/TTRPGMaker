using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Data;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Register the DbContext, configured to talk to PostgreSQL via Npgsql.
// The connection string comes from appsettings.json / appsettings.Development.json
// (or environment variables / user secrets in production) under
// "ConnectionStrings:Default".
builder.Services.AddDbContext<TTRPGMakerDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddSingleton<TokenService>();

// Keeps characters' formula values and dependency rows up to date (see CharacterResolution).
builder.Services.AddScoped<TTRPGMaker.Api.Characters.CharacterResolution>();

// The clock the notification timers run on (the API tests swap in one they can move forward).
builder.Services.AddSingleton(TimeProvider.System);

// Like/download/comment notifications, and the background job that sends their summaries.
builder.Services.AddScoped<TTRPGMaker.Api.Community.ActivityNotifier>();
builder.Services.AddHostedService<TTRPGMaker.Api.Community.NotificationSweeper>();

// Reports, removals, appeals and suspensions.
builder.Services.AddScoped<TTRPGMaker.Api.Moderation.ModerationService>();
builder.Services.AddScoped<TTRPGMaker.Api.Groups.ContentAccess>();

// JWT bearer auth for the access token. The signing key here comes from
// appsettings.Development.json for local dev (already gitignored, same
// as the DB connection string) - in a real deployment this needs to come
// from an actual secrets manager or environment variable instead, not a
// committed file.
var jwtSigningKey = builder.Configuration["Jwt:SigningKey"]
    ?? throw new InvalidOperationException("Jwt:SigningKey is not configured.");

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
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSigningKey)),
            ValidateLifetime = true,
            // Access tokens are short-lived (1 hour) by design - no need
            // for extra clock-skew tolerance beyond the default.
        };

        // A deleted account's access token must stop working at once, not when
        // it expires: otherwise it could still reach endpoints that create rows
        // owned by a user that no longer exists.
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var sub = context.Principal?.FindFirst("sub")?.Value;
                var db = context.HttpContext.RequestServices.GetRequiredService<TTRPGMakerDbContext>();
                if (!Guid.TryParse(sub, out var userId) || !await db.Users.AnyAsync(u => u.Id == userId))
                {
                    context.Fail("This account no longer exists.");
                }
            },
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

// "dotnet run -- admin grant|revoke USERNAME" / "admin list": change admins and exit.
if (await TTRPGMaker.Api.Moderation.AdminCommand.TryRun(app, args))
{
    return;
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Lets the API tests (WebApplicationFactory<Program>) see the generated Program class.
public partial class Program { }
