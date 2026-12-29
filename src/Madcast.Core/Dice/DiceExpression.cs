using System.Globalization;
using System.Text;

namespace Madcast.Core.Dice;

public sealed class DiceFormatException(string message) : FormatException(message);

/// <param name="Expression">Trecho que foi interpretado como rolagem.</param>
/// <param name="Breakdown">Detalhe dos dados, com os descartados entre "~".</param>
/// <param name="Label">Texto livre digitado depois da expressão.</param>
public sealed record RollResult(string Expression, long Total, string Breakdown, string Label);

/// <summary>
/// Interpreta e rola expressões como <c>2d6+3</c>, <c>4d6kh3</c> e <c>(1d8+2)*2</c>.
/// O texto depois da expressão vira rótulo: <c>1d20+5 ataque com espada</c>.
/// </summary>
public static class DiceExpression
{
    public const int MaxLength = 300;

    // Os limites existem porque a expressão vem de outros jogadores: sem eles,
    // um "999999999d6" travaria o computador do mestre.
    public const int MaxDice = 500;
    public const int MaxSides = 10_000;
    private const int MaxDepth = 30;

    public static RollResult Roll(string input, IDiceRoller roller)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(roller);

        var text = input.Trim();
        if (text.Length == 0)
            throw new DiceFormatException("Informe o que rolar, por exemplo: 2d6+3.");
        if (text.Length > MaxLength)
            throw new DiceFormatException("A rolagem é longa demais.");

