import {parseDecimal} from "../core/utils.js";

const nutritionFields = ['kcal', 'protein', 'carbs', 'fat', 'fiber'];
const nutritionFormat = new Intl.NumberFormat('en-GB', {useGrouping: false, maximumFractionDigits: 2});

function formatNutritionInput(value) {
    return value == null || value === '' || !Number.isFinite(Number(value))
        ? '' : nutritionFormat.format(Number(value));
}

function limitNutritionInputPrecision(form) {
    for (const key of nutritionFields) {
        const input = form.elements.namedItem(key);
        input.addEventListener('input', () => {
            const match = input.value.match(/^(\s*[+-]?\d*[.,]\d{2})\d+\s*$/);
            if (match) {
                input.value = match[1];
            }
        });
    }
}

function readManualIngredient(form) {
    const name = form.elements.namedItem('name').value.trim();
    const grams = parseDecimal(form.elements.namedItem('grams').value);
    const unit = form.elements.namedItem('unit').value;
    if (!name || !Number.isFinite(grams) || grams <= 0 || !['g', 'ml', 'pc'].includes(unit)) {
        return null;
    }

    const ingredient = {name, grams, unit};
    for (const key of nutritionFields) {
        const raw = form.elements.namedItem(key).value;
        const value = key === 'fiber' && raw === '' ? null : parseDecimal(raw);
        if (value !== null && (!Number.isFinite(value) || value < 0)) {
            return null;
        }
        ingredient[key] = value;
    }
    return ingredient;
}

export {formatNutritionInput, limitNutritionInputPrecision, nutritionFields, readManualIngredient};
