import type { HubConnection, IRetryPolicy } from '@microsoft/signalr';

const RETRY_DELAYS_MS = [1000, 2000, 5000, 10000, 15000];

const retryDelay = (previousRetries: number) => RETRY_DELAYS_MS[Math.min(previousRetries, RETRY_DELAYS_MS.length - 1)];

/** SignalR's default policy gives up after four attempts; this one never does. */
export const endlessRetryPolicy: IRetryPolicy = {
    nextRetryDelayInMilliseconds: ({ previousRetryCount }) => retryDelay(previousRetryCount),
};

/**
 * Starts the connection and keeps it running until the returned function is called. Automatic reconnect covers neither
 * a failed first start nor a close by the server, so both are retried here. `onRestored` runs after every connection
 * that did not succeed at the first attempt, because updates may have been missed.
 */
export function keepConnected(connection: HubConnection, onRestored: () => void): () => void {
    let stopped = false;
    let timer: ReturnType<typeof setTimeout> | undefined;

    const start = async (previousRetries: number, restored: boolean) => {
        try {
            await connection.start();
        } catch (err) {
            if (!stopped) {
                console.warn('Live connection failed, trying again:', err);
                timer = setTimeout(() => start(previousRetries + 1, true), retryDelay(previousRetries));
            }
            return;
        }
        if (restored && !stopped) onRestored();
    };

    connection.onreconnected(onRestored);
    connection.onclose(() => {
        if (!stopped) timer = setTimeout(() => start(0, true), retryDelay(0));
    });
    start(0, false);

    return () => {
        stopped = true;
        clearTimeout(timer);
        connection.stop();
    };
}
