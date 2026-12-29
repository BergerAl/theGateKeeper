self.addEventListener('install', (event) => {
    console.log('Service Worker installing...');
    event.waitUntil(self.skipWaiting());
});

self.addEventListener('activate', (event) => {
    console.log('Service Worker activated');
    event.waitUntil(self.clients.claim());
});

self.addEventListener('push', (event) => {
    let data = { title: 'The GateKeeper', body: 'New update!', icon: '/images/clown.png' };
    try {
        if (event.data) {
            data = { ...data, ...JSON.parse(event.data.text()) };
        }
    } catch (e) {
        console.error('Failed to parse push payload', e);
    }

    event.waitUntil(
        self.registration.showNotification(data.title, {
            body: data.body,
            icon: data.icon,
            badge: '/images/clown.png',
            // Only some messages have an address.
            data: { url: data.url },
        })
    );
});

// Only addresses of this app are opened.
function readAddress(url) {
    try {
        const address = new URL(url, self.location.origin);
        return address.origin === self.location.origin ? address : undefined;
    } catch (e) {
        return undefined;
    }
}

async function openMessage(url) {
    const clientList = await clients.matchAll({ type: 'window', includeUncontrolled: true });
    const address = typeof url === 'string' ? readAddress(url) : undefined;
    const open = clientList.find((client) => client.url && 'focus' in client
        && (!address || new URL(client.url).pathname === address.pathname));
    if (open) {
        return open.focus();
    }
    // The login belongs to one window, so an open one goes to the page instead of a new one, which would ask for the login.
    // The admin page has forms whose input is lost when the page changes, so it only comes to the front.
    const isAdminPage = (client) => new URL(client.url).pathname.startsWith('/admin');
    const other = address && clientList.find((client) => 'navigate' in client && !isAdminPage(client));
    if (other) {
        try {
            await other.focus();
            return await other.navigate(address.href);
        } catch (e) {
            console.warn('The open window could not go to the page', e);
        }
    }
    const adminPage = clientList.find((client) => isAdminPage(client) && 'focus' in client);
    if (!other && adminPage) {
        return adminPage.focus();
    }
    if (clients.openWindow) {
        return clients.openWindow(address ? address.href : '/');
    }
}

self.addEventListener('notificationclick', (event) => {
    event.notification.close();
    event.waitUntil(openMessage(event.notification.data?.url));
});
