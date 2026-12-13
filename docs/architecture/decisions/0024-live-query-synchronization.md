# ADR-0024: Synchronizing live queries in authenticated workspaces

Date: 2026-12-13
Status: Proposed
Owner: Architecture
Related: [ADR-0008](0008-standardize-app-experience-boundaries.md), [#1045](https://github.com/mobinseven/Vitarish/issues/1045), [#1155](https://github.com/mobinseven/Vitarish/issues/1155), [#1156](https://github.com/mobinseven/Vitarish/issues/1156)

## Context

A reservation affects several independent reads. The visit browser and dashboard use
a generated query, the agenda reads capacity, and reservation lists and details use
feature keys. A mutation that invalidates just its own list misses other views. A
voice confirmation may arrive without any form mutation in the current page.

## Decision

Keep authoritative reads in existing authorized HTTP queries. Bind each feature's
query keys to typed dependencies once. An app mounts synchronization for the
authenticated workspace. Pages consume hooks normally. The shared API client
observes enabled queries, shares subscriptions across consumers and releases them
when the last consumer leaves. One query may depend on several resources.

The domain that commits a write owns its effects. Persist change intent alongside
the write in its transaction. Retry dispatch independently of the initiating
command and wait for affected projections to become readable. A rollback must
leave no intent. Repeated, late and out-of-order invalidations must converge.
A local receipt can refresh immediately without waiting for remote delivery.
Never infer a completed transition from a proposal or a changed query result.

Export HTTP operation dependencies through OpenAPI and generate feature bindings
alongside Orval. Reuse generated key factories. Custom keys require one binding
at their feature owner. Reject missing classifications, unresolved identifiers
and generation drift in CI. The initial explicit schedule bindings are owned by
Clinic and must be replaced as their generated equivalents pass parity tests.

## Delivery and recovery

Use a notification-only SignalR connection per authenticated tab, with explicit
JSON contracts, an authenticated same-origin boundary and a Redis backplane for
multiple instances. Require native publish, proxy and multi-instance proof before
adoption. If these fail, evaluate a single server-sent event stream against the
same checks. Do not expose the legacy entity hub or send records over the wire.

Resolve scope from the server session. Authorize subscription and delivery
against current tenant, membership, resource visibility and assignment. Never
widen a personal read to a tenant feed. In particular, the existing dashboard
scopes ordinary users to their reserving identity. Permission to enter the
workspace alone cannot authorize a staff queue. Stop delivery on revocation,
dispose on context changes and isolate protected caches.

Subscribe before reconciling, reconcile again after reconnect and retain a
bounded trailing refresh for changes racing a read. Mark inactive matches stale.
Run one jittered recovery schedule per active resource every 25–30 seconds in the
foreground, suspend offline or hidden, and reconcile on return. Recovery alone
cannot meet the connected latency objective. Do not retry commands on reconnect.

Attention events have separate recipient checks and stable identities. They
can reach eligible users without an open destination page. Generic invalidation
is silent. Never put clinical content or credentials in hints or diagnostics.

## Evidence required for acceptance

Demonstrate independent staff sessions, denied and revoked subscriptions,
rollback and dispatcher restart, two backend instances, and a new consumer
using only an existing hook. Measure commit to render including projection delay
under a recorded workload. Targets are p95 at most one second and p99 at most
two seconds. Keep the existing HTTP path available during rollout and rollback.
