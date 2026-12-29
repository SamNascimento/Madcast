using Madcast.Core.Chat;

namespace Madcast.App.ViewModels;

/// <summary>Mensagem pronta para exibir. Não muda depois de criada.</summary>
public sealed class ChatMessageViewModel(ChatMessage message)
{
    public ChatKind Kind => message.Kind;
    public string Time { get; } = message.SentAt.ToLocalTime().ToString("HH:mm");
    public string Text => message.Text;

    public string Author => message.Kind switch
    {
        ChatKind.Whisper => $"{message.Author} → {message.WhisperTo}",
        ChatKind.Roll when message.Audience is not null => $"{message.Author} (secreto)",
        _ => message.Author,
    };

    public string RollTotal => message.Roll?.Total.ToString() ?? "";
    public string RollLabel => string.IsNullOrEmpty(message.Roll?.Label) ? message.Roll?.Expression ?? "" : message.Roll.Label;
    public string RollBreakdown => message.Roll?.Breakdown ?? "";
}
