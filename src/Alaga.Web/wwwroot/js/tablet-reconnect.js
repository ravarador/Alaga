// On a classroom tablet, the reconnect notice lists the entries that weren't confirmed when the
// connection dropped (docs/design/phase-1-spike.md, section 2, rule 4). The room screen marks each
// such entry's "Saving…" or "Not saved yet" note with data-waiting; the page keeps showing them
// while the connection is gone, so the list is read from it.
const modal = document.getElementById("components-reconnect-modal");
const box = document.getElementById("tablet-waiting");
const list = document.getElementById("tablet-waiting-list");

modal.addEventListener("components-reconnect-state-changed", event => {
    if (event.detail.state === "hide") {
        return;
    }
    const waiting = [...document.querySelectorAll("[data-waiting]")]
        .map(element => element.getAttribute("data-waiting"))
        .filter(text => text);
    list.replaceChildren(...waiting.map(text => {
        const item = document.createElement("li");
        item.textContent = text;
        return item;
    }));
    box.hidden = waiting.length === 0;
});
