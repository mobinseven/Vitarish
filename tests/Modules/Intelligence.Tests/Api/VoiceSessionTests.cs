using Vitarish.Intelligence.Application.Agents;
using Vitarish.Intelligence.Domain.Options;

namespace Intelligence.Tests.Api;

public sealed class VoiceSessionTests
{
    private static VoiceConfirmation Challenge(string language = "book") =>
        new(new VoiceProposal(Guid.NewGuid(), "Appointment", "{}", 1), language);

    [Fact]
    public void Misconfigured_pilot_fails_before_provider_activation()
    {
        AgentRuntimeOptions options = new();
        Assert.True(options.HasValidVoiceConfiguration());
        options.Voice.Enabled = true;
        Assert.False(options.HasValidVoiceConfiguration());
        options.SharedSecret = "test-only";
        options.Voice.Participants = [new() { Practice = "one", User = "a" }];
        options.Voice.Origin = "https://clinic.example";
        Assert.True(options.HasValidVoiceConfiguration());
        options.BaseUrl = "http://remote.example";
        Assert.False(options.HasValidVoiceConfiguration());
        options.BaseUrl = "https://remote.example";
        options.Voice.Origin = "http://clinic.example";
        Assert.False(options.HasValidVoiceConfiguration());
    }

    [Fact]
    public void Global_owner_access_requires_a_matching_https_clinic_origin()
    {
        AgentRuntimeOptions runtime = new() { SharedSecret = "test-only" };
        VoicePilotOptions options = runtime.Voice;
        options.Enabled = options.AllClinicOwners = true;
        Assert.False(runtime.HasValidVoiceConfiguration());
        options.ClinicBaseDomain = "clinic.example";
        Assert.True(runtime.HasValidVoiceConfiguration());
        Assert.True(options.Allows("practice", "owner"));
        Assert.False(options.Allows("", "owner"));
        const string host = "a.clinic.example";
        Assert.True(options.AllowsOrigin("https://" + host, host));
        Assert.False(options.AllowsOrigin("https://b.clinic.example", host));
        Assert.False(options.AllowsOrigin("http://" + host, host));
        foreach (string invalid in new[] { "clinic.example", "a.b.clinic.example", "a.clinic.example.evil", "a.clinic.example:8080" })
            Assert.False(options.AllowsOrigin("https://" + invalid, invalid));
    }

    [Fact]
    public void Participant_pairs_do_not_grant_cross_practice_access()
    {
        VoicePilotOptions options = new()
        {
            Participants = [new() { Practice = "one", User = "a" }, new() { Practice = "two", User = "b" }]
        };
        Assert.False(options.Allows("one", "a"));
        options.Enabled = true;
        Assert.True(options.Allows("one", "a"));
        Assert.False(options.Allows("one", "b"));
        Assert.False(options.Allows("two", "a"));
        Assert.False(options.SpokenConfirmation);
    }

    [Fact]
    public void Early_ambiguous_expired_and_replayed_confirmations_fail_closed()
    {
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        VoiceConfirmation early = Challenge();
        Assert.False(early.Accepts(early.Phrase, now));
        Assert.False(early.FinishReadback(now));
        VoiceConfirmation ambiguous = Challenge();
        Assert.True(ambiguous.FinishReadback(now));
        Assert.False(ambiguous.Accepts("yes", now));
        Assert.False(ambiguous.Accepts(ambiguous.Phrase, now));
        VoiceConfirmation wrongCode = Challenge();
        Assert.True(wrongCode.FinishReadback(now));
        char differentDigit = wrongCode.Phrase[^1] == '0' ? '1' : '0';
        Assert.False(wrongCode.Accepts(wrongCode.Phrase[..^1] + differentDigit, now));
        Assert.False(wrongCode.Accepts(wrongCode.Phrase, now));
        VoiceConfirmation expired = Challenge();
        Assert.True(expired.FinishReadback(now));
        Assert.False(expired.FinishReadback(now.AddSeconds(14)));
        Assert.False(expired.Accepts(expired.Phrase, now.AddSeconds(15)));
        VoiceConfirmation valid = Challenge();
        Assert.True(valid.FinishReadback(now));
        Assert.True(valid.Accepts(valid.Phrase.ToUpperInvariant() + ".", now));
        Assert.False(valid.Accepts(valid.Phrase, now));
    }

    [Fact]
    public void Persian_confirmation_accepts_local_digits_for_the_current_code()
    {
        VoiceConfirmation challenge = Challenge("رزرو نوبت");
        Assert.True(challenge.Persian);
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        Assert.True(challenge.FinishReadback(now));
        string localized = new(challenge.Phrase.Select(ch => char.IsAsciiDigit(ch) ? (char)('۰' + ch - '0') : ch).ToArray());
        Assert.True(challenge.Accepts(localized, now.AddSeconds(1)));
    }
}
