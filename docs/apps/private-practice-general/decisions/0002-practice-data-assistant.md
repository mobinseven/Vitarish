# Practice data in the operations assistant

Date: 2026-12-03
Status: Accepted
Scope: Clinic operations assistant: questions across all of a practice's patients (#1128, restructured by #1133)
Owner: Clinic app
Supersedes:
Superseded by:
Related: #1128, #1133, PR #1131 (shelved), Search module ADR-0001, Sea ADR-0002, global ADR-0022

## Context

#1128 asked for practice-level clinical research reports computed from chart notes, with a disclosure model that
included suppression cells and review queues. PR #1131 built a generic pipeline for it, which has been shelved
(see #1133).

The owner set the direction for the first release:

- We build the **infrastructure** that lets clinicians mine their own practice data through the assistant. We do
  not set clinical or research policy. Exposure definitions, outcome definitions, accuracy bars and minimum group
  sizes belong to the clinics.
- When such a value changes how a module retrieves or shows data, it becomes an advanced practice-admin setting
  with a safe default. Until then it is left out.
- The first release is experimental and stays small. It contains:
  - structured data plus note search;
  - **practice owner only**;
  - **on for every practice**;
  - **text notes as the main source**.

Repository evidence:
- **Medical holds structured, coded prescriptions** (`PrescriptionRecord`, `PrescriptionItem.ReferenceCode`) with a
  full status lifecycle.
- **Typed step notes are Sea attachments** (`AttachmentKind.Text`, `text/plain`, stored inline). They are already
  indexed in `sea.attachments`.
  - Uploaded files accept only image, video, PDF and Office formats (`FileTransferPolicy.UploadFormats`). So no
    file-content extraction is needed for text notes.
- **Search now serves a Sea hit only after Sea's own Read check** (Search ADR-0001, #1134).
- **The operations assistant is already limited** to `TenantOwner` and `PlatformAdmin`
  (`AssistantOperationsScope`).

## Decision

### 1. A `PracticeData` capability in the operations assistant

Three read tools are added, available where the operations assistant is (practice subject, owner or platform
admin role). The patient assistant does not get them.

| Tool | Answers from | Returns |
|---|---|---|
| `practice_prescription_usage` | Medical `GetPracticePrescribedItemUsageQuery` | Per item over a practice-local period: issued prescriptions, distinct patients, first and last issue dates. Can be narrowed by category or search. |
| `practice_prescribed_patients` | Medical `GetPracticePrescribedItemPatientsQuery` | The patients issued one item, as run-scoped patient candidates (the `search_patients` shape and presentation), so the other operations tools can follow up. |
| `practice_search_notes` | Search over `sea.attachments` and `sea.events` | Bounded excerpts of the step notes and step descriptions the user may open, each with its step and patient. |

No patient ID reaches the model. Patients are named through the existing candidate tokens.

### 2. Data rules stay with their owners

- **Issued prescriptions are defined by Medical**, in `PrescriptionRecord.IsIssued`. A prescription counts once it
  stands:
  - accepted by the provider, issued on paper, or reconciled by hand;
  - including while an edit or cancellation is pending, and while that change is resubmitted (`Submitting` after an
    accepted submission).

  Drafts, pending (`Submitted`), rejected, cancelled and unresolved submissions do not count.
  - This is a data-lifecycle fact, not a clinical judgment.
  - Figures are "prescribed", never "taken"; the assistant instructions say so.
- **Items are keyed** by reference code, or by the trimmed name of an uncoded item. The patients tool accepts the
  key the usage tool returns, unchanged. Code search ignores case.
- **The patients tool reports `patientCount`** from Medical. Patients who are no longer current patients of the
  practice cannot be listed, and the result reports how many of them were on the page (`notListedCount`).
- **A prescription is dated** by its submission time, or by its creation time when no submission time is recorded.
  Periods are practice-local days, converted with the practice time zone.
- **Note visibility belongs to Sea.** Search serves a hit only after Sea's Read check, and pages over the readable
  hits (Search ADR-0001). Step notes and step descriptions are interleaved by rank, because relevance scores of
  different indexes are not comparable.
  - The Sea index documents carry the event, procedure and project IDs; a Clinic patient's project ID is the
    patient ID.
  - Sea owns those index names and metadata keys (`SeaSearchIndexes`).

### 3. Bounded and explicit failure

- Each question reads at most `PracticePrescriptionQueryLimits.MaxItemsRead` prescription items and covers at most
  `MaxPeriodDays`. A broader question returns `tooBroad`; it is never answered from a partial count.
- Invalid input is refused before anything is read.
- Search or database failures are not swallowed. They fail the tool call through the assistant's normal error path.

### 4. Presentation

- `practice_prescribed_patients` reuses the patient-candidate presentation.
- Usage counts and note excerpts are exempt from presentation (`ClinicAssistantPresentations.Exempt`):
  - counts are stated with their period;
  - clinical free text is never projected onto a presented surface.

### 5. Not in this release

Text inside uploaded PDF and DOCX attachments is the next step, planned for right after this release is deployed
(#1138). Until then only typed step notes and step descriptions are searched.

The following are left out until a clinic needs them:
- saved report definitions;
- free-text outcome classification;
- accuracy bars;
- small-group suppression;
- review queues;
- per-practice settings.

When one of them changes how data is retrieved or shown, it becomes an advanced practice-admin setting owned by
the module that applies it, with a safe default. No setting is added before then, because there is no value to
configure.

## Consequences

- **Owners can ask:**
  - how often something was prescribed;
  - who received it;
  - what notes say, across the whole practice.
- **They cannot get computed rates, cohorts or outcome statistics.** The assistant is instructed not to derive
  them.
- **Freshness.** Note search reflects the last Sea index rebuild. Deleted notes are still dropped from results,
  because Sea's Read check no longer finds them. Making index updates incremental is #1135 (Sea ADR-0002).
- **Load.** Every question re-reads the period's prescription items. That is acceptable at the size of one
  practice, and the read bound caps it.

## Alternatives Considered

### Report pipeline with definitions, classification and suppression (#1128, PR #1131)

Deferred. It encodes clinical policy that the owner does not set, and it has no current consumer.

### Give the generic `search` tool note excerpts

Rejected. That tool is module-generic and also serves content and knowledge indexes. Practice note search needs Sea
metadata (step, patient) and Clinic patient candidates, which are Clinic-workflow concerns.

### Per-practice enablement setting

Not added. The owner chose "on for every practice", and access is already limited to owners.

## Validation / Enforcement

- `tests/Modules/Medical.Tests/.../PracticePrescriptionQueryHandlerTests.cs` covers:
  - the issued-status rule for every status;
  - period boundaries and submission dating;
  - clinic scoping;
  - search and category filters;
  - uncoded items, patient ordering and invalid input.
- `tests/Apps/Clinic.Tests/Infrastructure/PracticeDataToolsTests.cs` covers:
  - availability by subject and role;
  - practice-local period conversion and invalid-input refusal;
  - patient candidates with no IDs exposed;
  - note search limited to Sea indexes, with patient naming and excerpts.
- `tests/Modules/Sea.Tests/SearchProviders/SeaAttachmentsSearchProviderTests.cs` covers the note document metadata.
- Search ADR-0001 tests prove that unreadable Sea hits are withheld.
- The presentation coverage tests require each new read tool to be presented or exempt.
