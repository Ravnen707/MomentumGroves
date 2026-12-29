import {describeIngredient, nutritionTotals, portion, portionNutrition} from "../tracking/nutrition-runtime.js";
import {saveDialog} from "../modals/save-dialog.js";
import {parseDecimal} from "../core/utils.js";
import {ingredientRow, nutritionSummary} from "./ingredient-row.js?v=meal-edit";
import {bindNutritionInputs, readNutrition, showMeasurement} from "./nutrition-inputs.js";

export const openEntryEditor = (() => {
    'use strict';

    const dialog = document.querySelector('#edit-meal-dialog');
    if (!dialog) {
        return;
    }

    const form = document.querySelector('#edit-meal-form');
    bindNutritionInputs(form);
    const ingredientList = document.querySelector('#edit-meal-ingredient-list');
    const message = document.querySelector('#edit-meal-message');
    const nutrientKeys = ['kcal', 'protein', 'carbs', 'fat', 'fiber'];
    const numericKeys = ['grams', ...nutrientKeys];
    const input = key => form.elements.namedItem(key);
    let original = null;
    let save = null;
    let ingredientItems = [];
    let editingIngredients = false;
    let totalBasis = null;
    const editedNutrients = new Set();

    const close = () => dialog.close();
    document.querySelector('#close-edit-meal').addEventListener('click', close);
    document.querySelector('#cancel-edit-meal').addEventListener('click', close);

    function ingredientPer100(item, key) {
        if (item.per100g && item.per100g[key] != null) {
            return Number(item.per100g[key]);
        }
        if (item[key] == null) {
            return null;
        }
        const grams = Number(item.grams);
        return grams > 0 ? portion(item[key], 100, grams) : null;
    }

    function ingredientTotals() {
        const grams = ingredientItems.reduce((sum, item) => sum + Number(item.grams) * (item.diaryWeightFactor ?? 1),
            0);
        return {grams, ...nutritionTotals(ingredientItems.map(item => portionNutrition(item.per100g, item.grams)))};
    }

    function showTotals(totals) {
        input('grams').value = totals.grams;
        for (const key of nutrientKeys) showMeasurement(input(key), totals[key] ?? null);
    }

    function updateFromIngredients() {
        editingIngredients = true;
        const totals = ingredientTotals();
        showTotals(totals);
        input('ingredients').value = ingredientItems.map(describeIngredient).join(', ');
        message.textContent = '';
    }

    function renderIngredients() {
        ingredientList.replaceChildren();
        const items = ingredientItems.length ? ingredientItems : [{
            ...original, unit: original.type === 'drink' ? 'ml' : 'g'
        }];
        for (const [index, ingredient] of items.entries()) {
            const nutritionFor = grams => portionNutrition(ingredient.per100g, grams);
            const remove = ingredientItems.length > 1 ? () => {
                ingredientItems.splice(index, 1);
                updateFromIngredients();
                renderIngredients();
            } : null;
            const {row, amount, nutrition} = ingredientRow({
                ...ingredient, ...(ingredientItems.length ? nutritionFor(ingredient.grams) : {})
            }, remove);
            function updateAmount() {
                const value = parseDecimal(amount.value);
                const valid = Number.isFinite(value) && value > 0;
                amount.setCustomValidity(valid ? '' : 'Enter an amount greater than 0.');
                if (!valid) return;

                if (ingredientItems.length) {
                    ingredient.grams = value;
                    updateFromIngredients();
                    nutrition.textContent = nutritionSummary(nutritionFor(value));
                } else {
                    if (!totalBasis) {
                        amount.setCustomValidity('Correct the nutrition values first.');
                        return;
                    }
                    const totals = {grams: value, ...portionNutrition(totalBasis, value, totalBasis.grams)};
                    for (const key of nutrientKeys) {
                        if (!editedNutrients.has(key) && original.per100ml?.[key] != null) {
                            totals[key] = portion(original.per100ml[key], value);
                        }
                    }
                    showTotals(totals);
                    nutrition.textContent = nutritionSummary(totals);
                }
                message.textContent = '';
            }
            amount.addEventListener('input', updateAmount);
            if (!ingredientItems.length) {
                for (const key of nutrientKeys) {
                    input(key).oninput = () => {
                        editedNutrients.add(key);
                        const values = readNutrition(form, true);
                        totalBasis = values && {grams: Number(input('grams').value), ...values};
                        nutrition.textContent = totalBasis ? nutritionSummary(totalBasis) : 'Check nutrition values.';
                        if (totalBasis && amount.validity.customError) updateAmount();
                    };
                }
            }
            ingredientList.append(row);
        }
    }

    function open(item, callback) {
        if (item.type === 'drink') item = {...item, grams: item.ml ?? item.grams, unit: 'ml'};
        original = item;
        save = callback;
        editingIngredients = false;
        editedNutrients.clear();
        form.reset();
        for (const key of ['name', 'notes', 'ingredients']) input(key).value = item[key] ?? '';
        showTotals(item);
        for (const key of nutrientKeys) input(key).oninput = null;
        ingredientItems = item.type !== 'drink' && Array.isArray(item.ingredientItems)
            ? item.ingredientItems.map(entry => ({...entry, per100g: Object.fromEntries(nutrientKeys.map(key =>
                [key, ingredientPer100(entry, key)]))}))
            : [];
        totalBasis = Object.fromEntries(numericKeys.map(key => [key, item[key]]));
        for (const key of nutrientKeys) input(key).readOnly = ingredientItems.length > 0;
        input('ingredients').readOnly = ingredientItems.length > 0;
        document.querySelector('#edit-meal-details').open = false;
        renderIngredients();
        message.textContent = '';
        dialog.showModal();
        input('name').focus();
    }

    function readMealValues() {
        const grams = Number(input('grams').value);
        const nutrition = readNutrition(form, true);
        if (!nutrition || !Number.isFinite(grams) || grams <= 0) {
            message.textContent = 'Check the amount and nutritional values.';
            return null;
        }
        return {grams, ...nutrition};
    }

    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (!original || !save || !form.reportValidity()) {
            return;
        }
        const values = readMealValues();
        if (!values) return;
        const name = input('name').value.trim();
        if (!name) {
            message.textContent = 'Enter a name.';
            input('name').focus();
            return;
        }
        const updated = {
            ...values, name,
            notes: input('notes').value.trim(),
            ingredients: input('ingredients').value.trim()
        };
        const drink = original.type === 'drink';
        const basisKey = drink ? 'per100ml' : 'per100g';
        if (drink) Object.assign(updated, {ml: values.grams, unit: 'ml'});
        if (values.grams !== original.grams || nutrientKeys.some(key => values[key] !== (original[key] ?? null))) {
            const basis = portionNutrition(values, 100, values.grams);
            for (const key of nutrientKeys) {
                if (drink && original.per100ml?.[key] != null && !editedNutrients.has(key)) {
                    basis[key] = original.per100ml[key];
                }
            }
            if (Object.values(basis).some(value => value != null && !Number.isFinite(value))) {
                message.textContent = 'Check the amount and nutritional values.';
                return;
            }
            updated[basisKey] = basis;
        }
        if (editingIngredients) {
            updated.ingredientItems = ingredientItems.map(item => ({...item, ...portionNutrition(item.per100g, item.grams)}));
        }
        const submit = form.querySelector('[type="submit"]');
        await saveDialog(dialog, submit, message, report => save(updated, report));
    });
    return open;
})();
