using FinanceFlow.Application;
using FinanceFlow.Application.Categories;

namespace FinanceFlow.UnitTests.Application;

public class CategoryServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryCategoryRepository _repository = new();
    private readonly CategoryService _service;

    public CategoryServiceTests()
    {
        _service = new CategoryService(_repository, new FixedTimeProvider(Now));
    }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateAsync_WithValidName_SavesAndReturnsTrimmedCategory()
    {
        var result = await _service.CreateAsync(new CategoryRequest("  Groceries "), CancellationToken);

        Assert.Equal(ResultStatus.Success, result.Status);
        Assert.Equal("Groceries", result.Value!.Name);
        Assert.Equal(Now, result.Value.CreatedAt);
        Assert.Equal(result.Value.Id, Assert.Single(_repository.Items).Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateAsync_WithMissingName_ReturnsInvalid(string? name)
    {
        var result = await _service.CreateAsync(new CategoryRequest(name), CancellationToken);

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Name is required."], result.Errors["name"]);
        Assert.Empty(_repository.Items);
    }

    [Fact]
    public async Task CreateAsync_WithTooLongName_ReturnsInvalid()
    {
        var result = await _service.CreateAsync(new CategoryRequest(new string('a', 101)), CancellationToken);

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Contains("name", result.Errors.Keys);
    }

    [Theory]
    [InlineData("Food")]
    [InlineData("food")]
    [InlineData(" FOOD ")]
    public async Task CreateAsync_WithExistingNameInAnyCasing_ReturnsConflict(string name)
    {
        _repository.Seed("Food");

        var result = await _service.CreateAsync(new CategoryRequest(name), CancellationToken);

        Assert.Equal(ResultStatus.Conflict, result.Status);
        Assert.Equal("Category name already exists", result.Title);
        Assert.Single(_repository.Items);
    }

    [Fact]
    public async Task CreateAsync_WhenDatabaseRejectsDuplicate_ReturnsConflict()
    {
        _repository.ConflictOnNextWrite = PersistenceConflict.DuplicateCategoryName;

        var result = await _service.CreateAsync(new CategoryRequest("Food"), CancellationToken);

        Assert.Equal(ResultStatus.Conflict, result.Status);
    }

    [Fact]
    public async Task GetByIdAsync_WhenCategoryExists_ReturnsIt()
    {
        var category = _repository.Seed("Rent");

        var result = await _service.GetByIdAsync(category.Id, CancellationToken);

        Assert.Equal(ResultStatus.Success, result.Status);
        Assert.Equal("Rent", result.Value!.Name);
    }

    [Fact]
    public async Task GetByIdAsync_WhenCategoryDoesNotExist_ReturnsNotFound()
    {
        var result = await _service.GetByIdAsync(Guid.NewGuid(), CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
        Assert.Equal("Category not found", result.Title);
    }

    [Fact]
    public async Task ListAsync_ReturnsCategoriesInAlphabeticalOrder()
    {
        _repository.Seed("Transport");
        _repository.Seed("food");
        _repository.Seed("Bills");

        var categories = await _service.ListAsync(CancellationToken);

        Assert.Equal(["Bills", "food", "Transport"], categories.Select(category => category.Name));
    }

    [Fact]
    public async Task RenameAsync_WithNewName_ChangesAndSaves()
    {
        var category = _repository.Seed("Food");

        var result = await _service.RenameAsync(category.Id, new CategoryRequest(" Groceries "), CancellationToken);

        Assert.Equal(ResultStatus.Success, result.Status);
        Assert.Equal("Groceries", result.Value!.Name);
        Assert.Equal("Groceries", category.Name);
        Assert.Equal(1, _repository.SaveCount);
    }

    [Fact]
    public async Task RenameAsync_ChangingOnlyLetterCasing_IsAllowed()
    {
        var category = _repository.Seed("food");

        var result = await _service.RenameAsync(category.Id, new CategoryRequest("Food"), CancellationToken);

        Assert.Equal(ResultStatus.Success, result.Status);
        Assert.Equal("Food", category.Name);
    }

    [Fact]
    public async Task RenameAsync_ToAnotherCategorysName_ReturnsConflictAndKeepsName()
    {
        _repository.Seed("Rent");
        var category = _repository.Seed("Food");

        var result = await _service.RenameAsync(category.Id, new CategoryRequest("RENT"), CancellationToken);

        Assert.Equal(ResultStatus.Conflict, result.Status);
        Assert.Equal("Food", category.Name);
        Assert.Equal(0, _repository.SaveCount);
    }

    [Fact]
    public async Task RenameAsync_WhenCategoryDoesNotExist_ReturnsNotFound()
    {
        var result = await _service.RenameAsync(Guid.NewGuid(), new CategoryRequest("Food"), CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task RenameAsync_WithInvalidName_ReturnsInvalid()
    {
        var category = _repository.Seed("Food");

        var result = await _service.RenameAsync(category.Id, new CategoryRequest(" "), CancellationToken);

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal("Food", category.Name);
    }

    [Fact]
    public async Task RenameAsync_WhenDatabaseRejectsDuplicate_ReturnsConflict()
    {
        var category = _repository.Seed("Food");
        _repository.ConflictOnNextWrite = PersistenceConflict.DuplicateCategoryName;

        var result = await _service.RenameAsync(category.Id, new CategoryRequest("Rent"), CancellationToken);

        Assert.Equal(ResultStatus.Conflict, result.Status);
    }

    [Fact]
    public async Task DeleteAsync_WhenUnused_DeletesCategory()
    {
        var category = _repository.Seed("Food");

        var result = await _service.DeleteAsync(category.Id, CancellationToken);

        Assert.Equal(ResultStatus.Success, result.Status);
        Assert.Empty(_repository.Items);
    }

    [Fact]
    public async Task DeleteAsync_WhenInUse_ReturnsConflictAndKeepsCategory()
    {
        var category = _repository.Seed("Food");
        _repository.InUse.Add(category.Id);

        var result = await _service.DeleteAsync(category.Id, CancellationToken);

        Assert.Equal(ResultStatus.Conflict, result.Status);
        Assert.Equal("Category is in use", result.Title);
        Assert.Single(_repository.Items);
    }

    [Fact]
    public async Task DeleteAsync_WhenDatabaseRejectsDelete_ReturnsConflict()
    {
        var category = _repository.Seed("Food");
        _repository.ConflictOnNextWrite = PersistenceConflict.CategoryInUse;

        var result = await _service.DeleteAsync(category.Id, CancellationToken);

        Assert.Equal(ResultStatus.Conflict, result.Status);
    }

    [Fact]
    public async Task DeleteAsync_WhenCategoryDoesNotExist_ReturnsNotFound()
    {
        var result = await _service.DeleteAsync(Guid.NewGuid(), CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
    }
}
