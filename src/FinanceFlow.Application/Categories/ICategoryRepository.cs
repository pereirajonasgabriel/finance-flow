using FinanceFlow.Domain.Categories;

namespace FinanceFlow.Application.Categories;

/// <summary>
/// Stores and loads categories. Implemented by the Infrastructure layer.
/// </summary>
/// <remarks>
/// Writes throw <see cref="PersistenceConflictException"/> when a database constraint rejects them.
/// </remarks>
public interface ICategoryRepository
{
    /// <summary>Returns the category, or <see langword="null"/> when it does not exist. Changes to it are saved by <see cref="SaveChangesAsync"/>.</summary>
    Task<Category?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Returns every category, ordered by name.</summary>
    Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Whether another category has this name, ignoring letter casing.</summary>
    /// <param name="name">The name to look for.</param>
    /// <param name="excludingId">A category to ignore, such as the one being renamed.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<bool> NameExistsAsync(string name, Guid? excludingId, CancellationToken cancellationToken);

    /// <summary>Whether any transaction references the category.</summary>
    Task<bool> IsInUseAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Adds the category and saves it.</summary>
    Task AddAsync(Category category, CancellationToken cancellationToken);

    /// <summary>Saves changes made to categories loaded with <see cref="GetByIdAsync"/>.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Deletes the category and saves.</summary>
    Task RemoveAsync(Category category, CancellationToken cancellationToken);
}
