using System.Net;
using System.Net.Http.Json;
using System.Text;
using FinanceFlow.Application.Categories;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceFlow.IntegrationTests;

/// <summary>
/// Exercises PUT and DELETE /transactions/{id} over HTTP, checking the rows in PostgreSQL directly.
/// </summary>
[Collection(ApiTestGroup.Name)]
public class TransactionUpdateDeleteTests(FinanceFlowApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Put_WithValidBody_Returns200AndPersistsEveryField()
    {
        var food = await CreateCategoryAsync("Food");
        var rent = await CreateCategoryAsync("Rent");
        var original = await CreateTransactionAsync(food.Id);
        var request = new TransactionRequest(" Landlord ", 1200.5m, "usd", new DateOnly(2026, 11, 30), rent.Id);

        var response = await _client.PutAsJsonAsync($"/transactions/{original.Id}", request, CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<TransactionResponse>(CancellationToken);
        Assert.NotNull(updated);
        Assert.Equal(original.Id, updated.Id);
        Assert.Equal("Landlord", updated.Description);
        Assert.Equal(1200.5m, updated.Amount);
        Assert.Equal("USD", updated.Currency);
        Assert.Equal(new DateOnly(2026, 11, 30), updated.TransactionDate);
        Assert.Equal(rent.Id, updated.CategoryId);
        Assert.Equal(rent.Name, updated.CategoryName);

        var stored = await LoadFromDatabaseAsync(original.Id);
        Assert.NotNull(stored);
        Assert.Equal("Landlord", stored.Description);
        Assert.Equal(1200.5m, stored.Amount);
        Assert.Equal("USD", stored.Currency);
        Assert.Equal(new DateOnly(2026, 11, 30), stored.TransactionDate);
        Assert.Equal(rent.Id, stored.CategoryId);
        Assert.Equal(original.CreatedAt.ToUnixTimeMilliseconds(), stored.CreatedAt.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task Put_AssigningCategoryToUncategorizedTransaction_ReturnsItsCurrentName()
    {
        var original = await CreateTransactionAsync(categoryId: null);
        var category = await CreateCategoryAsync("Travel");

        var updated = await PutAsync(original.Id, Request(category.Id));

        Assert.Equal(category.Id, updated.CategoryId);
        Assert.Equal(category.Name, updated.CategoryName);
    }

    [Fact]
    public async Task Put_WithNullCategoryId_RemovesCategory()
    {
        var category = await CreateCategoryAsync("Food");
        var original = await CreateTransactionAsync(category.Id);

        var updated = await PutAsync(original.Id, Request(categoryId: null));

        Assert.Null(updated.CategoryId);
        Assert.Null(updated.CategoryName);
        Assert.Null((await LoadFromDatabaseAsync(original.Id))!.CategoryId);
    }

    [Fact]
    public async Task Put_WithoutCategoryIdField_RemovesCategory()
    {
        var category = await CreateCategoryAsync("Food");
        var original = await CreateTransactionAsync(category.Id);
        using var content = Json("""{"description":"Groceries","amount":10,"currency":"BRL","transactionDate":"2026-12-01"}""");

        var response = await _client.PutAsync($"/transactions/{original.Id}", content, CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await response.Content.ReadFromJsonAsync<TransactionResponse>(CancellationToken))!.CategoryId);
    }

    [Fact]
    public async Task Put_WithUnknownCategory_Returns404AndDoesNotModifyTransaction()
    {
        var category = await CreateCategoryAsync("Food");
        var original = await CreateTransactionAsync(category.Id);
        var request = new TransactionRequest("Changed", 999m, "USD", new DateOnly(2026, 1, 1), Guid.NewGuid());

        var response = await _client.PutAsJsonAsync($"/transactions/{original.Id}", request, CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Category not found");
        var stored = await LoadFromDatabaseAsync(original.Id);
        Assert.Equal(original.Description, stored!.Description);
        Assert.Equal(original.Amount, stored.Amount);
        Assert.Equal(original.Currency, stored.Currency);
        Assert.Equal(original.TransactionDate, stored.TransactionDate);
        Assert.Equal(category.Id, stored.CategoryId);
    }

    [Fact]
    public async Task Put_WhenTransactionDoesNotExist_Returns404AndCreatesNothing()
    {
        var id = Guid.NewGuid();

        var response = await _client.PutAsJsonAsync($"/transactions/{id}", Request(), CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Transaction not found");
        Assert.Null(await LoadFromDatabaseAsync(id));
    }

    [Fact]
    public async Task Put_WithInvalidValues_Returns400WithEveryFieldAndDoesNotModify()
    {
        var original = await CreateTransactionAsync(categoryId: null);
        using var content = Json("""{"description":" ","amount":-1,"currency":"R$"}""");

        var response = await _client.PutAsync($"/transactions/{original.Id}", content, CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(CancellationToken);
        Assert.Equal(
            ["amount", "currency", "description", "transactionDate"],
            problem!.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(original.Description, (await LoadFromDatabaseAsync(original.Id))!.Description);
    }

    [Theory]
    [InlineData("{\"description\": ")]
    [InlineData("")]
    public async Task Put_WithMalformedOrMissingBody_Returns400ProblemDetails(string body)
    {
        var original = await CreateTransactionAsync(categoryId: null);
        using var content = Json(body);

        var response = await _client.PutAsync($"/transactions/{original.Id}", content, CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Delete_WhenTransactionExists_Returns204AndKeepsCategoryAndOtherTransactions()
    {
        var category = await CreateCategoryAsync("Food");
        var toDelete = await CreateTransactionAsync(category.Id);
        var other = await CreateTransactionAsync(category.Id);

        var response = await _client.DeleteAsync($"/transactions/{toDelete.Id}", CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/transactions/{toDelete.Id}", CancellationToken)).StatusCode);
        Assert.Null(await LoadFromDatabaseAsync(toDelete.Id));
        Assert.Equal(category.Id, (await LoadFromDatabaseAsync(other.Id))!.CategoryId);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/categories/{category.Id}", CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Delete_LastTransactionOfCategory_AllowsDeletingTheCategory()
    {
        var category = await CreateCategoryAsync("Temporary");
        var transaction = await CreateTransactionAsync(category.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.DeleteAsync($"/categories/{category.Id}", CancellationToken)).StatusCode);

        await _client.DeleteAsync($"/transactions/{transaction.Id}", CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/categories/{category.Id}", CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Delete_WhenTransactionDoesNotExist_Returns404ProblemDetails()
    {
        var response = await _client.DeleteAsync($"/transactions/{Guid.NewGuid()}", CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Transaction not found");
    }

    [Fact]
    public async Task Delete_Twice_Returns404TheSecondTime()
    {
        var transaction = await CreateTransactionAsync(categoryId: null);

        var first = await _client.DeleteAsync($"/transactions/{transaction.Id}", CancellationToken);
        var second = await _client.DeleteAsync($"/transactions/{transaction.Id}", CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
    }

    private static TransactionRequest Request(Guid? categoryId = null) =>
        new("Groceries", 100m, "BRL", new DateOnly(2026, 12, 1), categoryId);

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private async Task<CategoryResponse> CreateCategoryAsync(string prefix)
    {
        var response = await _client.PostAsJsonAsync("/categories", new CategoryRequest($"{prefix} {Guid.NewGuid():N}"), CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CategoryResponse>(CancellationToken))!;
    }

    private async Task<TransactionResponse> CreateTransactionAsync(Guid? categoryId)
    {
        var request = new TransactionRequest("Groceries", 100m, "BRL", new DateOnly(2026, 12, 1), categoryId);
        var response = await _client.PostAsJsonAsync("/transactions", request, CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TransactionResponse>(CancellationToken))!;
    }

    private async Task<TransactionResponse> PutAsync(Guid id, TransactionRequest request)
    {
        var response = await _client.PutAsJsonAsync($"/transactions/{id}", request, CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TransactionResponse>(CancellationToken))!;
    }

    /// <summary>Reads the row with a fresh DbContext, bypassing the API, to check what PostgreSQL holds.</summary>
    private async Task<Domain.Transactions.Transaction?> LoadFromDatabaseAsync(Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>()
            .Transactions.AsNoTracking()
            .SingleOrDefaultAsync(transaction => transaction.Id == id, CancellationToken);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string title)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(CancellationToken);
        Assert.Equal(title, problem?.Title);
    }
}
