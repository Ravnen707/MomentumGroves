import {calculateNutrition as calculate, calculateNutritionRanges, excludedDay} from './nutrition-runtime.js';
import {renderBmi} from "./bmi.js";
import {read, saveNutrition, PROFILE_KEY, GOAL_KEY} from "../core/storage.js";
import {parseDecimal, fmt, setText, localDate} from "../core/utils.js";
import {selectedDate} from "../core/selected-date.js";
import {isCheatDay} from "./cheat-days.js";
import {isSickDay, fiberActive, fiberComplete} from "./sick-days.js";
const ZONE_COLORS = {low: '#F2C94C', good: '#A6DA7E', high: '#F2C94C', over: '#FF1111', cheat: '#FFA500'};

function nutritionZone(value, limits) {
    if (value < limits.low) {
        return 'low';
    }
    if (value <= limits.good) {
        return 'good';
    }
    if (value <= limits.high) {
        return 'high';
    }
    return 'over';
}

function nutritionColor(key, value, goal, date) {
    if (excludedDay(date)) {
        return 'var(--muted)';
    }
    const ranges = getNutritionRanges(date);
    if (!ranges || (goal <= 0 && key !== 'carbs')) return 'var(--muted)';
    if (key === 'fiber' && !fiberActive(date)) return '#8fb4ce';
    if (isSickDay(date)) {
        return '#8fb4ce';
    }
    if (isCheatDay(date)) {
        return ZONE_COLORS.cheat;
    }
    return ZONE_COLORS[nutritionZone(value, ranges[key])];
}

const zoneNames = {low: 'Low', good: 'Good', high: 'High', over: 'Above target'};

function zoneDescription(ranges, key, value, date, inactive, unknown) {
    if (excludedDay(date)) {
        return {title: 'Nutrition day off', text: ''};
    }
    if (!ranges) return {title: '', text: ''};
    if (inactive) return {title: 'Fibre was not assessed on this date', text: 'Not active yet'};
    if (unknown) return {title: 'Fibre is missing for one or more entries', text: 'Partially/not specified'};
    if (isSickDay(date)) return {title: 'Sick day – target assessment paused', text: 'Sick day – targets paused'};
    const text = isCheatDay(date) ? 'Cheat day – included in balance' : zoneNames[nutritionZone(value, ranges[key])];
    return {title: text, text};
}

function updateZoneDisplay(key, value, goal, date, prefix) {
    const ranges = getNutritionRanges(date);
    const inactive = key === 'fiber' && !fiberActive(date);
    const unknown = key === 'fiber' && !fiberComplete(date);
    const stat = document.querySelector(prefix === 'home' ? `#${key}-stat` : `#food-${key}`);
    const label = document.querySelector(prefix === 'home' ? `#${key}-zone` : `#food-${key}-zone`);
    if (!stat && !label) return;
    const description = zoneDescription(ranges, key, value, date, inactive, unknown);
    const color = inactive || unknown ? 'var(--muted)' : nutritionColor(key, value, goal, date);
    if (stat) {
        stat.style.color = color;
        stat.title = description.title;
    }
    if (label) {
        label.textContent = description.text;
        label.style.color = color;
    }
}


const getProfile = () => read(PROFILE_KEY, {});

const emptyGoals = {kcal: 0, protein: 0, carbs: 0, fat: 0, fiber: 0};

function targetSnapshot(profile, result) {
    const {kcal, protein, carbs, fat, fiber} = result;
    return {profile, goals: {kcal, protein, carbs, fat, fiber}};
}

function targetHistory() {
    const stored = read(GOAL_KEY, null);
    if (stored?.byDate) return stored;

    const profile = getProfile();
    const result = stored && calculate(profile);
    return {baseline: result ? targetSnapshot(profile, result) : null, byDate: {}};
}

function targetForDate(date) {
    const {baseline, byDate} = targetHistory();
    let effectiveDate = '';
    for (const candidate of Object.keys(byDate)) {
        if (candidate <= date && candidate > effectiveDate) effectiveDate = candidate;
    }
    return byDate[effectiveDate] ?? baseline;
}

function getGoals(date = selectedDate()) {
    return targetForDate(date)?.goals ?? emptyGoals;
}

function getNutritionRanges(date = selectedDate()) {
    if (excludedDay(date)) {
        return null;
    }
    const target = targetForDate(date);
    return target ? calculateNutritionRanges(target) : null;
}

function setProgress(selector, value, goal, date = localDate(), key = 'kcal') {
    const el = document.querySelector(selector);
    if (!el) return;
    el.style.width = `${!excludedDay(date) && goal > 0 ? Math.min(100, Math.max(0, value / goal * 100)) : 0}%`;
    el.style.background = key === 'fiber' && (!fiberActive(date) || !fiberComplete(date)) ? 'var(--muted)' : nutritionColor(key, value, goal, date);
}


