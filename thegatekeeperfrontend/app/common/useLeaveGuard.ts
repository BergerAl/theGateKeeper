import { useCallback, useEffect, useRef, useState } from 'react';
import { useRouter } from 'next/navigation';

/**
 * Stops the browser's back button and links of the app while `active`. `pending` is then set and goes on when called.
 * For closing or reloading the page the browser shows its own question. Call `release` before leaving on purpose.
 *
 * The page must keep showing the form while `onHold` last said true, whatever the address is: after the back button
 * the address changes first, and nothing can run before Next follows it.
 */
export function useLeaveGuard(active: boolean, onHold: (hold: boolean) => void) {
    const router = useRouter();
    const [pending, setPending] = useState<() => void>();
    const released = useRef(false);
    const release = useCallback(() => {
        released.current = true;
        onHold(false);
    }, [onHold]);

    useEffect(() => {
        if (!active) return;
        const addressOf = ({ pathname, search }: Pick<URL, 'pathname' | 'search'>) => pathname + search;
        const address = addressOf(window.location);
        const ask = (goOn: () => void) => setPending(() => () => {
            release();
            goOn();
        });

        const onPopState = () => {
            if (released.current || addressOf(window.location) === address) return;
            window.history.pushState({ openedInApp: true }, '', address);
            ask(() => window.history.back());
        };
        const onClick = (event: MouseEvent) => {
            const link = (event.target as Element | null)?.closest?.('a');
            if (released.current || !link?.href || link.target === '_blank' || event.ctrlKey || event.metaKey || event.shiftKey) return;
            event.preventDefault();
            const url = new URL(link.href);
            ask(() => url.origin === window.location.origin ? router.push(addressOf(url)) : window.location.assign(url));
        };
        const onBeforeUnload = (event: BeforeUnloadEvent) => {
            if (!released.current) event.preventDefault();
        };
        onHold(true);
        window.addEventListener('popstate', onPopState);
        document.addEventListener('click', onClick, true);
        window.addEventListener('beforeunload', onBeforeUnload);
        return () => {
            onHold(false);
            window.removeEventListener('popstate', onPopState);
            document.removeEventListener('click', onClick, true);
            window.removeEventListener('beforeunload', onBeforeUnload);
        };
    }, [active, onHold, release, router]);

    const stay = useCallback(() => setPending(undefined), []);
    return { pending, stay, release };
}
