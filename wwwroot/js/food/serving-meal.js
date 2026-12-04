import {FOOD_KEY, write} from '../core/storage.js';
import {nutritionSummary} from './ingredient-row.js?v=diary-units';
import {debounceSearch, resultButton, scaleNutrition, searchServings, servingNutrition} from './serving-data.js?v=my-servings';

export function setupServingMeal(dialog, picker, food, refresh) {
    const panel = dialog.querySelector('#serving-meal-panel');
    const sourcePicker = panel.querySelector('#serving-meal-picker');
    const search = panel.querySelector('#serving-meal-search');
    const results = panel.querySelector('#serving-meal-results');
    const form = panel.querySelector('form');
    const name = panel.querySelector('#serving-meal-name');
    const quantity = form.elements.namedItem('quantity');
    const notes = form.elements.namedItem('notes');
    const preview = panel.querySelector('#serving-meal-preview');
    const message = panel.querySelector('#serving-meal-message');
    const saveButton = form.querySelector('[type="submit"]');
    let servingId;
    let basis;
    let historical;
    let editing;
    let busy;
    let generation = 0;

    const load = debounceSearch(async current => {
        try {
            const servings = await searchServings(search.value);
            if (!current()) return;
            results.replaceChildren(...servings.filter(serving => serving.sourceName != null)
                .map(serving => resultButton(`${serving.name} · ${serving.weight} g`, () => select(serving.id))));
            if (!results.childElementCount) results.textContent = 'No available servings found.';
        } catch (error) {
            if (current()) results.textContent = error.message;
        }
    });

    function totals() {
        const count = quantity.valueAsNumber;
        if (!basis || !Number.isSafeInteger(count) || count < 1) return null;
        const values = {grams: basis.weight * count, ...scaleNutrition(basis, count)};
        return values.grams > 0 && Object.values(values).every(value => value === null || Number.isFinite(value)) ? values : null;
    }

    function update() {
        const values = totals();
        name.textContent = basis?.name ?? '';
        preview.textContent = values ? `${values.grams.toLocaleString('en-GB', {maximumSignificantDigits: 12})} g · ${nutritionSummary(values)}` : '';
        saveButton.disabled = busy || !values;
    }

    async function select(id) {
        if (busy) return;
        const current = ++generation;
        servingId = id;
        basis = null;
        message.textContent = 'Loading serving…';
        update();
        try {
            const value = await servingNutrition(id);
            if (current !== generation || !dialog.open) return;
            basis = value;
            message.textContent = '';
        } catch (error) {
            if (current !== generation || !dialog.open) return;
            message.textContent = error.message;
        }
        update();
    }

    function hide() {
        generation++;
        load(null);
        panel.hidden = true;
    }

    function open(item = null, edit = false) {
        hide();
        panel.hidden = false;
        historical = item;
        editing = edit;
        busy = false;
        servingId = null;
        basis = item?.servingBasis ?? null;
        sourcePicker.hidden = Boolean(item);
        form.reset();
        quantity.value = item?.servingQuantity ?? 1;
        notes.value = item?.notes ?? '';
        saveButton.textContent = edit ? 'Save changes' : 'Save meal';
        search.value = '';
        results.replaceChildren();
        message.textContent = '';
        update();
        if (!item) load(0);
    }

    search.addEventListener('input', () => {
        results.replaceChildren();
        load();
    });
    quantity.addEventListener('input', update);
    panel.querySelector('#cancel-serving-meal').addEventListener('click', () => dialog.close());
    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (busy || !totals()) return;
        const current = generation;
        const date = editing ? historical.date : picker.value;
        const entryId = editing ? historical.id : crypto.randomUUID();
        busy = true;
        message.textContent = '';
        update();
        try {
            if (!historical) {
                const value = await servingNutrition(servingId);
                if (current !== generation || !dialog.open) return;
                basis = value;
            }
            const values = totals();
            if (!values) throw new Error('Enter a valid number of servings.');
            const entries = food();
            if (editing && !entries.some(entry => entry.id === entryId)) {
                throw new Error('This entry is no longer in the diary.');
            }
            const item = {
                id: entryId, date, name: basis.name, type: 'food', unit: 'g', notes: notes.value.trim(),
                servingBasis: basis, servingQuantity: quantity.valueAsNumber, ...values
            };
            write(FOOD_KEY, editing ? entries.map(entry => entry.id === entryId ? item : entry) : [...entries, item]);
            dialog.close();
            refresh();
        } catch (error) {
            if (current === generation && dialog.open) message.textContent = error.message;
        } finally {
            if (current === generation) {
                busy = false;
                update();
            }
        }
    });

    return {open, hide};
}
