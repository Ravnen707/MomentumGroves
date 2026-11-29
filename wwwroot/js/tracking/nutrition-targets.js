import {renderBmi} from "./bmi.js";
import {read, write, PROFILE_KEY, GOAL_KEY} from "../core/storage.js";
import {parseDecimal, fmt, setText, localDate} from "../core/utils.js";
import {isCheatDay} from "./cheat-days.js";
import {isSickDay, fiberActive, fiberComplete} from "./sick-days.js";
import {food} from "../food/food-diary.js";

const NUTRITION_ZONES = {
    kcal: {low: 2150, good: 2550, high: 2700},
    protein: {low: 130, good: 170, high: 190},
    carbs: {low: 200, good: 320, high: 350},
    fat: {low: 60, good: 90, high: 105},
    fiber: {low: 25, good: 35, high: Infinity}
};
const ZONE_COLORS = {low: '#F2C94C', good: '#A6DA7E', high: '#F2C94C', over: '#FF1111', cheat: '#FFA500'};

function nutritionZone(key, value, goal) {
    const base = NUTRITION_ZONES[key];
    const limits = key === 'fiber' || !(goal > 0) ? base : {low: goal * 0.9, good: goal * 1.05, high: goal * 1.1};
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
    if (goal <= 0) return 'var(--muted)';
    if (key === 'fiber' && !fiberActive(date)) return '#8fb4ce';
    if (isSickDay(date)) {
        return '#8fb4ce';
    }
    if (isCheatDay(date)) {
        return ZONE_COLORS.cheat;
    }
    return ZONE_COLORS[nutritionZone(key, value, goal)];
}

const zoneNames = {low: 'Low', good: 'Good', high: 'High', over: 'Above target'};

function updateZoneDisplay(key, value, goal, date, prefix) {
    const hasTarget = goal > 0;
    const inactive = key === 'fiber' && !fiberActive(date);
    const unknown = key === 'fiber' && !fiberComplete(date);
    const stat = document.querySelector(prefix === 'home' ? `#${key}-stat` : `#food-${key}`);
    if (stat) {
        stat.style.color = inactive || unknown ? 'var(--muted)' : nutritionColor(key, value, goal, date);
        stat.title = !hasTarget ? '' : inactive ? 'Fibre was not assessed on this date' : unknown
            ? 'Fibre is missing for one or more entries' : isSickDay(date)
            ? 'Sick day – target assessment paused' : isCheatDay(date)
            ? 'Cheat day – included in balance' : zoneNames[nutritionZone(key, value, goal)];
    }
    const label = document.querySelector(prefix === 'home' ? `#${key}-zone` : `#food-${key}-zone`);
    if (label) {
        const cheat = !isSickDay(date) && isCheatDay(date);
        label.textContent = !hasTarget ? '' : inactive ? 'Not active yet' : unknown
            ? 'Partially/not specified' : isSickDay(date) ? 'Sick day – targets paused' : cheat
            ? 'Cheat day – included in balance' : zoneNames[nutritionZone(key, value, goal)];
        label.style.color = inactive || unknown ? 'var(--muted)' : nutritionColor(key, value, goal, date);
    }
}


const getProfile = () => read(PROFILE_KEY, {});

function calculate(profile) {
    const p = {...profile};
    for (const key of ['weight', 'targetWeight', 'height', 'age', 'trainingDays', 'deficit', 'proteinFactor', 'fatPercent']) {
        p[key] = Number(p[key]);
    }
    if (!Number.isFinite(p.weight) || p.weight < 20 || p.weight > 500
        || !Number.isFinite(p.targetWeight) || p.targetWeight < 20 || p.targetWeight > 500
        || !Number.isFinite(p.height) || p.height < 100 || p.height > 250
        || !Number.isInteger(p.age) || p.age < 18 || p.age > 110 || !['male', 'female'].includes(p.sex)
        || !Number.isInteger(p.trainingDays) || p.trainingDays < 0 || p.trainingDays > 7
        || ![0, 300, 500, 700].includes(p.deficit)
        || !Number.isFinite(p.proteinFactor) || p.proteinFactor < 0.8 || p.proteinFactor > 2.5
        || !Number.isFinite(p.fatPercent) || p.fatPercent < 15 || p.fatPercent > 45) {
        return null;
    }
    const bmr = 10 * p.weight + 6.25 * p.height - 5 * p.age + (p.sex === 'male' ? 5 : -161);
    const factor = p.includeTraining ? 1.2 + p.trainingDays * 0.05 : 1.2;
    const maintenance = Math.round(bmr * factor);
    const kcal = maintenance - p.deficit;
    const protein = Math.round(p.targetWeight * p.proteinFactor);
    const fat = Math.round(kcal * p.fatPercent / 100 / 9);
    const carbs = Math.round((kcal - protein * 4 - fat * 9) / 4);
    if (kcal < 1200 || carbs < 0) return null;
    return {bmr: Math.round(bmr), factor, maintenance, kcal, protein, fat, carbs, weeklyLoss: p.deficit * 7 / 7700};
}

