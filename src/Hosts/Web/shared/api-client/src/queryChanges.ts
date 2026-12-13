import { scheduleQueryRecovery } from "./queryRecovery";
import { partialMatchKey, type Query, type QueryClient, type QueryKey } from "@tanstack/query-core";

export interface QueryDependency<Resource> {
  readonly prefix: QueryKey;
  readonly reads: readonly Resource[];
}

/** One binding per authenticated cache. The transport owns authorization and reconnects. */
export function bindQueryChanges<Resource>(
  client: QueryClient,
  dependencies: readonly QueryDependency<Resource>[],
) {
  function matches(query: Query, changed: ReadonlySet<Resource>) {
    return dependencies.some(({ prefix, reads }) =>
      reads.some(resource => changed.has(resource)) && partialMatchKey(query.queryKey, prefix));
  }

  async function refresh(resources: readonly Resource[]) {
    const changed = new Set(resources);
    const predicate = (query: Query) => matches(query, changed);
    // Invalidation alone can reuse an initial fetch that began before the commit.
    await client.cancelQueries({ predicate, fetchStatus: "fetching" });
    await client.invalidateQueries({ predicate });
  }

  function observe(subscribe: (resource: Resource, reconcile: () => void) => () => void) {
    const cache = client.getQueryCache();
    const active = new Map<Query, Set<Resource>>();
    const subscriptions = new Map<Resource, { count: number; release: () => void }>();
    let disposed = false;

    function update(query: Query, removed = false) {
      const previous = active.get(query);
      if (removed || !query.isActive()) {
        if (!previous) return;
        active.delete(query);
        for (const resource of previous) {
          const entry = subscriptions.get(resource);
          if (entry && --entry.count === 0) {
            subscriptions.delete(resource);
            entry.release();
          }
        }
        return;
      }
      if (previous) return;
      const resources = new Set(dependencies
        .filter(({ prefix }) => partialMatchKey(query.queryKey, prefix))
        .flatMap(({ reads }) => reads));
      active.set(query, resources);
      for (const resource of resources) {
        const existing = subscriptions.get(resource);
        if (existing) {
          existing.count++;
          continue;
        }
        const entry = { count: 1, release: (): void => {} };
        subscriptions.set(resource, entry);
        entry.release = subscribe(resource, () => {
          if (!disposed && subscriptions.get(resource) === entry) void refresh([resource]);
        });
      }
    }

    const unsubscribe = cache.subscribe(event => {
      if (event.type === "observerAdded" || event.type === "observerRemoved" ||
          event.type === "observerOptionsUpdated" || event.type === "removed") {
        update(event.query, event.type === "removed");
      }
    });
    cache.getAll().forEach(query => update(query));
    return () => {
      disposed = true;
      unsubscribe();
      for (const entry of subscriptions.values()) entry.release();
      subscriptions.clear();
      active.clear();
    };
  }

  function recover() {
    // A joined query may read several resources. Reconcile it only once per tick.
    const observed = new Set<Resource>();
    let stop: (() => void) | undefined;
    return observe(resource => {
      observed.add(resource);
      stop ??= scheduleQueryRecovery(() => {
        void client.invalidateQueries({
          predicate: query => matches(query, observed),
        }, { cancelRefetch: false });
      });
      return () => {
        observed.delete(resource);
        if (!observed.size) {
          stop?.();
          stop = undefined;
        }
      };
    });
  }

  return { refresh, observe, recover };
}
