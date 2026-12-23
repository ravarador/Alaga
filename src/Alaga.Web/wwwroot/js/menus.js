// On a phone the menu and the person's own links open over the page (popovers: Components/Layout/MainMenu.razor and
// AppLayout.razor). In the app a followed link changes the page underneath without loading a new one, so close them.
document.addEventListener("click", event => {
    const open = event.target.closest("a[href]")?.closest("[popover]");
    if (open?.matches(":popover-open")) {
        open.hidePopover();
    }
});
