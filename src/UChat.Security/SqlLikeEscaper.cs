using System.Text;

namespace UChat.Security;

public sealed class SqlLikeEscaper : ISqlLikeEscaper
{
    public const char DefaultEscapeCharacter = '\\';

    public char EscapeCharacter => DefaultEscapeCharacter;

    public string Escape(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(input.Length + 8);
        foreach (char c in input)
        {
            if (c is '\\' or '%' or '_')
            {
                builder.Append(DefaultEscapeCharacter);
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    public string BuildContainsPattern(string? query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return string.Empty;
        }

        return $"%{Escape(query)}%";
    }
}