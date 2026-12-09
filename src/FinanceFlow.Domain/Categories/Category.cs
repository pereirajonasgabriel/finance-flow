namespace FinanceFlow.Domain.Categories;

/// <summary>
/// A reusable label for transactions, such as "Groceries" or "Rent".
/// </summary>
/// <remarks>
/// Names are unique regardless of letter casing ("Food" and "food" are the same category). Uniqueness
/// depends on every other category, so it cannot be checked by a single instance: the database enforces
/// it with a case-insensitive unique index, and the application reports conflicts.
/// </remarks>
public sealed class Category
{
    /// <summary>Maximum length of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 100;

    private Category(Guid id, string name, DateTimeOffset createdAt)
    {
        Id = id;
        Name = name;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    /// <summary>The display name, without surrounding whitespace.</summary>
    public string Name { get; private set; }

    /// <summary>When the category was created, in UTC.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Creates a new category after validating its name.
    /// </summary>
    /// <param name="name">Required, at most <see cref="NameMaxLength"/> characters; surrounding whitespace is removed.</param>
    /// <param name="createdAt">When the category is being created; stored in UTC.</param>
    /// <exception cref="DomainValidationException">The name is invalid.</exception>
    public static Category Create(string name, DateTimeOffset createdAt)
    {
        ThrowIfInvalid(name);

        return new Category(Guid.CreateVersion7(createdAt), name.Trim(), createdAt.ToUniversalTime());
    }

    /// <summary>
    /// Changes the name after validating it.
    /// </summary>
    /// <exception cref="DomainValidationException">The name is invalid.</exception>
    public void Rename(string name)
    {
        ThrowIfInvalid(name);

        Name = name.Trim();
    }

    /// <summary>
    /// Checks a name against the invariants without creating or changing a category.
    /// </summary>
    /// <returns>The violations keyed by <c>name</c>; empty when the name is valid.</returns>
    public static IReadOnlyDictionary<string, string> Validate(string? name)
    {
        var errors = new Dictionary<string, string>();
        var trimmed = name?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            errors[nameof(name)] = "Name is required.";
        }
        else if (trimmed.Length > NameMaxLength)
        {
            errors[nameof(name)] = $"Name must be at most {NameMaxLength} characters.";
        }

        return errors;
    }

    private static void ThrowIfInvalid(string? name)
    {
        var errors = Validate(name);

        if (errors.Count > 0)
        {
            throw new DomainValidationException(errors);
        }
    }
}
