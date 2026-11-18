namespace BrewTrack.Api.Common;

/// <summary>
/// A rule was broken or an input was invalid. Becomes an RFC 9457 problem document with a stable code
/// (API Outline, section 2.6 and the error catalogue in section 8.2).
/// </summary>
public sealed class AppException : Exception
{
    public AppException(string code, int status, string title, string? detail = null,
        IReadOnlyDictionary<string, string[]>? errors = null, object? current = null)
        : base(detail ?? title)
    {
        Code = code;
        Status = status;
        Title = title;
        Detail = detail;
        Errors = errors;
        Current = current;
    }

    public string Code { get; }
    public int Status { get; }
    public string Title { get; }
    public string? Detail { get; }
    public IReadOnlyDictionary<string, string[]>? Errors { get; }
    public object? Current { get; }

    public static AppException Validation(IReadOnlyDictionary<string, string[]> errors) =>
        new("VALIDATION_FAILED", 400, "Validation failed", "One or more fields are invalid.", errors);

    public static AppException NotFound(string detail) => new("NOT_FOUND", 404, "Not found", detail);

    public static AppException Conflict(string code, string title, string? detail = null,
        IReadOnlyDictionary<string, string[]>? errors = null, object? current = null) =>
        new(code, 409, title, detail, errors, current);
}
