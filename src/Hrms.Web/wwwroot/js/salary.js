// Salary fields, used on the employee form and the salary page.
// A box marked data-salary holds either an agreed gross ("Individual") or a grade + stage on its
// pay scale ("PayScale"). The stage list shows the basic pay of every stage, and choosing a new
// grade (a promotion) starts at the lowest stage that doesn't cut the current basic pay.
(() => {
    const fmt = v => Number(v).toLocaleString(undefined, { maximumFractionDigits: 2 });

    document.querySelectorAll("[data-salary]").forEach(box => {
        const grades = JSON.parse(box.dataset.grades || "[]");
        const gradeSelect = box.dataset.gradeSelect ? document.querySelector(box.dataset.gradeSelect) : box.querySelector("[data-role=grade]");
        const stageSelect = box.querySelector("[data-role=stage]");
        const basisInputs = [...box.querySelectorAll("[data-role=basis]")];
        const hint = box.querySelector("[data-role=hint]");
        const currentBasic = Number(box.dataset.currentBasic || 0);
        const initialStage = box.dataset.stage ?? "";

        const basis = () => basisInputs.find(i => i.checked || i.type === "hidden")?.value ?? "Individual";
        const grade = () => grades.find(g => String(g.id) === String(gradeSelect?.value));
        const onScale = g => g && g.increment > 0;
        const basicAt = (g, s) => Math.min(g.minimum + s * g.increment, g.maximum);
        const stageFor = (g, amount) => amount <= g.minimum ? 0 : Math.min(g.stages, Math.ceil((amount - g.minimum) / g.increment));

        function fillStages(choose) {
            if (!stageSelect) return;
            const g = grade();
            stageSelect.innerHTML = "";
            if (!onScale(g)) {
                stageSelect.add(new Option(g ? `${g.name} has no pay scale yet` : "Choose a grade first", ""));
                stageSelect.disabled = true;
                return;
            }
            stageSelect.disabled = false;
            for (let s = 0; s <= g.stages; s++) stageSelect.add(new Option(`Stage ${s}: ${fmt(basicAt(g, s))}${s === g.stages ? " (maximum)" : ""}`, s));
            stageSelect.value = String(Math.min(Number(choose) || 0, g.stages));
        }

        function refresh() {
            const b = basis();
            box.querySelectorAll("[data-show]").forEach(el => { el.hidden = el.dataset.show !== b; });
            // Hidden fields must not post: an old gross shouldn't ride along with a pay-scale salary.
            box.querySelectorAll("[data-show] input, [data-show] select").forEach(el => {
                if (el !== gradeSelect) el.disabled = el.closest("[data-show]").hidden || (el === stageSelect && !onScale(grade()));
            });
            // Fixed amounts fall back to the grade's standard allowance on a pay scale.
            const g = grade();
            box.closest("form")?.querySelectorAll("[data-component]").forEach(i => {
                const standard = b === "PayScale" ? g?.allowances?.[i.dataset.component] : undefined;
                i.placeholder = standard != null ? `${fmt(standard)} (grade)` : i.dataset.default;
            });
        }

        gradeSelect?.addEventListener("change", () => {
            const g = grade();
            const stage = onScale(g) && currentBasic > 0 ? stageFor(g, currentBasic) : 0;
            fillStages(stage);
            if (hint) hint.textContent = onScale(g) && currentBasic > 0
                ? `Stage ${stage} keeps basic pay at or above the current ${fmt(currentBasic)}.`
                : "";
            refresh();
            box.dispatchEvent(new Event("input", { bubbles: true }));
        });
        basisInputs.forEach(i => i.addEventListener("change", refresh));

        fillStages(initialStage);
        refresh();
    });
})();
