(() => {
    const form = document.querySelector('#nutrition-breaks');
    const list = document.querySelector('#break-list');
    const status = document.querySelector('#break-status');
    let original;
    let dates;

    function display() {
        list.replaceChildren();
        for (const date of dates) {
            const row = document.createElement('p');
            row.className = 'button-row';
            const remove = document.createElement('button');
            remove.className = 'button secondary';
            remove.textContent = 'Remove';
            remove.onclick = () => save(dates.filter(item => item !== date));
            const yearly = date.length === 5;
            const day = new Date((yearly ? '2000-' : '') + date + 'T12:00:00');
            const label = day.toLocaleDateString('en-GB', {day: 'numeric', month: 'short', year: yearly ? undefined : 'numeric'});
            row.append(yearly ? label + ' · Every year' : label, remove);
            list.append(row);
        }
        form.querySelector('button').disabled = false;
    }

    async function save(next) {
        if (form.inert || original === undefined) {
            return;
        }
        form.inert = list.inert = true;
        status.textContent = 'Saving…';
        try {
            const value = {dates: next};
            const response = await fetch('/Admin/api/nutrition-breaks', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    RequestVerificationToken: document.querySelector('#antiforgery-form input[name="__RequestVerificationToken"]').value
                },
                body: JSON.stringify({original, value})
            });
            if (!response.ok) {
                status.textContent = response.status === 409 ? 'Dates changed elsewhere. Reload before editing.' : 'Could not save dates. Reload to check.';
                return;
            }
            dates = next;
            original = value;
            display();
            status.textContent = 'Saved.';
            form.inert = list.inert = false;
        } catch {
            status.textContent = 'Save not confirmed. Reload to check.';
        }
    }

    form.onsubmit = event => {
        event.preventDefault();
        const key = form.elements.day.value;
        const date = form.elements.yearly.checked ? key.slice(5) : key;
        if (dates && !dates.includes(date)) {
            save([...dates, date]);
        } else {
            status.textContent = 'Already listed.';
        }
    };

    async function load() {
        try {
            const response = await fetch('/api/momentum-data', {cache: 'no-store'});
            if (!response.ok) {
                throw new Error();
            }
            original = (await response.json())['sunhed.nutrition-breaks.v1'] ?? null;
            dates = original?.dates ?? form.dataset.defaults.split(',');
            display();
        } catch {
            status.textContent = 'Unable to load nutrition days off. Reload to retry.';
        }
    }

    load();
})();
