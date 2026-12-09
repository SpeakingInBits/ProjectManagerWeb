// Makes the app installable and shows a friendly page when there's no network.
// It deliberately caches nothing else: every page needs the live Blazor circuit and the
// sign-in cookie, so stale copies of pages or scripts would only break things.

const CACHE = "pm-offline-v1";
const OFFLINE_URL = "offline.html";
const OFFLINE_ASSETS = [OFFLINE_URL, "icons/icon-192.png"];

// Never touch these: the circuit, sign-in and the GitHub webhook.
const PASS_THROUGH = ["/_blazor", "/signin-github", "/account/", "/github/webhook"];

self.addEventListener("install", event => {
    event.waitUntil((async () => {
        const cache = await caches.open(CACHE);
        await cache.addAll(OFFLINE_ASSETS.map(url => new Request(url, { cache: "reload" })));
        await self.skipWaiting();
    })());
});

self.addEventListener("activate", event => {
    event.waitUntil((async () => {
        const names = await caches.keys();
        await Promise.all(names.filter(n => n.startsWith("pm-") && n !== CACHE).map(n => caches.delete(n)));
        await self.clients.claim();
    })());
});

self.addEventListener("fetch", event => {
    const request = event.request;
    if (request.mode !== "navigate" || request.method !== "GET") {
        return; // Scripts, styles, images, the websocket, form posts: straight to the network.
    }

    const url = new URL(request.url);
    if (url.origin !== self.location.origin || PASS_THROUGH.some(p => url.pathname.startsWith(p))) {
        return;
    }

    // Page loads always go to the network; only when that fails is the offline page shown.
    // (No navigation preload: it would send a second request for the pass-through
    // paths above, and an OAuth callback must be requested exactly once.)
    event.respondWith((async () => {
        try {
            return await fetch(request);
        } catch {
            const offline = await caches.match(OFFLINE_URL);
            return offline || Response.error();
        }
    })());
});
