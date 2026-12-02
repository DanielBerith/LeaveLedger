using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Requests;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace LeaveLedger.Api.Http;

/// <summary>Maps application and domain exceptions to problem details responses.</summary>
internal sealed class ApiExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problem = ToProblem(exception);
        if (problem is null)
        {
            return false;
        }

        httpContext.Response.StatusCode = problem.Status!.Value;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    private static ProblemDetails? ToProblem(Exception exception) => exception switch
    {
        RequestValidationException validation => new HttpValidationProblemDetails(
            validation.Errors.ToDictionary(e => e.Key, e => e.Value))
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more validation errors occurred.",
        },
        BadHttpRequestException badRequest => Problem(badRequest.StatusCode, "The request could not be read.", badRequest.Message),
        NotFoundException notFound => Problem(StatusCodes.Status404NotFound, "Not found.", notFound.Message),
        LeaveRequestRejectedException rejected => WithCode(
            Problem(StatusCodes.Status422UnprocessableEntity, "The leave request is not allowed.", rejected.Message),
            rejected.Code,
            ("problems", rejected.Problems)),
        InvalidStatusTransitionException transition => WithCode(
            Problem(StatusCodes.Status409Conflict, "Invalid status transition.", transition.Message),
            transition.Code),
        ConflictException conflict => Problem(StatusCodes.Status409Conflict, "Conflict.", conflict.Message),
        BusinessRuleException rule => WithCode(
            Problem(StatusCodes.Status422UnprocessableEntity, "A business rule was broken.", rule.Message),
            rule.Code),
        _ => null,
    };

    private static ProblemDetails Problem(int status, string title, string detail) =>
        new() { Status = status, Title = title, Detail = detail };

    private static ProblemDetails WithCode(ProblemDetails problem, string code, params (string Key, object Value)[] extensions)
    {
        problem.Extensions["code"] = code;
        foreach (var (key, value) in extensions)
        {
            problem.Extensions[key] = value;
        }

        return problem;
    }
}
