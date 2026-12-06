import {renderBmi} from "./bmi.js";
import {read, write, PROFILE_KEY, GOAL_KEY} from "../core/storage.js";
import {parseDecimal, fmt, setText, localDate} from "../core/utils.js";
import {selectedDate} from "../core/selected-date.js";
import {isCheatDay} from "./cheat-days.js";
import {isSickDay, fiberActive, fiberComplete} from "./sick-days.js";
const ZONE_COLORS = {low: '#F2C94C', good: '#A6DA7E', high: '#F2C94C', over: '#FF1111', cheat: '#FFA500'};
const daysPerWeek = 7;
const kilocalorieToMegajoules = 0.004184;
const forbesLeanMassCoefficient = 10.4;
const fatEnergyDensity = 39.5;
const leanEnergyDensity = 7.6;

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

function updateZoneDisplay(key, value, goal, date, prefix) {
    const ranges = getNutritionRanges(date);
    const zoneLabel = ranges ? zoneNames[nutritionZone(value, ranges[key])] : '';
    const hasTarget = !!ranges;
    const inactive = key === 'fiber' && !fiberActive(date);
    const unknown = key === 'fiber' && !fiberComplete(date);
    const stat = document.querySelector(prefix === 'home' ? `#${key}-stat` : `#food-${key}`);
    if (stat) {
        stat.style.color = inactive || unknown ? 'var(--muted)' : nutritionColor(key, value, goal, date);
        stat.title = !hasTarget ? '' : inactive ? 'Fibre was not assessed on this date' : unknown
            ? 'Fibre is missing for one or more entries' : isSickDay(date)
            ? 'Sick day – target assessment paused' : isCheatDay(date)
            ? 'Cheat day – included in balance' : zoneLabel;
    }
    const label = document.querySelector(prefix === 'home' ? `#${key}-zone` : `#food-${key}-zone`);
    if (label) {
        const cheat = !isSickDay(date) && isCheatDay(date);
        label.textContent = !hasTarget ? '' : inactive ? 'Not active yet' : unknown
            ? 'Partially/not specified' : isSickDay(date) ? 'Sick day – targets paused' : cheat
            ? 'Cheat day – included in balance' : zoneLabel;
        label.style.color = inactive || unknown ? 'var(--muted)' : nutritionColor(key, value, goal, date);
    }
}


const getProfile = () => read(PROFILE_KEY, {});

function estimateWeeklyWeightLoss(weight, bodyFatPercent, dailyDeficit) {
    if (!Number.isFinite(bodyFatPercent) || bodyFatPercent < 0.1 || bodyFatPercent > 99.9) {
        return null;
    }

    const fatMass = weight * bodyFatPercent / 100;
    const fatShareOfWeightLoss = fatMass / (fatMass + forbesLeanMassCoefficient);
    const energyDensity = fatShareOfWeightLoss * fatEnergyDensity + (1 - fatShareOfWeightLoss) * leanEnergyDensity;
    return dailyDeficit * daysPerWeek * kilocalorieToMegajoules / energyDensity;
}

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
        || !Number.isFinite(p.deficit) || p.deficit < 0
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
    const dailyDeficit = maintenance - kcal;
    const weeklyLoss = estimateWeeklyWeightLoss(p.weight, p.bodyFatPercent, dailyDeficit);
    return {bmr: Math.round(bmr), factor, maintenance, kcal, protein, fat, carbs, dailyDeficit, weeklyLoss};
}

const emptyGoals = {kcal: 0, protein: 0, carbs: 0, fat: 0, fiber: 0};

function targetSnapshot(profile, result) {
    const {kcal, protein, carbs, fat} = result;
    return {profile, goals: {kcal, protein, carbs, fat, fiber: 30}};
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

function targetBand(target, tolerance, reference = null) {
    let low = Math.ceil(target * (1 - tolerance));
    let good = Math.max(1, Math.floor(target * (1 + tolerance)));
    if (reference && target >= reference.minimum && target <= reference.maximum) {
        low = Math.max(low, Math.ceil(reference.minimum));
        good = Math.min(good, Math.floor(reference.maximum));
    }

    // Keep at least one measurable whole unit between the green and red cutoffs.
    const high = Math.max(good + 1, Math.floor(target * (1 + 2 * tolerance)));
    return {low, good, high};
}

function getNutritionRanges(date = selectedDate()) {
    const target = targetForDate(date);
    if (!target) {
        return null;
    }
    const {goals, profile} = target;

    // These are MomentumGroves logging tolerances, not clinical thresholds. Energy gets a narrower
    // 5% band to retain the chosen energy adjustment. Macros get 10% for normal day-to-day variation.
    const energyTolerance = 0.05;
    const macroTolerance = 0.10;
    const protein = targetBand(goals.protein, macroTolerance, {minimum: goals.kcal * 0.10 / 4, maximum: goals.kcal * 0.20 / 4});
    // Use target weight as the same planning weight used for the saved protein target. A higher
    // selected protein factor can account for resistance training or a deficit without lowering that target.
    const proteinReference = Math.ceil(Number(profile.targetWeight) * 0.83);
    protein.low = Math.max(protein.low, Math.min(goals.protein, proteinReference));
    // NNR2023 energy shares provide context when the chosen strategy is within those ranges.
    // If it is outside, retain the calculator's own target as the centre of its tracking range.
    const carbs = targetBand(goals.carbs, macroTolerance, {minimum: goals.kcal * 0.45 / 4, maximum: goals.kcal * 0.60 / 4});
    const fat = targetBand(goals.fat, macroTolerance, {minimum: goals.kcal * 0.25 / 9, maximum: goals.kcal * 0.40 / 9});
    // Energy-adjusted fibre guidance is 3 g per MJ. Keep a 25 g planning floor and cap the
    // assessment minimum at the app's existing fibre target so meeting that target is always green.
    const fiberMinimum = Math.min(goals.fiber, Math.max(25, Math.ceil(goals.kcal * 0.004184 * 3)));
    return {
        kcal: targetBand(goals.kcal, energyTolerance), protein, carbs, fat,
        fiber: {low: fiberMinimum, good: Infinity, high: Infinity}
    };
}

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
            bodyFatPercent: form.elements.namedItem('bodyFatPercent').valueAsNumber || null,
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
        const {baseline, byDate} = targetHistory();
        const entries = {...byDate, [date]: targetSnapshot(p, result)};
        saveButton.disabled = true;
        dirty = false;
        try {
            if (!await write(GOAL_KEY, {baseline, byDate: entries})) {
                dirty = true;
                text('calculator-message', 'Could not save your nutrition targets.');
                return;
            }
            if (!await write(PROFILE_KEY, p)) {
                text('calculator-message', `Targets saved from ${date}. Could not update your shared profile.`);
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
