import {formatNutritionInput} from "./nutrition-inputs.js";
import {FOOD_KEY, read, write} from "../core/storage.js";
import {saveDialog} from "../modals/save-dialog.js";
import {fmt, esc, setText, setHTML} from "../core/utils.js";
import {selectedDate} from "../core/selected-date.js";
import {isCheatDay, setCheatDay} from "../tracking/cheat-days.js";
import {isSickDay, fiberActive, fiberKnown, fiberComplete, setSickDay} from "../tracking/sick-days.js";
import {displayNutrition, nutritionTotals, showDayNotice} from "../tracking/nutrition-runtime.js";
import {updateZoneDisplay, getGoals, setProgress} from "../tracking/nutrition-targets.js?v=body-fat-estimate";
import {setupDrinks} from "./drinks.js?v=nutrition-precision";
import {setupMealCopy} from "./meal-copy.js?v=meal-edit";
import {setupFoodSearch} from "./food-search.js?v=typed-search";
import {formatMealAmount} from "./food-amount.js?v=combined-meals";
import {openMealEditor} from "./meal-editor.js?v=nutrition-precision";

const food = () => {
    const value = read(FOOD_KEY, []);
    return Array.isArray(value) ? value : [];
};
const totals = date => {
    const entries = food().filter(item => item.date === date);
    const amounts = nutritionTotals(entries);
    return {...amounts, fiber: amounts.fiber ?? 0, grams: entries.reduce((sum, item) => sum + (Number(item.grams) || 0), 0)};
};

function nutrientIntake(key, value, goal, date, hideTarget) {
    const displayed = displayNutrition(value, true).toLocaleString("en-GB");
    if (key === 'fiber' && !fiberActive(date)) return '–';
    if (key === 'fiber' && !fiberComplete(date)) {
        return fiberKnown(date) ? `${displayed} g (partial)` : 'Not specified';
    }
    if (hideTarget) return `${displayed}${key === 'kcal' ? ' kcal' : ' g'}`;
    return `${displayed} / ${fmt(goal)}${key === 'kcal' ? '' : ' g'}`;
}

function updateDayFlags(sick, cheat) {
    const sickToggle = document.querySelector('#sick-day');
    const sickStatus = document.querySelector('#sick-day-status');
    if (sickToggle) sickToggle.checked = sick;
    if (sickStatus) sickStatus.textContent = sick
        ? 'Sick day: intake is logged normally, but the day is excluded from the weekly nutrition balance.'
        : 'Mark as a sick day if illness makes your usual nutrition targets inappropriate.';
    const cheatToggle = document.querySelector('#cheat-day');
    const cheatStatus = document.querySelector('#cheat-day-status');
    if (cheatToggle) {
        cheatToggle.checked = cheat;
    }
    if (cheatStatus) {
        cheatStatus.textContent = cheat
            ? 'Cheat day: intake is logged and still counts towards the weekly nutrition balance.'
            : 'Mark as a cheat day to highlight it in orange. The day still counts towards the balance.';
    }
}

function renderMeals(items, openFoodModal, update) {
    setText('#meal-count', `${items.length} entries`);
    setHTML('#food-list', items.length ? items.map(x => `
        <div class="meal-row">
            <div>
                <strong>${esc(x.name)}</strong>
                <small>${formatMealAmount(x)} · ${formatNutritionInput(x.kcal)} kcal · P: ${formatNutritionInput(x.protein)} g
                    · C: ${formatNutritionInput(x.carbs || 0)} g · F: ${formatNutritionInput(x.fat)} g
                    · Fibre: ${x.fiber == null ? 'not specified' : formatNutritionInput(x.fiber) + ' g'}</small>
                ${x.notes ? `<small>${esc(x.notes)}</small>` : ''}
            </div>
            <div class="meal-actions">
                <button type="button" class="btn secondary" data-edit="${esc(x.id)}">Edit</button>
                <button type="button" class="btn secondary" data-move="${esc(x.id)}">Move</button>
                <button type="button" class="btn danger" data-remove="${esc(x.id)}">Delete</button>
            </div>
        </div>`).join('') : '<div class="empty">No entries for this date.</div>');
    document.querySelectorAll('[data-remove]').forEach(btn => btn.addEventListener('click', async () => {
        if (!confirm('Delete this entry?')) return;
        btn.disabled = true;
        try {
            if (await write(FOOD_KEY, food().filter(x => String(x.id) !== btn.dataset.remove))) update();
        } finally {
            btn.disabled = false;
        }
    }));
    document.querySelectorAll('[data-edit]').forEach(btn => btn.addEventListener('click', () => {
        const item = food().find(x => String(x.id) === btn.dataset.edit);
        if (item) openMealEditor(item, openFoodModal, food, update);
    }));
}

