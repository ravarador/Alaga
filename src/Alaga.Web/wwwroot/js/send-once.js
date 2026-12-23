// Sign-in, the family pages, the public waitlist form and the tablet's lock screen are plain pages: a
// form is posted and the server answers with the next page. Until that arrives the old page still works,
// so a second tap on "Send" sent the message, or a medication authorization, twice. This ignores it.
//
// It listens on the window, which hears of a form last. Interactive pages handle their own forms and
// tell the browser not to post them, and so does the passkey button, so those are left alone here.
const answerWithin = 10_000;

let sent = new WeakMap();

window.addEventListener("submit", event => {
    if (event.defaultPrevented) {
        return;
    }
    const form = event.target;
    // A live page that is only drawn can't take its form yet: the server would answer "Saved" without what was
    // typed. Its buttons wait until then (Alaga.Shared's app.css), and this is for the Enter key.
    if (form.closest("[data-render-mode=waking]")) {
        event.preventDefault();
        return;
    }
    const now = performance.now();
    // After ten seconds a second try is meant: the connection may have dropped, or the person pressed Stop.
    if (sent.has(form) && now - sent.get(form) < answerWithin) {
        event.preventDefault();
        return;
    }
    sent.set(form, now);
});

// The Back button can bring the same page back as it was left. Its forms can then be sent again.
window.addEventListener("pageshow", () => {
    sent = new WeakMap();
});
