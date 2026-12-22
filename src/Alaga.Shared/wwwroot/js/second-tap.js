// A tap on a classroom screen can move what is under the finger: a child goes home and the list moves
// up, or "Remove" gives way to "Yes, remove". The second tap of a double tap then lands on another
// button, and checks in the next child or signs out the next person. This ignores that second tap.
//
// Two quick taps on the same button both reach it, and so do quick taps in two places, because
// educators check in children one after the other.
//
// With a mouse, the browser says which click is the second of a double click. A touch screen doesn't
// say, so there it is a tap in the same place within 400 ms.
const doubleTap = 400;
const samePlace = 24;

let last = null;

// On the window, before anything on the page hears of the tap.
window.addEventListener("click", event => {
    // A key or a script clicks without a place.
    if (event.detail === 0) {
        return;
    }
    const button = event.target.closest("label")?.control ?? event.target.closest("a, button, input, select, summary, textarea");
    // The words too: the list reuses a button for the child who moved up.
    const words = button?.getAttribute("aria-label") ?? button?.textContent;
    const again = event.pointerType === "mouse"
        ? event.detail > 1
        : last !== null
            && event.timeStamp - last.at < doubleTap
            && Math.hypot(event.clientX - last.x, event.clientY - last.y) < samePlace;
    if (again && last !== null && (button !== last.button || words !== last.words)) {
        // A third tap is compared with the first as well.
        last.at = event.timeStamp;
        event.preventDefault();
        event.stopImmediatePropagation();
        return;
    }
    last = { at: event.timeStamp, x: event.clientX, y: event.clientY, button, words };
}, { capture: true });
