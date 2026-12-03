using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class ResearchDisclosureTests
{
    [Fact]
    public void CalculatesTwoDifferentDefinitionsThroughTheSamePolicy()
    {
        const string resolved = "resolved";
        const string persistent = "persistent";
        const string missing = "missing";
        const string attended = "attended";
        const string missed = "missed";

        var response = Define([resolved, persistent, missing],
            new("documented-rate", Cells(resolved), Cells(resolved, persistent), 1),
            new("lower-bound", Cells(resolved), Cells(resolved, persistent, missing), 0),
            new("upper-bound", Cells(resolved, missing), Cells(resolved, persistent, missing), 0));
        var attendance = Define([attended, missed],
            new ResearchMeasureDefinition("attendance-rate", Cells(attended), Cells(attended, missed), 0));

        Assert.Equal([84.4m, 76m, 86m], ResearchDisclosure.Evaluate(
            response, Contributions((resolved, 76), (persistent, 14), (missing, 10)), [])!
            .Select(measure => measure.Percentage));
        Assert.Equal(75m, Assert.Single(ResearchDisclosure.Evaluate(
            attendance, Contributions((attended, 30), (missed, 10)), [])!).Percentage);
    }

    [Fact]
    public void WithholdsTheBundleWhenASmallCellCanBeInferredFromOtherMeasures()
    {
        const string observed = "observed";
        const string missing = "missing";
        var definition = Define([observed, missing],
            new ResearchMeasureDefinition("coverage", Cells(observed), Cells(observed, missing), 1));

        Assert.Null(ResearchDisclosure.Evaluate(definition, Contributions((observed, 40), (missing, 9)), []));
        Assert.Null(ResearchDisclosure.Evaluate(definition, [], []));
    }

    [Fact]
    public void WithholdsWhenComparingWithAnEarlierReleaseWouldExposeASmallChange()
    {
        const string included = "included";
        const string excluded = "excluded";
        var definition = Define([included, excluded],
            new ResearchMeasureDefinition("inclusion", Cells(included), Cells(included, excluded), 0));
        var earlier = Contributions((included, 30), (excluded, 30));
        var changed = earlier.ToArray();
        changed[0] = changed[0] with { OutcomeCell = excluded };

        Assert.NotNull(ResearchDisclosure.Evaluate(definition, earlier, [earlier]));
        Assert.Null(ResearchDisclosure.Evaluate(definition, changed, [earlier]));
        Assert.Null(ResearchDisclosure.Evaluate(definition, [.. earlier, earlier[0]], []));
    }

    [Fact]
    public void ComparesTheFullHistoryWhenEachPairOfReleasesWouldPass()
    {
        const string included = "included";
        const string excluded = "excluded";
        var definition = Define([included, excluded],
            new ResearchMeasureDefinition("inclusion", Cells(included), Cells(included, excluded), 0));
        var units = Enumerable.Range(0, 40).Select(_ => Guid.NewGuid()).ToArray();
        ResearchContribution[] Release(int bit) => units.Select((unit, index) =>
            new ResearchContribution(unit, ((index / 5) & bit) == 0 ? included : excluded)).ToArray();

        var current = Release(1);
        var first = Release(2).Select(row => row with
        {
            OutcomeCell = row.OutcomeCell == included ? "attended" : "missed"
        }).ToArray();
        var second = Release(4);

        Assert.NotNull(ResearchDisclosure.Evaluate(definition, current, [first]));
        Assert.NotNull(ResearchDisclosure.Evaluate(definition, current, [second]));
        Assert.Null(ResearchDisclosure.Evaluate(definition, current, [first, second]));
    }

    private static ReviewedResearchDefinition Define(
        string[] outcomeCells,
        params ResearchMeasureDefinition[] measures) =>
        new(new(Guid.NewGuid(), 1), Cells(outcomeCells), measures, 10, TimeSpan.Zero);

    private static HashSet<string> Cells(params string[] keys) => new(keys, StringComparer.Ordinal);

    private static ResearchContribution[] Contributions(params (string Cell, int Count)[] groups) =>
        groups.SelectMany(group => Enumerable.Range(0, group.Count)
            .Select(_ => new ResearchContribution(Guid.NewGuid(), group.Cell))).ToArray();
}
