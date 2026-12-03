# Synthetic research proof

The E2E host owns the example definitions and their seeded practice. The Clinic
application consumes the same reviewed-definition, approval, evidence, and
publication contracts for every report.

| Definition | Version | Reporting period | Seeded measures |
| --- | --- | --- | --- |
| Antibiotic response | 1 | January through March 2026 | 76 documented resolutions, 14 documented persistence outcomes, and 10 missing outcomes. The report shows 84.4% among documented outcomes and sensitivity bounds of 76% and 86%. |
| Follow-up appointment attendance | 1 | January through March 2026 | 66 attended and 34 missed. The report shows 66% attendance. |
| Attendance with a stricter disclosure threshold | 1 | January through March 2026 | The same attendance partition fails the fixture minimum of 40. The tool returns the withheld status without a citation or measures. |

[E2eResearchReports.cs](E2eResearchReports.cs) owns the exact cutoff, definition
IDs, and fixture decisions. The cohort covers all 100 seeded charts. The first
report waits through day seven, including follow-up in April for treatment on
March 31. Its conflicting chart enters the review queue and is resolved through
the ordinary adjudication path. The publication worker requires a reconciled
inventory, complete coverage, current approvals, and a passing disclosure
check. A changed source watermark prevents an older release or evidence result
from being served.

The E2E host owns the synthetic tenant, private approval JSON, seeded file
storage, case records, and publication ledger. Its in-memory state ends when
the host stops. The proof runner owns the disposable Elasticsearch instance.
Discard that instance and its data when the proof ends. Retain the requested
synthetic proof screenshot and test report only. The production retention and
real-data activation decisions are outside the synthetic proof.

Set VITARISH_E2E_RESEARCH_SEARCH_ORIGIN to the disposable loopback Elasticsearch
origin. For a node that requires authentication, configure
Vitarish__Search__Username and Vitarish__Search__Password for the E2E host
and trust the disposable node CA in both Node and .NET. Run the single
scenario from the Web workspace at finalization.

    npm run test:e2e:two-host -- research-reports.spec.ts --retries=0

The scenario checks both citations, a withheld response from the signed
callback, and denial for the other practice. Preserve and inspect the
authenticated proof screenshot from that same run.
