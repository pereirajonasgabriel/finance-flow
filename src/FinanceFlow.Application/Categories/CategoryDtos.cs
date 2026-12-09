using System.ComponentModel;
using FinanceFlow.Domain.Categories;

namespace FinanceFlow.Application.Categories;

/// <summary>
/// Body of a request to create or rename a category.
/// </summary>
public sealed record CategoryRequest(
    [property: Description("The category name. Required, at most 100 characters; surrounding spaces are removed. Must be unique, ignoring letter casing.")]
    string? Name);

/// <summary>
/// A category as returned by the API.
/// </summary>
public sealed record CategoryResponse(
    [property: Description("Unique identifier.")]
    Guid Id,
    [property: Description("The category name.")]
    string Name,
    [property: Description("When the category was created, in UTC.")]
    DateTimeOffset CreatedAt)
{
    public static CategoryResponse FromDomain(Category category)
    {
        ArgumentNullException.ThrowIfNull(category);

        return new CategoryResponse(category.Id, category.Name, category.CreatedAt);
    }
}
