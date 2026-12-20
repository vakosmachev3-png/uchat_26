using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UChat.Protocol.Contracts;

namespace UChat.Server.Contracts;

public static class ApiErrorResults
{
    public static ObjectResult BadRequest(string code, string message) =>
        Create(StatusCodes.Status400BadRequest, code, message);

    public static ObjectResult Unauthorized(string code, string message) =>
        Create(StatusCodes.Status401Unauthorized, code, message);

    // for when trying to manipulate other person's message (edit, delete)
    public static ObjectResult Forbidden(string code, string message) =>
        Create(StatusCodes.Status403Forbidden, code, message);

    public static ObjectResult NotFound(string code, string message) =>
        Create(StatusCodes.Status404NotFound, code, message);

    public static ObjectResult Conflict(string code, string message) =>
        Create(StatusCodes.Status409Conflict, code, message);

    private static ObjectResult Create(int statusCode, string code, string message) =>
        new(new ErrorResponse(code, message)) { StatusCode = statusCode };
}