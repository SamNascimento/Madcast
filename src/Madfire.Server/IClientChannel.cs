namespace Madfire.Server;

/// <summary>Saída de eventos para um app conectado. Os eventos chegam na ordem em que foram postados.</summary>
public interface IClientChannel
{
    void Post(string eventName, object payload);

    /// <summary>Entrega o que já foi postado e encerra a conexão.</summary>
    void Close();
}
