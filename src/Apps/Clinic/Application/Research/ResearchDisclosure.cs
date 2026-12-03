namespace Vitarish.Clinic.Application.Research;

/// <summary>
/// Evaluates measures over a reviewed partition of disjoint outcome cells. The publication owner
/// supplies prior comparable releases, including superseded releases and overlapping report periods.
/// </summary>
public static class ResearchDisclosure
{
    public static IReadOnlyList<ResearchComputedMeasure>? Evaluate(
        ReviewedResearchDefinition definition,
        IReadOnlyCollection<ResearchContribution> contributions,
        IReadOnlyCollection<IReadOnlyCollection<ResearchContribution>> comparableReleases)
    {
        if (!IsValid(definition) ||
            !TryPartition(definition, contributions, out var cells) ||
            cells.Values.Any(cell => cell.Count < definition.MinimumCellSize))
        {
            return null;
        }

        if (!PreservesMinimumAcrossReleases(definition, contributions, comparableReleases))
        {
            return null;
        }

        var measures = new List<ResearchComputedMeasure>(definition.Measures.Count);
        foreach (var measure in definition.Measures)
        {
            int denominator = measure.DenominatorCells.Sum(key => cells[key].Count);
            int numerator = measure.NumeratorCells.Sum(key => cells[key].Count);
            decimal percentage = Math.Round(100m * numerator / denominator, measure.DecimalPlaces);
            measures.Add(new ResearchComputedMeasure(measure.Key, percentage));
        }

        return measures.AsReadOnly();
    }

    private static bool IsValid(ReviewedResearchDefinition definition) =>
        definition.Identity.DefinitionId != Guid.Empty &&
        definition.Identity.Version > 0 &&
        definition.MinimumCellSize >= 2 &&
        definition.EvidenceMaturity >= TimeSpan.Zero &&
        definition.OutcomeCells.Count > 0 &&
        definition.OutcomeCells.All(key => !string.IsNullOrWhiteSpace(key)) &&
        definition.Measures.Count > 0 &&
        definition.Measures.Select(measure => measure.Key).Distinct(StringComparer.Ordinal).Count() ==
            definition.Measures.Count &&
        definition.Measures.All(measure =>
            !string.IsNullOrWhiteSpace(measure.Key) &&
            measure.DecimalPlaces is >= 0 and <= 6 &&
            measure.NumeratorCells.Count > 0 &&
            measure.NumeratorCells.All(key => measure.DenominatorCells.Contains(key, StringComparer.Ordinal)) &&
            measure.DenominatorCells.All(key => definition.OutcomeCells.Contains(key, StringComparer.Ordinal)));

    private static bool TryPartition(
        ReviewedResearchDefinition definition,
        IEnumerable<ResearchContribution> contributions,
        out Dictionary<string, HashSet<Guid>> cells)
    {
        cells = definition.OutcomeCells.ToDictionary(
            key => key, _ => new HashSet<Guid>(), StringComparer.Ordinal);

        var seen = new HashSet<Guid>();
        foreach (var contribution in contributions)
        {
            if (contribution.UnitId == Guid.Empty ||
                !seen.Add(contribution.UnitId) ||
                !cells.TryGetValue(contribution.OutcomeCell, out var cell))
            {
                return false;
            }

            cell.Add(contribution.UnitId);
        }

        return true;
    }

    private static bool PreservesMinimumAcrossReleases(
        ReviewedResearchDefinition definition,
        IReadOnlyCollection<ResearchContribution> current,
        IReadOnlyCollection<IReadOnlyCollection<ResearchContribution>> previous)
    {
        var releases = previous.Prepend(current).Select(release =>
            release.ToLookup(contribution => contribution.UnitId, contribution => contribution.OutcomeCell))
            .ToArray();
        var universe = releases.SelectMany(release => release.Select(unit => unit.Key)).Distinct().ToArray();
        if (releases.Any(release => release.Any(unit => unit.Count() != 1 ||
            unit.Key == Guid.Empty || !definition.OutcomeCells.Contains(unit.Single(), StringComparer.Ordinal))))
        {
            return false;
        }

        // Compare the entire release history, including absence from a cohort.
        IEnumerable<IEnumerable<Guid>> groups = [universe];
        foreach (var release in releases)
        {
            var partitions = groups.SelectMany(group => group.GroupBy(
                unit => release[unit].SingleOrDefault(), StringComparer.Ordinal)).ToArray();
            if (partitions.Any(group => group.Count() < definition.MinimumCellSize))
            {
                return false;
            }

            groups = partitions;
        }

        return true;
    }
}
