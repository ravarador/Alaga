// On a phone the menu and the person's own links open over the page (popovers: Components/Layout/MainMenu.razor and
// AppLayout.razor). The browser opens them, and closes them on a tap beside them. This is what it doesn't do itself.
if ("popover" in HTMLElement.prototype) {
    // In the app a followed link changes the page underneath without loading a new one, so close what is open.
    document.addEventListener("click", event => {
        if (event.target.closest("a[href]")) {
            document.querySelector(":popover-open")?.hidePopover();
        }
    });

    // A page is drawn anew as it comes alive, a moment after it is first seen. One that was opened before that would be
    // gone, and the tap meant for it would land on what is beneath, so open the new one. The browser says when one is
    // opened or closed, but not when it is taken out of the page.
    let open = document.querySelector(":popover-open");
    addEventListener("beforetoggle", event => {
        if (event.target.popover && event.newState === "open") {
            open = event.target;
        } else if (event.target === open) {
            open = null;
        }
    }, true);
    new MutationObserver(() => {
        if (open?.isConnected === false) {
            document.getElementById(open.id)?.showPopover();
        }
    }).observe(document.body, { childList: true, subtree: true });

    // A tap beside an open one only closes it. The browser would also follow the link or press the button that is there.
    let beside = false;
    addEventListener("pointerdown", event => {
        beside = document.querySelector(":popover-open") !== null && !event.target.closest("[popover], [popovertarget]");
    }, true);
    for (const kind of ["mousedown", "click"]) {
        addEventListener(kind, event => {
            // A click from the keyboard or from a script counts no presses, and is never beside anything.
            if (beside && event.detail > 0) {
                event.preventDefault();
                event.stopImmediatePropagation();
            }
        }, true);
    }
}
