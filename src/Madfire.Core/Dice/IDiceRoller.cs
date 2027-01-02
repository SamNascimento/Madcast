using System.Security.Cryptography;

namespace Madfire.Core.Dice;

/// <summary>Fonte de resultados de dados. É uma interface para os testes usarem valores previsíveis.</summary>
public interface IDiceRoller
{
    /// <summary>Devolve um valor entre 1 e <paramref name="sides"/>, inclusive.</summary>
    int Roll(int sides);
}

public sealed class SecureDiceRoller : IDiceRoller
{
    public int Roll(int sides) => RandomNumberGenerator.GetInt32(1, sides + 1);
}
