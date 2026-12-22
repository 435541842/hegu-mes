import { ref } from "vue";

export const shellWaiting = ref(false);
export const shellFailed = ref(false);

export async function registerShell() {
  if (!("serviceWorker" in navigator)) {
    shellFailed.value = true;
    return;
  }
  try {
    const registration = await navigator.serviceWorker.register("/sw.js", {
      updateViaCache: "none",
    });
    function observe() {
      const worker = registration.installing;
      const refresh = () => {
        shellWaiting.value = !!registration.waiting && !!registration.active;
        if (
          worker?.state === "redundant" &&
          !registration.waiting &&
          !registration.installing
        )
          shellFailed.value = true;
        if (worker?.state === "installed" || worker?.state === "activated")
          shellFailed.value = false;
      };
      worker?.addEventListener("statechange", refresh);
      refresh();
    }
    observe();
    registration.addEventListener("updatefound", observe);
    // Long-running kiosks rarely navigate. Request a check at most once per hour.
    let checked = Date.now();
    function check() {
      if (
        document.hidden ||
        registration.installing ||
        registration.waiting ||
        Date.now() - checked < 3600000
      )
        return;
      checked = Date.now();
      void registration.update().catch(() => {
        /* Offline. Keep the active shell. */
      });
    }
    document.addEventListener("visibilitychange", check);
    window.addEventListener("online", check);
    window.setInterval(check, 3600000);
  } catch {
    shellFailed.value = true;
  }
}
