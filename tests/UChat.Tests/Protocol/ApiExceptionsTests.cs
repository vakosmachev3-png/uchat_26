using System.Net;
using UChat.Protocol.Client;
using Xunit;

namespace UChat.Tests.Protocol;

public sealed class ApiExceptionTests
{
    [Fact]
    public void Constructor_WithRequiredArgs_DefaultsOptionalPropertiesToNull()
    {
        var ex = new ApiException("some_code", "Something went wrong.");

        Assert.Equal("some_code", ex.Code);
        Assert.Equal("Something went wrong.", ex.Message);
        Assert.Null(ex.StatusCode);
        Assert.Null(ex.InnerException);
    }

    [Fact]
    public void Constructor_WithAllArgs_PreservesStatusCodeAndInnerException()
    {
        var inner = new InvalidOperationException("inner");
        var ex = new ApiException("bad_gateway", "Gateway failed.", HttpStatusCode.BadGateway, inner);

        Assert.Equal("bad_gateway", ex.Code);
        Assert.Equal("Gateway failed.", ex.Message);
        Assert.Equal(HttpStatusCode.BadGateway, ex.StatusCode);
        Assert.Same(inner, ex.InnerException);
    }
}