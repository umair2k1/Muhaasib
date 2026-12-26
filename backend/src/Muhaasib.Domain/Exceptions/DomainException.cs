namespace Muhaasib.Domain.Exceptions;

public class DomainException : Exception
{
    public string Code { get; }
    public IReadOnlyDictionary<string, object?>? Extensions { get; }

    public DomainException(string code, string message, IReadOnlyDictionary<string, object?>? extensions = null)
        : base(message)
    {
        Code = code;
        Extensions = extensions;
    }
}

public class DomainValidationException : DomainException
{
    public DomainValidationException(string code, string message, IReadOnlyDictionary<string, object?>? extensions = null)
        : base(code, message, extensions) { }
}
