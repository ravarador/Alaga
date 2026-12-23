// "Today" on a child's page, on their family's phone: what the staff log shows while the page is open.
// It asks for this part of the page again (docs/design/phase-1-spike.md, section 2: live parts refresh
// by fetching, not over a connection that can drop). The server answers as soon as the day differs
// from what the page shows, or after a while that it doesn't; either way this asks again. While the
// page is out of sight it asks nothing, and it catches up when the parent comes back to it.
const atMostEvery = 1_000;
const giveUpAfter = 45_000; // Longer than the server ever keeps a page waiting, so the connection is gone.
const tryAgainAfter = [2_000, 5_000, 15_000, 30_000];

const pause = milliseconds => new Promise(done => setTimeout(done, milliseconds));

// Puts in the lines that are new and takes out those that are gone. The others stay as they are, so
// their photos aren't loaded again and a screen reader reads out only what is new.
function update(list, newList) {
    const newLines = [...newList.children];
    const keys = new Set(newLines.map(line => line.dataset.key));
    const kept = new Map();
    for (const line of [...list.children]) {
        if (keys.has(line.dataset.key)) {
            kept.set(line.dataset.key, line);
        } else {
            line.remove();
        }
    }
    let next = list.firstElementChild;
    for (const newLine of newLines) {
        const line = kept.get(newLine.dataset.key);
        if (!line) {
            newLine.classList.add("fresh");
            list.insertBefore(newLine, next);
            continue;
        }
        if (line === next) {
            next = line.nextElementSibling;
        } else {
            list.insertBefore(line, next);
        }
        // A photo that isn't loaded yet, or couldn't be: its link works for 15 minutes only, and this one is new.
        const photo = line.querySelector("img");
        if (photo && photo.naturalWidth === 0) {
            photo.src = newLine.querySelector("img").src;
        }
    }
}

customElements.define("family-today", class extends HTMLElement {
    static observedAttributes = ["data-from"];

    connectedCallback() {
        this.removed = new AbortController();
        const { signal } = this.removed;
        document.addEventListener("visibilitychange", () => this.follow(), { signal });
        window.addEventListener("online", () => this.follow(), { signal });
        this.addEventListener("error", event => this.renew(event.target), { capture: true, signal });
        this.start();
    }

    disconnectedCallback() {
        this.removed.abort();
        this.follow();
    }

    // Going back in the browser can put another child's page in the place of this one, without a page load.
    attributeChangedCallback() {
        if (this.removed) {
            this.start();
        }
    }

    start() {
        this.say("following"); // The page has just come from the server.
        this.follow();
    }

    // Keeps the part up to date for as long as it is in sight. A new call takes over from the one before.
    async follow() {
        const turn = this.turn = Symbol();
        const goesOn = () => this.turn === turn && this.isConnected && document.visibilityState === "visible";
        this.request?.abort();
        let failures = 0;
        while (goesOn()) {
            const asked = performance.now();
            let answer;
            try {
                answer = await this.ask();
            } catch {
                if (goesOn()) {
                    // One failure is common when a phone wakes up; it's worth a word if the next try fails too.
                    // No answer at all, until the timer in ask() stopped waiting for one, is worth it at once.
                    if (failures > 0 || this.request.signal.aborted) {
                        this.say("offline");
                    }
                    // Asked without a version, the server answers at once: the page then knows that it's back.
                    this.dataset.version = "";
                    await pause(tryAgainAfter[Math.min(failures++, tryAgainAfter.length - 1)]);
                }
                continue;
            }
            if (!goesOn()) {
                return;
            }
            if (!answer.theirs) {
                this.say("stopped");
                return;
            }
            if (answer.page) {
                this.show(answer.page);
            }
            failures = 0;
            this.say("following");
            await pause(atMostEvery - (performance.now() - asked));
        }
    }

    async ask() {
        const request = this.request = new AbortController();
        const timer = setTimeout(() => request.abort(), giveUpAfter);
        try {
            const response = await fetch(`${this.dataset.from}?shown=${encodeURIComponent(this.dataset.version)}`,
                { signal: request.signal, redirect: "manual", cache: "no-store" });
            // Signed out, which sends on to the sign-in page, or no longer this person's child to see.
            if (response.type === "opaqueredirect" || [401, 403, 404].includes(response.status)) {
                return { theirs: false };
            }
            if (!response.ok) {
                throw new Error(`The server answered ${response.status}.`);
            }
            return { theirs: true, page: response.status === 204 ? null : await response.text() };
        } finally {
            clearTimeout(timer);
        }
    }

    show(page) {
        const now = new DOMParser().parseFromString(page, "text/html").querySelector("family-today");
        if (now.dataset.from !== this.dataset.from) {
            return;
        }
        const part = (of, name) => of.querySelector(`[data-part=${name}]`);
        part(this, "status").replaceWith(part(now, "status"));
        const day = part(this, "day");
        const newDay = part(now, "day");
        const list = day.querySelector("ul");
        const newList = newDay.querySelector("ul");
        if (list && newList) {
            update(list, newList);
        } else {
            newList?.querySelectorAll("li").forEach(line => line.classList.add("fresh"));
            day.replaceChildren(...newDay.childNodes);
        }
        this.dataset.version = now.dataset.version;
    }

    // Whether the page keeps up, in words: they are in the page already, in the parent's language.
    say(state) {
        for (const note of this.querySelectorAll("[data-when]")) {
            note.hidden = note.dataset.when !== state;
        }
    }

    // A photo scrolled to when its link no longer works: asks for the whole part again, with new links, once.
    renew(photo) {
        if (photo instanceof HTMLImageElement && !photo.dataset.renewed) {
            photo.dataset.renewed = "true";
            this.dataset.version = "";
            this.follow();
        }
    }
});
