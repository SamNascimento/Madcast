namespace Madcast.Core.Combat;

public enum Disposition { Friend, Neutral, Foe }

public enum ActorVisibility
{
    /// <summary>Todos veem o ator, as anotações e os efeitos.</summary>
    Public,
    /// <summary>Todos veem o ator, mas só o mestre vê anotações e efeitos.</summary>
    Protected,
    /// <summary>Só o mestre sabe que o ator existe.</summary>
    Private,
}

/// <param name="RoundsLeft">Turnos do próprio ator que faltam para o efeito acabar.</param>
public sealed record CombatEffect(string Id, string Name, int RoundsLeft);

public sealed record CombatActor
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public int? Initiative { get; init; }
    public int Bonus { get; init; }
    public Disposition Disposition { get; init; } = Disposition.Neutral;
    public ActorVisibility Visibility { get; init; }
    public string Notes { get; init; } = "";
    public IReadOnlyList<CombatEffect> Effects { get; init; } = [];
}

public sealed record CombatState
{
    /// <summary>Zero enquanto o combate não começou.</summary>
    public int Round { get; init; }
    public string? CurrentActorId { get; init; }
    public IReadOnlyList<CombatActor> Actors { get; init; } = [];

    public static CombatState Empty { get; } = new();

    /// <summary>Remove o que um jogador não deve saber antes de o estado sair do servidor.</summary>
    public CombatState ForPlayers()
    {
        var visible = Actors
            .Where(a => a.Visibility != ActorVisibility.Private)
            .Select(a => a.Visibility == ActorVisibility.Protected ? a with { Notes = "", Effects = [] } : a)
            .ToList();
        var currentIsVisible = visible.Any(a => a.Id == CurrentActorId);
        return this with { Actors = visible, CurrentActorId = currentIsVisible ? CurrentActorId : null };
    }
}
