namespace Vitarish.Clinic.Application.Tests.Research.Fixtures;

/// <summary>Bilingual synthetic chart notes for the antibiotic response reference cohort.</summary>
internal static class AntibioticResponseFixtureCharts
{
    public static readonly DateOnly QuarterStart = new(2026, 1, 1);
    public static readonly DateOnly LastTreatment = new(2026, 3, 31);
    public static readonly DateOnly MatureCutoff = new(2026, 4, 7);
    private const int CohortSize = 100;

    private static readonly string EnglishTreatment = FormattableString.Invariant(
        $"Uncomplicated cystitis. Nitrofurantoin administered on {LastTreatment:yyyy-MM-dd}.");
    private static readonly string PersianTreatment = FormattableString.Invariant(
        $"سیستیت بدون عارضه. نیتروفورانتوئین در {LastTreatment:yyyy-MM-dd} مصرف شد.");
    private static readonly string EnglishResolution = FormattableString.Invariant(
        $"{MatureCutoff:yyyy-MM-dd}: symptoms resolved.");
    private static readonly string PersianResolution = FormattableString.Invariant(
        $"{MatureCutoff:yyyy-MM-dd}: علائم رفع شد.");
    private static readonly string EnglishPersistence = FormattableString.Invariant(
        $"{MatureCutoff:yyyy-MM-dd}: symptoms persisted.");
    private static readonly string PersianPersistence = FormattableString.Invariant(
        $"{MatureCutoff:yyyy-MM-dd}: علائم ادامه داشت.");

    private static readonly Dictionary<string, AntibioticFollowUpOutcome> Outcomes = new(StringComparer.Ordinal)
    {
        [EnglishResolution] = AntibioticFollowUpOutcome.Resolved,
        [PersianResolution] = AntibioticFollowUpOutcome.Resolved,
        [EnglishPersistence] = AntibioticFollowUpOutcome.Persistent,
        [PersianPersistence] = AntibioticFollowUpOutcome.Persistent
    };

    internal static Dictionary<Guid, IReadOnlyList<AntibioticEpisode>> BuildCohort(int resolved, int persistent)
    {
        var patients = new Dictionary<Guid, IReadOnlyList<AntibioticEpisode>>(CohortSize);
        for (int index = 0; index < CohortSize; index++)
        {
            var patient = new Guid(index + 1, 0x7361, 0x7263, new byte[8]);
            bool persian = index % 2 == 0;
            string treatment = persian ? PersianTreatment : EnglishTreatment;
            string? followUp = index < resolved ? (persian ? PersianResolution : EnglishResolution) :
                index < resolved + persistent ? (persian ? PersianPersistence : EnglishPersistence) : null;
            string note = followUp is null ? treatment : treatment + "\n" + followUp;
            patients.Add(patient, [InterpretFixtureNote(patient, note)]);
        }

        return patients;
    }

    private static AntibioticEpisode InterpretFixtureNote(Guid episode, string text)
    {
        string[] lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length is < 1 or > 2 || (lines[0] != EnglishTreatment && lines[0] != PersianTreatment))
        {
            return new(episode, null, AntibioticEligibility.Uncertain, []);
        }

        if (lines.Length == 1)
        {
            return new(episode, LastTreatment, AntibioticEligibility.Eligible, []);
        }

        AntibioticFollowUpOutcome outcome = Outcomes.GetValueOrDefault(lines[1], AntibioticFollowUpOutcome.Uncertain);
        return new(episode, LastTreatment, AntibioticEligibility.Eligible, [new(MatureCutoff, outcome)]);
    }
}
