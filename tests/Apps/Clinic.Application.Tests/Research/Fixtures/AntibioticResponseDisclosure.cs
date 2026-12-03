namespace Vitarish.Clinic.Application.Tests.Research.Fixtures;

/// <summary>Checks the expected minimum cell size for the synthetic cohort.</summary>
internal static class AntibioticResponseDisclosure
{
    public const int MinimumCellSize = 10;

    // All three mutually exclusive cells can be recovered directly or by subtraction.
    public static bool CanDiscloseTogether(AntibioticResponseCounts counts) =>
        counts.Resolved >= MinimumCellSize &&
        counts.Persistent >= MinimumCellSize &&
        counts.MissingFollowUp >= MinimumCellSize;
}
