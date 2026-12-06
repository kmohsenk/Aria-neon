namespace Aria.Domain.Exceptions;

public class AriaDomainException : Exception
{
    public string Code { get; }
    public int HttpStatus { get; }
    public object? Details { get; }

    public AriaDomainException(string code, string message, int httpStatus = 400, object? details = null)
        : base(message)
    {
        Code = code;
        HttpStatus = httpStatus;
        Details = details;
    }
}
