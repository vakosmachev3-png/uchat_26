namespace UChat.Security;

public interface ISqlLikeEscaper
{
    char EscapeCharacter { get; }

    string Escape(string? input);

    string BuildContainsPattern(string? query);
}