function setupMoveEntry(update) {
    const dialog = document.querySelector('#move-entry-dialog');
    const form = dialog.querySelector('form');
    const destination = form.elements.namedItem('destination');
    const message = form.querySelector('output');
    let original;
    document.querySelector('#food-list').addEventListener('click', event => {
        const button = event.target.closest('[data-move]');
        if (!button) return;
        original = food().find(entry => String(entry.id) === button.dataset.move && entry.date === selectedDate());
        if (!original) return;
        dialog.querySelector('#move-entry-name').textContent = original.name;
        destination.value = original.date;
        message.textContent = '';
        dialog.showModal();
    });
    form.querySelector('[type=button]').onclick = () => dialog.close();
    form.onsubmit = async event => {
        event.preventDefault();
        if (destination.value === original.date) {
            message.textContent = 'Choose a different destination date.';
            return;
        }
        const entries = food();
        if (!entries.includes(original) || entries.filter(entry => String(entry.id) === String(original.id)).length !== 1) {
            message.textContent = 'Reload the diary to check this entry before moving it.';
            return;
        }
        const moved = entries.map(entry => entry === original ? {...entry, date: destination.value} : entry);
        if (await saveDialog(dialog, form.querySelector('[type=submit]'), message,
            report => write(FOOD_KEY, moved, report))) update();
    };
}

function renderFood() {
    if (!document.querySelector('#food-list')) return;
    const picker = document.querySelector('#selected-date');
    const openFoodModal = setupFoodSearch(picker, food, update);
    function update() {
        const date = selectedDate();
        const t = totals(date), g = getGoals(date), items = food().filter(x => x.date === date);
        const sick = isSickDay(date);
        const off = showDayNotice(date);
        const cheat = isCheatDay(date);
        document.querySelector('#cheat-day')?.closest('.cheat-day-panel')?.classList.toggle('cheat-day-active', cheat);
        document.querySelector('#food-list')?.classList.toggle('cheat-day-entries', cheat);
        document.querySelector('.stats.stats-four')?.classList.toggle('cheat-day-stats', cheat && !sick);
        for (const key of ['kcal', 'protein', 'carbs', 'fat', 'fiber']) {
            setText(`#food-${key}`, nutrientIntake(key, t[key], g[key], date, off || sick || cheat));
            setProgress(`#food-${key}-bar`, t[key], g[key], date, key);
            updateZoneDisplay(key, t[key], g[key], date, 'food');
            const stat = document.querySelector(`#food-${key}`);
            if (stat) stat.classList.toggle('cheat-over', !off && !sick && cheat && t[key] > g[key]);
        }
        updateDayFlags(sick, cheat);
        if (off) {
            setText('#cheat-day-status', 'Your day off takes precedence over this flag.');
        }
        renderMeals(items, openFoodModal, update);
    }

    const sickToggle = document.querySelector('#sick-day');
    if (sickToggle) sickToggle.addEventListener('change', async () => {
        sickToggle.disabled = true;
        try {
            await setSickDay(picker.value, sickToggle.checked);
            update();
        } finally {
            sickToggle.disabled = false;
        }
    });
    const cheatToggle = document.querySelector('#cheat-day');
    if (cheatToggle) cheatToggle.addEventListener('change', async () => {
        cheatToggle.disabled = true;
        try {
            await setCheatDay(picker.value, cheatToggle.checked);
            update();
        } finally {
            cheatToggle.disabled = false;
        }
    });
    window.momentumRefreshFood = update;
    document.addEventListener('momentum-date-change', update);
    setupMoveEntry(update);
    setupDrinks(picker, update);
    if (openFoodModal) setupMealCopy(picker, openFoodModal, food);
    update();
}

// The drink picker never changes the diary until the user explicitly presses Save.


export {food, totals, renderFood};
