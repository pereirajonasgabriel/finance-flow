using FinanceFlow.Domain.Categories;

namespace FinanceFlow.Application.Categories;

/// <summary>
/// Use cases for categories: create, get, list, rename and delete.
/// </summary>
/// <remarks>
/// Name rules live in <see cref="Category"/>. Uniqueness and "in use" are checked here first to return a
/// clear error, and the database constraints catch the rare concurrent case (see
/// <see cref="PersistenceConflictException"/>).
/// </remarks>
public sealed class CategoryService(ICategoryRepository repository, TimeProvider timeProvider)
{
    private const string DuplicateTitle = "Category name already exists";
    private const string InUseTitle = "Category is in use";

    public async Task<Result<CategoryResponse>> CreateAsync(CategoryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = Category.Validate(request.Name);
        if (errors.Count > 0)
        {
            return Result<CategoryResponse>.Invalid(ToFieldErrors(errors));
        }

        var name = request.Name!.Trim();
        if (await repository.NameExistsAsync(name, excludingId: null, cancellationToken).ConfigureAwait(false))
        {
            return DuplicateName(name);
        }

        var category = Category.Create(name, timeProvider.GetUtcNow());

        try
        {
            await repository.AddAsync(category, cancellationToken).ConfigureAwait(false);
        }
        catch (PersistenceConflictException exception) when (exception.Conflict == PersistenceConflict.DuplicateCategoryName)
        {
            return DuplicateName(name);
        }

        return Result<CategoryResponse>.Success(CategoryResponse.FromDomain(category));
    }

    public async Task<Result<CategoryResponse>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var category = await repository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);

        return category is null
            ? NotFound<CategoryResponse>(id)
            : Result<CategoryResponse>.Success(CategoryResponse.FromDomain(category));
    }

    /// <summary>Returns every category in alphabetical order.</summary>
    public async Task<IReadOnlyList<CategoryResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var categories = await repository.ListAsync(cancellationToken).ConfigureAwait(false);

        return [.. categories.Select(CategoryResponse.FromDomain)];
    }

    public async Task<Result<CategoryResponse>> RenameAsync(
        Guid id,
        CategoryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = Category.Validate(request.Name);
        if (errors.Count > 0)
        {
            return Result<CategoryResponse>.Invalid(ToFieldErrors(errors));
        }

        var category = await repository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (category is null)
        {
            return NotFound<CategoryResponse>(id);
        }

        // Excluding this category allows changing only the letter casing, such as "food" to "Food".
        var name = request.Name!.Trim();
        if (await repository.NameExistsAsync(name, excludingId: id, cancellationToken).ConfigureAwait(false))
        {
            return DuplicateName(name);
        }

        category.Rename(name);

        try
        {
            await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PersistenceConflictException exception) when (exception.Conflict == PersistenceConflict.DuplicateCategoryName)
        {
            return DuplicateName(name);
        }

        return Result<CategoryResponse>.Success(CategoryResponse.FromDomain(category));
    }

    /// <returns>The id of the deleted category when successful.</returns>
    public async Task<Result<Guid>> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var category = await repository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (category is null)
        {
            return NotFound<Guid>(id);
        }

        if (await repository.IsInUseAsync(id, cancellationToken).ConfigureAwait(false))
        {
            return InUse(category);
        }

        try
        {
            await repository.RemoveAsync(category, cancellationToken).ConfigureAwait(false);
        }
        catch (PersistenceConflictException exception) when (exception.Conflict == PersistenceConflict.CategoryInUse)
        {
            return InUse(category);
        }

        return Result<Guid>.Success(id);
    }

    internal static Result<T> NotFound<T>(Guid id) =>
        Result<T>.NotFound("Category not found", $"No category exists with id '{id}'.");

    private static Result<CategoryResponse> DuplicateName(string name) =>
        Result<CategoryResponse>.Conflict(
            DuplicateTitle,
            $"A category named '{name}' already exists. Names are compared ignoring letter casing.");

    private static Result<Guid> InUse(Category category) =>
        Result<Guid>.Conflict(
            InUseTitle,
            $"Category '{category.Name}' is used by one or more transactions and cannot be deleted.");

    private static Dictionary<string, string[]> ToFieldErrors(IReadOnlyDictionary<string, string> errors) =>
        errors.ToDictionary(error => error.Key, error => new[] { error.Value });
}
