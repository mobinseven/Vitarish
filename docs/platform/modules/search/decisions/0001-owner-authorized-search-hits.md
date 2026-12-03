# Owner-authorized search hits

Date: 2026-12-03
Status: Proposed
Scope: Search module read boundary and every registered search index
Owner: Search module
Supersedes:
Superseded by:
Related: #1134, Sea ADR-0001, Sea ADR-0002, `src/Modules/AGENTS.md` (Derived read models)

## Context

Search indexes copies of data owned by other modules. The only access filter on a query was the caller's tenant. That is enough for data every tenant member may read, but Sea events and attachments carry object-level Read authorization (Sea ADR-0001): per-user and per-event roles, with attachments inheriting from their event.

Two generic read paths served Sea documents with tenant filtering alone (#1134):
- `POST /api/modules/search` returned full bodies;
- the Clinic operations assistant's `search` tool returned titles and identifiers.

Search cannot evaluate Sea roles itself, and must not copy them into the index, because role changes would then require reindexing.

## Decision

1. Every `ISearchIndexProvider` declares `ReadAccess`:
   - `TenantMembers`: every tenant member may read every document; tenant filtering suffices.
   - `OwnerAuthorized`: the default, so an undeclared index fails closed.
2. The owner of an `OwnerAuthorized` index registers one `ISearchHitAuthorizer` that claims the index. After the engine returns a page, `SearchService` passes that index's hits to the authorizer and keeps only the identifiers it returns, in the original ranking order.
   - No authorizer, or more than one, means no hits from that index.
   - Hits from an index that is not registered are dropped.
3. When any queried index is owner-authorized, `Skip` and `Limit` count readable hits. `SearchService` reads the ranked hits in batches from the start and authorizes them until one hit beyond the page is readable, the matches run out, or `MaximumAuthorizedScan` ranked hits have been read. That limit equals `SearchOptions.MaxLimit` (100), because every hit can cost the owner several store reads, and it keeps one request's authorization cost no higher than that of the largest page. `TotalCount` counts the readable matches found, and `SearchResult.HasMore` says whether another page exists. The engine total is never returned, because it would disclose how many unreadable documents matched.
4. An authorizer decides for the subject bound to the trusted request context, and denies when none is bound (for example, a background job).

Classification at introduction:

| Index | Read access | Reason |
|---|---|---|
| `contents.items` | TenantMembers | Only published items are indexed |
| `commerce.products` | TenantMembers | Only published products are indexed |
| `knowledge-chunks` | TenantMembers | Active corpora are tenant-level; any member may ask them |
| `sea.projects`, `sea.procedures`, `sea.events`, `sea.attachments` | OwnerAuthorized | Sea ADR-0001 object-level Read, via `ISeaResourceAccess` |

## Consequences

- Generic search never returns a Sea document that the caller could not open through Sea's own endpoints.
- Owner-authorized searches reach only the top 100 ranked matches, and filling a page can take several engine requests and authorization batches. Owners that need exhaustive listing use their own use cases.
- Each search over Sea indexes costs one Read decision per hit. Event decisions are batch-primed, and Limit is at most 100.
- An assistant run with no authenticated user bound sees no Sea hits.
- Adding an index means declaring its read access. Forgetting to declare it hides its hits instead of leaking them.

## Alternatives Considered

### Owner authorizer port with a fail-closed declaration (chosen)

Authorization stays with the data owner, and Search knows nothing about Sea roles.

### Index access principals (role and user ids) into each document

Rejected. It duplicates Sea's authorization state in Elasticsearch, and every role change would require reindexing affected documents.

### Remove Sea indexes from generic search

Rejected by the owner in favor of keeping Sea search working with correct authorization.

### Do nothing

Practice staff could read clinical event and attachment text for events they have no role on.

## Validation / Enforcement

- Search tests: no authorizer, several authorizers, partial allowance with ranking preserved, total not disclosed, tenant-wide pass-through, and an undeclared provider defaulting to owner-authorized.
- Sea tests: each Sea index uses its own resource Read decision, event roles are primed in one batch, non-Sea identifiers are withheld, and the authorizer claims exactly the Sea indexes.
- The `src/Modules/AGENTS.md` Derived read models rule applies to every new index.
