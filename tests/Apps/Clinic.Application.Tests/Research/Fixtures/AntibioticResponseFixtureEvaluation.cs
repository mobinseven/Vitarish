namespace Vitarish.Clinic.Application.Tests.Research.Fixtures;

internal abstract record AntibioticResponseCandidate
{
    private AntibioticResponseCandidate() { }

    public sealed record Incomplete : AntibioticResponseCandidate;
    public sealed record Withheld : AntibioticResponseCandidate;
    public sealed record ReadyForReleaseChecks(AntibioticResponseCounts Counts) : AntibioticResponseCandidate;
}

/// <summary>Evaluates the reference cases once their observation window has closed and inventory is complete.</summary>
internal static class AntibioticResponseFixtureEvaluation
{
    public static AntibioticResponseCandidate Evaluate(
        DateOnly quarterStart,
        DateOnly reconciledThrough,
        bool inventoryComplete,
        IReadOnlyDictionary<Guid, IReadOnlyList<AntibioticEpisode>> patients)
    {
        DateOnly quarterEnd = AntibioticResponseCohort.GetQuarterEnd(quarterStart);
        DateOnly finalObservationDay = quarterEnd.AddDays(AntibioticResponseCohort.FollowUpDays - 1);
        if (!inventoryComplete || reconciledThrough < finalObservationDay)
        {
            return new AntibioticResponseCandidate.Incomplete();
        }

        int resolved = 0;
        int persistent = 0;
        int missingFollowUp = 0;

        foreach (IReadOnlyList<AntibioticEpisode> episodes in patients.Values)
        {
            switch (AntibioticResponseCohort.ClassifyPatient(quarterStart, episodes))
            {
                case AntibioticPatientOutcome.Excluded:
                    break;
                case AntibioticPatientOutcome.Resolved:
                    resolved++;
                    break;
                case AntibioticPatientOutcome.Persistent:
                    persistent++;
                    break;
                case AntibioticPatientOutcome.MissingFollowUp:
                    missingFollowUp++;
                    break;
                default:
                    return new AntibioticResponseCandidate.Incomplete();
            }
        }

        var counts = new AntibioticResponseCounts(resolved, persistent, missingFollowUp);
        return AntibioticResponseDisclosure.CanDiscloseTogether(counts)
            ? new AntibioticResponseCandidate.ReadyForReleaseChecks(counts)
            : new AntibioticResponseCandidate.Withheld();
    }
}
