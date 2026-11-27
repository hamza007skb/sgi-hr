// Clickable table rows: <tr class="row-link" data-href="...">
document.addEventListener("click", e => {
    const row = e.target.closest("tr.row-link[data-href]");
    if (row && !e.target.closest("a, button, input, form")) window.location = row.dataset.href;
});

// Ask before destructive actions: <form data-confirm="Delete this?">, or on the button that submits it.
document.addEventListener("submit", e => {
    const msg = e.submitter?.dataset.confirm ?? e.target.dataset.confirm;
    if (msg && !window.confirm(msg)) e.preventDefault();
});

// Open the tab named in ?tab= on profile pages.
document.addEventListener("DOMContentLoaded", () => {
    const tab = new URLSearchParams(location.search).get("tab");
    if (tab && window.bootstrap) {
        const trigger = document.querySelector(`[data-bs-target="#tab-${tab}"]`);
        if (trigger) bootstrap.Tab.getOrCreateInstance(trigger).show();
    }
});

// The menu button. Wide screens: hide or show the sidebar, remembered per browser.
// Narrow screens: open it over the page; a tap on the shaded backdrop, or Esc, closes it.
(() => {
    const button = document.getElementById("sidebarToggle"), sidebar = document.getElementById("sidebar"), backdrop = document.getElementById("sidebarBackdrop");
    if (!button || !sidebar) return;
    const wide = window.matchMedia("(min-width: 992px)");
    const root = document.documentElement;
    const sync = () => button.setAttribute("aria-expanded", String(wide.matches ? !root.classList.contains("sidebar-hidden") : sidebar.classList.contains("open")));
    const setOpen = open => {
        sidebar.classList.toggle("open", open);
        if (backdrop) backdrop.hidden = !open;
        sync();
    };
    button.addEventListener("click", () => {
        if (!wide.matches) { setOpen(!sidebar.classList.contains("open")); return; }
        const hidden = root.classList.toggle("sidebar-hidden");
        try { localStorage.setItem("hrms.sidebar", hidden ? "hidden" : "shown"); } catch { }
        sync();
    });
    backdrop?.addEventListener("click", () => setOpen(false));
    document.addEventListener("keydown", e => {
        if (e.key === "Escape" && sidebar.classList.contains("open")) { setOpen(false); button.focus(); }
    });
    wide.addEventListener("change", () => setOpen(false));
    sync();
})();

