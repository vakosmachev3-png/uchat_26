using UChat.Security;
using Xunit;

namespace UChat.Tests.Security;

public sealed class SqlLikeEscaperTests
{
    private readonly SqlLikeEscaper _escaper = new();

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("hello world", "hello world")]
    [InlineData("100%", @"100\%")]
    [InlineData("user_name", @"user\_name")]
    [InlineData(@"C:\temp\file", @"C:\\temp\\file")]
    [InlineData(@"100%_test\path", @"100\%\_test\\path")]
    [InlineData(@"\%_\", @"\\\%\_\\")]
    public void Escape_EscapesAllSqlLikeWildcardsAndBackslashes(string? input, string expected)
    {
        string escaped = _escaper.Escape(input);

        Assert.Equal(expected, escaped);
        AssertNoUnescapedWildcards(escaped);
    }

    [Fact]
    public void BuildContainsPattern_WrapsEscapedQueryInWildcards()
    {
        Assert.Equal(string.Empty, _escaper.BuildContainsPattern(null));
        Assert.Equal(string.Empty, _escaper.BuildContainsPattern(string.Empty));
        Assert.Equal(@"%50\%\_off\\now%", _escaper.BuildContainsPattern(@"50%_off\now"));
    }

    private static void AssertNoUnescapedWildcards(string escaped)
    {
        for (int i = 0; i < escaped.Length; i++)
        {
            char c = escaped[i];
            if (c == '\\')
            {
                Assert.True(i + 1 < escaped.Length, "Found trailing unescaped backslash.");
                char next = escaped[i + 1];
                Assert.True(next is '\\' or '%' or '_', $"Unexpected escape sequence '\\{next}'.");
                i++;
                continue;
            }

            Assert.NotEqual('%', c);
            Assert.NotEqual('_', c);
        }
    }
}