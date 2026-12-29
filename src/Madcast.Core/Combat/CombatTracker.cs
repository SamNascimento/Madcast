using Madcast.Core.Dice;
using Madcast.Core.Rooms;

namespace Madcast.Core.Combat;

public sealed record TurnStarted(CombatActor Actor, int Round, IReadOnlyList<CombatEffect> ExpiredEffects);

/// <summary>Controla iniciativa, rodadas e duração de efeitos.</summary>
public sealed class CombatTracker(CombatState? initial = null)
{
    private const int MaxActors = 200;

    public CombatState State { get; private set; } = initial ?? CombatState.Empty;

    public void Add(CombatActor actor)
    {
        if (State.Actors.Count >= MaxActors)
            throw new RoomException(ErrorCodes.InvalidInput, "O combate já tem atores demais.");
        SetActors([.. State.Actors, actor]);
    }

    /// <summary>Atualiza os dados do ator, preservando os efeitos, que têm operações próprias.</summary>
    public void Update(CombatActor changed)
    {
        var current = Find(changed.Id);
        Replace(changed with { Effects = current.Effects });
    }

    /// <summary>
    /// Remove o ator. Se era a vez dele, passa a vez antes, para ninguém perder o turno.
    /// </summary>
    public TurnStarted? Remove(string actorId)
    {
        Find(actorId);
        TurnStarted? turn = null;
        if (State.CurrentActorId == actorId && State.Actors.Count > 1)
            turn = NextTurn();

        SetActors(State.Actors.Where(a => a.Id != actorId));
        if (State.Actors.Count == 0)
            State = CombatState.Empty;
        return turn;
    }

    public CombatActor RollInitiative(string actorId, IDiceRoller roller)
    {
        var actor = Find(actorId);
        actor = actor with { Initiative = roller.Roll(20) + actor.Bonus };
        Replace(actor);
        return actor;
    }

    public TurnStarted NextTurn()
    {
        if (State.Actors.Count == 0)
            throw new RoomException(ErrorCodes.InvalidInput, "Adicione alguém ao combate primeiro.");

        var index = IndexOf(State.CurrentActorId) + 1;
        var round = Math.Max(State.Round, 1);
        if (index >= State.Actors.Count)
        {
            index = 0;
            round++;
        }

        var actor = State.Actors[index];
        var effects = actor.Effects.Select(e => e with { RoundsLeft = e.RoundsLeft - 1 }).ToList();
        actor = actor with { Effects = effects.Where(e => e.RoundsLeft > 0).ToList() };

        Replace(actor);
        State = State with { Round = round, CurrentActorId = actor.Id };
        return new TurnStarted(actor, round, effects.Where(e => e.RoundsLeft <= 0).ToList());
    }

    public void AddEffect(string actorId, CombatEffect effect)
    {
        var actor = Find(actorId);
        Replace(actor with { Effects = [.. actor.Effects, effect] });
    }

    public void RemoveEffect(string actorId, string effectId)
    {
        var actor = Find(actorId);
        Replace(actor with { Effects = actor.Effects.Where(e => e.Id != effectId).ToList() });
    }

    public void Clear() => State = CombatState.Empty;

    private CombatActor Find(string actorId) =>
        State.Actors.FirstOrDefault(a => a.Id == actorId)
        ?? throw new RoomException(ErrorCodes.NotFound, "Esse ator não está mais no combate.");

    private int IndexOf(string? actorId)
    {
        for (var i = 0; i < State.Actors.Count; i++)
        {
            if (State.Actors[i].Id == actorId)
                return i;
        }
        return -1;
    }

    private void Replace(CombatActor actor) =>
        SetActors(State.Actors.Select(a => a.Id == actor.Id ? actor : a));

    // OrderBy é estável: em empate total, vale a ordem em que o mestre adicionou.
    private void SetActors(IEnumerable<CombatActor> actors) =>
        State = State with
        {
            Actors = actors
                .OrderByDescending(a => a.Initiative ?? int.MinValue)
                .ThenByDescending(a => a.Bonus)
                .ToList(),
        };
}
