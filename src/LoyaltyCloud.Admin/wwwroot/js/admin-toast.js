let timer;

export function success(message) {
    const toast = document.getElementById("admin-success-toast");
    const announcer = document.getElementById("admin-toast-announcer");
    if (!toast || !announcer) throw new Error("Admin success notification host is missing.");

    const content = toast.querySelector("[data-toast-message]");
    clearTimeout(timer);
    function close() {
        clearTimeout(timer);
        if (toast.hidePopover && toast.matches(":popover-open")) toast.hidePopover();
        toast.hidden = true;
        content.textContent = "";
        announcer.textContent = "";
    }

    content.textContent = message;
    announcer.textContent = message;
    toast.querySelector("[data-toast-close]").onclick = close;
    toast.hidden = false;
    if (toast.showPopover && !toast.matches(":popover-open")) toast.showPopover();
    timer = setTimeout(close, 6500);
}
