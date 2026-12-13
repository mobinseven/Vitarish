import { QueryClient, QueryObserver } from "@tanstack/query-core";
import { describe, expect, it, vi } from "vitest";
import { bindQueryChanges } from "../queryChanges";

const resource = Symbol();
const other = Symbol();
const prefix = ["range"];
const dependencies = [{ prefix, reads: [resource, other] }];

describe("query changes", () => {
  it("shares subscriptions across enabled observers and ignores callbacks after release", async () => {
    const client = new QueryClient();
    const changes = bindQueryChanges(client, dependencies);
    const read = vi.fn(async () => 1);
    const options = { queryKey: [...prefix, 1], queryFn: read, staleTime: Infinity };
    await client.fetchQuery(options);
    const first = new QueryObserver(client, options);
    const second = new QueryObserver(client, { ...options, queryKey: [...prefix, 2], initialData: 2 });
    const release = vi.fn();
    const subscribe = vi.fn((_resource: symbol, _refresh: () => void) => release);
    const leave = first.subscribe(() => {});
    const stop = changes.observe(subscribe);
    const close = second.subscribe(() => {});
    expect(subscribe.mock.calls.map(([key]) => key)).toEqual([resource, other]);
    const notify = subscribe.mock.calls[1][1];
    notify();
    await vi.waitFor(() => expect(read).toHaveBeenCalledTimes(3));
    leave();
    expect(release).not.toHaveBeenCalled();
    second.setOptions({ ...options, queryKey: [...prefix, 2], enabled: false });
    expect(release).toHaveBeenCalledTimes(2);
    notify();
    await Promise.resolve();
    expect(client.getQueryState(options.queryKey)?.isInvalidated).toBe(false);
    second.setOptions(options);
    expect(subscribe).toHaveBeenCalledTimes(4);
    stop();
    close();
    expect(release).toHaveBeenCalledTimes(4);
    client.clear();
  });

  it("cannot let an old initial result overwrite a committed change", async () => {
    const client = new QueryClient();
    let finish!: (data: number) => void;
    const pending = new Promise<number>(resolve => { finish = resolve; });
    const read = vi.fn(async () => 2).mockReturnValueOnce(pending);
    const observer = new QueryObserver(client, { queryKey: prefix, queryFn: read });
    const leave = observer.subscribe(() => {});
    await bindQueryChanges(client, dependencies).refresh([resource, other]);
    finish(1);
    await pending;
    expect(read).toHaveBeenCalledTimes(2);
    expect(client.getQueryData(prefix)).toBe(2);
    leave();
    client.clear();
  });
});
