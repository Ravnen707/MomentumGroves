import {read} from '../core/storage.js';

export function validExerciseWeight(text) {
    return exports.ValidExerciseWeight(text);
}

export const suggestedMealName = (current, source) => exports.MealName(current, source);
export const manualDrink = items => exports.ManualDrink(items.length, items[0].unit ?? '',
    items[0].source ?? '', items[0].entryMode ?? '');

export function customAmount(amount, unit, raw, amounts, units) {
    return exports.CustomAmount(amount, unit, raw, amounts, units);
}

export function describeIngredient(item) {
    return exports.DescribeIngredient(item.name ?? '', Number(item.grams), item.unit || 'g');
}

export function forecast(points, target) {
    const [status, rate] = exports.Forecast(points.map(p => p.date), points.map(p => p.trend), target).split('|');
    return rate ? {date: new Date(status + 'T12:00:00'), weeklyRate: displayNutrition(Number(rate))}
        : {reached: status === 'reached', stalled: status === 'stalled'};
}

export function validWeight(kilograms) {
    return exports.ValidWeight(kilograms);
}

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
    // The parent of tracking/ is the module snapshot, which also fingerprints dotnet.js.
    const version = new URL('../', import.meta.url).pathname.split('/').at(-2);
    url.searchParams.set('v', version);
    const {dotnet} = await import(url);
    const runtime = await dotnet.withDiagnosticTracing(false).create();
    const assembly = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    const nutrition = assembly.MomentumGroves.Browser.NutritionExports;
    if (typeof nutrition?.NutritionTotals !== 'function') {
        throw new Error('The Browser WASM assembly is missing NutritionTotals. Deploy matching Web and Browser files.');
    }
    exports = nutrition;
}

export function calculateNutrition(profile) {
    if (profile.bodyFatPercent != null && !Number.isFinite(Number(profile.bodyFatPercent))) return null;
    const values = exports.Calculate(Number(profile.weight), Number(profile.targetWeight), Number(profile.height),
        Number(profile.age), String(profile.sex), Boolean(profile.includeTraining), Number(profile.trainingDays),
        Number(profile.deficit), profile.bodyFatPercent == null ? Number.NaN : Number(profile.bodyFatPercent),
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

const nutritionObject = values => values.length
    ? Object.fromEntries(nutrientKeys.map((key, index) => [key, values[index]])) : null;

export const resolveNutrition = fields => nutritionObject(exports.NutritionInput(fields));
export const displayNutrition = (value, overview = false) => exports.DisplayNutrition(value, overview);
export const wholeServings = count => exports.WholeServings(count);
export const recipeAmount = (amount, size, toPieces) => exports.RecipeAmount(amount, size, toPieces);
export const recipeFactor = (recipe, originalUnit, quantity, unit) => exports.RecipeFactor(
    Number(recipe.grams), originalUnit, quantity, unit, Number(recipe.recipeFinishedWeight ?? NaN), recipe.recipeMeasurementUnit ?? originalUnit);

export function servingPreview(source, quantity, referenceQuantity) {
    const values = exports.Serving(nutrientKeys.map(key => source[key] ?? 0), quantity, referenceQuantity);
    const result = nutritionObject(values);
    if (result && source.fiber == null) result.fiber = null;
    return result;
}

export function portion(value, quantity, referenceQuantity = 100) {
    return value == null ? null : exports.Portion(Number(value), Number(quantity), Number(referenceQuantity));
}

export function manualTotals(source, amount) {
    const values = nutrientKeys.map(key => Number(source[key] ?? (key === 'fiber' ? NaN : 0)));
    const totals = nutritionObject(exports.ManualTotals(values, amount, Number(source.grams)));
    if (totals && Number.isNaN(totals.fiber)) totals.fiber = null;
    return totals;
}

export function portionNutrition(source, quantity, referenceQuantity = 100) {
    return nutritionObject(nutrientKeys.map(key => portion(source[key], quantity, referenceQuantity)));
}

export function nutritionTotals(items, ingredientAmounts = []) {
    const measurements = items.flatMap(item => nutrientKeys.map(key => Number(item[key] ?? (key === 'fiber' ? NaN : 0))));
    const totals = nutritionObject(exports.NutritionTotals(measurements, ingredientAmounts));
    if (!totals) throw new Error("Check the ingredient quantities.");
    if (Number.isNaN(totals.fiber)) totals.fiber = null;
    return totals;
}
