// Runs `poll` now and again `intervalMs` after each run ends. A hidden tab makes no requests and catches up as soon as it is shown.
export function pollWhileVisible(poll: () => Promise<void>, intervalMs: number) {
  let timer: ReturnType<typeof setTimeout>;
  let stopped = false;
  let running = false;
  async function tick() {
    clearTimeout(timer);
    if (stopped || running || document.hidden) return;
    running = true;
    try { await poll(); } finally { running = false; }
    if (!stopped && !document.hidden) timer = setTimeout(() => void tick(), intervalMs);
  }
  const onVisibility = () => void tick();
  document.addEventListener("visibilitychange", onVisibility);
  void tick();
  return () => { stopped = true; clearTimeout(timer); document.removeEventListener("visibilitychange", onVisibility); };
}
