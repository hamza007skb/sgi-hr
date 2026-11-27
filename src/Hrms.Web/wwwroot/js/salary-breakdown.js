// The Salary tab of the employee form: a live breakdown of what the salary comes to in a full month.
// Every amount box shows a figure and can be changed; the totals, tax and net pay follow as you type.
// A box that's typed in becomes the employee's own figure (it gets a name, so it's saved, and is
// highlighted); one left alone follows its pay component's rule.
// Where the earnings worked out from the gross add up to it (basic, house rent and a balancing
// allowance), they move together: changing one keeps the others as they show and sets the gross to
// what they add up to, rather than the balancing rule quietly taking the difference back. Typing a
// new gross works them out from it again. Where they don't (an allowance as a share of basic, paid on
// top), a changed figure is simply the employee's own and the rules follow it. "Formula" puts every amount that has a rule back to it; own fixed figures (fuel…) stay.
(() => {
    const box = document.getElementById("salaryBreakdown");
    if (!box) return;
    const form = box.closest("form");
    const fmt = v => Number(v || 0).toLocaleString(undefined, { maximumFractionDigits: 2 });
    const raw = v => String(Math.round((Number(v) || 0) * 100) / 100);
    const out = name => document.querySelectorAll(`[data-out="${name}"]`);
    const set = (name, value) => out(name).forEach(el => { el.textContent = value; });
    const amounts = [...box.querySelectorAll("[data-amount]")];
    const editable = amounts.filter(i => !i.readOnly);
    const split = editable.filter(i => i.dataset.split);
    const value = sel => form.querySelector(sel);
    const gross = value("#GrossSalary");
    const basis = () => [...form.querySelectorAll("[data-role=basis]")].find(i => i.checked || i.type === "hidden")?.value ?? "Individual";

    const isOwn = i => i.dataset.own === "1";
    const setOwn = (i, own) => {
        if (own) i.name = `SalaryAmounts[${i.dataset.amount}]`; else i.removeAttribute("name");
        i.classList.toggle("salary-own", own);
        i.dataset.own = own ? "1" : "";
        i.title = own ? "This employee's own figure. Clear it, or use Formula, to go back to the rule." : "By the rule. Type to give this employee their own figure.";
    };
    editable.forEach(i => { i.dataset.own = i.value.trim() !== "" ? "1" : ""; });

    const splitSum = () => split.reduce((sum, x) => sum + (Number(x.value) || 0), 0);
    // Whether the split, as last shown, came to the gross: set after each breakdown.
    let balanced = false;

    let timer, seq = 0;
    async function refresh() {
        const data = new FormData();
        const token = value("input[name=__RequestVerificationToken]");
        if (token) data.append("__RequestVerificationToken", token.value);
        data.append("basis", basis());
        if (basis() === "PayScale") {
            const stage = value("#SalaryStage")?.value;
            if (!stage) return blank("Choose the grade and stage to see the breakdown.");
            data.append("gradeId", value("#GradeId")?.value ?? "");
            data.append("stage", stage);
        } else {
            if (!gross?.value) return blank("Enter the monthly gross to see the breakdown.");
            data.append("grossSalary", gross.value);
            if (value("#GradeId")?.value) data.append("gradeId", value("#GradeId").value);
        }
        editable.filter(isOwn).forEach(i => data.append(`fixedAmounts[${i.dataset.amount}]`, i.value));
        data.append("eobiMember", value("#AllowEobi")?.checked ? "true" : "false");
        data.append("providentFundMember", value("#AllowProvidentFund")?.checked ? "true" : "false");

        const mine = ++seq;
        let r, ok;
        try {
            const res = await fetch(box.dataset.previewUrl, { method: "POST", body: data });
            ok = res.ok;
            r = await res.json();
        } catch { ok = false; r = { error: "The breakdown couldn't be worked out just now." }; }
        if (mine !== seq) return; // a newer request has gone out
        if (!ok) return blank(r.error || "The breakdown couldn't be worked out.", true);

        const byComponent = new Map(r.lines.filter(l => l.componentId != null).map(l => [l.componentId, l.amount]));
        amounts.forEach(i => {
            if (isOwn(i)) return;
            const v = byComponent.get(Number(i.dataset.amount)) ?? 0;
            if (i.readOnly) i.value = fmt(v);
            // A box being retyped stays empty until the person types (the rule's figure shows faintly meanwhile).
            else if (i === document.activeElement && i.value === "") i.placeholder = fmt(v);
            else i.value = raw(v);
        });
        balanced = basis() === "Individual" && !!gross?.value && split.length > 1 && Math.abs(splitSum() - Number(gross.value)) <= 1;
        set("total", fmt(r.totalEarnings));
        set("earnings", fmt(r.totalEarnings));
        set("taxable", fmt(r.taxableIncome));
        set("liability", fmt(r.annualTax));
        set("tax", fmt(r.incomeTax));
        set("deductions", fmt(r.totalDeductions));
        set("net", fmt(r.netPay));
        const notes = [...(r.warnings || [])];
        if (r.employerContributions > 0) notes.unshift(`Employer contributions on top: ${fmt(r.employerContributions)}.`);
        out("message").forEach(el => { el.className = "small mt-2 " + (r.warnings?.length ? "text-warning-emphasis" : "text-muted"); el.textContent = notes.join(" "); });
    }

    function blank(message, isError) {
        ["total", "earnings", "taxable", "liability", "tax", "deductions", "net"].forEach(n => set(n, "—"));
        amounts.forEach(i => { if (!isOwn(i)) { i.value = ""; if (!i.readOnly) i.placeholder = "by rule"; } });
        out("message").forEach(el => { el.className = "small mt-2 " + (isError ? "text-danger" : "text-muted"); el.textContent = message; });
    }

    const later = () => { clearTimeout(timer); timer = setTimeout(refresh, 300); };

    editable.forEach(i => i.addEventListener("input", () => {
        const typed = i.value.trim() !== "";
        setOwn(i, typed); // cleared: back to the rule
        if (typed && i.dataset.split && balanced) {
            // The split of the gross becomes the employee's own: the others keep what they show…
            split.forEach(x => { if (!isOwn(x) && x.value !== "") setOwn(x, true); });
            // …and the gross is what it adds up to. (Set directly, so it doesn't count as typing a new gross.)
            gross.value = raw(splitSum());
        }
        later();
    }));

    // A new gross: its split is worked out from it again. Own fixed figures and deductions stay.
    gross?.addEventListener("input", () => { split.forEach(x => setOwn(x, false)); later(); });

    box.querySelector("[data-formula]")?.addEventListener("click", () => {
        editable.filter(i => i.dataset.rule).forEach(i => setOwn(i, false));
        refresh();
    });
    ["#GrossSalary", "#SalaryStage", "#GradeId", "#AllowEobi", "#AllowProvidentFund"].forEach(sel => value(sel)?.addEventListener("change", later));
    ["#SalaryStage", "#GradeId"].forEach(sel => value(sel)?.addEventListener("input", later));
    form.querySelectorAll("[data-role=basis]").forEach(i => i.addEventListener("change", later));

    refresh();
})();
