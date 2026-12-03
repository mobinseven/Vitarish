# Capture Sea source changes in a transactional outbox

Date: 2026-12-03
Status: Proposed
Scope: Sea module persistence and its derived read models
Owner: Sea module
Supersedes:
Superseded by:
Related: Sea ADR-0001, global ADR-0010, #1135 (implementation), #1134, #1133 (item 3), #1128, PR #1131

## Context

Sea owns projects, procedures, events, and attachments. Two derived copies of that data exist or are planned:

1. **Sea search indexes** (`sea.projects`, `sea.procedures`, `sea.events`, `sea.attachments`). Today a recurring Hangfire job rebuilds each index by upserting every *non-deleted* row (`SeaIndexingProcessor` → `ISearchService.RebuildIndexAsync`). Nothing ever removes a document. A soft-deleted event, or an attachment whose text was replaced, stays searchable in Elasticsearch indefinitely, and new data waits for the next full rebuild. Root `AGENTS.md` rule 2 requires every derived index to have an explicit synchronization path. Sea search has none for deletions.
2. **Practice research evidence** (#1128). This is not active and has no approved design (#1133 item 4).

PR #1131 added a tenant journal table, written in `SeaDbContext.SaveChanges`, as the only way to detect changes. The capture point was right. The read contract was not:
- Every source read required the *whole tenant's* journal count and highest sequence to equal a captured watermark, so any write anywhere in a practice invalidated every in-flight read.
- Each read counted a table with no retention.
- The journal existed only for the research feature, which this repository is not activating (#1133).

The present need is the search synchronization path. The research consumer is a foreseeable second consumer, so the decision must not block it.

## Decision

1. **One capture point.** `SeaDbContext` writes a `SourceChange` outbox row in the *same* `SaveChanges` transaction for every added, modified, or deleted tracked `Project`, `Procedure`, `Event`, and `Attachment`. A soft delete (`DeletedAt` set) is recorded as a removal. A row carries:
   - the tenant;
   - the source kind and id;
   - the owning project id;
   - whether the source was removed;
   - the creation instant (UTC, per ADR-0002);
   - processing state.

   It never carries source text. Capture lives in the existing save pipeline (the same place as the attachment-integrity interceptor), not in callers, so no write path can forget it.
2. **Delivery uses the repository's existing outbox pattern.** It is the leased, per-tenant work queue that `ContentPublicationOutboxProcessor` uses:
   - batches are claimed with `FOR UPDATE SKIP LOCKED`;
   - each record has bounded attempts, a lease, and a completion instant;
   - work is idempotent.

   No sequence, cursor, or watermark is introduced for the search consumer.
3. **The first consumer is Sea search maintenance.**
   - For each record it re-reads the source through the normal tenant query filters.
   - If the source is present, it upserts that one document.
   - If it is absent or removed, it deletes that document (and, for a project, the documents of its children) from the owning index.

   Re-reading the current state instead of applying the recorded change makes processing order-insensitive and idempotent: a late or repeated record converges to the current source state.
4. **Full rebuild becomes reconciliation.** The recurring rebuild remains the repair path. It must also remove documents whose source no longer qualifies; an upsert-only rebuild is not a repair.
5. **Retention.** Completed records are deleted after a retention window, and failed records after their final attempt plus the same window. Exhausted records surface as an operational signal; they are never silently dropped.
6. **Extension rule for a second consumer.** If research (or another consumer) is approved, it gets its own delivery state over the same capture point. That is either its own per-record outbox rows or a sequenced feed with a commit-safe read horizon. Commit-safe means reading only below the oldest in-progress writer: a PostgreSQL `xid8` per row compared with `pg_snapshot_xmin`, never a tenant-wide count. Freshness is checked *per source* (the row's own revision), never per tenant. Choosing between the two is that consumer's decision record, not this one.

## Consequences

- Deleted and replaced Sea content stops being searchable shortly after the change instead of never. This closes a pre-existing data-protection gap.
- Each Sea save writes one more row per changed tracked entity. Bulk operations through `ExecuteUpdate`/`ExecuteDelete` or raw SQL bypass the change tracker. Sea has none today except view initialization; adding one requires writing outbox rows in the same transaction.
- Search needs a delete-by-document-identity operation; `SearchDeleteOptions` currently filters only by tenant, type, corpus, and metadata. It is added to the Search boundary and restricted to registered indexes like every other named-index operation.
- A Sea EF migration adds the outbox table (additive; no backfill needed). Existing stale Elasticsearch documents are removed by the first reconciling rebuild after deployment. Rollback is safe: an older binary ignores the table, and rows written meanwhile are drained on redeploy.
- Mixed-version rollout: while an old binary still writes Sea rows, its changes produce no outbox rows. The reconciling rebuild covers that window.
- This does **not** fix the separate gap that generic Search serves Sea documents with tenant-only filtering, bypassing Sea ADR-0001 event-level Read authorization. That is tracked in #1134.

## Alternatives Considered

### Transactional outbox with the Contents leased-queue pattern (chosen)

It uses an existing, already-operated pattern. It is order-insensitive by re-reading the current state, it has bounded retries at the initiating boundary, and it needs no new infrastructure.

### The tenant journal from PR #1131

Rejected. A tenant-wide count and maximum-sequence check makes every read fail under concurrent writes, costs a full count per read, has no retention, and was built only for an inactive consumer.

### Delete documents synchronously inside Sea commands

Rejected. It couples Sea writes to Elasticsearch availability, leaves no retry path, and splits one change across two systems with no atomicity.

### Logical replication or CDC (Debezium, `pgoutput`)

Rejected for now. It adds a new infrastructure dependency and operational surface for one consumer. It can replace the capture point later without changing consumers that re-read the current state.

### Do nothing

Deleted clinical text stays searchable, and research has no lossless change source.

## Validation / Enforcement

- Persistence tests on the production provider (PostgreSQL):
  - one outbox row per changed tracked entity, written atomically with it;
  - a failed save writes neither;
  - a soft delete is recorded as a removal;
  - two tenants never see each other's rows.
- Consumer tests:
  - duplicate and reordered records converge to the current state;
  - deletion of an event, an attachment, and a project removes the right documents;
  - Elasticsearch failure retries within the attempt limit, then surfaces;
  - leases recover after an interrupted worker.
- A reconciling rebuild test proves that stale documents are removed.
- Code review rule: a new Sea bulk-write path must write outbox rows in the same transaction or be rejected.
- Migrations are generated with the canonical `dotnet ef migrations add` command (see `docs/codebase-map.md`), never hand-written.

## Notes

- The useful parts of PR #1131's capture code (change detection in the save pipeline, soft-delete detection, detaching rows when a save fails) can be reused. Its read contract and watermark types must not be.
- Follow-up: the Search delete-by-identity operation and the Sea consumer are implemented in the change that adds the migration.
