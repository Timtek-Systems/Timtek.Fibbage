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

internal sealed record OperatorBluff(string Author, string Text);

internal sealed record OperatorScore(string Name, bool Online, int Total, int? RoundPoints);

internal sealed record OperatorGameView(OperatorRoomSummary Room, string? Category, string? Prompt,
    ImmutableArray<OperatorBluff> Bluffs, ImmutableArray<OperatorScore> Scores, string? Truth, string? Explanation)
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
        ImmutableArray<OperatorBluff> bluffs = round is null ? [] :
            [.. from answer in round.Answers
                join player in state.Players on answer.AuthorId equals (Guid?)player.Id
                select new OperatorBluff(player.Name, answer.Text)];

        ImmutableArray<OperatorScore> scores = [.. state.Players.OrderByDescending(player => player.Score)
            .Select(player => new OperatorScore(player.Name, player.Online, player.Score,
                revealed ? round?.Points.GetValueOrDefault(player.Id) : null))];
        return new OperatorGameView(summary, round?.Question.Category, round?.Question.Prompt, bluffs, scores,
            revealed ? round?.Question.CorrectAnswer : null, revealed ? round?.Question.Explanation : null);
    }
}
