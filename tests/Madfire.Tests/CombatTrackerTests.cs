using Madfire.Core.Combat;
using Madfire.Core.Rooms;

namespace Madfire.Tests;

public class CombatTrackerTests
{
    private static CombatActor Actor(string id, int? initiative, int bonus = 0) =>
        new() { Id = id, Name = id, Initiative = initiative, Bonus = bonus };

    private static CombatTracker TrackerWith(params CombatActor[] actors)
    {
        var tracker = new CombatTracker();
        foreach (var actor in actors)
            tracker.Add(actor);
        return tracker;
    }

    private static string Order(CombatTracker tracker) => string.Join("", tracker.State.Actors.Select(a => a.Id));

    [Fact]
    public void Orders_by_initiative_then_bonus_then_arrival() =>
        Assert.Equal("cbade", Order(TrackerWith(
            Actor("a", 10, 1), Actor("b", 10, 3), Actor("c", 18), Actor("d", 10, 1), Actor("e", null))));

    [Fact]
    public void Advances_turns_and_rounds()
    {
        var tracker = TrackerWith(Actor("a", 20), Actor("b", 10));
        Assert.Equal(("a", 1), (tracker.NextTurn().Actor.Id, tracker.State.Round));
        Assert.Equal(("b", 1), (tracker.NextTurn().Actor.Id, tracker.State.Round));
        Assert.Equal(("a", 2), (tracker.NextTurn().Actor.Id, tracker.State.Round));
    }

    [Fact]
    public void Effect_expires_when_its_actor_has_played_the_given_turns()
    {
        var tracker = TrackerWith(Actor("a", 20), Actor("b", 10));
        tracker.AddEffect("a", new CombatEffect("e", "Atordoado", 2));

        Assert.Empty(tracker.NextTurn().ExpiredEffects);
        tracker.NextTurn();
        Assert.Equal("Atordoado", Assert.Single(tracker.NextTurn().ExpiredEffects).Name);
        Assert.Empty(tracker.State.Actors[0].Effects);
    }

    [Fact]
    public void Removing_current_actor_passes_the_turn()
    {
        var tracker = TrackerWith(Actor("a", 20), Actor("b", 10), Actor("c", 5));
        tracker.NextTurn();
        Assert.Equal("b", tracker.Remove("a")!.Actor.Id);
        Assert.Equal("c", tracker.NextTurn().Actor.Id);
    }

    [Fact]
    public void Removing_the_last_actor_resets_combat()
    {
        var tracker = TrackerWith(Actor("a", 20));
        tracker.NextTurn();
        Assert.Null(tracker.Remove("a"));
        Assert.Equal(0, tracker.State.Round);
        Assert.Null(tracker.State.CurrentActorId);
    }

    [Fact]
    public void Update_keeps_effects_and_current_turn()
    {
        var tracker = TrackerWith(Actor("a", 20), Actor("b", 10));
        tracker.AddEffect("a", new CombatEffect("e", "Veneno", 3));
        tracker.NextTurn();
        tracker.Update(Actor("a", 1));
        Assert.Equal("ba", Order(tracker));
        Assert.Equal("a", tracker.State.CurrentActorId);
        Assert.Single(tracker.State.Actors[1].Effects);
    }

    [Fact]
    public void Next_turn_without_actors_is_an_expected_error() =>
        Assert.Throws<RoomException>(() => new CombatTracker().NextTurn());

    [Fact]
    public void Players_do_not_receive_hidden_information()
    {
        var state = new CombatState
        {
            Round = 1,
            CurrentActorId = "hidden",
            Actors =
            [
                Actor("open", 3) with { Notes = "ok" },
                Actor("guarded", 2) with
                {
                    Visibility = ActorVisibility.Protected, Notes = "fraco a fogo", Effects = [new("e", "Veneno", 1)],
                },
                Actor("hidden", 1) with { Visibility = ActorVisibility.Private },
            ],
        };

        var seen = state.ForPlayers();
        Assert.Equal(["open", "guarded"], seen.Actors.Select(a => a.Id));
        Assert.Equal("ok", seen.Actors[0].Notes);
        Assert.Equal("", seen.Actors[1].Notes);
        Assert.Empty(seen.Actors[1].Effects);
        Assert.Null(seen.CurrentActorId);
    }
}