// Searchable dropdowns: a <select data-searchable> gets a box you type into to filter its options
// (every word typed must appear, in any order, so "ali 0012" finds "Ali Khan (ACM-0012)"). The
// select stays in the form and keeps the value, so posting and validation are unchanged.
(() => {
    let uid = 0;
    document.querySelectorAll("select[data-searchable]").forEach(select => {
        const read = () => [...select.options].filter(o => o.value !== "").map(o => ({ value: o.value, text: o.text, key: o.text.toLowerCase() }));
        let options = read();
        const listId = "searchable-list-" + ++uid;

        const wrap = document.createElement("div");
        wrap.className = "searchable-select";
        const input = document.createElement("input");
        input.type = "text";
        input.className = "form-select";
        input.autocomplete = "off";
        input.spellcheck = false;
        input.placeholder = select.dataset.searchable || "Type to search…";
        input.setAttribute("role", "combobox");
        input.setAttribute("aria-autocomplete", "list");
        input.setAttribute("aria-expanded", "false");
        input.setAttribute("aria-controls", listId);
        const list = document.createElement("ul");
        list.className = "dropdown-menu searchable-menu";
        list.id = listId;
        list.setAttribute("role", "listbox");

        select.parentNode.insertBefore(wrap, select);
        wrap.append(input, list, select);
        select.classList.add("searchable-source");
        select.tabIndex = -1;
        select.setAttribute("aria-hidden", "true");
        // The field's label now points at the search box.
        if (select.id) {
            document.querySelectorAll(`label[for="${select.id}"]`).forEach(l => l.htmlFor = select.id + "-search");
            input.id = select.id + "-search";
        }

        const selectedText = () => select.selectedOptions[0]?.value ? select.selectedOptions[0].text : "";
        let shown = [], active = -1;

        function render(term) {
            const words = term.toLowerCase().split(/\s+/).filter(Boolean);
            shown = options.filter(o => words.every(w => o.key.includes(w))).slice(0, 200);
            list.innerHTML = "";
            if (shown.length === 0) {
                const li = document.createElement("li");
                li.innerHTML = '<span class="dropdown-item-text text-muted small">No matches</span>';
                list.append(li);
            }
            shown.forEach((o, i) => {
                const li = document.createElement("li");
                const item = document.createElement("button");
                item.type = "button";
                item.className = "dropdown-item" + (o.value === select.value ? " active" : "");
                item.textContent = o.text;
                item.id = `${listId}-${i}`;
                item.setAttribute("role", "option");
                item.tabIndex = -1;
                // mousedown, not click: it fires before the box loses focus.
                item.addEventListener("mousedown", e => { e.preventDefault(); choose(o); });
                li.append(item);
                list.append(li);
            });
            active = shown.findIndex(o => o.value === select.value);
            highlight();
        }
        function highlight() {
            [...list.querySelectorAll(".dropdown-item")].forEach((b, i) => b.classList.toggle("focus", i === active));
            const current = list.querySelector(".dropdown-item.focus");
            if (current) { current.scrollIntoView({ block: "nearest" }); input.setAttribute("aria-activedescendant", current.id); }
            else input.removeAttribute("aria-activedescendant");
        }
        function open() { if (!list.classList.contains("show")) { list.classList.add("show"); input.setAttribute("aria-expanded", "true"); } }
        function close() { list.classList.remove("show"); input.setAttribute("aria-expanded", "false"); }
        function choose(o) {
            select.value = o ? o.value : "";
            input.value = o ? o.text : "";
            input.classList.remove("is-invalid");
            select.dispatchEvent(new Event("change", { bubbles: true }));
            close();
        }

        input.value = selectedText();
        input.addEventListener("focus", () => { input.select(); render(""); open(); });
        input.addEventListener("input", () => { render(input.value); open(); if (shown.length) { active = 0; highlight(); } });
        input.addEventListener("keydown", e => {
            if (e.key === "ArrowDown" || e.key === "ArrowUp") {
                e.preventDefault();
                if (!list.classList.contains("show")) { render(""); open(); return; }
                if (shown.length) { active = (active + (e.key === "ArrowDown" ? 1 : -1) + shown.length) % shown.length; highlight(); }
            } else if (e.key === "Enter") {
                if (list.classList.contains("show")) { e.preventDefault(); if (shown[active]) choose(shown[active]); }
            } else if (e.key === "Escape") {
                if (list.classList.contains("show")) { e.preventDefault(); input.value = selectedText(); close(); }
            } else if (e.key === "Tab" && list.classList.contains("show") && input.value.trim() && shown[active]) {
                choose(shown[active]);
            }
        });
        // Leaving the box: an emptied box clears the choice; half-typed text goes back to the choice.
        input.addEventListener("blur", () => {
            if (!input.value.trim()) { if (select.value) choose(null); }
            else input.value = selectedText();
            close();
        });
        // The browser's "please select" check fires on the hidden select; show it on the box instead.
        select.addEventListener("invalid", e => { e.preventDefault(); input.classList.add("is-invalid"); input.focus(); });
        select.form?.addEventListener("reset", () => setTimeout(() => { input.value = selectedText(); }));
        // A page that swaps the options (e.g. the people of the chosen branch) tells the box to read them again.
        select.addEventListener("searchable:refresh", () => { options = read(); input.value = selectedText(); });
    });
})();

// Permission grid (roles): Manage, Approve and the others bring View with them; clearing View
// clears the rest of the row, since nobody can manage what they can't see.
document.querySelectorAll("[data-perm-grid]").forEach(grid => {
    const boxes = () => [...grid.querySelectorAll('input[name="permissions"]:not(:disabled)')];
    grid.addEventListener("change", e => {
        const box = e.target.closest('input[name="permissions"]');
        if (!box) return;
        const row = box.closest("[data-perm-module]");
        const view = row?.querySelector('[data-perm-verb="view"]');
        if (!view) return;
        if (box !== view && box.checked) view.checked = true;
        if (box === view && !view.checked) row.querySelectorAll('input[name="permissions"]').forEach(b => b.checked = false);
    });
    grid.querySelector("[data-perm-all]")?.addEventListener("click", () => boxes().forEach(b => b.checked = true));
    grid.querySelector("[data-perm-none]")?.addEventListener("click", () => boxes().forEach(b => b.checked = false));
    grid.querySelector("[data-perm-view]")?.addEventListener("click", () => boxes().forEach(b => b.checked = b.dataset.permVerb === "view"));
});
