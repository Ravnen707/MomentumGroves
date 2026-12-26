import {wholeServings, portionNutrition, resolveNutrition} from '../tracking/nutrition-runtime.js';
import {formatNutritionInput} from './nutrition-inputs.js?v=manual-ingredients';
import {nutritionSummary} from './ingredient-row.js?v=diary-units';
import {debounceSearch, resultButton, searchServings, servingNutrition} from './serving-data.js?v=my-servings';

export function servingMealItem(basis, count, historical = false) {
    if (!basis || !wholeServings(count)) return null;
    if (!historical) {
        const nutrition = resolveNutrition(['kcal', 'protein', 'carbs', 'fat', 'fiber'].map(key => String(basis[key] ?? '')));
        if (!nutrition) return null;
        basis = {...basis, ...nutrition};
    }
    const values = {grams: basis.weight * count, ...portionNutrition(basis, count, 1)};
    if (values.grams <= 0 || !Object.values(values).every(value => value === null || Number.isFinite(value))) return null;
    return {name: basis.name, unit: basis.unit ?? 'g', servingBasis: basis, servingQuantity: count, ...values};
}

export function setupServingMeal(dialog, addToMeal) {
    const panel = dialog.querySelector('#serving-meal-panel');
    const picker = dialog.querySelector('#serving-meal-picker');
    const search = picker.querySelector('#serving-meal-search');
    const results = picker.querySelector('#serving-meal-results');
    const form = panel.querySelector('form');
    const name = panel.querySelector('#serving-meal-name');
    const quantity = form.elements.namedItem('quantity');
    const preview = panel.querySelector('#serving-meal-preview');
    const message = picker.querySelector('#serving-meal-message');
    const saveButton = form.querySelector('[type="submit"]');
    let basis;
    let generation = 0;

    const load = debounceSearch(async current => {
        try {
            const servings = await searchServings(search.value);
            if (!current()) return;
            results.replaceChildren(...servings.filter(serving => serving.sourceName != null)
                .map(serving => resultButton(`${serving.name} · ${serving.weight} ${serving.unit}`, () => select(serving.id))));
            message.textContent = results.childElementCount ? '' : 'No available servings found.';
        } catch (error) {
            if (current()) message.textContent = error.message;
        }
    });

    function update() {
        const values = servingMealItem(basis, quantity.valueAsNumber);
        panel.hidden = !basis;
        name.textContent = basis?.name ?? '';
        preview.textContent = values ? `${values.grams.toLocaleString('en-GB', {maximumSignificantDigits: 12})} ${values.unit} · ${nutritionSummary(values, formatNutritionInput)}` : '';
        saveButton.disabled = !values;
    }

    async function select(id) {
        const current = ++generation;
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
        load(null);
        picker.hidden = true;
        clearSelection();
    }

    function clearSelection() {
        generation++;
        basis = null;
        form.reset();
        message.textContent = '';
        update();
    }

    function open() {
        hide();
        picker.hidden = false;
        search.value = '';
        results.replaceChildren();
        search.focus();
    }

    search.addEventListener('input', () => {
        results.replaceChildren();
        const query = search.value.trim();
        if (query.length < 2) {
            load(null);
            message.textContent = query ? 'Enter at least 2 characters.' : '';
            return;
        }
        message.textContent = 'Searching…';
        load();
    });
    quantity.addEventListener('input', update);
    panel.querySelector('#cancel-serving-meal').addEventListener('click', () => {
        clearSelection();
        search.focus();
    });
    form.addEventListener('submit', event => {
        event.preventDefault();
        const item = servingMealItem(basis, quantity.valueAsNumber);
        if (!item) {
            message.textContent = 'Enter a valid number of servings.';
            return;
        }
        addToMeal(item);
        clearSelection();
        load(null);
        search.value = '';
        results.replaceChildren();
        message.textContent = `${item.name} added. Search for another serving or choose a different source.`;
        search.focus();
    });

    return {open, hide, hasSelection: () => Boolean(basis)};
}
