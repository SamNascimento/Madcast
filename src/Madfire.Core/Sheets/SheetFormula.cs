using System.Globalization;
using System.Text.RegularExpressions;

namespace Madfire.Core.Sheets;

public static partial class SheetFormula
{
    private const int NeutralAttribute = 10;

    /// <summary>Modificador no estilo d20: 10 e 11 valem 0, e cada 2 pontos mudam 1.</summary>
    public static int Modifier(string? value)
    {
        var score = ParseInt(value) ?? NeutralAttribute;
        // A divisão inteira do C# arredonda para zero; 9 precisa virar -1, não 0.
        return (int)Math.Floor((score - NeutralAttribute) / 2.0);
    }

    public static string Resolve(string formula, IReadOnlyDictionary<string, string> fields)
    {
        var resolved = Placeholder().Replace(formula, match =>
        {
            fields.TryGetValue(match.Groups["key"].Value, out var value);
            if (match.Groups["mod"].Success)
                return Modifier(value).ToString(CultureInfo.InvariantCulture);
            return string.IsNullOrWhiteSpace(value) ? "0" : value.Trim();
        });

        // Bônus negativos ou digitados com sinal deixariam "+-1" e "++3" na rolagem.
        return resolved.Replace("+-", "-").Replace("++", "+");
    }

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
        && number is > -100_000 and < 100_000
            ? number
            : null;

    [GeneratedRegex(@"\{(?<key>[\w.]+)(?<mod>:mod)?\}")]
    private static partial Regex Placeholder();
}
