using Vitarish.Clinic.Application.Tests.Research.Fixtures;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class AntibioticResponseCountsTests
{
    [Fact]
    public void ReferenceCohortUsesDocumentedFollowUpForThePrimaryRate()
    {
        var counts = new AntibioticResponseCounts(resolved: 76, persistent: 14, missingFollowUp: 10);

        Assert.Equal(90, counts.DocumentedFollowUp);
        Assert.Equal(100, counts.Eligible);
        Assert.Equal(84.4m, counts.DocumentedResolutionPercent);
        Assert.Equal(76m, counts.LowerSensitivityPercent);
        Assert.Equal(86m, counts.UpperSensitivityPercent);
    }

    [Fact]
    public void MissingFollowUpAloneLeavesPrimaryRateUnavailable()
    {
        var counts = new AntibioticResponseCounts(resolved: 0, persistent: 0, missingFollowUp: 10);

        Assert.Null(counts.DocumentedResolutionPercent);
        Assert.Equal(0m, counts.LowerSensitivityPercent);
        Assert.Equal(100m, counts.UpperSensitivityPercent);
    }

    [Fact]
    public void EmptyCohortHasNoRates()
    {
        var counts = new AntibioticResponseCounts(resolved: 0, persistent: 0, missingFollowUp: 0);

        Assert.Null(counts.DocumentedResolutionPercent);
        Assert.Null(counts.LowerSensitivityPercent);
        Assert.Null(counts.UpperSensitivityPercent);
    }

    [Theory]
    [InlineData(76, 14, 10, true)]
    [InlineData(9, 81, 10, false)]
    [InlineData(81, 9, 10, false)]
    [InlineData(76, 15, 9, false)]
    [InlineData(100, 0, 0, false)]
    public void ReportMeasuresRequireEveryRecoverableCellToMeetTheThreshold(
        int resolved, int persistent, int missingFollowUp, bool expected)
    {
        var counts = new AntibioticResponseCounts(resolved, persistent, missingFollowUp);

        Assert.Equal(expected, AntibioticResponseDisclosure.CanDiscloseTogether(counts));
    }
}
