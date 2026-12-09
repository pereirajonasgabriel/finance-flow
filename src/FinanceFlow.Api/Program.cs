using FinanceFlow.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // Serves the OpenAPI document at /openapi/v1.json.
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapHealthChecks("/health");

app.Run();

/// <summary>
/// Exposes the implicit Program class so tests can reference the API assembly.
/// </summary>
public partial class Program;
