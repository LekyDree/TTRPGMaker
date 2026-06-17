using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Data;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Register the DbContext, configured to talk to PostgreSQL via Npgsql.
// The connection string comes from appsettings.json / appsettings.Development.json
// (or environment variables / user secrets in production) under
// "ConnectionStrings:Default".
builder.Services.AddDbContext<TTRPGMakerDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.Run();
