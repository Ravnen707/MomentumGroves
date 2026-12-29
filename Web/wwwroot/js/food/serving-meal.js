import {wholeServings, portionNutrition, resolveNutrition} from '../tracking/nutrition-runtime.js';
import {formatNutritionInput, bindNutritionInputs, readNutrition, nutritionField, nutritionFields, showMeasurement} from './nutrition-inputs.js?v=manual-ingredients';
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
    let editing;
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

    bindNutritionInputs(form);

    function currentItem() {
        if (!basis) return null;
        const nutrition = readNutrition(form, Boolean(editing));
        return nutrition && servingMealItem({...basis, ...nutrition}, quantity.valueAsNumber, true);
    }

    function update() {
        const values = currentItem();
        panel.hidden = !basis;
        name.textContent = basis?.name ?? '';
        preview.textContent = values ? `${values.grams.toLocaleString('en-GB', {maximumSignificantDigits: 12})} ${values.unit} · ${nutritionSummary(values, formatNutritionInput)}` : '';
        if (basis && !values) preview.textContent = 'Check the number of servings and nutrition values.';
        saveButton.disabled = !values;
    }

    function edit(item) {
        open();
        editing = item;
        basis = {...item.servingBasis, name: item.name, unit: item.unit};
        quantity.value = item.servingQuantity;
        for (const key of nutritionFields) showMeasurement(nutritionField(form, key), basis[key] ?? null);
        form.querySelector('details').open = true;
        saveButton.textContent = 'Update item';
        update();
    }

    async function select(id) {
        clearSelection();
        const current = ++generation;
        basis = null;
        message.textContent = 'Loading serving…';
        update();
        try {
            const value = await servingNutrition(id);
            if (current !== generation || !dialog.open) return;
            basis = value;
            for (const key of nutritionFields) showMeasurement(nutritionField(form, key), value[key] ?? null);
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
        editing = null;
        saveButton.textContent = 'Add to meal';
        form.reset();
        form.querySelector("details").open = false;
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
    form.addEventListener('input', update);
    panel.querySelector('#cancel-serving-meal').addEventListener('click', () => {
        clearSelection();
        search.focus();
    });
    form.addEventListener('submit', event => {
        event.preventDefault();
        const item = currentItem();
        if (!item) {
            message.textContent = 'Enter a valid number of servings.';
            return;
        }
        const action = editing ? 'updated' : 'added';
        addToMeal(item, editing);
        clearSelection();
        load(null);
        search.value = '';
        results.replaceChildren();
        message.textContent = `${item.name} ${action}. Search for another serving or choose a different source.`;
        search.focus();
    });

    return {open, hide, edit, isEditing: item => editing === item, hasSelection: () => Boolean(basis)};
}
