import { focusManager, onlineManager } from "@tanstack/query-core";

const maxRecoveryDelayMs = 30_000;
const recoveryJitterMs = 5_000;

/** One schedule per observed resource. Resume immediately after a visibility or connectivity gap. */
export function scheduleQueryRecovery(reconcile: () => void) {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const available = () => focusManager.isFocused() && onlineManager.isOnline();
  function schedule() {
    timer = setTimeout(resume, maxRecoveryDelayMs - Math.random() * recoveryJitterMs);
  }
  function resume() {
    clearTimeout(timer);
    if (!available()) return;
    schedule();
    reconcile();
  }
  const stopFocus = focusManager.subscribe(resume);
  const stopOnline = onlineManager.subscribe(resume);
  if (available()) schedule();
  return () => {
    clearTimeout(timer);
    stopFocus();
    stopOnline();
  };
}
