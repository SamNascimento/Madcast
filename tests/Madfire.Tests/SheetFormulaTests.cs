using Madfire.Core.Dice;
using Madfire.Core.Sheets;

namespace Madfire.Tests;

public class SheetFormulaTests
{
    [Theory]
    [InlineData("10", 0)]
    [InlineData("11", 0)]
    [InlineData("17", 3)]
    [InlineData("9", -1)]
    [InlineData("8", -1)]
    [InlineData("1", -5)]
    [InlineData("", 0)]
    [InlineData("abc", 0)]
    [InlineData(null, 0)]
    public void Calculates_modifier(string? value, int expected) =>
        Assert.Equal(expected, SheetFormula.Modifier(value));

    [Theory]
    [InlineData("1d20+{dex:mod}", "17", "1d20+3")]
    [InlineData("1d20+{dex:mod}", "8", "1d20-1")]
    [InlineData("1d20+{dex}", "+4", "1d20+4")]
    [InlineData("1d20+{dex}", "", "1d20+0")]
    public void Resolves_placeholders(string formula, string value, string expected) =>
        Assert.Equal(expected, SheetFormula.Resolve(formula, new Dictionary<string, string> { ["dex"] = value }));

    [Fact]
    public void Every_template_roll_works_on_an_empty_sheet()
    {
        var fields = SheetTemplates.ForCharacters.SelectMany(t => t.Sections).SelectMany(s => s.Fields);
        foreach (var field in fields.Where(f => f.RollFormula is not null))
            DiceExpression.Roll(SheetFormula.Resolve(field.RollFormula!, new Dictionary<string, string>()), new FixedDice(1));
    }

    [Fact]
    public void Template_field_keys_are_unique()
    {
        foreach (var template in SheetTemplates.ForCharacters)
        {
            var keys = template.Sections.SelectMany(s => s.Fields).Select(f => f.Key).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }
    }
}
