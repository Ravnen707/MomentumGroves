import {read} from '../core/storage.js';

let initialization;
let exports;

export function excludedDay(date) {
    const dates = read('sunhed.nutrition-breaks.v1', null)?.dates;
    return exports.NutritionExcluded(date, dates?.join(',') ?? 'default');
}

export function showDayNotice(date) {
    const notice = document.querySelector('#nutrition-day-notice');
    const greeting = exports.NutritionGreeting(date);
    const excluded = excludedDay(date);
    notice.hidden = !greeting && !excluded;
    notice.textContent = [greeting, excluded ? 'Nutrition day off · Log if you like. No assessment or weekly impact.' : ''].filter(Boolean).join('  ');
    notice.dataset.season = greeting ? (date.endsWith('-12-24') ? 'christmas' : 'new-year') : '';
    return excluded;
}

export function weightTrend(previous, weight, days) {
    return exports.WeightTrend(previous ?? NaN, weight, days);
}

export function weightGoals(current, final, enabled, milestones) {
    return exports.WeightGoals(current ?? NaN, Number(final), enabled, milestones.map(Number));
}
const nutrientKeys = ['kcal', 'protein', 'carbs', 'fat', 'fiber'];

export function initializeNutritionRuntime() {
    initialization ??= loadRuntime();
    return initialization;
}

async function loadRuntime() {
    const url = new URL('../../../nutrition-runtime/_framework/dotnet.js', import.meta.url);
    const {dotnet} = await import(url);
    const runtime = await dotnet.withDiagnosticTracing(false).create();
    const assembly = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    exports = assembly.MomentumGroves.Browser.NutritionExports;
}

export function calculateNutrition(profile) {
    const values = exports.Calculate(Number(profile.weight), Number(profile.targetWeight), Number(profile.height),
        Number(profile.age), String(profile.sex), Boolean(profile.includeTraining), Number(profile.trainingDays),
        Number(profile.deficit), Number.isFinite(profile.bodyFatPercent) ? profile.bodyFatPercent : Number.NaN,
        Number(profile.proteinFactor), Number(profile.fatPercent));
    if (!values.length) return null;
    const [bmr, factor, maintenance, kcal, protein, carbs, fat, dailyDeficit, weeklyLoss, fiber] = values;
    return {
        bmr,
        factor,
        maintenance,
        kcal,
        protein,
        carbs,
        fat,
        dailyDeficit,
        weeklyLoss: Number.isNaN(weeklyLoss) ? null : weeklyLoss,
        fiber
    };
}

export function calculateNutritionRanges(target) {
    const {goals, profile} = target;
    const limits = exports.Ranges(Number(profile.targetWeight), ...nutrientKeys.map(key => Number(goals[key])));
    return Object.fromEntries(nutrientKeys.map((key, index) => {
        const [low, good, high] = limits.slice(index * 3, index * 3 + 3);
        return [key, {low, good, high}];
    }));
}

export function scaleNutrition(source, ratio) {
    const amounts = nutrientKeys.map(key => source[key]);
    const scaled = exports.Scale(...amounts.map(Number), Number(ratio));
    return Object.fromEntries(nutrientKeys.map((key, index) => [key, amounts[index]
    == null ? null : scaled[index]]));
}

export function bodyMassIndex(weight, height) {
    return exports.BodyMassIndex(weight, height);
}
