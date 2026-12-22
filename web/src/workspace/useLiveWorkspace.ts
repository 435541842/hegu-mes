import { onScopeDispose, watch, type Ref } from 'vue';
import {
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { changeScheduler } from './changeScheduler';

interface Context {
  logged: Ref<boolean>;
  offline: Ref<boolean>;
  reload: () => Promise<unknown>;
  tick: () => void;
  poll: () => Promise<void>;
  reconnect: () => Promise<boolean | void>;
  onError: (message: string) => void;
}

// Register disposal during setup, even if session initialization never completes.
export function useLiveWorkspace(context: Context) {
  let disposed = false;
  let disconnect: (() => void) | undefined;
  function stop() {
    disconnect?.();
    disconnect = undefined;
  }
  watch(
    context.logged,
    (logged) => {
      if (!logged) stop();
    },
    { flush: 'sync' },
  );
  onScopeDispose(() => {
    disposed = true;
    stop();
  });

  return function start() {
    if (disposed || disconnect || !context.logged.value) return;
    const lifetime = new AbortController();
    const { signal } = lifetime;
    const conn = new HubConnectionBuilder()
      .withUrl('/updates')
      .configureLogging(LogLevel.Error)
      .withAutomaticReconnect()
      .build();
    function connect() {
      if (
        !signal.aborted &&
        !context.offline.value &&
        conn.state === HubConnectionState.Disconnected
      )
        void conn.start().catch(() => {
          /* Periodic polling retries after a failed start. */
        });
    }
    async function run(work: () => Promise<unknown>) {
      if (signal.aborted) return;
      try {
        await work();
      } catch {
        if (!signal.aborted)
          context.onError('工作台刷新失败，请检查网络和本机存储');
      }
    }
    const updates = changeScheduler(() => run(context.reload));
    conn.on('changed', updates.changed);
    conn.on('transfer', () => window.dispatchEvent(new Event('mes-transfer')));
    conn.onreconnected(() => run(context.reload));

    // A competing snapshot or a previous sync can take the first reconnect slot.
    // Only retry when no submission was started. A fresh network event supersedes it.
    let generation = 0;
    let retry: ReturnType<typeof setTimeout> | undefined;
    function cancelRetry() {
      generation++;
      clearTimeout(retry);
    }
    window.addEventListener('online', () => {
      cancelRetry();
      const current = generation;
      void run(async () => {
        const started = await context.reconnect();
        if (current !== generation || signal.aborted) return;
        connect();
        if (started === false) {
          retry = setTimeout(() => {
            if (current === generation && !signal.aborted)
              void run(context.reconnect).then(connect);
          }, 800);
        }
      });
    }, { signal });
    window.addEventListener(
      'offline',
      () => {
        cancelRetry();
        context.offline.value = true;
        void run(context.reload);
      },
      { signal },
    );
    const tick = window.setInterval(context.tick, 1000);
    let polling = false;
    const poll = window.setInterval(async () => {
      if (polling) return;
      polling = true;
      try {
        await run(context.poll);
        connect();
      } finally {
        polling = false;
      }
    }, 15000);

    disconnect = () => {
      cancelRetry();
      lifetime.abort();
      updates.dispose();
      clearInterval(tick);
      clearInterval(poll);
      conn.off('changed');
      conn.off('transfer');
      void conn.stop().catch(() => {});
    };
    connect();
  };
}
