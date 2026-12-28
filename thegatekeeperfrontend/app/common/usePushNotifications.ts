'use client';

import { useState, useEffect, useCallback, useRef } from 'react';
import { domainUrlPrefix } from '@/store/backEndCalls';
import { callApi, EntryError } from '@/store/entryCalls';
import { PushClaimDtoV1 } from '@/types';

// Chrome requires a Uint8Array for applicationServerKey, not a plain string.
// Explicit ArrayBuffer construction ensures the correct generic type (Uint8Array<ArrayBuffer>).
function urlBase64ToUint8Array(base64String: string): Uint8Array<ArrayBuffer> {
    const padding = '='.repeat((4 - (base64String.length % 4)) % 4);
    const base64 = (base64String + padding).replace(/-/g, '+').replace(/_/g, '/');
    const rawData = window.atob(base64);
    const buffer = new ArrayBuffer(rawData.length);
    const outputArray = new Uint8Array(buffer);
    for (let i = 0; i < rawData.length; i++) {
        outputArray[i] = rawData.charCodeAt(i);
    }
    return outputArray;
}

function sendSubscription<T = void>(path: string, subscription: PushSubscription, accessToken: string | undefined): Promise<T> {
    const { endpoint, keys } = subscription.toJSON();
    return callApi<T>(accessToken, 'POST', `/api/notifications/${path}`, 'The server did not answer. Please try again.',
        { body: { endpoint, p256dh: keys?.p256dh, auth: keys?.auth } });
}

/** `isSubscribed` says whether the messages of the user go to this browser. They go to one device, the last one subscribed. */
export function usePushNotifications(accessToken: string | undefined, userId: string | undefined) {
    const [isSubscribed, setIsSubscribed] = useState(false);
    const [isLoading, setIsLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);

    useEffect(() => {
        if (!('serviceWorker' in navigator) || !('PushManager' in window)) return;
        navigator.serviceWorker.register('/sw.js').catch(() => { /* sw registration failed silently on mount */ });
    }, []);

    // The browser keeps its subscription when somebody else logs in, or when the user subscribes another device. Only the
    // backend knows whose it is. Without its answer the bell is off: a click then subscribes this browser again, which
    // is right in every case, and reports the problem if there still is one.
    const token = useRef(accessToken);
    token.current = accessToken;
    useEffect(() => {
        if (!userId || !('serviceWorker' in navigator) || !('PushManager' in window)) return;
        let isCurrent = true;
        const claim = async () => {
            const registration = await navigator.serviceWorker.register('/sw.js');
            const subscription = await registration.pushManager.getSubscription();
            return !!subscription && (await sendSubscription<PushClaimDtoV1>('claim', subscription, token.current)).isActive;
        };
        setIsLoading(true);
        claim()
            .catch(err => {
                console.warn('Could not check the push subscription:', err);
                return false;
            })
            .then(isActive => {
                if (!isCurrent) return;
                setIsSubscribed(isActive);
                setIsLoading(false);
            });
        return () => { isCurrent = false; };
    }, [userId]);

    const subscribe = useCallback(() => {
        if (!('serviceWorker' in navigator) || !('PushManager' in window)) {
            setError('Push notifications are not supported in this browser.');
            return;
        }
        if (!accessToken) {
            setError('You must be logged in to subscribe to notifications.');
            return;
        }

        setIsLoading(true);
        setError(null);

        const run = async () => {
            // 1. Check if the user has explicitly blocked notifications
            if (Notification.permission === 'denied') {
                throw new Error('Notification permission is blocked. Please allow notifications for this site in your browser settings and try again.');
            }

            // 2. Ensure service worker is registered and active
            await navigator.serviceWorker.register('/sw.js');
            const registration = await navigator.serviceWorker.ready;

            // 3. Fetch VAPID public key from backend
            const keyRes = await fetch(`${domainUrlPrefix()}/api/notifications/vapid-public-key`);
            if (!keyRes.ok) throw new Error('Could not reach notification service.');
            const { publicKey } = await keyRes.json();

            // 4. Subscribe via PushManager (prompts browser permission dialog)
            // Chrome requires a Uint8Array — passing a plain string causes "push service error".
            const subscription = await registration.pushManager.subscribe({
                userVisibleOnly: true,
                applicationServerKey: urlBase64ToUint8Array(publicKey),
            });

            // 5. Send subscription to backend
            try {
                await sendSubscription('subscribe', subscription, accessToken);
            } catch (err) {
                // The address is stored for somebody else. The browser gets a new one with the next click.
                if (err instanceof EntryError && err.status === 403) {
                    await subscription.unsubscribe();
                    throw new Error('This browser could not be subscribed. Please try again.');
                }
                throw err;
            }
            setIsSubscribed(true);
        };

        run()
            .catch((err: unknown) => {
                const msg = err instanceof Error ? err.message : 'Failed to subscribe.';
                setError(msg);
                console.warn('Subscribe failed:', err);
            })
            .finally(() => setIsLoading(false));
    }, [accessToken]);

    const unsubscribe = useCallback(() => {
        if (!accessToken) return;
        setIsLoading(true);
        setError(null);

        const run = async () => {
            await navigator.serviceWorker.register('/sw.js');
            const registration = await navigator.serviceWorker.ready;
            const subscription = await registration.pushManager.getSubscription();
            await subscription?.unsubscribe();
            setIsSubscribed(false);

            // From here on no message arrives. What the backend may still have, it removes with the next message.
            if (subscription) {
                await callApi(accessToken, 'DELETE', '/api/notifications/unsubscribe', '', { body: { endpoint: subscription.endpoint } })
                    .catch(err => console.warn('Could not remove the push subscription:', err));
            }
        };

        run()
            .catch((err: unknown) => {
                const msg = err instanceof Error ? err.message : 'Failed to unsubscribe.';
                setError(msg);
                console.warn('Unsubscribe failed:', err);
            })
            .finally(() => setIsLoading(false));
    }, [accessToken]);

    return { isSubscribed, isLoading, error, subscribe, unsubscribe };
}
