using Vitarish.Clinic.Application.Tests.Research.Fixtures;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class AntibioticResponseCohortTests
{
    private static readonly DateOnly QuarterStart = AntibioticResponseFixtureCharts.QuarterStart;
    private static readonly DateOnly TreatmentDate = AntibioticResponseFixtureCharts.LastTreatment;

    [Theory]
    [InlineData(-1, AntibioticPatientOutcome.MissingFollowUp)]
    [InlineData(0, AntibioticPatientOutcome.Resolved)]
    [InlineData(7, AntibioticPatientOutcome.Resolved)]
    [InlineData(8, AntibioticPatientOutcome.MissingFollowUp)]
    public void FollowUpWindowIncludesTreatmentAndDaySevenAcrossTheQuarterBoundary(
        int day, AntibioticPatientOutcome expected)
    {
        var followUp = new AntibioticFollowUp(TreatmentDate.AddDays(day), AntibioticFollowUpOutcome.Resolved);
        var candidate = new AntibioticEpisode(Guid.NewGuid(), TreatmentDate, AntibioticEligibility.Eligible, [followUp]);

        Assert.Equal(expected, AntibioticResponseCohort.ClassifyPatient(QuarterStart, [candidate]));
    }

    [Fact]
    public void EarliestEligibleEpisodeOwnsThePatientOutcomeRegardlessOfInputOrder()
    {
        var earlierDate = TreatmentDate.AddDays(-10);
        var earlier = new AntibioticEpisode(Guid.NewGuid(), earlierDate, AntibioticEligibility.Eligible,
            [new(earlierDate.AddDays(2), AntibioticFollowUpOutcome.Persistent)]);
        var later = new AntibioticEpisode(Guid.NewGuid(), TreatmentDate, AntibioticEligibility.Eligible,
            [new(TreatmentDate.AddDays(1), AntibioticFollowUpOutcome.Resolved)]);

        Assert.Equal(AntibioticPatientOutcome.Persistent,
            AntibioticResponseCohort.ClassifyPatient(QuarterStart, [later, earlier]));
        Assert.Equal(AntibioticPatientOutcome.Persistent,
            AntibioticResponseCohort.ClassifyPatient(QuarterStart, [earlier, later]));
    }

    [Fact]
    public void UncertainEarlierTreatmentRequiresReview()
    {
        var earlier = new AntibioticEpisode(Guid.NewGuid(), TreatmentDate.AddDays(-2), AntibioticEligibility.Uncertain, []);
        var later = new AntibioticEpisode(Guid.NewGuid(), TreatmentDate, AntibioticEligibility.Eligible, []);

        Assert.Equal(AntibioticPatientOutcome.ReviewRequired,
            AntibioticResponseCohort.ClassifyPatient(QuarterStart, [later, earlier]));
    }

    [Fact]
    public void ConflictingOrUndatedFollowUpRequiresReview()
    {
        var resolved = new AntibioticFollowUp(TreatmentDate.AddDays(1), AntibioticFollowUpOutcome.Resolved);
        var persistent = new AntibioticFollowUp(TreatmentDate.AddDays(2), AntibioticFollowUpOutcome.Persistent);
        var candidate = new AntibioticEpisode(Guid.NewGuid(), TreatmentDate, AntibioticEligibility.Eligible,
            [resolved, persistent]);

        Assert.Equal(AntibioticPatientOutcome.ReviewRequired,
            AntibioticResponseCohort.ClassifyPatient(QuarterStart, [candidate]));
        Assert.Equal(AntibioticPatientOutcome.ReviewRequired,
            AntibioticResponseCohort.ClassifyPatient(QuarterStart,
                [candidate with { FollowUps = [resolved with { ObservedOn = null }] }]));
    }

    [Fact]
    public void RepeatedEpisodeIdentityRequiresReconciliationBeforeClassification()
    {
        var candidate = new AntibioticEpisode(Guid.NewGuid(), TreatmentDate, AntibioticEligibility.Eligible, []);

        Assert.Equal(AntibioticPatientOutcome.ReviewRequired,
            AntibioticResponseCohort.ClassifyPatient(QuarterStart,
                [candidate, candidate with { Eligibility = AntibioticEligibility.Excluded }]));
    }

    [Fact]
    public void EligibilityRequiresAdultAgeAtTreatmentAndConfirmedExposure()
    {
        var eighteenthBirthday = TreatmentDate.AddYears(-18);

        Assert.Equal(AntibioticEligibility.Eligible,
            AntibioticResponseCohort.DetermineEligibility(eighteenthBirthday, TreatmentDate, true, true));
        Assert.Equal(AntibioticEligibility.Excluded,
            AntibioticResponseCohort.DetermineEligibility(eighteenthBirthday.AddDays(1), TreatmentDate, true, true));
        Assert.Equal(AntibioticEligibility.Excluded,
            AntibioticResponseCohort.DetermineEligibility(eighteenthBirthday, TreatmentDate, true, false));
        Assert.Equal(AntibioticEligibility.Uncertain,
            AntibioticResponseCohort.DetermineEligibility(eighteenthBirthday, TreatmentDate, true, null));
    }
}
