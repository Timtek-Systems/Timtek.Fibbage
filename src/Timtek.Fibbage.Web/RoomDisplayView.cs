using System.Collections.Immutable;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web;

internal enum DisplayVote { Correct, Incorrect, NoVote }

internal sealed record DisplayPlayer(string Name, int Rank, int Score, int? RoundPoints, DisplayVote? Vote);

internal sealed record RoomDisplayView(OperatorRoomSummary Room, DateTime? PhaseStartedUtc, string? Category,
    string? Prompt, string? Truth, string? Explanation, ImmutableArray<DisplayPlayer> Players)
{
    internal ImmutableHashSet<string> CompletedPlayers { get; init; } = [];

    internal static RoomDisplayView Create(Guid id, GameState state)
    {
        var summary = OperatorGameView.Summarize(id, state);
        var question = state.Round?.Question;
        var revealedRound = state.Phase is GamePhase.Reveal or GamePhase.Intermission or GamePhase.Finished
            ? state.Round : null;
        var standings = state.Phase == GamePhase.Finished
            ? GameEngine.FinalStandings(state.Players).Select(player => (player.Id, player.Name, player.Score, Rank: player.FinalRank!.Value))
            : LiveStandings(state.Players);
        var truthId = revealedRound?.Answers.Single(answer => answer.AuthorIds.IsEmpty).Id;
        var choices = revealedRound?.Votes.ToDictionary(vote => vote.PlayerId, vote => (Guid?)vote.AnswerId);
        ImmutableArray<DisplayPlayer> players =
        [
            .. standings.Select(player => new DisplayPlayer(player.Name, player.Rank, player.Score,
                revealedRound?.Points.GetValueOrDefault(player.Id), VoteOutcome(choices?.GetValueOrDefault(player.Id), truthId)))
        ];
        var phaseStartedUtc = state.DeadlineUtc.HasValue ? state.PhaseStartedUtc : null;
        return new RoomDisplayView(summary, phaseStartedUtc, question?.Category, question?.Prompt,
            revealedRound?.Question.CorrectAnswer, revealedRound?.Question.Explanation, players)
        {
            CompletedPlayers = [.. state.Players.Where(player => GameEngine.HasCompletedInput(state, player.Id))
                .Select(player => player.Name)]
        };
    }

    private static IEnumerable<(Guid Id, string Name, int Score, int Rank)> LiveStandings(ImmutableArray<Player> players)
    {
        var rank = 1;
        foreach (var placement in players.OrderByDescending(player => player.Score).GroupBy(player => player.Score))
        {
            foreach (var player in placement)
            {
                yield return (player.Id, player.Name, player.Score, rank);
            }
            rank += placement.Count();
        }
    }

    private static DisplayVote? VoteOutcome(Guid? choice, Guid? truth) => truth is null ? null : choice switch
    {
        null => DisplayVote.NoVote,
        _ when choice == truth => DisplayVote.Correct,
        _ => DisplayVote.Incorrect
    };
}
