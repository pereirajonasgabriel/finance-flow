using FinanceFlow.Application;
using FinanceFlow.Application.Categories;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace FinanceFlow.Api.Categories;

/// <summary>
/// HTTP endpoints for categories. They translate HTTP to use-case calls and back; the rules live in
/// the Application and Domain layers.
/// </summary>
internal static class CategoryEndpoints
{
    public static IEndpointRouteBuilder MapCategoryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/categories").WithTags("Categories");

        group.MapPost("/", CreateAsync)
            .WithName("CreateCategory")
            .WithSummary("Create a category")
            .WithDescription(
                "Creates a category. The name is trimmed and must be unique ignoring letter casing. Returns 201 "
                + "with the category and a Location header, 400 for an invalid name, or 409 when the name exists.")
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/", ListAsync)
            .WithName("ListCategories")
            .WithSummary("List categories")
            .WithDescription("Returns every category in alphabetical order of name.");

        group.MapGet("/{id:guid}", GetByIdAsync)
            .WithName("GetCategoryById")
            .WithSummary("Get a category by id")
            .WithDescription("Returns the category, or 404 when it does not exist.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{id:guid}", RenameAsync)
            .WithName("RenameCategory")
            .WithSummary("Rename a category")
            .WithDescription(
                "Changes the category name; transactions show the new name immediately. Returns 200 with the "
                + "category, 400 for an invalid name, 404 when it does not exist, or 409 when another category "
                + "has the name. Changing only the letter casing of the current name is allowed.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteCategory")
            .WithSummary("Delete a category")
            .WithDescription(
                "Deletes a category that no transaction uses. Returns 204, 404 when it does not exist, or 409 "
                + "when transactions still reference it.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<Results<Created<CategoryResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        [FromBody] CategoryRequest request,
        CategoryService service,
        CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);

        return result.Status switch
        {
            ResultStatus.Success => TypedResults.Created($"/categories/{result.Value!.Id}", result.Value),
            ResultStatus.Invalid => result.ToValidationProblem(),
            _ => result.ToProblem(),
        };
    }

    private static async Task<Ok<IReadOnlyList<CategoryResponse>>> ListAsync(
        CategoryService service,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    private static async Task<Results<Ok<CategoryResponse>, ProblemHttpResult>> GetByIdAsync(
        Guid id,
        CategoryService service,
        CancellationToken cancellationToken)
    {
        var result = await service.GetByIdAsync(id, cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.ToProblem();
    }

    private static async Task<Results<Ok<CategoryResponse>, ValidationProblem, ProblemHttpResult>> RenameAsync(
        Guid id,
        [FromBody] CategoryRequest request,
        CategoryService service,
        CancellationToken cancellationToken)
    {
        var result = await service.RenameAsync(id, request, cancellationToken);

        return result.Status switch
        {
            ResultStatus.Success => TypedResults.Ok(result.Value!),
            ResultStatus.Invalid => result.ToValidationProblem(),
            _ => result.ToProblem(),
        };
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        Guid id,
        CategoryService service,
        CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, cancellationToken);

        return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
    }
}
