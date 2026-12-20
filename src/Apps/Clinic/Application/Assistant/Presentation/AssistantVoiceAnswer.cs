using System.Text.RegularExpressions;

namespace Vitarish.Clinic.Application.Assistant.Presentation;

/// <summary>Projects the validated human-readable parts of a Clinic reply for spoken clarification.</summary>
public static partial class AssistantVoiceAnswer
{
    public static string Compose(AssistantResult result)
    {
        bool IsSpokenText(string text) =>
            !string.IsNullOrWhiteSpace(text) &&
            !text.Contains('{') && !text.TrimStart().StartsWith('[') &&
            !Identifier().IsMatch(text) &&
            result.Candidates?.Any(candidate => text.Contains(candidate.CandidateToken, StringComparison.Ordinal)) != true;

        string answer = string.Join(' ', result.Messages.Select(message => message.Content.Trim())
            .Where(IsSpokenText).Distinct(StringComparer.OrdinalIgnoreCase));
        if (result.Question is not { } question || !IsSpokenText(question.Prompt))
            return answer;

        // A message may already contain the prompt and some or all of its choices.
        if (!ContainsPhrase(answer, question.Prompt))
            answer = Join(answer, question.Prompt);
        IEnumerable<string> labels = question.Options.Select(option => option.Label)
            .Where(label => IsSpokenText(label) && !ContainsPhrase(answer, label))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        string separator = question.Prompt.Contains('؟') ? "، " : ", ";
        return Join(answer, string.Join(separator, labels));
    }

    private static string Join(string first, string second) =>
        first.Length == 0 ? second : second.Length == 0 ? first : $"{first} {second}";

    private static bool ContainsPhrase(string text, string phrase)
    {
        static string Words(string value) => $" {Separators().Replace(value, " ").Trim()} ";
        return Words(text).Contains(Words(phrase), StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"[^\p{L}\p{M}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Separators();

    [GeneratedRegex(@"\b[\da-f]{8}(?:-?[\da-f]{4}){3}-?[\da-f]{12}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
}
