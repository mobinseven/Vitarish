# Practice research report definitions and disclosure model

Date: 2026-12-03
Status: Proposed — sections marked **Owner decision** need product, clinical, or privacy sign-off before acceptance
Scope: Clinic practice research reports (#1128, restructured by #1133)
Owner: Clinic app
Supersedes:
Superseded by:
Related: #1128, #1133, PR #1131 (shelved), Sea ADR-0002, global ADR-0010, ADR-0012, ADR-0023

## Context

#1128 asked for practice-level research reports, such as "the share of adults with uncomplicated cystitis on nitrofurantoin whose symptoms had resolved by day 7", computed from chart notes, clinical events, and text attachments. It required that a new report definition need no code or schema change. It also asked for a primary, complementary, and cross-release suppression model with a minimum cell size of 10.

PR #1131 implemented a generic pipeline but did not meet that requirement:
- Each definition is a C# `IResearchCaseDefinition.Assess` implementation.
- The only implementations live in the E2E host and work by exact-line string matching.
- Production ships no definition and no decision provider, so the feature can never activate.
- Every report run re-reads and re-parses every source against a practice-wide watermark.
- Its cross-release check withholds any release after a change of fewer than ten patients.

The unresolved questions sit upstream of all the code: how a rule is expressed, what accuracy is acceptable, which disclosure threats exist, and who owns a definition. This record settles them before rebuilding.

Repository evidence that #1128 did not use:
- **The Medical module already holds structured prescriptions.** `PrescriptionRecord` carries `PatientId`, `TenantId`, and submission time. `PrescriptionItem` carries a coded `ReferenceCode`, `DurationDays`, and dosage. Medical also models coded terminologies (`CodeSystem`, `MedicalCode`), whose categories include Diagnosis.
- **Clinic patients carry a date of birth** (`PatientWriteDto.DateOfBirth`).

## Decision

### 1. Prefer structured data, and use text only where no structured source exists

A definition selects its cohort and exposure from structured, coded data wherever it exists:
- age from the patient record;
- exposure from Medical prescriptions by drug code and date;
- diagnosis from coded diagnoses where recorded.

Free-text evidence (chart notes, event descriptions, text attachments) is used only for facts that have no structured home. In the reference example, that is the day-7 outcome. Every text-derived fact is flagged as such in the result's coverage statement.

**Consequence for the example:** "received nitrofurantoin" becomes "was *prescribed* nitrofurantoin" (a coded prescription). That changes what is measured. **Owner decision:** whether prescription-based exposure is acceptable for the first report.

### 2. Definitions are reviewed code, and storage is definition-agnostic

A report definition is a versioned C# type in a Clinic-owned research definitions project:
- It implements one Application-owned contract that declares its identity, version, outcome cells, measures, period rules, and maturity window.
- It evaluates eligibility and outcome over typed evidence.

Shared storage, the review queue, publication, and the assistant tools are keyed by definition id and version and know nothing about any one definition. So a new definition needs **no schema change, but does need a code change**, reviewed like any other clinical logic.

Why this deliberately drops #1128's "no code change" goal:
- A declarative rules language (term lists, negation and hypothetical handling, episode linking, time windows, in two languages) would be a new cross-cutting framework. Root `AGENTS.md` restricts that choice and requires a current need.
- One definition is not that need.
- Code review, tests, and version control already give clinical rules an audit trail that a configuration store would have to rebuild.

**Revision trigger:** reopen this section when a non-developer must author definitions, or when there are three or more active definitions whose logic is mostly shared vocabulary.

### 3. Text classification is local, deterministic, and gated by a measured bar

Free text is classified locally (#1128 forbids external processors for raw notes) with versioned, bilingual term lists plus explicit negation, hypothetical, historical, and other-person handling. Any case the rules cannot decide goes to the restricted review queue.

Before a definition can be activated, it must meet these bars on a held-out labeled set whose expected labels were frozen before the run:

| Metric | Bar (proposed) |
|---|---|
| Precision of outcome classification | ≥ 0.95 |
| Recall of outcome classification | ≥ 0.90 |
| Share of cases routed to review | ≤ 0.20 |
| Per-language results | reported separately and each must meet the bar |

**Owner decision:** the bar values. If local rules cannot meet them on real labeled data, the definition is not activated, and that finding is reported instead of being discovered after the build.

### 4. Definition semantics that shape storage are fixed per definition version

Each definition version states the following explicitly, and they become part of the stored assessment key:
- **day zero** (prescription date for the example);
- **window inclusivity** (day 7 inclusive);
- **episode tie-break** (the earliest qualifying episode per patient per reporting period);
- **period assignment** (an episode belongs to the period containing day zero; follow-up may fall after the period end);
- **unit of analysis** (patient).

### 5. Disclosure threat model

**Readers.** Authenticated staff of one practice who hold the research-read permission. Most of them can already open individual charts in that practice. A report never leaves the practice. There is no cross-practice or public release.

**Threats this model addresses:**
- **T1 — identifying an individual a reader may not open.** A reader without record access to a patient learns that patient's outcome from a small cell.
- **T2 — inference through the assistant.** A model answer reveals a suppressed figure, or invents one.
- **T3 — differencing across releases.** Comparing two releases of the *same* definition and period isolates a few patients.

**Out of scope:** an adversary with chart access to the same patients, who can read the outcome directly. Suppression adds nothing against them.

**Controls:**

| Threat | Control |
|---|---|
| T1 | Primary suppression: withhold the report if any published cell (including derived bounds) is below the minimum cell size. Complementary suppression is unnecessary because the whole report is withheld rather than partly blanked. |
| T2 | Figures are rendered only from the typed tool result as a structured card. The model may introduce or explain the card but never writes figures. A withheld result carries no numbers anywhere: not in errors, history, links, or accessible text. |
| T3 | A new revision of the same definition, version, and period is published only if every cell's change since the last published revision is zero or at least the minimum cell size. Overlapping *different* periods are not compared, because nested-period differencing is out of scope for practice-internal readers. |

**Minimum cell size: 10 (proposed).** At single-practice scale this will withhold many reports, and that is acceptable: a withheld report is a correct outcome, not a failure. **Owner decision:** the threshold, and whether T3 is required for practice-internal readers at all.

This replaces #1128's cross-release partition check over every past release. That check withheld any release after cohort churn of fewer than ten patients, guarding against a threat the readers do not pose.

### 6. Approvals are a dedicated, tenant-keyed record

Ruleset approvals, case adjudications, and publication confirmations are rows in a Clinic-owned approvals table. A row carries tenant, operation, subject, revision, status, actor or source, correlation reference, and expiry, with optimistic concurrency.

They are *not* a JSON document on the Parties tenant row:
- approvals have their own lifecycle and are queried for revalidation;
- they would otherwise contend on the tenant aggregate;
- they belong to Clinic, not Parties.

Approval checks happen per definition version and per publication, never per source per run.

### 7. Extraction dependencies

- **PDF text:** PdfPig (Apache-2.0). Text layer only, with page locators and an explicit per-file byte ceiling enforced before any bytes are read.
- **DOCX body text:** `System.IO.Compression.ZipArchive` plus `XmlReader` from the base library, with no new package.
- **No OCR.**
- Every new package goes through `dotnet run --project tools/architecture -- dependency-vulnerability-baseline`.

### 8. First definition, owner, and activation

- **Owner decision:** name the clinical owner, the first definition intended for real use, and the privacy owner.
- Activation on real data requires a real approval provider, the measured bar in section 3, and the privacy owner's sign-off. None of these are faked in production.
- Fixture approvals exist only in the isolated E2E host composition (global ADR-0013).

## Consequences

- The amount of free-text NLP drops to the facts that have no structured source, which makes the accuracy bar reachable.
- Adding a definition is a reviewed code change, not configuration. That is slower for non-developers but auditable and testable.
- Fewer disclosure controls to build and to prove; the controls that remain map to a named threat.
- Many reports at small practices will be withheld. The UI must present "withheld" as a normal outcome.
- Prescription-based exposure measures prescribing, not ingestion. The coverage statement must say so.

## Alternatives Considered

### Structured-first, code-defined definitions with a measured bar (chosen)

The smallest design that can produce a trustworthy figure, and it reuses existing coded data.

### Declarative rules language (#1128 as written)

Deferred. It is a new framework without a current need (see the revision trigger in section 2).

### Generic pipeline from PR #1131

Rejected:
- definitions are code anyway, but live only in tests;
- re-parsing every source per run against a practice-wide watermark does not scale;
- the over-strict cross-release check withholds almost every later release.

### LLM extraction of outcomes

Rejected while #1128 forbids external processors for raw notes. A locally hosted model would need its own decision record covering validation, determinism, and versioning.

### Do nothing

No research reports. Shared hardening (Search index boundary; Sea ADR-0002) still proceeds, because it has present needs of its own.

## Validation / Enforcement

- Architecture review: the definitions project depends only on the Clinic research Application contract. Storage, publication, and tool code must not reference a concrete definition (repository search in review).
- Each definition ships with:
  - a labeled fixture covering boundary dates, negation, both languages, conflicting follow-up, and a zero denominator;
  - per-patient classification assertions, not only totals.
- The disclosure rules are tested at their owner, including a 9-of-100 cell and a revision that differs by fewer than ten patients.
- The assistant renders figures only from the typed result. A test asserts that a withheld result carries no numeric content in any serialized surface.

## Notes

The open owner decisions are:
1. prescription-based exposure;
2. the classification bar values;
3. the minimum cell size and whether T3 is needed;
4. the clinical owner, first definition, and privacy owner.

They are tracked in #1133. This record moves to Accepted once they are answered.
