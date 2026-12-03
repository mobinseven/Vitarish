namespace Vitarish.Clinic.Application.Tests.Research.Fixtures;

public enum AntibioticEligibility
{
    Uncertain,
    Excluded,
    Eligible
}

public enum AntibioticFollowUpOutcome
{
    Uncertain,
    Resolved,
    Persistent
}

public enum AntibioticPatientOutcome
{
    Excluded,
    ReviewRequired,
    Resolved,
    Persistent,
    MissingFollowUp
}

public sealed record AntibioticFollowUp(DateOnly? ObservedOn, AntibioticFollowUpOutcome Outcome);

public sealed record AntibioticEpisode(
    Guid EpisodeId,
    DateOnly? TreatmentDate,
    AntibioticEligibility Eligibility,
    IReadOnlyList<AntibioticFollowUp> FollowUps);

/// <summary>Classifies adjudicated evidence for the synthetic antibiotic response cohort.</summary>
internal static class AntibioticResponseCohort
{
    public const int FollowUpDays = 7;

    public static AntibioticPatientOutcome ClassifyPatient(
        DateOnly quarterStart,
        IReadOnlyList<AntibioticEpisode> episodes)
    {
        DateOnly quarterEnd = GetQuarterEnd(quarterStart);
        // Replayed source revisions must be reconciled before classification. A repeated episode
        // identifier here could hide conflicting treatment dates, eligibility or outcomes.
        var episodeIds = new HashSet<Guid>();
        if (episodes.Any(episode => episode.EpisodeId == Guid.Empty || !episodeIds.Add(episode.EpisodeId)))
        {
            return AntibioticPatientOutcome.ReviewRequired;
        }

        AntibioticEpisode[] candidates = episodes
            .Where(episode => episode.Eligibility != AntibioticEligibility.Excluded &&
                (episode.TreatmentDate is null ||
                    (episode.TreatmentDate >= quarterStart && episode.TreatmentDate < quarterEnd)))
            .OrderBy(episode => episode.TreatmentDate)
            .ThenBy(episode => episode.EpisodeId)
            .ToArray();

        if (candidates.Length == 0)
        {
            return AntibioticPatientOutcome.Excluded;
        }

        // A missing treatment date or ambiguous earliest candidate can change which episode enters the cohort.
        AntibioticEpisode first = candidates[0];
        if (first.TreatmentDate is not { } treatmentDate ||
            first.Eligibility != AntibioticEligibility.Eligible)
        {
            return AntibioticPatientOutcome.ReviewRequired;
        }

        return ClassifyFollowUp(first.FollowUps, treatmentDate);
    }

    private static AntibioticPatientOutcome ClassifyFollowUp(
        IReadOnlyList<AntibioticFollowUp> followUps,
        DateOnly treatmentDate)
    {
        DateOnly lastDay = treatmentDate.AddDays(FollowUpDays);
        var outcomes = followUps
            .Where(followUp => followUp.ObservedOn is null ||
                (followUp.ObservedOn >= treatmentDate && followUp.ObservedOn <= lastDay))
            .Select(followUp => followUp.ObservedOn is null
                ? AntibioticFollowUpOutcome.Uncertain
                : followUp.Outcome)
            .Distinct()
            .ToArray();

        return outcomes.Length switch
        {
            0 => AntibioticPatientOutcome.MissingFollowUp,
            1 when outcomes[0] == AntibioticFollowUpOutcome.Resolved => AntibioticPatientOutcome.Resolved,
            1 when outcomes[0] == AntibioticFollowUpOutcome.Persistent => AntibioticPatientOutcome.Persistent,
            _ => AntibioticPatientOutcome.ReviewRequired
        };
    }

    public static AntibioticEligibility DetermineEligibility(
        DateOnly? birthDate,
        DateOnly? treatmentDate,
        bool? uncomplicatedCystitis,
        bool? receivedNitrofurantoin)
    {
        if (uncomplicatedCystitis is false || receivedNitrofurantoin is false)
        {
            return AntibioticEligibility.Excluded;
        }

        if (birthDate is not { } birth || treatmentDate is not { } treatment || birth > treatment)
        {
            return AntibioticEligibility.Uncertain;
        }

        int age = treatment.Year - birth.Year;
        if (birth.Month > treatment.Month ||
            (birth.Month == treatment.Month && birth.Day > treatment.Day))
        {
            age--;
        }

        if (age < 18)
        {
            return AntibioticEligibility.Excluded;
        }

        return uncomplicatedCystitis is true && receivedNitrofurantoin is true
            ? AntibioticEligibility.Eligible
            : AntibioticEligibility.Uncertain;
    }

    internal static DateOnly GetQuarterEnd(DateOnly quarterStart)
    {
        if (quarterStart.Day != 1 || (quarterStart.Month - 1) % 3 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quarterStart));
        }

        return quarterStart.AddMonths(3);
    }
}
