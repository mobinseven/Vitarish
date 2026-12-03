namespace Vitarish.Clinic.Application.Tests.Research.Fixtures;

/// <summary>Counts distinct eligible patients by documented day-seven outcome.</summary>
internal sealed record AntibioticResponseCounts
{
    public AntibioticResponseCounts(int resolved, int persistent, int missingFollowUp)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(resolved);
        ArgumentOutOfRangeException.ThrowIfNegative(persistent);
        ArgumentOutOfRangeException.ThrowIfNegative(missingFollowUp);

        Resolved = resolved;
        Persistent = persistent;
        MissingFollowUp = missingFollowUp;
        DocumentedFollowUp = checked(resolved + persistent);
        Eligible = checked(DocumentedFollowUp + missingFollowUp);
    }

    public int Resolved { get; }
    public int Persistent { get; }
    public int MissingFollowUp { get; }
    public int DocumentedFollowUp { get; }
    public int Eligible { get; }

    public decimal? DocumentedResolutionPercent => Percent(Resolved, DocumentedFollowUp);
    public decimal? LowerSensitivityPercent => Percent(Resolved, Eligible);
    public decimal? UpperSensitivityPercent => Percent(Resolved + MissingFollowUp, Eligible);

    private static decimal? Percent(int numerator, int denominator) =>
        denominator == 0 ? null : decimal.Round(100m * numerator / denominator, 1, MidpointRounding.AwayFromZero);
}