        var parser = new Parser(text, roller);
        try
        {
            var total = parser.ParseSum(0);
            var end = parser.Position;
            var rest = text[end..];
            if (rest.Length > 0 && !char.IsWhiteSpace(rest[0]))
                throw new DiceFormatException($"Não entendi \"{rest}\" na rolagem.");

            return new RollResult(text[..end], total, parser.Breakdown, rest.Trim());
        }
        catch (OverflowException)
        {
            throw new DiceFormatException("O resultado da rolagem é grande demais.");
        }
    }

    private sealed class Parser(string text, IDiceRoller roller)
    {
        private readonly StringBuilder _breakdown = new();
        private int _pos;
        private int _diceCount;

        public int Position => _pos;
        public string Breakdown => _breakdown.ToString();

        public long ParseSum(int depth)
        {
            var value = ParseProduct(depth);
            while (TryReadOperator("+-", out var op))
            {
                var right = ParseProduct(depth);
                value = checked(op == '+' ? value + right : value - right);
            }
            return value;
        }

        private long ParseProduct(int depth)
        {
            var value = ParseUnary(depth);
            while (TryReadOperator("*/", out var op))
            {
                var right = ParseUnary(depth);
                if (op == '/' && right == 0)
                    throw new DiceFormatException("Não dá para dividir por zero.");
                value = checked(op == '*' ? value * right : value / right);
            }
            return value;
        }

        private long ParseUnary(int depth)
        {
            if (depth > MaxDepth)
                throw new DiceFormatException("A rolagem tem parênteses demais.");

            if (Peek() == '-')
            {
                _pos++;
                _breakdown.Append('-');
                return checked(-ParseUnary(depth + 1));
            }

            if (Peek() == '(')
            {
                _pos++;
                SkipSpaces();
                _breakdown.Append('(');
                var value = ParseSum(depth + 1);
                SkipSpaces();
                if (Peek() != ')')
                    throw new DiceFormatException("Faltou fechar um parêntese na rolagem.");
                _pos++;
                _breakdown.Append(')');
                return value;
            }

            return ParseNumberOrDice();
        }

        private long ParseNumberOrDice()
        {
            var hasCount = char.IsAsciiDigit(Peek());
            if (!hasCount && !IsDice(_pos))
                throw new DiceFormatException("Rolagem inválida. Use algo como 1d20 ou 2d6+3.");

            var count = hasCount ? ReadNumber() : 1;
            if (!IsDice(_pos))
            {
                _breakdown.Append(count.ToString(CultureInfo.InvariantCulture));
                return count;
            }

            _pos++;
            int sides;
            if (Peek() == '%')
            {
                _pos++;
                sides = 100;
            }
            else
            {
                sides = ReadNumber();
            }

            if (count < 1 || count > MaxDice - _diceCount)
                throw new DiceFormatException($"Role entre 1 e {MaxDice} dados por vez.");
            if (sides is < 1 or > MaxSides)
                throw new DiceFormatException($"O dado precisa ter entre 1 e {MaxSides} lados.");
            _diceCount += count;

            var keep = ReadKeep(count, out var keepHighest);
            var rolls = Enumerable.Range(0, count).Select(_ => roller.Roll(sides)).ToArray();
            var kept = Enumerable.Range(0, count)
                .OrderBy(i => keepHighest ? -rolls[i] : rolls[i])
                .Take(keep)
                .ToHashSet();

            var details = rolls.Select((roll, i) => kept.Contains(i) ? $"{roll}" : $"~{roll}~");
            _breakdown.Append(CultureInfo.InvariantCulture, $"{count}d{sides}[{string.Join(", ", details)}]");
            return kept.Sum(i => (long)rolls[i]);
        }

        /// <summary>Lê "kh3" (manter os 3 maiores) ou "kl1" (manter o menor), se houver.</summary>
        private int ReadKeep(int count, out bool highest)
        {
            highest = true;
            if (char.ToLowerInvariant(Peek()) != 'k')
                return count;

            var mode = char.ToLowerInvariant(Peek(1));
            if (mode is not ('h' or 'l'))
                return count;

            highest = mode == 'h';
            _pos += 2;
            var keep = char.IsAsciiDigit(Peek()) ? ReadNumber() : 1;
            if (keep < 1 || keep > count)
                throw new DiceFormatException("A quantidade de dados mantidos não bate com a de dados rolados.");
            return keep;
        }

        /// <summary>
        /// Um operador solto seguido de texto pertence ao rótulo ("1d20 - ataque"), mas colado
        /// em algo inválido é erro de digitação ("1d20+for") e não pode ser ignorado em silêncio.
        /// </summary>
        private bool TryReadOperator(string operators, out char op)
        {
            var start = _pos;
            SkipSpaces();
            op = Peek();
            if (op == '\0' || !operators.Contains(op))
            {
                _pos = start;
                return false;
            }

            _pos++;
            var glued = _pos < text.Length && !char.IsWhiteSpace(text[_pos]);
            SkipSpaces();
            if (!StartsOperand(_pos))
            {
                if (glued || _pos >= text.Length)
                    throw new DiceFormatException($"Falta um número ou dado depois de \"{op}\".");
                _pos = start;
                return false;
            }

            _breakdown.Append(' ').Append(op).Append(' ');
            return true;
        }

        private bool StartsOperand(int index)
        {
            while (index < text.Length && text[index] == '-')
                index++;
            return index < text.Length
                && (char.IsAsciiDigit(text[index]) || text[index] == '(' || IsDice(index));
        }

        private bool IsDice(int index) =>
            index + 1 < text.Length
            && text[index] is ('d' or 'D')
            && (char.IsAsciiDigit(text[index + 1]) || text[index + 1] == '%');

        private int ReadNumber()
        {
            var start = _pos;
            while (char.IsAsciiDigit(Peek()))
                _pos++;
            if (_pos - start > 9)
                throw new DiceFormatException("Há um número grande demais na rolagem.");
            return int.Parse(text.AsSpan(start, _pos - start), NumberStyles.None, CultureInfo.InvariantCulture);
        }

        private void SkipSpaces()
        {
            while (char.IsWhiteSpace(Peek()))
                _pos++;
        }

        private char Peek(int offset = 0) => _pos + offset < text.Length ? text[_pos + offset] : '\0';
    }
}
