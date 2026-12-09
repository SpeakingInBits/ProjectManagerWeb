// Registers the service worker that makes the app installable (see service-worker.js).
if ("serviceWorker" in navigator) {
    window.addEventListener("load", () => {
        navigator.serviceWorker.register("service-worker.js", { scope: "./" })
            .catch(error => console.warn("Service worker registration failed:", error));
    });
}
