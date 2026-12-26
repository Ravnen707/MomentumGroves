import {libraryRequest} from './serving-data.js?v=my-servings';

export function setupLibraryPages({library, search, list, more, status, counter, append}) {
    let timer;
    let request;
    let page = 0;
    let total;
    let nextId;
    const displayed = new Set();
    const label = more.textContent.trim();

    async function load() {
        if (request) return;
        const current = new AbortController();
        request = current;
        more.disabled = true;
        const params = new URLSearchParams({page: page + 1, q: search.value});
        try {
            const result = await libraryRequest(`/api/library/${library}/paged?${params}`, {signal: current.signal});
            if (current.signal.aborted) return;

            // A changed boundary can skip rows even when none of the new IDs are duplicates.
            const shifted = nextId != null && result.items[0]?.id !== nextId;
            if (page && (shifted || result.total !== total || result.items.some(item => displayed.has(item.id)))) {
                return reload();
            }

            append(result.items);
            for (const item of result.items) displayed.add(item.id);
            page++;
            total = result.total;
            nextId = result.nextId;
            if (counter) counter.textContent = `Showing ${displayed.size} of ${total} saved foods`;
            more.hidden = !result.hasMore;
            more.textContent = label;
            return true;
        } catch (error) {
            if (current.signal.aborted) return;
            status.textContent = error.message;
            more.textContent = 'Retry';
            more.hidden = false;
        } finally {
            if (request === current) {
                request = null;
                more.disabled = false;
            }
        }
    }

    function reset() {
        clearTimeout(timer);
        request?.abort();
        request = null;
        page = 0;
        displayed.clear();
        list.replaceChildren();
        if (counter) counter.textContent = '';
        status.textContent = '';
        more.hidden = true;
    }

    function reload() {
        reset();
        return load();
    }

    search.addEventListener('input', () => {
        reset();
        timer = setTimeout(load, 250);
    });
    more.addEventListener('click', () => {
        status.textContent = '';
        load();
    });
    return reload;
}