function setupCalculator(test = false) {
    const prefix = test ? 'test-' : '';
    const select = id => document.querySelector(`#${prefix}${id}`);
    const text = (id, value) => setText(`#${prefix}${id}`, value);
    const form = select('calculator-form');
    if (!form) return;
    let dirty = false;
    const saveButton = form.querySelector('[type="submit"]');

    function showEffectiveDate() {
        const date = selectedDate();
        text('calculator-effective-date', date);
        if (dirty || saveButton.disabled) return;
        form.reset();
        const saved = targetForDate(date)?.profile ?? getProfile();
        for (const [key, value] of Object.entries(saved)) {
            const el = form.elements.namedItem(key);
            if (!el) continue;
            if (el.type === 'checkbox') el.checked = Boolean(value); else el.value = String(value ?? '');
        }
        text('calculator-message', '');
        update();
    }

    function current() {
        const d = new FormData(form);
        const bodyFat = form.elements.namedItem('bodyFatPercent');
        return {
            weight: parseDecimal(d.get('weight')),
            targetWeight: parseDecimal(d.get('targetWeight')),
            height: parseDecimal(d.get('height')),
            age: parseDecimal(d.get('age')),
            sex: String(d.get('sex')),
            includeBmi: form.elements.namedItem('includeBmi').checked,
            includeTraining: form.elements.namedItem('includeTraining').checked,
            trainingDays: parseDecimal(d.get('trainingDays')),
            deficit: form.elements.namedItem('deficit').valueAsNumber,
            bodyFatPercent: bodyFat.value || bodyFat.validity.badInput ? bodyFat.valueAsNumber : null,
            proteinFactor: parseDecimal(d.get('proteinFactor')),
            fatPercent: parseDecimal(d.get('fatPercent'))
        };
    }

    function update() {
        const p = current(), result = calculate(p);
        renderBmi(select('calculator-bmi'), p.includeBmi, p.weight, p.height, test ? 'Example weight' : 'Entered weight');
        select('training-settings').hidden = !p.includeTraining;
        text('training-info', 'You can adjust the number of training days without changing your training programmes.');
        if (!result) {
            for (const key of ['bmr', 'maintenance', 'kcal', 'protein', 'carbs', 'fat', 'loss']) {
                text(`calc-${key}`, '–');
            }
            text('calc-explanation', 'Check your entries.');
            for (const k of ['protein', 'carbs', 'fat']) {
                select(`macro-${k}`).style.flex = '0';
                select(`macro-${k}`).removeAttribute('title');
            }
            return;
        }
        text('calc-bmr', `${fmt(result.bmr)} kcal`);
        text('calc-maintenance', `${fmt(result.maintenance)} kcal`);
        text('calc-kcal', `${fmt(result.kcal)} kcal`);
        text('calc-protein', `${fmt(result.protein)} g`);
        text('calc-carbs', `${fmt(result.carbs)} g`);
        text('calc-fat', `${fmt(result.fat)} g`);
        const weeklyLoss = result.weeklyLoss;
        text('calc-loss', weeklyLoss === null ? '—' :
            `${weeklyLoss.toLocaleString('en-GB', {minimumFractionDigits: 2, maximumFractionDigits: 2})} kg/week`);
        const activity = p.includeTraining ? `${p.trainingDays} training sessions/week` : 'Sedentary';
        const factor = result.factor.toLocaleString('en-GB', {maximumFractionDigits: 2});
        text('calc-explanation', `${activity} · activity factor ${factor} · ${fmt(result.dailyDeficit)} kcal deficit`);
        const macroKcal = [result.protein * 4, result.carbs * 4, result.fat * 9],
            sum = macroKcal.reduce((a, b) => a + b, 0);
        ['protein', 'carbs', 'fat'].forEach((k, i) => {
            const el = select(`macro-${k}`);
            el.style.flex = String(macroKcal[i]);
            el.title = `${k}: ${macroKcal[i]} kcal (${Math.round(macroKcal[i] / sum * 100)} %)`;
        });
    }

    form.addEventListener('input', () => {
        if (!test) {
            dirty = true;
            text('calculator-message', 'Changes have not been saved yet.');
        }
        update();
    });
    form.addEventListener('change', update);
    form.addEventListener('submit', async e => {
        e.preventDefault();
        if (test || saveButton.disabled || !form.reportValidity()) return;
        const p = current(), result = calculate(p);
        if (!result) {
            text('calculator-message', 'Invalid calculation. Check your details.');
            return;
        }
        const date = selectedDate();
        const history = targetHistory();
        const entries = {...history.byDate, [date]: targetSnapshot(p, result)};
        saveButton.disabled = true;
        dirty = false;
        try {
            if (!await saveNutrition({[GOAL_KEY]: {...history, byDate: entries}, [PROFILE_KEY]: p})) {
                dirty = true;
                text('calculator-message', 'Could not save your nutrition targets.');
                return;
            }
            if (!dirty && selectedDate() !== date) {
                saveButton.disabled = false;
                showEffectiveDate();
            }
            if (!dirty) text('calculator-message', `Nutrition targets saved from ${date}.`);
        } finally {
            saveButton.disabled = false;
        }
    });
    if (test) {
        update();
    } else {
        showEffectiveDate();
        document.addEventListener('momentum-date-change', showEffectiveDate);
        form.inert = false;
    }
}

function renderCalculator() {
    setupCalculator();
}

function renderCalculationTest() {
    const toggle = document.querySelector('#calculation-test-toggle');
    const overview = document.querySelector('#calculation-test');
    const calculator = document.querySelector('#saved-calculator');
    if (!toggle || !overview || !calculator) {
        return;
    }

    const openLabel = toggle.textContent.trim();
    toggle.addEventListener('click', () => {
        const open = overview.hidden;
        overview.hidden = !open;
        calculator.hidden = open;
        toggle.setAttribute('aria-expanded', String(open));
        toggle.textContent = open ? 'Back to calculator' : openLabel;
    });
    setupCalculator(true);
    toggle.disabled = false;
}


export {
    renderCalculationTest,
    getNutritionRanges,
    ZONE_COLORS,
    nutritionZone,
    nutritionColor,
    zoneNames,
    updateZoneDisplay,
    getProfile,
    calculate,
    getGoals,
    setProgress,
    renderCalculator
};
