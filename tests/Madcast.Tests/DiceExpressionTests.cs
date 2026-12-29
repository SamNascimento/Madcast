using Madcast.Core.Dice;

namespace Madcast.Tests;

public class DiceExpressionTests
{
    [Theory]
    [InlineData("2d6+3", 11, "2d6[4, 4] + 3")]
    [InlineData("d20", 4, "1d20[4]")]
    [InlineData("1D20 - 5", -1, "1d20[4] - 5")]
    [InlineData("2+3*4", 14, "2 + 3 * 4")]
    [InlineData("(2+3)*4", 20, "(2 + 3) * 4")]
    [InlineData("7/2", 3, "7 / 2")]
    [InlineData("-2+1d4", 2, "-2 + 1d4[4]")]
    [InlineData("d%", 4, "1d100[4]")]
    public void Rolls_expression(string input, long total, string breakdown)
    {
        var result = DiceExpression.Roll(input, new FixedDice(4));
        Assert.Equal(total, result.Total);
        Assert.Equal(breakdown, result.Breakdown);
        Assert.Equal("", result.Label);
    }

    [Theory]
    [InlineData("4d6kh3", 14, "4d6[3, ~1~, 6, 5]")]
    [InlineData("4d6kl1", 1, "4d6[~3~, 1, ~6~, ~5~]")]
    [InlineData("4d6kh", 6, "4d6[~3~, ~1~, 6, ~5~]")]
    public void Keeps_only_requested_dice(string input, long total, string breakdown)
    {
        var result = DiceExpression.Roll(input, new FixedDice(3, 1, 6, 5));
        Assert.Equal(total, result.Total);
        Assert.Equal(breakdown, result.Breakdown);
    }

    [Theory]
    [InlineData("1d20+5 ataque com espada", "1d20+5", "ataque com espada")]
    [InlineData("1d20 - ataque", "1d20", "- ataque")]
    [InlineData("1d6 dano", "1d6", "dano")]
    [InlineData("1d20 (furtividade)", "1d20", "(furtividade)")]
    public void Separates_label_from_expression(string input, string expression, string label)
    {
        var result = DiceExpression.Roll(input, new FixedDice(1));
        Assert.Equal(expression, result.Expression);
        Assert.Equal(label, result.Label);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ataque")]
    [InlineData("1d20+for")]
    [InlineData("2d6+")]
    [InlineData("2d6abc")]
    [InlineData("(1d6")]
    [InlineData("1/0")]
    [InlineData("0d6")]
    [InlineData("1d0")]
    [InlineData("501d6")]
    [InlineData("300d6+300d6")]
    [InlineData("1d10001")]
    [InlineData("2d6kh3")]
    [InlineData("99999999999")]
    [InlineData("999999999*999999999*999999999")]
    public void Rejects_invalid_or_abusive_expression(string input) =>
        Assert.Throws<DiceFormatException>(() => DiceExpression.Roll(input, new FixedDice(1)));

    [Fact]
    public void Rejects_deep_nesting_without_crashing() =>
        Assert.Throws<DiceFormatException>(
            () => DiceExpression.Roll(new string('(', 200) + "1", new FixedDice(1)));

    [Fact]
    public void Secure_roller_stays_within_range_and_reaches_both_ends()
    {
        var roller = new SecureDiceRoller();
        var rolls = Enumerable.Range(0, 2000).Select(_ => roller.Roll(6)).ToList();
        Assert.Equal(1, rolls.Min());
        Assert.Equal(6, rolls.Max());
    }
}
