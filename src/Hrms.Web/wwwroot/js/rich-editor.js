// Rich text editor: a <textarea data-rich> becomes an editable box under a Word-style toolbar
// (Font and Paragraph groups). The textarea stays in the form, hidden, and holds the HTML that is
// posted; the server cleans it down to formatting (RichText.Clean). data-rich="list" turns plain
// text from before the editor, one item per line, into a bulleted list.
(() => {
    const FONTS = ["Calibri", "Arial", "Cambria", "Georgia", "Segoe UI", "Tahoma", "Times New Roman", "Trebuchet MS", "Verdana", "Courier New"];
    const SIZES = [8, 9, 10, 10.5, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72];
    const COLORS = ["#000000", "#404040", "#7f7f7f", "#c00000", "#ff0000", "#ffc000", "#ffff00", "#92d050", "#00b050", "#00b0f0", "#0070c0", "#002060", "#7030a0", "#ffffff"];
    const HIGHLIGHTS = ["#ffff00", "#00ff00", "#00ffff", "#ff00ff", "#0000ff", "#ff0000", "#000080", "#008080", "#008000", "#800080", "#800000", "#808000", "#808080", "#c0c0c0"];
    const BLOCKS = "P,DIV,LI,H1,H2,H3,H4,BLOCKQUOTE";
    const MARK = "__rte__";

    const esc = s => s.replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);
    const btn = (attrs, icon, title) => `<button type="button" class="rte-btn" ${attrs} title="${title}" aria-label="${title}">${icon}</button>`;
    // Colour menus stay open for "More colours…" (the browser's picker needs its input shown); a swatch closes them.
    const menu = (title, icon, items, cls = "") => `
        <div class="dropdown rte-drop">
            <button type="button" class="rte-btn rte-caret" data-bs-toggle="dropdown" ${cls === "rte-colors" ? 'data-bs-auto-close="outside"' : ""} title="${title}" aria-label="${title}" aria-expanded="false">${icon}<i class="bi bi-caret-down-fill"></i></button>
            <div class="dropdown-menu ${cls}">${items}</div>
        </div>`;
    const item = (attrs, label) => `<button type="button" class="dropdown-item" ${attrs}>${label}</button>`;
    const swatches = (attr, colors, none) =>
        `<div class="rte-swatches">${colors.map(c => `<button type="button" class="rte-swatch" ${attr}="${c}" style="background:${c}" title="${c}"></button>`).join("")}</div>
         <div class="dropdown-divider"></div>${item(`${attr}=""`, none)}
         <label class="dropdown-item rte-more">More colours… <input type="color" ${attr}-pick></label>`;

    function toolbar() {
        return `
        <div class="rte-toolbar" role="toolbar">
            <div class="rte-group">
                <div class="rte-row">
                    <select class="form-select form-select-sm rte-font" title="Font" aria-label="Font"><option value="">Font</option>${FONTS.map(f => `<option style="font-family:'${f}'">${f}</option>`).join("")}</select>
                    <select class="form-select form-select-sm rte-size" title="Font size" aria-label="Font size"><option value="">Size</option>${SIZES.map(s => `<option>${s}</option>`).join("")}</select>
                    ${btn('data-act="grow"', 'A<sup>▲</sup>', "Increase font size")}
                    ${btn('data-act="shrink"', 'A<sup>▼</sup>', "Decrease font size")}
                    ${menu("Change case", "Aa", [["sentence", "Sentence case."], ["lower", "lowercase"], ["upper", "UPPERCASE"], ["title", "Capitalize Each Word"], ["toggle", "tOGGLE cASE"]].map(([k, l]) => item(`data-case="${k}"`, l)).join(""))}
                    ${btn('data-act="clear"', '<i class="bi bi-eraser"></i>', "Clear all formatting")}
                </div>
                <div class="rte-row">
                    ${btn('data-cmd="bold"', '<i class="bi bi-type-bold"></i>', "Bold (Ctrl+B)")}
                    ${btn('data-cmd="italic"', '<i class="bi bi-type-italic"></i>', "Italic (Ctrl+I)")}
                    ${btn('data-cmd="underline"', '<i class="bi bi-type-underline"></i>', "Underline (Ctrl+U)")}
                    ${btn('data-cmd="strikeThrough"', '<i class="bi bi-type-strikethrough"></i>', "Strikethrough")}
                    ${btn('data-cmd="subscript"', '<i class="bi bi-subscript"></i>', "Subscript")}
                    ${btn('data-cmd="superscript"', '<i class="bi bi-superscript"></i>', "Superscript")}
                    ${menu("Text effects", '<i class="bi bi-magic"></i>', [["shadow", "Shadow"], ["glow", "Glow"], ["outline", "Outline"], ["", "No effect"]].map(([k, l]) => item(`data-effect="${k}"`, l)).join(""))}
                    <span class="rte-split">${btn('data-act="highlight"', '<i class="bi bi-highlighter"></i><span class="rte-bar" data-bar="highlight" style="background:#ffff00"></span>', "Text highlight colour")}
                        ${menu("Highlight colours", "", swatches("data-highlight", HIGHLIGHTS, "No colour"), "rte-colors")}</span>
                    <span class="rte-split">${btn('data-act="color"', '<i class="bi bi-fonts"></i><span class="rte-bar" data-bar="color" style="background:#c00000"></span>', "Font colour")}
                        ${menu("Font colours", "", swatches("data-color", COLORS, "Automatic"), "rte-colors")}</span>
                </div>
                <div class="rte-label">Font</div>
            </div>
            <div class="rte-group">
                <div class="rte-row">
                    ${menu("Bullets", '<i class="bi bi-list-ul"></i>', [["disc", "● Filled circle"], ["circle", "○ Hollow circle"], ["square", "■ Square"]].map(([k, l]) => item(`data-list="ul" data-style="${k}"`, l)).join(""))}
                    ${menu("Numbering", '<i class="bi bi-list-ol"></i>', [["decimal", "1. 2. 3."], ["lower-alpha", "a. b. c."], ["upper-alpha", "A. B. C."], ["lower-roman", "i. ii. iii."], ["upper-roman", "I. II. III."]].map(([k, l]) => item(`data-list="ol" data-style="${k}"`, l)).join(""))}
                    ${menu("Multilevel list", '<i class="bi bi-list-nested"></i>', item('data-list="ol" data-style=""', "1. › a. › i.") + item('data-list="ul" data-style=""', "● › ○ › ■") + '<div class="dropdown-item-text small text-muted">Tab moves an item a level down, Shift+Tab back up.</div>')}
                    ${btn('data-cmd="outdent"', '<i class="bi bi-text-indent-right"></i>', "Decrease indent")}
                    ${btn('data-cmd="indent"', '<i class="bi bi-text-indent-left"></i>', "Increase indent")}
                    ${btn('data-act="sort"', '<i class="bi bi-sort-alpha-down"></i>', "Sort the selected lines A to Z (again for Z to A)")}
                    ${btn('data-act="marks"', '<i class="bi bi-paragraph"></i>', "Show paragraph marks")}
                </div>
                <div class="rte-row">
                    ${btn('data-cmd="justifyLeft"', '<i class="bi bi-text-left"></i>', "Align left")}
                    ${btn('data-cmd="justifyCenter"', '<i class="bi bi-text-center"></i>', "Centre")}
                    ${btn('data-cmd="justifyRight"', '<i class="bi bi-text-right"></i>', "Align right")}
                    ${btn('data-cmd="justifyFull"', '<i class="bi bi-justify"></i>', "Justify")}
                    ${menu("Line spacing", '<i class="bi bi-distribute-vertical"></i>', ["1.0", "1.15", "1.5", "2.0", "2.5", "3.0"].map(v => item(`data-spacing="${v}"`, v)).join(""))}
                    ${menu("Shading", '<i class="bi bi-paint-bucket"></i>', swatches("data-shading", ["#f2f2f2", "#d9d9d9", "#fff2cc", "#e2efda", "#ddebf7", "#fce4d6", "#ededed", "#ffe699", "#c6e0b4", "#bdd7ee", "#f8cbad", "#d9e1f2", "#ffd966", "#a9d08e"], "No shading"), "rte-colors")}
                    ${menu("Borders", '<i class="bi bi-border-outer"></i>', [["bottom", "bi-border-bottom", "Bottom border"], ["top", "bi-border-top", "Top border"], ["left", "bi-border-left", "Left border"], ["right", "bi-border-right", "Right border"], ["all", "bi-border-outer", "Outside borders"], ["", "bi-border", "No border"]].map(([k, i, l]) => item(`data-border="${k}"`, `<i class="bi ${i} me-2"></i>${l}`)).join(""))}
                </div>
                <div class="rte-label">Paragraph</div>
            </div>
        </div>`;
    }

    // Plain text from before the editor, as paragraphs (or a list, one item per line).
    function fromPlain(text, asList) {
        const lines = text.replace(/\r/g, "").split("\n");
        if (asList && lines.filter(l => l.trim()).length > 1)
            return "<ul>" + lines.filter(l => l.trim()).map(l => `<li>${esc(l.replace(/^\s*[-•*]\s*/, "").trim())}</li>`).join("") + "</ul>";
        return lines.map(l => l.trim() ? `<p>${esc(l)}</p>` : "<p><br></p>").join("");
    }

    document.querySelectorAll("textarea[data-rich]").forEach(textarea => {
        const wrap = document.createElement("div");
        wrap.className = "rte";
        wrap.innerHTML = toolbar();
        const area = document.createElement("div");
        area.className = "rte-area form-control";
        area.contentEditable = "true";
        area.setAttribute("role", "textbox");
        area.setAttribute("aria-multiline", "true");
        area.dataset.placeholder = textarea.placeholder || "";
        area.style.minHeight = `${(+textarea.rows || 5) * 1.7}em`;
        wrap.append(area);
        textarea.before(wrap);
        textarea.hidden = true;
        if (textarea.id) {
            document.querySelectorAll(`label[for="${textarea.id}"]`).forEach(l => l.addEventListener("click", () => area.focus()));
            area.setAttribute("aria-label", document.querySelector(`label[for="${textarea.id}"]`)?.textContent ?? "");
        }
        const value = textarea.value.trim();
        area.innerHTML = value.startsWith("<") ? value : value ? fromPlain(value, textarea.dataset.rich === "list") : "<p><br></p>";

        const bar = wrap.querySelector(".rte-toolbar");
        let saved = null;
        const colors = { color: "#c00000", highlight: "#ffff00" };

        // The selection, kept while the toolbar's lists and colour pickers have the focus.
        document.addEventListener("selectionchange", () => {
            const sel = getSelection();
            if (sel.rangeCount && area.contains(sel.getRangeAt(0).commonAncestorContainer)) { saved = sel.getRangeAt(0).cloneRange(); state(); }
        });
        function restore() {
            const sel = getSelection();
            // Still in the box (typing, a shortcut, a toolbar button that kept the focus): use the selection as it is.
            if (document.activeElement === area && sel.rangeCount && area.contains(sel.getRangeAt(0).commonAncestorContainer)) return;
            area.focus();
            if (!saved) return;
            sel.removeAllRanges();
            sel.addRange(saved);
        }
        function exec(cmd, val = null, css = true) {
            restore();
            document.execCommand("styleWithCSS", false, css);
            document.execCommand(cmd, false, val);
            sync();
        }
        function sync() {
            // Browsers sometimes put a new list inside the paragraph it came from; lists can't go there.
            area.querySelectorAll("p > ul, p > ol").forEach(l => {
                const p = l.parentElement;
                p.after(l);
                if (!p.textContent.trim() && !p.querySelector("img,br + *")) p.remove();
            });
            const empty = !area.textContent.trim() && !area.querySelector("li,hr");
            textarea.value = empty ? "" : area.innerHTML;
            area.classList.toggle("is-empty", empty);
            textarea.dispatchEvent(new Event("change", { bubbles: true }));
            if (document.activeElement === area) state();
        }

        // Wraps the selection in spans with the given styles, even across paragraphs: the browser
        // marks it with a made-up font, which is then swapped for the spans.
        function styleSelection(styles) {
            restore();
            if (getSelection().isCollapsed) return;
            document.execCommand("styleWithCSS", false, false);
            document.execCommand("fontName", false, MARK);
            const spans = [];
            area.querySelectorAll(`font[face="${MARK}"], span[style*="${MARK}"]`).forEach(f => {
                const span = document.createElement("span");
                Object.assign(span.style, styles);
                // Inner spans lose the same styles, so the new ones show.
                f.querySelectorAll("[style]").forEach(el => Object.keys(styles).forEach(k => el.style[k] = ""));
                while (f.firstChild) span.append(f.firstChild);
                f.replaceWith(span);
                spans.push(span);
            });
            // Swapping the elements loses the selection; select the same text again for the next step.
            if (spans.length) {
                const r = document.createRange();
                r.setStart(spans[0], 0);
                r.setEnd(spans.at(-1), spans.at(-1).childNodes.length);
                const sel = getSelection();
                sel.removeAllRanges();
                sel.addRange(r);
                saved = r.cloneRange();
            }
            sync();
        }

        // Paragraphs (or list items) the selection touches; bare text is made a paragraph first.
        function blocks() {
            restore();
            const blockOf = n => { for (let e = n.nodeType === 1 ? n : n.parentElement; e && e !== area; e = e.parentElement) if (e.matches(BLOCKS)) return e; return null; };
            let r = getSelection().getRangeAt(0);
            if (!blockOf(r.startContainer)) { document.execCommand("formatBlock", false, "p"); r = getSelection().getRangeAt(0); }
            // The innermost ones: a list item, not the paragraph around its list.
            const touched = [...area.querySelectorAll(BLOCKS)].filter(b => !b.querySelector(BLOCKS) && r.intersectsNode(b));
            const start = blockOf(r.startContainer);
            return touched.length ? touched : start ? [start] : [];
        }
        function styleBlocks(styles) {
            blocks().forEach(b => Object.assign(b.style, styles));
            sync();
        }

        function currentSizePt() {
            const sel = getSelection();
            const node = sel.rangeCount ? sel.getRangeAt(0).startContainer : area;
            const el = node.nodeType === 1 ? node : node.parentElement;
            return Math.round(parseFloat(getComputedStyle(el).fontSize) * 0.75 * 2) / 2;
        }
        function setSize(pt) { styleSelection({ fontSize: `${pt}pt` }); }

        // Change case: the selected characters themselves, as Word does.
        function changeCase(kind) {
            restore();
            const range = getSelection().getRangeAt(0);
            if (range.collapsed) return;
            const walker = document.createTreeWalker(area, NodeFilter.SHOW_TEXT);
            const parts = [];
            for (let n = walker.nextNode(); n; n = walker.nextNode()) {
                if (!range.intersectsNode(n)) continue;
                const start = n === range.startContainer ? range.startOffset : 0;
                const end = n === range.endContainer ? range.endOffset : n.length;
                if (end > start) parts.push({ n, start, end });
            }
            const whole = parts.map(p => p.n.data.slice(p.start, p.end)).join("");
            let out;
            switch (kind) {
                case "lower": out = whole.toLowerCase(); break;
                case "upper": out = whole.toUpperCase(); break;
                case "title": out = whole.toLowerCase().replace(/(^|[\s(\-"'“])(\p{L})/gu, (m, a, b) => a + b.toUpperCase()); break;
                case "toggle": out = [...whole].map(c => c === c.toUpperCase() ? c.toLowerCase() : c.toUpperCase()).join(""); break;
                default: out = whole.toLowerCase().replace(/(^\s*|[.!?]\s+)(\p{L})/gu, (m, a, b) => a + b.toUpperCase());
            }
            let i = 0;
            parts.forEach(p => {
                const len = p.end - p.start;
                p.n.data = p.n.data.slice(0, p.start) + out.slice(i, i + len) + p.n.data.slice(p.end);
                i += len;
            });
            const sel = getSelection();
            const r = document.createRange();
            r.setStart(parts[0].n, parts[0].start);
            r.setEnd(parts.at(-1).n, parts.at(-1).end);
            sel.removeAllRanges();
            sel.addRange(r);
            saved = r.cloneRange();
            sync();
        }

        // Lists: make one if the selection isn't in one of the right kind, then set its marker style.
        function list(tag, style) {
            restore();
            const inList = () => { const s = getSelection(); const n = s.rangeCount ? s.getRangeAt(0).startContainer : null; const e = n && (n.nodeType === 1 ? n : n.parentElement); return e?.closest("ul,ol"); };
            const current = inList();
            if (!current || current.tagName.toLowerCase() !== tag || !area.contains(current)) exec(tag === "ul" ? "insertUnorderedList" : "insertOrderedList");
            const l = inList();
            if (l && area.contains(l)) l.style.listStyleType = style;
            sync();
        }

        // Sort the selected paragraphs or list items by their text; again to reverse.
        function sort() {
            const items = blocks();
            if (items.length < 2) return;
            const parent = items[0].parentElement;
            const same = items.filter(b => b.parentElement === parent);
            const key = b => b.textContent.trim().toLocaleLowerCase();
            const asc = [...same].sort((a, b) => key(a).localeCompare(key(b), undefined, { numeric: true }));
            const already = asc.every((b, i) => b === same[i]);
            const order = already ? asc.reverse() : asc;
            const anchor = same.at(-1).nextSibling;
            order.forEach(b => parent.insertBefore(b, anchor));
            // Moving them loses the selection; keep the sorted lines selected for the next step (e.g. bullets).
            const r = document.createRange();
            r.setStartBefore(order[0].firstChild ?? order[0]);
            r.setEndAfter(order.at(-1).lastChild ?? order.at(-1));
            const sel = getSelection();
            sel.removeAllRanges();
            sel.addRange(r);
            saved = r.cloneRange();
            sync();
        }

        const effects = { shadow: "2px 2px 3px rgba(0,0,0,.45)", glow: "0 0 4px #ffd54a, 0 0 8px #ffd54a", outline: "-1px -1px 0 #333, 1px -1px 0 #333, -1px 1px 0 #333, 1px 1px 0 #333" };
        const borders = { bottom: ["borderBottom"], top: ["borderTop"], left: ["borderLeft"], right: ["borderRight"], all: ["borderTop", "borderRight", "borderBottom", "borderLeft"] };

        // Toolbar buttons mustn't take the focus, or the selection goes with it.
        bar.addEventListener("mousedown", e => { if (e.target.closest("button") && !e.target.closest("[data-bs-toggle]")) e.preventDefault(); });
        bar.addEventListener("click", e => {
            const b = e.target.closest("button");
            if (!b || b.dataset.bsToggle) return;
            const d = b.dataset;
            const toggle = b.closest(".dropdown-menu")?.previousElementSibling;
            if (toggle) bootstrap.Dropdown.getOrCreateInstance(toggle).hide();
            if (d.cmd) exec(d.cmd);
            else if (d.act === "grow" || d.act === "shrink") {
                const now = currentSizePt();
                const next = d.act === "grow" ? SIZES.find(s => s > now) ?? now : [...SIZES].reverse().find(s => s < now) ?? now;
                setSize(next);
            }
            else if (d.act === "clear") { exec("removeFormat"); exec("unlink"); blocks().forEach(x => x.removeAttribute("style")); sync(); }
            else if (d.act === "highlight") exec("hiliteColor", colors.highlight);
            else if (d.act === "color") exec("foreColor", colors.color);
            else if (d.act === "sort") sort();
            else if (d.act === "marks") { area.classList.toggle("show-marks"); b.classList.toggle("active"); }
            else if (d.case) changeCase(d.case);
            else if ("effect" in d) styleSelection({ textShadow: effects[d.effect] ?? "" });
            else if ("highlight" in d) { if (d.highlight) colors.highlight = d.highlight; paintBar("highlight", d.highlight || "transparent"); exec("hiliteColor", d.highlight || "transparent"); }
            else if ("color" in d) { if (d.color) colors.color = d.color; paintBar("color", d.color || "#000"); exec("foreColor", d.color || "#000000"); }
            else if (d.list) list(d.list, d.style);
            else if (d.spacing) styleBlocks({ lineHeight: d.spacing });
            else if ("shading" in d) styleBlocks({ backgroundColor: d.shading, padding: d.shading ? "2px 6px" : "" });
            else if ("border" in d) {
                const sides = ["borderTop", "borderRight", "borderBottom", "borderLeft"];
                blocks().forEach(x => {
                    if (!d.border) sides.forEach(s => x.style[s] = "");
                    else borders[d.border].forEach(s => x.style[s] = "1px solid #333");
                    x.style.padding = sides.some(s => x.style[s]) ? "2px 6px" : x.style.backgroundColor ? x.style.padding : "";
                });
                sync();
            }
        });
        const paintBar = (which, c) => { const el = bar.querySelector(`[data-bar="${which}"]`); if (el) el.style.background = c; };
        bar.querySelector("[data-color-pick]").addEventListener("input", e => { colors.color = e.target.value; paintBar("color", e.target.value); exec("foreColor", e.target.value); });
        bar.querySelector("[data-highlight-pick]").addEventListener("input", e => { colors.highlight = e.target.value; paintBar("highlight", e.target.value); exec("hiliteColor", e.target.value); });
        bar.querySelector("[data-shading-pick]").addEventListener("input", e => styleBlocks({ backgroundColor: e.target.value, padding: "2px 6px" }));
        bar.querySelector(".rte-font").addEventListener("change", e => { if (e.target.value) exec("fontName", e.target.value); });
        bar.querySelector(".rte-size").addEventListener("change", e => { if (e.target.value) setSize(+e.target.value); });

        // Which buttons are on, and the font and size, where the cursor is.
        const stateful = ["bold", "italic", "underline", "strikeThrough", "subscript", "superscript", "justifyLeft", "justifyCenter", "justifyRight", "justifyFull"];
        function state() {
            stateful.forEach(c => bar.querySelector(`[data-cmd="${c}"]`)?.classList.toggle("active", document.queryCommandState(c)));
            const sel = getSelection();
            if (!sel.rangeCount) return;
            const n = sel.getRangeAt(0).startContainer;
            const el = n.nodeType === 1 ? n : n.parentElement;
            const family = getComputedStyle(el).fontFamily.split(",")[0].replace(/["']/g, "").trim();
            bar.querySelector(".rte-font").value = FONTS.includes(family) ? family : "";
            const pt = currentSizePt();
            bar.querySelector(".rte-size").value = SIZES.includes(pt) ? String(pt) : "";
        }

        area.addEventListener("input", sync);
        area.addEventListener("keydown", e => {
            // Tab in a list moves the item a level down (Shift+Tab up), as in Word.
            if (e.key === "Tab" && getSelection().anchorNode?.parentElement?.closest("li")) {
                e.preventDefault();
                exec(e.shiftKey ? "outdent" : "indent");
            }
        });
        area.addEventListener("focus", () => { document.execCommand("defaultParagraphSeparator", false, "p"); });
        textarea.form?.addEventListener("submit", sync);
        sync();
    });
})();
