(() => {
    const openClass = "kb-app--menu-open";

    function getApp(element) {
        return element?.closest?.(".kb-app") ?? document.querySelector(".kb-app");
    }

    function setMenuOpen(app, open) {
        if (!app) return;

        app.classList.toggle(openClass, open);
        const toggle = app.querySelector("[data-admin-menu-toggle]");
        const sidebar = app.querySelector(".kb-sidebar");
        const backdrop = app.querySelector(".kb-sidebar-backdrop");
        if (toggle) {
            toggle.setAttribute("aria-expanded", open ? "true" : "false");
        }
        sidebar?.classList.toggle("kb-sidebar--open", open);
        backdrop?.classList.toggle("kb-sidebar-backdrop--open", open);
    }

    function closeAllMenus() {
        document.querySelectorAll(`.${openClass}`).forEach(app => setMenuOpen(app, false));
    }

    document.addEventListener("click", event => {
        const toggle = event.target.closest("[data-admin-menu-toggle]");
        if (toggle) {
            event.preventDefault();
            const app = getApp(toggle);
            if (!app) return;
            setMenuOpen(app, !app.classList.contains(openClass));
            return;
        }

        const close = event.target.closest("[data-admin-menu-close]");
        if (close) {
            setMenuOpen(getApp(close), false);
            return;
        }

        const nav = event.target.closest("[data-admin-menu-nav]");
        if (nav && event.target.closest("a")) {
            setMenuOpen(getApp(nav), false);
        }
    });

    document.addEventListener("keydown", event => {
        if (event.key === "Escape") {
            closeAllMenus();
        }
    });

    document.addEventListener("enhancedload", closeAllMenus);
})();

(() => {
    let timer;
    function close() {
        clearTimeout(timer);
        const toast = document.getElementById("admin-success-toast");
        if (!toast) return;
        toast.hidden = true;
        toast.querySelector("[data-toast-message]").textContent = "";
        document.getElementById("admin-toast-announcer").textContent = "";
    }

    window.loyaltyCloudToast = {
        success(message) {
            close();
            const toast = document.getElementById("admin-success-toast");
            if (!toast) return;
            toast.hidden = false;
            toast.querySelector("[data-toast-close]").onclick = close;
            toast.querySelector("[data-toast-message]").textContent = message;
            document.getElementById("admin-toast-announcer").textContent = message;
            timer = setTimeout(close, 5000);
        }
    };
})();
