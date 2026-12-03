using Vitarish.Clinic.Application.Tests.Research.Fixtures;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class AntibioticResponseFixtureEvaluationTests
{
    private static readonly DateOnly QuarterStart = AntibioticResponseFixtureCharts.QuarterStart;
    private static readonly DateOnly MatureCutoff = AntibioticResponseFixtureCharts.MatureCutoff;

    [Fact]
    public void ReconciledGoldenCohortProducesDistinctPatientCounts()
    {
        var candidate = AntibioticResponseFixtureEvaluation.Evaluate(
            QuarterStart, MatureCutoff, inventoryComplete: true,
            AntibioticResponseFixtureCharts.BuildCohort(resolved: 76, persistent: 14));

        var ready = Assert.IsType<AntibioticResponseCandidate.ReadyForReleaseChecks>(candidate);
        Assert.Equal(new AntibioticResponseCounts(76, 14, 10), ready.Counts);
    }

    [Fact]
    public void ReconciledCohortWithSmallRecoverableCellReturnsStatusOnly()
    {
        var candidate = AntibioticResponseFixtureEvaluation.Evaluate(
            QuarterStart, MatureCutoff, inventoryComplete: true,
            AntibioticResponseFixtureCharts.BuildCohort(resolved: 76, persistent: 15));

        Assert.IsType<AntibioticResponseCandidate.Withheld>(candidate);
    }

    [Fact]
    public void IncompleteInventoryOrObservationWindowReturnsStatusOnly()
    {
        var patients = AntibioticResponseFixtureCharts.BuildCohort(resolved: 76, persistent: 14);

        Assert.IsType<AntibioticResponseCandidate.Incomplete>(
            AntibioticResponseFixtureEvaluation.Evaluate(QuarterStart, MatureCutoff, inventoryComplete: false, patients));
        Assert.IsType<AntibioticResponseCandidate.Incomplete>(
            AntibioticResponseFixtureEvaluation.Evaluate(QuarterStart, MatureCutoff.AddDays(-1), inventoryComplete: true, patients));
    }

    [Fact]
    public void UnresolvedClassificationBlocksTheWholeCandidate()
    {
        var patients = AntibioticResponseFixtureCharts.BuildCohort(resolved: 76, persistent: 14);
        Guid patient = patients.Keys.First();
        AntibioticEpisode episode = patients[patient].Single();
        patients[patient] = [episode with { Eligibility = AntibioticEligibility.Uncertain }];

        Assert.IsType<AntibioticResponseCandidate.Incomplete>(
            AntibioticResponseFixtureEvaluation.Evaluate(QuarterStart, MatureCutoff, inventoryComplete: true, patients));
    }
}
