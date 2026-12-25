const tracker = document.querySelector("[data-applications]");
const applicationDialog = document.querySelector(".application-dialog");

if (tracker && applicationDialog) {
    const storageKey = "role-radar-applications-v1";
    const resultLinks = [...document.querySelectorAll("[data-open-job]")];
    const emptyState = document.querySelector("[data-application-empty]");
    const countLabel = document.querySelector("[data-application-count]");
    const storageWarning = document.querySelector("[data-tracking-error]");
    const dialogJob = applicationDialog.querySelector("#application-job");
    const dateFormat = new Intl.DateTimeFormat("en", { dateStyle: "medium" });
    const labels = { opened: "Link opened", "not-applied": "Not applied yet", applied: "Applied" };
    let activeUrl;
    let records = new Map();

    function safeUrl(value) {
        try {
            const url = new URL(value);
            return url.protocol === "https:" && !url.username && !url.password ? url.href : null;
        } catch {
            return null;
        }
    }

    function readRecords() {
        try {
            const entries = JSON.parse(localStorage.getItem(storageKey) ?? "[]");
            if (!Array.isArray(entries)) return new Map();
            return new Map(entries.filter(entry => entry && safeUrl(entry.url) &&
                typeof entry.title === "string" && typeof entry.company === "string" &&
                typeof entry.source === "string" && Object.hasOwn(labels, entry.status) &&
                Number.isFinite(entry.openedAt)).map(entry => [entry.url, entry]));
        } catch {
            return null;
        }
    }

    function update(url, changes) {
        const latest = readRecords() ?? records;
        latest.set(url, { ...latest.get(url), ...changes });
        records = latest;
        try {
            localStorage.setItem(storageKey, JSON.stringify([...records.values()]));
        } catch {
            storageWarning.textContent = "This browser could not save the tracker. Changes are available only on this page.";
            storageWarning.hidden = false;
        }
        render();
    }

    function statusText(record) {
        return record.status === "opened" ? labels.opened : `${labels.opened} · ${labels[record.status]}`;
    }

    function openQuestion(record) {
        activeUrl = record.url;
        dialogJob.textContent = [record.title, record.company].filter(Boolean).join(" · ");
        if (!applicationDialog.open) applicationDialog.showModal();
    }

    function registerOpen(link) {
        const url = safeUrl(link.href);
        if (!url) return;
        const card = link.closest(".job-card");
        const previous = (readRecords() ?? records).get(url);
        update(url, {
            url,
            title: card.querySelector("h3").textContent.trim(),
            company: card.querySelector(".employer").textContent.trim(),
            source: card.dataset.jobSource,
            status: previous?.status ?? "opened",
            openedAt: Date.now()
        });
        openQuestion(records.get(url));
    }

    function element(tag, className, value) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (value) node.textContent = value;
        return node;
    }

    function render() {
        const ordered = [...records.values()].sort((first, second) => second.openedAt - first.openedAt);
        emptyState.hidden = ordered.length > 0;
        countLabel.hidden = ordered.length === 0;
        const appliedCount = ordered.filter(record => record.status === "applied").length;
        countLabel.textContent = `${appliedCount} applied · ${ordered.length} opened`;

        const rows = ordered.map(record => {
            const row = element("li", "job-card tracked-job");
            const details = element("div", "job-card-content");
            details.append(element("h3", "", record.title));
            const meta = [record.company, record.source, `Opened ${dateFormat.format(record.openedAt)}`];
            if (record.status === "applied" && Number.isFinite(record.appliedAt)) {
                meta.push(`Applied ${dateFormat.format(record.appliedAt)}`);
            }
            details.append(element("p", "employer", meta.filter(Boolean).join(" · ")));

            const actions = element("div", "tracked-actions");
            actions.dataset.applicationStatus = record.status;
            actions.append(element("span", "tracking-status", statusText(record)));
            const original = element("a", "button button-outline", "Open listing ↗");
            original.href = safeUrl(record.url);
            original.target = "_blank";
            original.rel = "noopener noreferrer";
            original.addEventListener("click", () => update(record.url, { openedAt: Date.now() }));
            const change = element("button", "button button-outline", "Update status");
            change.type = "button";
            change.addEventListener("click", () => openQuestion(record));
            actions.append(original, change);
            row.append(details, actions);
            return row;
        });
        tracker.replaceChildren(...rows);

        for (const link of resultLinks) {
            const label = link.closest(".job-card").querySelector("[data-job-status]");
            const record = records.get(safeUrl(link.href));
            label.hidden = !record;
            label.textContent = record ? statusText(record) : "";
            label.parentElement.dataset.applicationStatus = record?.status ?? "";
        }
    }

    for (const link of resultLinks) {
        link.addEventListener("click", () => registerOpen(link));
        link.addEventListener("auxclick", event => {
            if (event.button === 1) registerOpen(link);
        });
    }

    applicationDialog.querySelector("form").addEventListener("submit", event => {
        const status = event.submitter?.value;
        if (!activeUrl || (status !== "applied" && status !== "not-applied")) return;
        const current = records.get(activeUrl);
        update(activeUrl, { status, appliedAt: status === "applied" ? current?.appliedAt ?? Date.now() : null });
    });

    window.addEventListener("storage", event => {
        if (event.key !== storageKey && event.key !== null) return;
        records = readRecords() ?? records;
        render();
    });

    records = readRecords() ?? records;
    render();
}
