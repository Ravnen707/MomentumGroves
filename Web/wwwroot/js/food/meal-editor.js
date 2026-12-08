import {FOOD_KEY, write} from "../core/storage.js";
import {openEntryEditor} from "./edit-meal.js?v=nutrition-precision";

export function openMealEditor(item, openFoodModal, food, refresh) {
    if (item.type !== 'drink') {
        openFoodModal(item, {edit: true});
        return;
    }

    openEntryEditor?.(item, async updated => {
        const entries = [...food()];
        const index = entries.findIndex(entry => String(entry.id) === String(item.id));
        if (index < 0) return false;
        entries[index] = {...entries[index], ...updated};
        if (!await write(FOOD_KEY, entries)) return false;
        refresh();
        return true;
    });
}
