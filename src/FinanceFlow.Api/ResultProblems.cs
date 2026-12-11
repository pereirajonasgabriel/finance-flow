using FinanceFlow.Application;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FinanceFlow.Api;

/// <summary>
/// Turns failed use-case results into Problem Details responses.
/// </summary>
internal static class ResultProblems
{
    /// <summary>400 with every invalid field.</summary>
    public static ValidationProblem ToValidationProblem<T>(this Result<T> result) =>
        TypedResults.ValidationProblem(result.Errors, detail: result.Detail);

    /// <summary>404 for <see cref="ResultStatus.NotFound"/>, 409 for <see cref="ResultStatus.Conflict"/>.</summary>
    public static ProblemHttpResult ToProblem<T>(this Result<T> result) =>
        TypedResults.Problem(
            statusCode: result.Status switch
            {
                ResultStatus.NotFound => StatusCodes.Status404NotFound,
                ResultStatus.Conflict => StatusCodes.Status409Conflict,
                _ => throw new InvalidOperationException($"No problem response for status {result.Status}."),
            },
            title: result.Title,
            detail: result.Detail);
}
