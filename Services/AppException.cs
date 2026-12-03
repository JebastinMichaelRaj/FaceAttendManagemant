namespace FaceAttend.Services;

public enum ErrorKind { Validation, NotFound, Conflict, Rule, Locked, Unavailable, Unauthorized }

/// <summary>An error whose message is safe to show to the end user.</summary>
public class AppException : Exception
{
    public ErrorKind Kind { get; }
    public AppException(string message, ErrorKind kind = ErrorKind.Validation, Exception? inner = null) : base(message, inner) => Kind = kind;

    public int StatusCode => Kind switch
    {
        ErrorKind.NotFound => 404,
        ErrorKind.Conflict => 409,
        ErrorKind.Locked => 423,
        ErrorKind.Unavailable => 503,
        ErrorKind.Unauthorized => 403,
        _ => 400
    };
}

public sealed class DatabaseUnavailableException(string message, Exception inner)
    : AppException(message, ErrorKind.Unavailable, inner);

public sealed class StorageUnavailableException(string message, Exception inner)
    : AppException(message, ErrorKind.Unavailable, inner);
