using System.Security.Cryptography;

namespace Vitarish.Intelligence.Application.Agents;

/// <summary>One read-back, one utterance, scoped to one authorized session and proposal.</summary>
public sealed class VoiceConfirmation
{
    private DateTimeOffset? expires;
    private bool consumed;

    public VoiceConfirmation(VoiceProposal proposal, string message)
    {
        Proposal = proposal;
        Persian = message.Any(ch => ch is >= '؀' and <= 'ۿ');
        int code = RandomNumberGenerator.GetInt32(1000, 10000);
        Phrase = Persian ? $"تأیید درخواست {code}" : $"confirm request {code}";
    }

    public const int WindowSeconds = 15;
    public VoiceProposal Proposal { get; }
    public bool Persian { get; }
    public string Phrase { get; }

    public bool FinishReadback(DateTimeOffset now)
    {
        if (expires.HasValue || consumed) return false;
        expires = now.AddSeconds(WindowSeconds);
        return true;
    }

    public bool Accepts(string spoken, DateTimeOffset now)
    {
        if (consumed) return false;
        consumed = true;
        return now < expires && string.Equals(Normalize(spoken), Phrase, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string value) => new(value.Trim().TrimEnd('.', '!', '،').Select(ch =>
        ch is >= '۰' and <= '۹' ? (char)('0' + ch - '۰') : ch).ToArray());

}
