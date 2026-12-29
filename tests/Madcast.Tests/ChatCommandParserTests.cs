using Madcast.Core.Chat;
using Madcast.Core.Rooms;

namespace Madcast.Tests;

public class ChatCommandParserTests
{
    public static TheoryData<string, ChatCommand> Commands => new()
    {
        { "olá", new ChatCommand.Say("olá") },
        { "//barra", new ChatCommand.Say("/barra") },
        { "/r 1d20+2 ataque", new ChatCommand.Roll("1d20+2 ataque", false) },
        { "/RS 1d20", new ChatCommand.Roll("1d20", true) },
        { "/me sorri", new ChatCommand.Act("sorri") },
        { "/n Anoitece.", new ChatCommand.Narrate("Anoitece.") },
        { "/w Ana oi, tudo bem?", new ChatCommand.Whisper("Ana", "oi, tudo bem?") },
        { "/w \"O Sábio\" oi", new ChatCommand.Whisper("O Sábio", "oi") },
        { "/npc \"Velho Ferreiro\" Boa noite", new ChatCommand.SpeakAsNpc("Velho Ferreiro", "Boa noite") },
        { "/barra vida -5", new ChatCommand.ChangeBar("vida", -5, true) },
        { "/barra vida + 5", new ChatCommand.ChangeBar("vida", 5, true) },
        { "/barra \"Pontos de vida\" =8", new ChatCommand.ChangeBar("Pontos de vida", 8, false) },
        { "/barra vida 8", new ChatCommand.ChangeBar("vida", 8, false) },
        { "/turno", new ChatCommand.NextTurn() },
        { "/ajuda", new ChatCommand.Help() },
    };

    [Theory]
    [MemberData(nameof(Commands))]
    public void Parses(string input, ChatCommand expected) =>
        Assert.Equal(expected, ChatCommandParser.Parse(input));

    [Theory]
    [InlineData("   ", ErrorCodes.InvalidInput)]
    [InlineData("/me", ErrorCodes.InvalidInput)]
    [InlineData("/w Ana", ErrorCodes.InvalidInput)]
    [InlineData("/w \"Ana oi", ErrorCodes.InvalidInput)]
    [InlineData("/barra vida", ErrorCodes.InvalidInput)]
    [InlineData("/dançar", ErrorCodes.UnknownCommand)]
    public void Rejects(string input, string code) =>
        Assert.Equal(code, Assert.Throws<RoomException>(() => ChatCommandParser.Parse(input)).Code);
}
