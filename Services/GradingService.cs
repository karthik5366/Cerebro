using Cerebro.Models;

namespace Cerebro.Services;

public interface IGradingService
{
    (byte Correct, decimal Percentage) Grade(ICollection<Question>? questions, IDictionary<int, string>? answers);
}

public sealed class GradingService : IGradingService
{
    public (byte Correct, decimal Percentage) Grade(ICollection<Question>? questions, IDictionary<int, string>? answers)
    {
        if (questions == null || questions.Count == 0)
            return (0, 0m);

        byte correct = 0;
        if (answers != null)
        {
            foreach (var q in questions)
            {
                if (q == null || string.IsNullOrWhiteSpace(q.CorrectOption))
                    continue;

                if (answers.TryGetValue(q.Id, out var ans)
                    && !string.IsNullOrWhiteSpace(ans)
                    && ans.Trim().Equals(q.CorrectOption.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    correct++;
                }
            }
        }

        decimal pct = Math.Round(((decimal)correct / questions.Count) * 100m, 2);
        return (correct, pct);
    }
}
