import {fmt} from "../core/utils.js";

export function foodUnit(item) {
    if (item.type === 'drink' || item.unit?.toLowerCase() === 'ml') return 'ml';
    return item.unit === 'pc' ? 'pc' : 'g';
}

export function unitLabel(unit, amount = 2) {
    if (unit === 'ml') return 'mL';
    if (unit === 'pc') return Number(amount) === 1 ? 'pc' : 'pcs';
    return 'g';
}

export function amountByUnit(ingredients) {
    const amounts = new Map();
    for (const item of ingredients) {
        const unit = foodUnit(item);
        amounts.set(unit, (amounts.get(unit) ?? 0) + (Number(item.grams) || 0));
    }
    return amounts;
}

export function formatMealAmount(item) {
    const singleItem = item.ingredientItems?.length === 1 ? item.ingredientItems[0] : item;
    if (singleItem.servingBasis) {
        const quantity = Number(singleItem.servingQuantity);
        const grams = Number(singleItem.grams).toLocaleString('en-GB', {maximumSignificantDigits: 12});
        return `${quantity} ${quantity === 1 ? 'serving' : 'servings'} · ${grams} ${unitLabel(foodUnit(singleItem), grams)}`;
    }
    const amounts = item.ingredientItems?.length
        ? amountByUnit(item.ingredientItems)
        : new Map([[foodUnit(item), item.grams]]);
    return [...amounts].map(([unit, amount]) => `${fmt(amount)} ${unitLabel(unit, amount)}`).join(' + ');
}
