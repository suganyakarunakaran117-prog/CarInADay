using System.Diagnostics;
using Car.Domain.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Car.Api.Errors;

/// <summary>RFC 9457 ProblemDetails with a stable <c>code</c> from the agreed error catalogue. No internals are exposed.</summary>
public static class Problems
{
    public static int StatusFor(ErrorKind kind) => kind switch
    {
        ErrorKind.Validation => StatusCodes.Status400BadRequest,
        ErrorKind.NoRole or ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        ErrorKind.NotFound => StatusCodes.Status404NotFound,
        ErrorKind.Conflict => StatusCodes.Status409Conflict,
        ErrorKind.IllegalTransition or ErrorKind.Unprocessable => StatusCodes.Status422UnprocessableEntity,
        ErrorKind.TooLarge => StatusCodes.Status413PayloadTooLarge,
        ErrorKind.UnsupportedType => StatusCodes.Status415UnsupportedMediaType,
        _ => StatusCodes.Status500InternalServerError,
    };

    public static ProblemDetails Create(HttpContext ctx, int status, string code, string title, IReadOnlyDictionary<string, string[]>? errors = null)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://car.local/errors/{code.Replace('.', '-')}",
            Title = title,
            Status = status,
            Instance = ctx.Request.Path,
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? ctx.TraceIdentifier;
        if (errors is { Count: > 0 }) problem.Extensions["errors"] = errors;
        return problem;
    }

    public static IResult ToProblem(this Error error, HttpContext ctx)
    {
        var status = StatusFor(error.Kind);
        return Results.Json(Create(ctx, status, error.Code, error.Message, error.FieldErrors),
            statusCode: status, contentType: "application/problem+json");
    }

    public static IResult ToHttp<T>(this Result<T> result, HttpContext ctx) =>
        result.IsSuccess ? Results.Ok(result.Value) : result.Error!.ToProblem(ctx);

    public static IResult ToNoContent(this Result result, HttpContext ctx) =>
        result.IsSuccess ? Results.NoContent() : result.Error!.ToProblem(ctx);

    public static Task WriteAsync(HttpContext ctx, int status, string code, string title) =>
        ctx.Response.WriteAsJsonAsync(Create(ctx, status, code, title), (System.Text.Json.JsonSerializerOptions?)null,
            "application/problem+json");
}

/// <summary>Global handler: 413 for oversized bodies, otherwise a generic 500 without stack traces.</summary>
public sealed partial class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception exception, CancellationToken ct)
    {
        if (exception is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
        {
            ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await Problems.WriteAsync(ctx, 413, ErrorCodes.FileTooLarge, "Files can be at most 25 MB.");
            return true;
        }
        if (exception is BadHttpRequestException bad)
        {
            ctx.Response.StatusCode = bad.StatusCode;
            await Problems.WriteAsync(ctx, bad.StatusCode, ErrorCodes.FieldsMissing, "The request is not valid.");
            return true;
        }

        LogUnhandled(logger, exception, ctx.Request.Method, ctx.Request.Path);
        ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await Problems.WriteAsync(ctx, 500, ErrorCodes.ServerError, "An unexpected error occurred.");
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception for {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, Exception ex, string method, string path);
}
