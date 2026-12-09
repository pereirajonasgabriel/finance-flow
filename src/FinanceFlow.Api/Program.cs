using FinanceFlow.Api;
using FinanceFlow.Api.Categories;
using FinanceFlow.Api.Transactions;
using FinanceFlow.Application;
using FinanceFlow.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

// Errors (400, 404, 500 and malformed requests) are returned as RFC 9457 Problem Details.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    // Serves the OpenAPI document at /openapi/v1.json.
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapHealthChecks("/health");
app.MapCategoryEndpoints();
app.MapTransactionEndpoints();

app.Run();

/// <summary>
/// Exposes the implicit Program class so tests can reference the API assembly.
/// </summary>
public partial class Program;
