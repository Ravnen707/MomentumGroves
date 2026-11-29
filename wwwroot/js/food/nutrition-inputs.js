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

export {formatNutritionInput, limitNutritionInputPrecision};
