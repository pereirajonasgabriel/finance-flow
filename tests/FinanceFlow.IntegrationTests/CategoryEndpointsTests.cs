using System.Net;
using System.Net.Http.Json;
using FinanceFlow.Application.Categories;
using FinanceFlow.Application.Transactions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace FinanceFlow.IntegrationTests;

/// <summary>
/// Exercises the category endpoints and the transaction-category relationship over HTTP, down to PostgreSQL.
/// </summary>
/// <remarks>
/// Tests share one database, so each one uses names with a unique suffix instead of clearing tables.
/// </remarks>
[Collection(ApiTestGroup.Name)]
public class CategoryEndpointsTests(FinanceFlowApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Post_WithValidName_Returns201WithTrimmedName()
    {
        var name = UniqueName("Groceries");

        var response = await _client.PostAsJsonAsync("/categories", new CategoryRequest($"  {name}  "), CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CategoryResponse>(CancellationToken);
        Assert.NotNull(created);
        Assert.Equal(name, created.Name);
        Assert.Equal($"/categories/{created.Id}", response.Headers.Location?.ToString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"name\":null}")]
    [InlineData("{\"name\":\"\"}")]
    [InlineData("{\"name\":\"   \"}")]
    public async Task Post_WithMissingName_Returns400ProblemDetails(string body)
    {
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/categories", content, CancellationToken);

        await AssertValidationProblemAsync(response, "name");
    }

    [Fact]
    public async Task Post_WithTooLongName_Returns400ProblemDetails()
    {
        var response = await _client.PostAsJsonAsync("/categories", new CategoryRequest(new string('a', 101)), CancellationToken);

        await AssertValidationProblemAsync(response, "name");
    }

    [Fact]
    public async Task Post_WithNameDifferingOnlyByCase_Returns409()
    {
        var name = UniqueName("Food");
        await CreateCategoryAsync(name);

        var response = await _client.PostAsJsonAsync("/categories", new CategoryRequest($" {name.ToUpperInvariant()} "), CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "Category name already exists");
    }

    [Fact]
    public async Task Post_ConcurrentRequestsWithSameName_CreateExactlyOneCategory()
    {
        var name = UniqueName("Concurrent");
        var requests = Enumerable.Range(0, 10).Select(index =>
            _client.PostAsJsonAsync(
                "/categories",
                new CategoryRequest(index % 2 == 0 ? name : name.ToUpperInvariant()),
                CancellationToken));

        var responses = await Task.WhenAll(requests);

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.All(
            responses.Where(response => response.StatusCode != HttpStatusCode.Created),
            response => Assert.Equal(HttpStatusCode.Conflict, response.StatusCode));
        var categories = await ListCategoriesAsync();
        Assert.Single(categories, category => string.Equals(category.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Get_WhenCategoryExists_Returns200()
    {
        var created = await CreateCategoryAsync(UniqueName("Rent"));

        var response = await _client.GetAsync($"/categories/{created.Id}", CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fetched = await response.Content.ReadFromJsonAsync<CategoryResponse>(CancellationToken);
        Assert.Equal(created.Id, fetched!.Id);
        Assert.Equal(created.Name, fetched.Name);
    }

    [Fact]
    public async Task Get_WhenCategoryDoesNotExist_Returns404ProblemDetails()
    {
        var response = await _client.GetAsync($"/categories/{Guid.NewGuid()}", CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Category not found");
    }

    [Fact]
    public async Task List_ReturnsCategoriesAlphabeticallyIgnoringCase()
    {
        var suffix = Guid.NewGuid().ToString("N");
        foreach (var name in new[] { "zeta", "Alpha", "beta" })
        {
            await CreateCategoryAsync($"{name} {suffix}");
        }

        var names = (await ListCategoriesAsync())
            .Select(category => category.Name)
            .Where(name => name.EndsWith(suffix, StringComparison.Ordinal));

        Assert.Equal([$"Alpha {suffix}", $"beta {suffix}", $"zeta {suffix}"], names);
    }

    [Fact]
    public async Task Put_WithNewName_Returns200AndTransactionsShowNewName()
    {
        var category = await CreateCategoryAsync(UniqueName("Food"));
        var transaction = await CreateTransactionAsync(category.Id);
        var newName = UniqueName("Groceries");

        var response = await _client.PutAsJsonAsync($"/categories/{category.Id}", new CategoryRequest(newName), CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(newName, (await response.Content.ReadFromJsonAsync<CategoryResponse>(CancellationToken))!.Name);
        var fetched = await _client.GetFromJsonAsync<TransactionResponse>($"/transactions/{transaction.Id}", CancellationToken);
        Assert.Equal(category.Id, fetched!.CategoryId);
        Assert.Equal(newName, fetched.CategoryName);
    }

    [Fact]
    public async Task Put_ChangingOnlyLetterCasing_Returns200()
    {
        var name = UniqueName("food");
        var category = await CreateCategoryAsync(name);

        var response = await _client.PutAsJsonAsync($"/categories/{category.Id}", new CategoryRequest(name.ToUpperInvariant()), CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(name.ToUpperInvariant(), (await response.Content.ReadFromJsonAsync<CategoryResponse>(CancellationToken))!.Name);
    }

    [Fact]
    public async Task Put_ToAnotherCategorysName_Returns409()
    {
        var existing = await CreateCategoryAsync(UniqueName("Rent"));
        var category = await CreateCategoryAsync(UniqueName("Food"));

        var response = await _client.PutAsJsonAsync(
            $"/categories/{category.Id}", new CategoryRequest(existing.Name.ToLowerInvariant()), CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "Category name already exists");
    }

    [Fact]
    public async Task Put_WithInvalidName_Returns400()
    {
        var category = await CreateCategoryAsync(UniqueName("Food"));

        var response = await _client.PutAsJsonAsync($"/categories/{category.Id}", new CategoryRequest(""), CancellationToken);

        await AssertValidationProblemAsync(response, "name");
    }

    [Fact]
    public async Task Put_WhenCategoryDoesNotExist_Returns404()
    {
        var response = await _client.PutAsJsonAsync($"/categories/{Guid.NewGuid()}", new CategoryRequest("Food"), CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Category not found");
    }

    [Fact]
    public async Task Delete_WhenUnused_Returns204AndRemovesCategory()
    {
        var category = await CreateCategoryAsync(UniqueName("Old"));

        var response = await _client.DeleteAsync($"/categories/{category.Id}", CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/categories/{category.Id}", CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Delete_WhenUsedByTransaction_Returns409AndKeepsCategory()
    {
        var category = await CreateCategoryAsync(UniqueName("Bills"));
        await CreateTransactionAsync(category.Id);

        var response = await _client.DeleteAsync($"/categories/{category.Id}", CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "Category is in use");
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/categories/{category.Id}", CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Delete_WhenCategoryDoesNotExist_Returns404()
    {
        var response = await _client.DeleteAsync($"/categories/{Guid.NewGuid()}", CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Category not found");
    }

    [Fact]
    public async Task PostTransaction_WithCategory_ReturnsCategoryIdAndName()
    {
        var category = await CreateCategoryAsync(UniqueName("Food"));

        var created = await CreateTransactionAsync(category.Id);

        Assert.Equal(category.Id, created.CategoryId);
        Assert.Equal(category.Name, created.CategoryName);
        var fetched = await _client.GetFromJsonAsync<TransactionResponse>($"/transactions/{created.Id}", CancellationToken);
        Assert.Equal(category.Name, fetched!.CategoryName);
    }

    [Fact]
    public async Task PostTransaction_WithUnknownCategory_Returns404AndSavesNothing()
    {
        var description = UniqueName("Orphan");
        var request = new CreateTransactionRequest(description, 10m, "BRL", new DateOnly(2026, 12, 1), Guid.NewGuid());

        var response = await _client.PostAsJsonAsync("/transactions", request, CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Category not found");
        var page = await _client.GetFromJsonAsync<PagedResponse<TransactionResponse>>("/transactions?pageSize=100", CancellationToken);
        Assert.DoesNotContain(page!.Items, item => item.Description == description);
    }

    private static string UniqueName(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private async Task<CategoryResponse> CreateCategoryAsync(string name)
    {
        var response = await _client.PostAsJsonAsync("/categories", new CategoryRequest(name), CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CategoryResponse>(CancellationToken))!;
    }

    private async Task<TransactionResponse> CreateTransactionAsync(Guid categoryId)
    {
        var request = new CreateTransactionRequest("Purchase", 25.5m, "BRL", new DateOnly(2026, 12, 2), categoryId);
        var response = await _client.PostAsJsonAsync("/transactions", request, CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TransactionResponse>(CancellationToken))!;
    }

    private async Task<IReadOnlyList<CategoryResponse>> ListCategoriesAsync() =>
        (await _client.GetFromJsonAsync<List<CategoryResponse>>("/categories", CancellationToken))!;

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string title)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(CancellationToken);
        Assert.Equal(title, problem?.Title);
        Assert.Equal((int)status, problem?.Status);
    }

    private static async Task AssertValidationProblemAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(CancellationToken);
        Assert.Contains(field, problem!.Errors.Keys);
    }
}
