namespace Car.Domain.Common;

/// <summary>Category of an expected business failure. The API maps each kind to an HTTP status.</summary>
public enum ErrorKind
{
    Validation,        // 400
    NoRole,            // 403 auth.no-role
    Forbidden,         // 403
    NotFound,          // 404
    Conflict,          // 409
    IllegalTransition, // 422
    Unprocessable,     // 422
    TooLarge,          // 413
    UnsupportedType,   // 415
}

/// <summary>An expected business failure (Result pattern). Never carries stack traces or internals.</summary>
public sealed record Error(
    string Code,
    string Message,
    ErrorKind Kind,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null)
{
    public static Error Validation(IReadOnlyDictionary<string, string[]> fieldErrors, string message = "Required fields are missing") =>
        new(ErrorCodes.FieldsMissing, message, ErrorKind.Validation, fieldErrors);

    public static Error Validation(string field, string message) =>
        new(ErrorCodes.FieldsMissing, "One or more fields are invalid", ErrorKind.Validation,
            new Dictionary<string, string[]> { [field] = [message] });

    public static Error Forbidden(string message = "You are not allowed to perform this action on this CAR.") =>
        new(ErrorCodes.WorkflowForbidden, message, ErrorKind.Forbidden);

    public static Error NotFound(string message = "CAR not found.") =>
        new(ErrorCodes.CarNotFound, message, ErrorKind.NotFound);
}

public static class ErrorCodes
{
    public const string AuthRequired = "auth.required";
    public const string AuthNoRole = "auth.no-role";
    public const string WorkflowForbidden = "workflow.forbidden";
    public const string CarNotFound = "car.not-found";
    public const string AttachmentNotFound = "attachment.not-found";
    public const string FieldsMissing = "workflow.fields-missing";
    public const string IllegalTransition = "workflow.illegal-transition";
    public const string FieldLocked = "car.field-locked";
    public const string Concurrency = "car.concurrency";
    public const string FileTooLarge = "file.too-large";
    public const string FileTypeNotAllowed = "file.type-not-allowed";
    public const string FileLimitReached = "file.limit-reached";
    public const string ReadOnly = "car.read-only";
    public const string ServerError = "server.error";
}

public class Result
{
    protected Result(Error? error) => Error = error;

    public Error? Error { get; }
    public bool IsSuccess => Error is null;
    public bool IsFailure => !IsSuccess;

    public static Result Success() => new(null);
    public static Result Failure(Error error) => new(error ?? throw new ArgumentNullException(nameof(error)));
    public static Result<T> Success<T>(T value) => Result<T>.Ok(value);

    public static implicit operator Result(Error error) => Failure(error);
}

public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T? value, Error? error) : base(error) => _value = value;

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("Cannot read the value of a failed result.");

    public static Result<T> Ok(T value) => new(value, null);
    public static new Result<T> Failure(Error error) => new(default, error ?? throw new ArgumentNullException(nameof(error)));

    public static implicit operator Result<T>(Error error) => Failure(error);
    public static implicit operator Result<T>(T value) => Ok(value);
}
