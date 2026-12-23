// Shows the notifications Alaga sends to families' phones and computers, also while Alaga is closed (gaps in
// the plan, task 4). Safari shows them by itself; the other browsers wake this. It does nothing else: it keeps
// no pages and answers no requests, so the family's pages always come from the website.

// A new version takes over at once, rather than when the last page is closed.
self.addEventListener("install", () => self.skipWaiting());

self.addEventListener("push", event => {
    const { title, navigate, ...options } = event.data.json().notification;
    event.waitUntil(self.registration.showNotification(title, { ...options, data: { navigate } }));
});

self.addEventListener("notificationclick", event => {
    event.notification.close();
    // In a window of its own: one that is open may hold a message somebody is still writing.
    event.waitUntil(self.clients.openWindow(event.notification.data.navigate));
});
