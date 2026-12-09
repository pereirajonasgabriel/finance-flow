using System.Net;
using System.Net.Http.Json;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceFlow.IntegrationTests;

/// <summary>
/// Exercises the transaction endpoints over HTTP, through every layer, down to PostgreSQL.
/// </summary>
[Collection(ApiTestGroup.Name)]
public class TransactionEndpointsTests(FinanceFlowApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Post_WithValidBody_Returns201AndPersistsTransaction()
    {
        var request = new TransactionRequest(" Groceries ", 150.75m, "brl", new DateOnly(2026, 12, 1), null);

        var response = await _client.PostAsJsonAsync("/transactions", request, CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<TransactionResponse>(CancellationToken);
        Assert.NotNull(created);
        Assert.Equal($"/transactions/{created.Id}", response.Headers.Location?.ToString());
        Assert.Equal("Groceries", created.Description);
        Assert.Equal("BRL", created.Currency);

        using var scope = factory.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>()
            .Transactions.SingleAsync(transaction => transaction.Id == created.Id, CancellationToken);
        Assert.Equal(150.75m, saved.Amount);
        Assert.Null(saved.CategoryId);
    }

    [Fact]
    public async Task Get_AfterCreate_ReturnsTheSameTransaction()
    {
        var request = new TransactionRequest("Rent", 1200m, "BRL", new DateOnly(2026, 12, 5), null);
        var createResponse = await _client.PostAsJsonAsync("/transactions", request, CancellationToken);
        var created = await createResponse.Content.ReadFromJsonAsync<TransactionResponse>(CancellationToken);

        var response = await _client.GetAsync(createResponse.Headers.Location, CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fetched = await response.Content.ReadFromJsonAsync<TransactionResponse>(CancellationToken);
        Assert.NotNull(fetched);
        Assert.Equal(created!.Id, fetched.Id);
        Assert.Equal("Rent", fetched.Description);
        Assert.Equal(1200m, fetched.Amount);
        Assert.Null(fetched.CategoryId);
        Assert.Null(fetched.CategoryName);
    }

    [Fact]
    public async Task Get_WhenTransactionDoesNotExist_Returns404ProblemDetails()
    {
        var response = await _client.GetAsync($"/transactions/{Guid.NewGuid()}", CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(CancellationToken);
        Assert.Equal("Transaction not found", problem?.Title);
    }

    [Fact]
    public async Task Post_WithInvalidValues_Returns400WithEveryFieldError()
    {
        var body = new { description = "", amount = -1, currency = "R$" };

        var response = await _client.PostAsJsonAsync("/transactions", body, CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(CancellationToken);
        Assert.NotNull(problem);
        Assert.Equal(
            ["amount", "currency", "description", "transactionDate"],
            problem.Errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Post_WithMalformedJson_Returns400ProblemDetails()
    {
        using var content = new StringContent("{\"amount\": \"abc\"", System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/transactions", content, CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task List_ReturnsBoundedPagesNewestFirst()
    {
        await factory.ClearTransactionsAsync();
        foreach (var day in new[] { 1, 3, 2 })
        {
            var request = new TransactionRequest($"Day {day}", 10m, "BRL", new DateOnly(2026, 12, day), null);
            (await _client.PostAsJsonAsync("/transactions", request, CancellationToken)).EnsureSuccessStatusCode();
        }

        var first = await _client.GetFromJsonAsync<PagedResponse<TransactionResponse>>(
            "/transactions?page=1&pageSize=2", CancellationToken);
        var second = await _client.GetFromJsonAsync<PagedResponse<TransactionResponse>>(
            "/transactions?page=2&pageSize=2", CancellationToken);

        Assert.NotNull(first);
        Assert.Equal(["Day 3", "Day 2"], first.Items.Select(item => item.Description));
        Assert.Equal(3, first.TotalCount);
        Assert.Equal(2, first.TotalPages);
        Assert.NotNull(second);
        Assert.Equal(["Day 1"], second.Items.Select(item => item.Description));
    }

    [Fact]
    public async Task List_WithoutParameters_UsesDefaultPageSize()
    {
        var page = await _client.GetFromJsonAsync<PagedResponse<TransactionResponse>>("/transactions", CancellationToken);

        Assert.NotNull(page);
        Assert.Equal(1, page.Page);
        Assert.Equal(TransactionService.DefaultPageSize, page.PageSize);
    }

    [Theory]
    [InlineData("/transactions?page=1073741825&pageSize=2")]
    [InlineData("/transactions?page=2147483647&pageSize=100")]
    public async Task List_WithLargePageNumber_Returns200WithEmptyPage(string url)
    {
        var response = await _client.GetAsync(url, CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<PagedResponse<TransactionResponse>>(CancellationToken);
        Assert.NotNull(page);
        Assert.Empty(page.Items);
    }

    [Theory]
    [InlineData("/transactions?page=0")]
    [InlineData("/transactions?pageSize=101")]
    [InlineData("/transactions?page=abc")]
    public async Task List_WithInvalidParameters_Returns400ProblemDetails(string url)
    {
        var response = await _client.GetAsync(url, CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task OpenApiDocument_DescribesTransactionEndpoints()
    {
        var document = await _client.GetStringAsync("/openapi/v1.json", CancellationToken);

        Assert.Contains("\"/transactions\"", document, StringComparison.Ordinal);
        Assert.Contains("\"/transactions/{id}\"", document, StringComparison.Ordinal);
        Assert.Contains("\"TransactionRequest\"", document, StringComparison.Ordinal);
        Assert.Contains("\"UpdateTransaction\"", document, StringComparison.Ordinal);
        Assert.Contains("\"DeleteTransaction\"", document, StringComparison.Ordinal);
        Assert.Contains("\"/categories\"", document, StringComparison.Ordinal);
        Assert.Contains("\"/categories/{id}\"", document, StringComparison.Ordinal);
        Assert.Contains("\"CategoryRequest\"", document, StringComparison.Ordinal);
    }
}
