using System.Text.Json;
using System.Text.Json.Serialization;

namespace Madcast.App.Services;

[JsonConverter(typeof(ThemePreferenceConverter))]
public enum ThemePreference
{
    /// <summary>Acompanha o modo de aplicativo escolhido no Windows.</summary>
    System,
    Light,
    Dark,
}

/// <summary>
/// Lê qualquer valor desconhecido como <see cref="ThemePreference.System"/>. O conversor padrão
/// lançaria um erro, e uma preferência de aparência não pode custar a identidade e as mesas salvas.
/// </summary>
public sealed class ThemePreferenceConverter : JsonConverter<ThemePreference>
{
    /// <summary>Sem isto, um nulo no arquivo nem chegaria a <see cref="Read"/> e daria erro.</summary>
    public override bool HandleNull => true;

    public override ThemePreference Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            // Objetos e listas precisam ser consumidos até o fim, ou o resto do arquivo se perde.
            reader.Skip();
            return ThemePreference.System;
        }

        // Enum.TryParse aceitaria "7" e "Light,Dark".
        return reader.GetString()?.ToUpperInvariant() switch
        {
            "LIGHT" => ThemePreference.Light,
            "DARK" => ThemePreference.Dark,
            _ => ThemePreference.System,
        };
    }

    public override void Write(Utf8JsonWriter writer, ThemePreference value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
