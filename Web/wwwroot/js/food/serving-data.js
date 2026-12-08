const endpoint = '/api/library/servings';
const nutrientKeys = ['kcal', 'protein', 'carbs', 'fat', 'fiber'];

export function scaleNutrition(source, ratio) {
    return Object.fromEntries(nutrientKeys.map(key => [key, source[key] == null ? null : source[key] * ratio]));
}

export async function libraryRequest(url, options = {}) {
    const response = await fetch(url, {cache: 'no-store', ...options});
    if (response.status === 204) return;
    if (!response.ok) {
        const error = await response.json().catch(() => null);
        throw new Error(error?.message ?? 'The library request failed.');
    }
    return response.json();
}

export function searchServings(query) {
    return libraryRequest(endpoint + '?q=' + encodeURIComponent(query.trim()));
}

export function servingNutrition(id) {
    return libraryRequest(endpoint + '/' + id + '/nutrition');
}

export function saveServing(id, definition) {
    return libraryRequest(id == null ? endpoint : endpoint + '/' + id, {
        method: id == null ? 'POST' : 'PUT',
        headers: {'Content-Type': 'application/json'},
        body: JSON.stringify(definition)
    });
}

export function deleteServing(id) {
    return libraryRequest(endpoint + '/' + id, {method: 'DELETE'});
}

export function resultButton(text, handler) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'drink-result';
    button.textContent = text;
    button.addEventListener('click', handler);
    return button;
}

export function debounceSearch(callback) {
    let timer;
    let generation = 0;
    return (delay = 250) => {
        clearTimeout(timer);
        const current = ++generation;
        if (delay === null) return;
        timer = setTimeout(() => callback(() => current === generation), delay);
    };
}
