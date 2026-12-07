using System.Collections.Immutable;

namespace Timtek.Fibbage.Game;

internal sealed class QuestionHistory
{
    internal static readonly StringComparer PromptComparer = StringComparer.OrdinalIgnoreCase;

    private readonly object gate = new();
    private readonly Random random;
    private readonly IQuestionHistoryStore? store;
    private ImmutableDictionary<string, long> lastShown;
    private long lastDraw;

    internal QuestionHistory(Random random, IQuestionHistoryStore? store)
    {
        this.random = random;
        this.store = store;
        lastShown = store?.Load().ToImmutableDictionary(PromptComparer)
            ?? ImmutableDictionary.Create<string, long>(PromptComparer);
        lastDraw = lastShown.Values.DefaultIfEmpty().Max();
    }

    internal static string PromptKey(Question question) => question.Prompt.Trim();

    internal ImmutableArray<Question> PlanNextRound(ImmutableArray<Question> shown,
        IEnumerable<Question> eligible, int totalRounds)
    {
        var shownPrompts = shown.Select(PromptKey).ToHashSet(PromptComparer);
        var candidates = eligible.Where(question => !shownPrompts.Contains(PromptKey(question))).ToArray();
        lock (gate)
        {
            random.Shuffle(candidates);
            var upcoming = candidates.OrderBy(question => lastShown.GetValueOrDefault(PromptKey(question)))
                .Take(totalRounds - shown.Length)
                .ToArray();

            // Later rounds are provisional; only the question being shown consumes a draw.
            var nextDraw = checked(lastDraw + 1);
            var prompt = PromptKey(upcoming[0]);
            var updated = lastShown.SetItem(prompt, nextDraw);
            store?.Save(updated);
            lastShown = updated;
            lastDraw = nextDraw;
            return shown.AddRange(upcoming);
        }
    }
}
