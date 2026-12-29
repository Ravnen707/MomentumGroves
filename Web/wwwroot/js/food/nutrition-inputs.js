import {parseDecimal} from "../core/utils.js";
import {displayNutrition, resolveNutrition} from "../tracking/nutrition-runtime.js";

export const nutritionFields = ['kcal', 'protein', 'carbs', 'fat', 'fiber'];
const measurements = new WeakMap();

export function formatNutritionInput(value) {
    return value == null || value === '' ? '' : String(displayNutrition(Number(value)));
}

export function showMeasurement(input, value) {
    input.value = formatNutritionInput(value);
    measurements.set(input, {value, text: input.value});
}

function originalMeasurement(input) {
    const saved = measurements.get(input);
    return saved && saved.text === input.value ? saved.value : undefined;
}

export function nutritionField(form, key) {
    return form.elements.namedItem((form.dataset.nutritionPrefix ?? '') + key);
}

export function bindNutritionInputs(form) {
    const inputs = nutritionFields.map(key => nutritionField(form, key));
    form.addEventListener('reset', () => inputs.forEach(input => measurements.delete(input)));
    for (const [index, input] of inputs.entries()) {
        input.addEventListener('input', () => measurements.delete(input));
        input.addEventListener('blur', () => {
            if (originalMeasurement(input) !== undefined || !input.value.trim()) return;
            const values = readNutrition(form);
            if (values) showMeasurement(input, values[nutritionFields[index]]);
        });
    }
}

export function readNutrition(form, preserveUnknownFiber = false) {
    const fields = nutritionFields.map(key => {
        const input = nutritionField(form, key);
        return String(originalMeasurement(input) ?? input.value);
    });
    const values = resolveNutrition(fields);
    if (values && preserveUnknownFiber && originalMeasurement(nutritionField(form, 'fiber')) === null) {
        values.fiber = null;
    }
    return values;
}

export function readManualIngredient(form) {
    const name = form.elements.namedItem('name').value.trim();
    const grams = parseDecimal(form.elements.namedItem('grams').value);
    const unit = form.elements.namedItem('unit').value;
    const values = readNutrition(form);
    if (!name || !Number.isFinite(grams) || grams <= 0 || !['g', 'ml', 'pc'].includes(unit) || !values) return null;
    return {name, grams, unit, ...values};
}