const getGoals = () => {
    const result = read(GOAL_KEY, null) && calculate(getProfile());
    return result ? {
        kcal: result.kcal, protein: result.protein, carbs: result.carbs, fat: result.fat, fiber: 30
    } : {kcal: 0, protein: 0, carbs: 0, fat: 0, fiber: 0};
};

function setProgress(selector, value, goal, date = localDate(), key = 'kcal') {
    const el = document.querySelector(selector);
    if (!el) return;
    el.style.width = `${goal > 0 ? Math.min(100, Math.max(0, value / goal * 100)) : 0}%`;
    el.style.background = key === 'fiber' && (!fiberActive(date) || !fiberComplete(date)) ? 'var(--muted)' : nutritionColor(key, value, goal, date);
}


function setupCalculator(test = false) {
    const prefix = test ? 'test-' : '';
    const select = id => document.querySelector(`#${prefix}${id}`);
    const text = (id, value) => setText(`#${prefix}${id}`, value);
    const form = select('calculator-form');
    if (!form) return;
    const saved = test ? {} : getProfile();
    for (const [key, value] of Object.entries(saved)) {
        const el = form.elements.namedItem(key);
        if (!el) continue;
        if (el.type === 'checkbox') el.checked = Boolean(value); else el.value = String(value);
    }

    function current() {
        const d = new FormData(form);
        return {
            weight: parseDecimal(d.get('weight')),
            targetWeight: parseDecimal(d.get('targetWeight')),
            height: parseDecimal(d.get('height')),
            age: parseDecimal(d.get('age')),
            sex: String(d.get('sex')),
            includeBmi: form.elements.namedItem('includeBmi').checked,
            includeTraining: form.elements.namedItem('includeTraining').checked,
            trainingDays: parseDecimal(d.get('trainingDays')),
            deficit: parseDecimal(d.get('deficit')),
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
        text('calc-loss', `${result.weeklyLoss.toLocaleString('en-GB', {maximumFractionDigits: 2})} kg/week`);
        const activity = p.includeTraining ? `${p.trainingDays} training sessions/week` : 'Sedentary';
        const factor = result.factor.toLocaleString('en-GB', {maximumFractionDigits: 2});
        text('calc-explanation', `${activity} · activity factor ${factor} · ${p.deficit} kcal deficit`);
        const macroKcal = [result.protein * 4, result.carbs * 4, result.fat * 9],
            sum = macroKcal.reduce((a, b) => a + b, 0);
        ['protein', 'carbs', 'fat'].forEach((k, i) => {
            const el = select(`macro-${k}`);
            el.style.flex = String(macroKcal[i]);
            el.title = `${k}: ${macroKcal[i]} kcal (${Math.round(macroKcal[i] / sum * 100)} %)`;
        });
    }

    form.addEventListener('input', () => {
        if (!test) text('calculator-message', 'Changes have not been saved yet.');
        update();
    });
    form.addEventListener('change', update);
    form.addEventListener('submit', e => {
        e.preventDefault();
        if (test || !form.reportValidity()) return;
        const p = current(), result = calculate(p);
        if (!result) {
            text('calculator-message', 'Invalid calculation. Check your details.');
            return;
        }
        write(PROFILE_KEY, p);
        write(GOAL_KEY, {kcal: result.kcal, protein: result.protein, carbs: result.carbs, fat: result.fat});
        text('calculator-message', '✓ Calculation saved. The dashboard and food diary now use your new targets.');
    });
    update();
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
}


export {
    renderCalculationTest,
    NUTRITION_ZONES,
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
