using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.LoadTests;

/// <summary>An independent browser seat used by a game scenario.</summary>
public interface ILoadPlayer : IAsyncDisposable
{
    /// <summary>Fetches the player-specific view.</summary>
    Task<GameView> GetStateAsync(CancellationToken cancellationToken);

    /// <summary>Invokes a game command, surfacing server validation errors.</summary>
    Task CommandAsync(string method, object?[] arguments, CancellationToken cancellationToken);

    /// <summary>Waits for an invalidation or a recovery refresh.</summary>
    Task WaitForChangeAsync(CancellationToken cancellationToken);
}

/// <summary>Drives a seat through every round without voting for its own bluff.</summary>
public sealed class PlayerScenario
{
    /// <summary>Completes the requested rounds or reports a missing action or server failure.</summary>
    public async Task RunAsync(ILoadPlayer player, int rounds, CancellationToken cancellationToken)
    {
        var submittedRound = 0;
        var votedRound = 0;
        var bluffPrefix = $"Load {Guid.NewGuid():N}";
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var view = await player.GetStateAsync(cancellationToken);
            if (view.You is null)
            {
                throw new InvalidOperationException("The load-test player has lost its seat.");
            }
            if (view.Phase == GamePhase.Finished)
            {
                if (view.TotalRounds != rounds || view.RoundNumber != rounds || submittedRound != rounds || votedRound != rounds)
                {
                    throw new InvalidOperationException("The game finished without completing every requested round action.");
                }
                return;
            }
            if (view.Phase == GamePhase.Writing && submittedRound != view.RoundNumber)
            {
                if (view.RoundNumber != submittedRound + 1 || votedRound != submittedRound)
                {
                    throw new InvalidOperationException($"The player missed an action before writing round {view.RoundNumber}.");
                }
                object?[] arguments = [view.RoundNumber, $"{bluffPrefix} {view.RoundNumber}"];
                await player.CommandAsync("SubmitBluff", arguments, cancellationToken);
                submittedRound = view.RoundNumber;
            }
            if (view.Phase == GamePhase.Voting && votedRound != view.RoundNumber)
            {
                if (submittedRound != view.RoundNumber)
                {
                    throw new InvalidOperationException($"The player missed writing round {view.RoundNumber}.");
                }
                var eligible = view.Answers.Where(answer => answer.CanVote).ToArray();
                if (eligible.Length == 0)
                {
                    throw new InvalidOperationException($"The player has no eligible answer in round {view.RoundNumber}.");
                }
                var answerIndex = Random.Shared.Next(eligible.Length);
                var answer = eligible[answerIndex];
                object?[] arguments = [view.RoundNumber, answer.Id];
                await player.CommandAsync("CastVote", arguments, cancellationToken);
                votedRound = view.RoundNumber;
            }
            await player.WaitForChangeAsync(cancellationToken);
        }
    }
}
