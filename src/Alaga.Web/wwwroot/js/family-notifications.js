// Turning notifications on, on a family's "Emails and notifications" (gaps in the plan, task 4). Only the
// browser can ask its owner whether a website may show them, and only when they press a button. What it gives
// then goes to the server in the page's own form. What to say in each case is in the page already, in the
// parent's language: this shows the part that fits the browser.
const worker = "/push-worker.js";
const scope = "/app/family";

// The site's key is written as in addresses; Safari and older browsers want its bytes.
const bytesOf = key => Uint8Array.from(atob(key.replaceAll("-", "+").replaceAll("_", "/")), character => character.charCodeAt(0));

const same = (one, other) => one.length === other.length && one.every((byte, i) => byte === other[i]);

customElements.define("family-notifications", class extends HTMLElement {
    connectedCallback() {
        this.removed = new AbortController();
        const { signal } = this.removed;
        this.addEventListener("submit", event => this.turnOn(event), { signal });
        // They may come back from the browser's settings, where they allowed it.
        document.addEventListener("visibilitychange", () => this.look(), { signal });
        this.look();
    }

    disconnectedCallback() {
        this.removed.abort();
    }

    async look() {
        const state = await this.state();
        for (const part of this.querySelectorAll("[data-when]")) {
            part.hidden = part.dataset.when !== state;
        }
    }

    async state() {
        if (!("serviceWorker" in navigator && "PushManager" in window && "Notification" in window)) {
            // Only browsers on an iPhone or iPad have "standalone": there, an app on the Home Screen can.
            return navigator.standalone === false ? "home-screen" : "unsupported";
        }
        if (Notification.permission === "denied") {
            return "blocked";
        }
        const registration = await navigator.serviceWorker.getRegistration(scope);
        const works = Notification.permission === "granted" && await registration?.pushManager.getSubscription();
        return this.dataset.on === "true" && works ? "on" : "off";
    }

    note(name) {
        for (const note of this.querySelectorAll("[data-note]")) {
            note.hidden = note.dataset.note !== name;
        }
    }

    async turnOn(event) {
        const form = event.target;
        if (form.elements.Address.value) {
            return; // Filled in below: this time it goes to the server.
        }
        event.preventDefault();
        if (this.busy) {
            return;
        }
        this.busy = true;
        this.note(null);
        try {
            // Before anything that takes time: Safari asks only right after the press.
            if (await Notification.requestPermission() !== "granted") {
                this.note(Notification.permission === "denied" ? null : "unanswered");
                await this.look();
                return;
            }
            await navigator.serviceWorker.register(worker, { scope });
            const { pushManager } = await navigator.serviceWorker.ready;
            const { endpoint, keys } = (await this.subscribe(pushManager)).toJSON();
            form.elements.Address.value = endpoint;
            form.elements.PublicKey.value = keys.p256dh;
            form.elements.Secret.value = keys.auth;
            form.elements.Touch.value = navigator.maxTouchPoints > 1;
            form.requestSubmit();
        } catch (error) {
            console.warn("Notifications couldn't be turned on.", error);
            this.note("failed");
        } finally {
            this.busy = false;
        }
    }

    // A browser has one for each website, made for the key it was asked with. A parent with children at two
    // organisations uses the same for both, so it is kept unless the site's key changed or it stopped working.
    async subscribe(pushManager) {
        const key = bytesOf(this.dataset.key);
        const before = await pushManager.getSubscription();
        const madeFor = before?.options.applicationServerKey;
        if (madeFor && same(new Uint8Array(madeFor), key) && this.dataset.renew !== "true") {
            return before;
        }
        await before?.unsubscribe();
        return await pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: key });
    }
});
