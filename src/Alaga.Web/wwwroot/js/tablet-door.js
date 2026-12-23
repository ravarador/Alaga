// The code parents scan at the centre's door, on a classroom tablet (Components/Tablet/TabletDoor.razor).
// It changes every half minute, so this asks the server for the part of the page that holds it, for as
// long as the page is open, and keeps the screen on. Without a connection the code gets too old to open
// anything: it is hidden then, and the page says why.
customElements.define("tablet-door", class extends HTMLElement {
    connectedCallback() {
        this.removed = new AbortController();
        const { signal } = this.removed;
        this.freshAt = Date.now(); // By the clock: a timer stands still while the tablet sleeps.
        this.timer = setInterval(() => this.refresh(), this.dataset.every * 1_000);
        document.addEventListener("visibilitychange", () => {
            this.refresh();
            this.stayOn();
        }, { signal });
        window.addEventListener("online", () => this.refresh(), { signal });
        this.stayOn();
    }

    disconnectedCallback() {
        this.removed.abort();
        clearInterval(this.timer);
        this.screenLock?.release();
    }

    async refresh() {
        if (document.visibilityState !== "visible") {
            return;
        }
        // Before asking: a tablet that slept for an hour doesn't show an old code while it waits.
        this.say(Date.now() - this.freshAt < this.dataset.shownFor * 1_000);
        this.request?.abort();
        const request = this.request = new AbortController();
        const timer = setTimeout(() => request.abort(), this.dataset.every * 1_000);
        try {
            const response = await fetch(this.dataset.from, { signal: request.signal, cache: "no-store" });
            if (response.status === 404) {
                // Not a classroom tablet any more: its lock screen says so.
                location.assign("/tablet");
                return;
            }
            if (!response.ok) {
                throw new Error(`The server answered ${response.status}.`);
            }
            const fresh = new DOMParser().parseFromString(await response.text(), "text/html").querySelector("tablet-door");
            if (this.isConnected && this.request === request) {
                this.replaceChildren(...fresh.childNodes);
                this.freshAt = Date.now();
            }
        } catch {
            // Asked again in a moment. What shows meanwhile is decided above.
        } finally {
            clearTimeout(timer);
        }
    }

    say(isFresh) {
        for (const part of this.querySelectorAll("[data-when]")) {
            part.hidden = (part.dataset.when === "connected") !== isFresh;
        }
    }

    // The browser lets go of this by itself whenever the page is out of sight.
    async stayOn() {
        if (document.visibilityState !== "visible") {
            return;
        }
        try {
            this.screenLock = await navigator.wakeLock?.request("screen");
            if (!this.isConnected) {
                this.screenLock?.release();
            }
        } catch {
            // The browser can't, or the battery is low: the tablet's own settings decide.
        }
    }
});
