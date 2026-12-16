using System.Net;

namespace UChat.Protocol.Client;

public class ApiException : Exception
{
    public string Code { get; }
    public HttpStatusCode? StatusCode { get; }

    public ApiException(
        string code,
        string message,
        HttpStatusCode? statusCode = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
        StatusCode = statusCode;
    }
}