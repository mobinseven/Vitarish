import { focusManager, onlineManager, QueryClient, QueryObserver } from "@tanstack/query-core";
import { expect, it, vi } from "vitest";
import { bindQueryChanges } from "../queryChanges";

it("reconciles once per active family, suspends while hidden or offline and stops on disposal", async () => {
  vi.useFakeTimers();
  const client = new QueryClient();
  const key = ["appointments"];
  const read = vi.fn(async () => 1);
  const options = { queryKey: key, queryFn: read, initialData: 0, staleTime: Infinity };
  const binding = bindQueryChanges(client, [{ prefix: key, reads: [Symbol()] }]);
  const stop = binding.recover();
  const first = new QueryObserver(client, options).subscribe(() => {});
  const second = new QueryObserver(client, options).subscribe(() => {});
  try {
    await vi.advanceTimersByTimeAsync(30_000);
    expect(read).toHaveBeenCalledTimes(1);
    focusManager.setFocused(false);
    onlineManager.setOnline(false);
    focusManager.setFocused(true);
    await vi.advanceTimersByTimeAsync(60_000);
    expect(read).toHaveBeenCalledTimes(1);
    onlineManager.setOnline(true);
    await vi.advanceTimersByTimeAsync(0);
    expect(read).toHaveBeenCalledTimes(2);
    stop();
    await vi.advanceTimersByTimeAsync(60_000);
    expect(read).toHaveBeenCalledTimes(2);
  } finally {
    first();
    second();
    stop();
    client.clear();
    focusManager.setFocused(undefined);
    onlineManager.setOnline(true);
    vi.useRealTimers();
  }
});
