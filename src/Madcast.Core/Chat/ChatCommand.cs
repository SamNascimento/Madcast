using System.Globalization;
using Madcast.Core.Rooms;

namespace Madcast.Core.Chat;

public abstract record ChatCommand
{
    public sealed record Say(string Text) : ChatCommand;
    public sealed record Act(string Text) : ChatCommand;
    public sealed record Narrate(string Text) : ChatCommand;
    public sealed record SpeakAsNpc(string Name, string Text) : ChatCommand;
    public sealed record Whisper(string Nick, string Text) : ChatCommand;
    public sealed record Roll(string Expression, bool IsSecret) : ChatCommand;
    public sealed record ChangeBar(string Bar, int Value, bool IsRelative) : ChatCommand;
    public sealed record NextTurn : ChatCommand;
    public sealed record Help : ChatCommand;
}

/// <summary>Transforma o texto digitado em um comando. Sem barra no começo, é uma fala comum.</summary>
public static class ChatCommandParser
{
    public const string HelpText = """
        /r 2d6+3 texto — rola dados (também d20, 4d6kh3, 2d20kl1, 1d%)
        /rs 1d20 — rolagem secreta, só você e o mestre veem
        /me texto — descreve uma ação
        /w nick texto — mensagem privada (use "nick com espaço" entre aspas)
        /barra vida -5 — altera sua barra (+5 soma, -5 subtrai, =5 define)
        /n texto — narração (mestre)
        /npc "Nome" texto — fala como NPC (mestre)
        /turno — passa para o próximo turno (mestre)
        """;

    public static ChatCommand Parse(string input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0)
            throw Invalid("Escreva uma mensagem.");
        if (text[0] != '/')
            return new ChatCommand.Say(text);

        // "//" permite começar uma fala com barra de verdade.
        if (text.StartsWith("//", StringComparison.Ordinal))
            return new ChatCommand.Say(text[1..]);

        var (name, rest) = SplitFirst(text[1..]);
        switch (name.ToLowerInvariant())
        {
            case "r" or "rolar":
                return new ChatCommand.Roll(rest, IsSecret: false);
            case "rs":
                return new ChatCommand.Roll(rest, IsSecret: true);
            case "me":
                return new ChatCommand.Act(Require(rest, "/me saca a espada"));
            case "n" or "narrar":
                return new ChatCommand.Narrate(Require(rest, "/n A noite cai sobre a vila."));
            case "npc":
            {
                var (npc, speech) = SplitName(rest);
                Require(npc, "/npc \"Velho Ferreiro\" Boa noite.");
                return new ChatCommand.SpeakAsNpc(npc, Require(speech, "/npc \"Velho Ferreiro\" Boa noite."));
            }
            case "w":
            {
                var (nick, message) = SplitName(rest);
                Require(nick, "/w Ana olá");
                return new ChatCommand.Whisper(nick, Require(message, "/w Ana olá"));
            }
            case "barra":
                return ParseBar(rest);
            case "turno":
                return new ChatCommand.NextTurn();
            case "ajuda" or "help" or "?":
                return new ChatCommand.Help();
            default:
                throw new RoomException(ErrorCodes.UnknownCommand,
                    $"Não conheço o comando /{name}. Digite /ajuda para ver a lista.");
        }
    }

    private static ChatCommand ParseBar(string rest)
    {
        const string example = "/barra vida -5";
        var (bar, amount) = SplitName(rest);
        Require(bar, example);

        amount = amount.Replace(" ", "");
        var isRelative = amount.StartsWith('+') || amount.StartsWith('-');
        if (!int.TryParse(amount.TrimStart('='), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            throw Invalid($"Faltou o valor. Exemplo: {example}");
        return new ChatCommand.ChangeBar(bar, value, isRelative);
    }

    private static (string First, string Remainder) SplitFirst(string text)
    {
        var index = text.AsSpan().IndexOfAny(" \t\r\n");
        return index < 0 ? (text, "") : (text[..index], text[index..].Trim());
    }

    /// <summary>Separa um nome do restante, aceitando aspas para nomes com espaço.</summary>
    private static (string Name, string Remainder) SplitName(string text)
    {
        if (!text.StartsWith('"'))
            return SplitFirst(text);

        var end = text.IndexOf('"', 1);
        if (end < 0)
            throw Invalid("Faltou fechar as aspas do nome.");
        return (text[1..end].Trim(), text[(end + 1)..].Trim());
    }

    private static string Require(string value, string example) =>
        value.Length > 0 ? value : throw Invalid($"Comando incompleto. Exemplo: {example}");

    private static RoomException Invalid(string message) => new(ErrorCodes.InvalidInput, message);
}
