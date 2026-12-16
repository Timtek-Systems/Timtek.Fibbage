using System.Collections.Immutable;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web;

internal sealed record OperatorRoomSummary(Guid Id, string? Host, GamePhase Phase, int RoundNumber, int TotalRounds,
    int OnlinePlayers, int TotalPlayers, DateTime? DeadlineUtc, DateTime? StartsAtUtc, bool ScheduledStartMissed)
{
    internal int SortOrder => Phase switch
    {
        GamePhase.Lobby when StartsAtUtc.HasValue => 1,
        GamePhase.Lobby when OnlinePlayers > 0 => 2,
        GamePhase.Finished => 3,
        _ when OnlinePlayers == 0 => 4,
        _ => 0
    };
}

internal sealed record OperatorSubmission(string Author, string Text);

internal sealed record OperatorScore(string Name, bool Online, int Total, int? RoundPoints)
{
    internal bool InputComplete { get; init; }
    internal int? FinalRank { get; init; }
    internal string? ScoreTieBreak { get; init; }
}

internal sealed record OperatorGameView(OperatorRoomSummary Room, string? Category, string? Prompt,
    ImmutableArray<OperatorSubmission> Submissions, ImmutableArray<OperatorScore> Scores, string? Truth, string? Explanation)
{
    internal static OperatorRoomSummary Summarize(Guid id, GameState state)
    {
        var host = state.Players.FirstOrDefault(player => player.Id == state.HostId);
        var online = state.Players.Count(player => player.Online);
        return new OperatorRoomSummary(id, host?.Name, state.Phase, state.RoundNumber, state.Questions.Length,
            online, state.Players.Length, state.DeadlineUtc, state.ScheduledStart?.StartsAtUtc, state.ScheduledStartMissed);
    }

    internal static OperatorGameView Observe(Guid id, GameState state)
    {
        var summary = Summarize(id, state);
        var round = state.Round;
        var revealed = state.Phase is GamePhase.Reveal or GamePhase.Intermission or GamePhase.Finished;
        ImmutableArray<OperatorSubmission> submissions = round is null ? [] :
            [.. from submission in round.Submissions
                join player in state.Players on submission.AuthorId equals player.Id
                select new OperatorSubmission(player.Name, submission.Text)];

        var scores = state.Phase == GamePhase.Finished ? FinalScores(state) : CurrentScores(state, revealed ? round?.Points : null);
        return new OperatorGameView(summary, round?.Question.Category, round?.Question.Prompt, submissions, scores,
            revealed ? round?.Question.CorrectAnswer : null, revealed ? round?.Question.Explanation : null);
    }

    private static ImmutableArray<OperatorScore> CurrentScores(GameState state, ImmutableDictionary<Guid, int>? points) =>
        [.. state.Players.OrderByDescending(player => player.Score)
            .Select(player => new OperatorScore(player.Name, player.Online, player.Score, points?.GetValueOrDefault(player.Id))
            {
                InputComplete = GameEngine.HasCompletedInput(state, player.Id)
            })];

    private static ImmutableArray<OperatorScore> FinalScores(GameState state)
    {
        var standings = GameEngine.FinalStandings(state.Players);
        var points = state.Round?.Points;
        return [.. standings.Select(player =>
        {
            var roundPoints = points?.GetValueOrDefault(player.Id);
            return new OperatorScore(player.Name, player.Online, player.Score, roundPoints)
            {
                FinalRank = player.FinalRank,
                ScoreTieBreak = player.ScoreTieBreak
            };
        })];
    }
}
