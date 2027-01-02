namespace Madfire.Core.Rooms;

/// <summary>Erro esperado de regra de negócio, seguro para mostrar a quem fez a ação.</summary>
public sealed class RoomException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public static class ErrorCodes
{
    public const string Forbidden = "FORBIDDEN";
    public const string InvalidInput = "INVALID_INPUT";
    public const string InvalidRoll = "INVALID_ROLL";
    public const string NickInUse = "NICK_IN_USE";
    public const string NotFound = "NOT_FOUND";
    public const string NotJoined = "NOT_JOINED";
    public const string ProtocolMismatch = "PROTOCOL_MISMATCH";
    public const string TooManyAttempts = "TOO_MANY_ATTEMPTS";
    public const string UntrustedRoom = "UNTRUSTED_ROOM";
    public const string UnknownCommand = "UNKNOWN_COMMAND";
    public const string WrongPassword = "WRONG_PASSWORD";
}
