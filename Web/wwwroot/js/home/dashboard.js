import {
    completedProgrammesThisWeek,
    hasProgrammeCompletionId,
    readTrainingProgrammes,
    refreshTrainingCompletion,
    setProgrammeCompleted
} from "../core/training-storage.js?v=weekly-completions";
import {showDataError} from "../core/storage.js";
import {fmt, esc, setText, setHTML, monday, shift} from "../core/utils.js";
import {selectedDate} from "../core/selected-date.js";
import {isCheatDay} from "../tracking/cheat-days.js";
import {isSickDay, fiberActive, fiberKnown, fiberComplete} from "../tracking/sick-days.js";
import {excludedDay, showDayNotice} from "../tracking/nutrition-runtime.js";
import {
    nutritionColor,
    updateZoneDisplay,
    getGoals,
    setProgress
} from "../tracking/nutrition-targets.js?v=body-fat-estimate";
import {food, totals} from "../food/food-diary.js?v=selected-date";
import {formatMealAmount} from "../food/food-amount.js";

function signedAmount(value, unit) {
    let sign = '';
    if (value > 0) sign = '+';
    if (value < 0) sign = '−';
    return `${sign}${fmt(Math.abs(value))} ${unit}`;
}

function chartDayStatus(sick, cheat) {
    if (sick) return {className: ' sick-chart-day', icon: ' 🩺', title: 'Sick day – excluded from balance'};
    if (cheat) return {className: ' cheat-chart-day', icon: ' ★', title: 'Cheat day – included in balance'};
    return {className: '', icon: '', title: 'Difference from daily target'};
}

function chartTitle({date, value, goal, unit, difference, sick, cheat, inactive}) {
    if (sick) return `${date}: Sick day. Logged ${fmt(value)} ${unit}; the day is not assessed against the target.`;
    if (cheat && goal !== null) {
        return `${date}: Cheat day. Logged ${fmt(value)} ${unit}; the day counts towards the 7-day balance.`;
    }
    if (inactive) return `${date}: Fibre not logged or not yet enabled.`;
    if (goal === null) return `${date}: ${fmt(value)} ${unit}. No target set.`;
    let direction = 'At';
    if (difference > 0) direction = 'Over';
    if (difference < 0) direction = 'Under';
    return `${date}: ${fmt(value)} ${unit}. Target: ${fmt(goal)} ${unit}. ` +
        `${direction} target by ${fmt(Math.abs(difference))} ${unit}.`;
}

function chartDifference(difference, unit, goal, sick, cheat, inactive) {
    if (sick) return 'Sick';
    if (cheat && goal !== null) return '★ ' + signedAmount(difference, unit);
    if (inactive || goal === null) return '–';
    return signedAmount(difference, unit);
}

function drawChart() {
    const root = document.querySelector('#week-chart');
    if (!root) {
        return;
    }
    const selector = document.querySelector('#week-chart-metric');
    const metric = ['kcal', 'protein', 'carbs', 'fat', 'fiber'].includes(selector?.value) ? selector.value : 'kcal';
    const definitions = {
        kcal: {name: 'calories', unit: 'kcal'},
        protein: {name: 'protein', unit: 'g'},
        carbs: {name: 'carbohydrates', unit: 'g'},
        fat: {name: 'fat', unit: 'g'},
        fiber: {name: 'fibre', unit: 'g'}
    };
    const definition = definitions[metric];
    const day = selectedDate();
    const dates = Array.from({length: 7}, (_, index) => shift(day, index - 6));
    const goals = dates.map(date => excludedDay(date) ? null : getGoals(date));
    const chartTargets = goals.map(goal => goal?.kcal > 0 ? goal[metric] : null);
    const values = dates.map(date => excludedDay(date) || metric === 'fiber' && (!fiberActive(date) || !fiberComplete(date))
        ? null : totals(date)[metric]);
    const max = Math.max(...chartTargets, ...values, 1) * 1.12;
    const unit = definition.unit;
    root.innerHTML = dates.map((date, index) => {
        const value = values[index];
        const goal = chartTargets[index];
        const label = new Date(date + 'T12:00:00').toLocaleDateString('en-GB', {weekday: 'short'});
        if (excludedDay(date)) {
            return `<div class="bar-col" title="${date} · Nutrition day off"><div class="bar-number">–</div>` +
                `<div class="bar-wrap"></div><div class="bar-label">${label}<small class="bar-date">${date.slice(8)}/${date.slice(5, 7)}</small></div>` +
                '<div class="bar-difference">Off</div></div>';
        }
        const difference = (value ?? 0) - goal;
        const sick = isSickDay(date);
        const cheat = isCheatDay(date);
        const excluded = sick || goal === null;
        const inactive = metric === 'fiber' && value === null;
        const status = chartDayStatus(sick, cheat);
        const title = chartTitle({date, value, goal, unit, difference, sick, cheat, inactive});
        const change = chartDifference(difference, unit, goal, sick, cheat, inactive);
        const height = value ? Math.max(1, value / max * 100) : 0;
        const color = nutritionColor(metric, value, goal, date);
        const shortDate = date.slice(8, 10) + '/' + date.slice(5, 7);
        const number = inactive ? '–' : fmt(value);
        const goalStyle = `bottom:${goal / max * 100}%;${excluded ? 'display:none;' : ''}`;
        return `<div class="bar-col${status.className}" title="${title}">` +
            `<div class="bar-number">${number}</div><div class="bar-wrap">` +
            `<div class="goal-line" style="${goalStyle}"></div>` +
            `<div class="bar" style="height:${height}%;background:${color}"></div></div>` +
            `<div class="bar-label">${label}${status.icon}<small class="bar-date">${shortDate}</small></div>` +
            `<div class="bar-difference" title="${status.title}">${change}</div></div>`;
    }).join('');
    const selectedTarget = chartTargets.at(-1);
    const targetLabel = excludedDay(dates.at(-1)) ? 'Nutrition day off.' : selectedTarget === null ? `No ${definition.name} target for the selected date.`
        : `Target for ${definition.name} on the selected date: ${fmt(selectedTarget)} ${definition.unit}.`;
    setText('#week-chart-goal', targetLabel + ' Each bar uses the target for its date. ' +
        'Sick days and days off are excluded. Other logged days with a target count towards the balance.');
}

function dayCount(count, kind) {
    if (!count) return '';
    return `${count} ${kind} day${count === 1 ? '' : 's'}`;
}

function balanceZone(balance, limits) {
    if (balance < limits[0]) return 0;
    if (balance < limits[1]) return 1;
    if (balance <= limits[2]) return 2;
    return balance <= limits[3] ? 3 : 4;
}

function renderCalorieBalance() {
    const totalElement = document.querySelector('#balance-total');
    const select = document.querySelector('#balance-metric');
    if (!totalElement || !select) {
        return;
    }
    const metrics = {
        kcal: {name: 'Calorie balance', unit: 'kcal'},
        protein: {name: 'Protein balance', unit: 'g'},
        carbs: {name: 'Carbohydrate balance', unit: 'g'},
        fat: {name: 'Fat balance', unit: 'g'},
        fiber: {name: 'Fibre balance', unit: 'g'}
    };
    const key = metrics[select.value] ? select.value : 'kcal';
    const metric = metrics[key];
    const day = selectedDate();
    const dates = Array.from({length: 7}, (_, i) => shift(day, i - 6));
    const eligible = dates.filter(date => !excludedDay(date));
    const targets = new Map(eligible.map(date => [date, getGoals(date)]));
    const entries = food();
    const sickCount = eligible.filter(isSickDay).length;
    const cheatCount = eligible.filter(date => isCheatDay(date) && !isSickDay(date)).length;
    const recorded = eligible.filter(date => targets.get(date).kcal > 0 && !isSickDay(date) && (key !== 'fiber' || (fiberActive(date)
        && fiberComplete(date))) && entries.some(item => item.date === date));
    const daysCount = recorded.length;
    const expected = recorded.reduce((sum, date) => sum + targets.get(date)[key], 0);
    const actual = recorded.reduce((sum, date) => sum + totals(date)[key], 0);
    const balance = actual - expected;
    const statusElement = document.querySelector('#balance-status');
    const formatSigned = value => signedAmount(value, metric.unit);
    setText('#balance-heading', `${metric.name} – last 7 days`);
    const sickDays = dayCount(sickCount, 'sick');
    const cheatDays = dayCount(cheatCount, 'cheat');
    setText('#balance-days', [`${daysCount} of ${eligible.length} days`, dayCount(7 - eligible.length, 'excluded'), sickDays, cheatDays].filter(Boolean).join(' · '));
    setText('#balance-actual',
        daysCount
        ? `Logged: ${fmt(actual)} ${metric.unit} · Target for ${daysCount} days: ${fmt(
        expected)} ${metric.unit}` : 'No logged days yet');
    const sickNote = sickDays ? sickDays + ' excluded from both actual intake and targets. ' : '';
    const cheatNote = cheatDays ? cheatDays + ' included in both actual intake and targets. ' : '';
    setText('#balance-note', 'Logged days with targets count towards the balance, except sick days and days off. ' +
        `${sickNote}${cheatNote}Fixed ranges for the total difference; no averaging.`);

    const zoneElements = document.querySelectorAll('#balance-zones .balance-zone');
    // Fixed ranges for the total difference over the last 7 days.
    // Calories retain the original thresholds and status names.
    const limits = {
        kcal: [-3500, -1500, 200, 700],
        protein: [-250, -100, 100, 200],
        carbs: [-450, -180, 180, 350],
        fiber: [-80, -30, 30, 60],
        fat: [-130, -50, 50, 100]
    }[key];
    const labels = ['Large deficit', 'Moderate deficit', 'Good balance', 'Small surplus', 'Large surplus'];
    const colors = ['#ef4444', '#f59e0b', '#a6da7e', '#f59e0b', '#ef4444'];
    const ranges = [
        `Under ${formatSigned(limits[0])}`,
        `${formatSigned(limits[0])} to ${formatSigned(limits[1])}`,
        `${formatSigned(limits[1])} to ${formatSigned(limits[2])}`,
        `${formatSigned(limits[2])} to ${formatSigned(limits[3])}`,
        `Over ${formatSigned(limits[3])}`
    ];
    zoneElements.forEach((element, index) => {
        element.querySelector('strong').textContent = labels[index];
        element.querySelector('small').textContent = ranges[index];
        element.querySelector('.balance-zone-bar').style.backgroundColor = colors[index];
        element.classList.remove('balance-zone-active');
    });
    if (!daysCount || !Number.isFinite(expected)) {
        totalElement.textContent = '–';
        statusElement.textContent = !eligible.length ? 'All seven days excluded' : [...targets.values()].some(goal => goal.kcal > 0)
            ? 'No eligible logged days yet' : 'Save a calculation to set your daily targets';
        totalElement.style.color = 'var(--muted)';
        statusElement.style.color = 'var(--muted)';
        return;
    }
    const zoneIndex = balanceZone(balance, limits);
    totalElement.textContent = formatSigned(balance);
    statusElement.textContent = labels[zoneIndex];
    totalElement.style.color = colors[zoneIndex];
    statusElement.style.color = colors[zoneIndex];
    zoneElements[zoneIndex]?.classList.add('balance-zone-active');
}

let pendingWorkouts = Promise.resolve();
let savingWorkout = false;
let refreshingWorkouts = false;

function queueWorkoutChange(operation, errorMessage) {
    pendingWorkouts = pendingWorkouts.then(operation).catch(error => {
        showDataError(`${errorMessage} ${error.message}`);
    }).finally(() => renderHomeWorkouts(selectedDate()));
    return pendingWorkouts;
}

function refreshHomeWorkouts() {
    if (document.hidden || refreshingWorkouts || !document.querySelector('#home-workouts')) return;
    refreshingWorkouts = true;
    queueWorkoutChange(refreshTrainingCompletion, 'Could not refresh training completion.').finally(() => {
        refreshingWorkouts = false;
    });
}

function renderHomeWorkouts(date) {
    const weekStart = monday(date);
    const formatDay = day => new Date(day + 'T12:00:00').toLocaleDateString('en-GB', {
        day: 'numeric', month: 'short', year: 'numeric'
    });
    setText('#home-training-week', `Training week · ${formatDay(weekStart)} to ${formatDay(shift(weekStart, 6))}`);
    const completed = completedProgrammesThisWeek(date);
    const {groups, dashboardGroupId} = readTrainingProgrammes();
    const dashboardGroup = dashboardGroupId == null ? null : groups.find(group => group?.id === dashboardGroupId);
    const programmes = Array.isArray(dashboardGroup?.programmes)
        ? dashboardGroup.programmes.filter(hasProgrammeCompletionId) : [];
    setHTML('#home-workouts', programmes.map(programme => {
        const title = esc(programme.title || 'Training programme');
        return `<label class="workout-tile"><span class="workout-tile-copy"><strong>${title}</strong></span>
            <input class="check" type="checkbox" ${savingWorkout ? 'disabled' : ''}
            data-done="${esc(programme.id)}" ${completed.has(String(programme.id)) ? 'checked' : ''}
            aria-label="${title} completed"></label>`;
    }).join('') || (dashboardGroup
        ? '<div class="empty">This group has no programmes yet.</div>'
        : '<div class="empty">Choose a programme group on the Training page to show it here.</div>'));
    const checkboxes = document.querySelectorAll('#home-workouts [data-done]');
    checkboxes.forEach(input => input.addEventListener('change', () => {
        const {done: programmeId} = input.dataset;
        const completed = input.checked;
        savingWorkout = true;
        checkboxes.forEach(checkbox => checkbox.disabled = true);
        queueWorkoutChange(async () => {
            try {
                await setProgrammeCompleted(programmeId, completed, date);
            } finally {
                savingWorkout = false;
            }
        }, 'Could not confirm the training completion save. Refresh to check the saved state.');
    }));
}

const nutritionValues = document.querySelectorAll('.dashboard-nutrition .stat-value');
if (nutritionValues.length) {
    // Observe both the available width and the natural text width, which can change independently.
    const fitNutritionValues = new ResizeObserver(entries => {
        for (const {target} of entries) {
            const value = target.matches('.stat-value') ? target : target.firstElementChild;
            const naturalWidth = value.offsetWidth;
            const availableWidth = value.parentElement.clientWidth;
            const scale = naturalWidth > availableWidth ? availableWidth / naturalWidth : 1;
            value.style.setProperty('--stat-scale', scale);
        }
    });
    for (const value of nutritionValues) {
        fitNutritionValues.observe(value);
        fitNutritionValues.observe(value.parentElement);
    }
}

function remainingLabel(date, delta, unit) {
    if (isSickDay(date)) return 'Sick day – target assessment paused';
    if (isCheatDay(date)) return 'Cheat day – included in balance';
    return `${fmt(Math.abs(delta))} ${unit} ${delta >= 0 ? 'remaining' : 'above target'}`;
}

function renderHomeNutrient(key, date, t, g, hasTargets, needsFibre) {
    const unit = key === 'kcal' ? 'kcal' : 'g', delta = g[key] - t[key];
    const off = excludedDay(date);
    const incomplete = key === 'fiber' && needsFibre;
    const intake = incomplete && !fiberKnown(date) ? '–' : fmt(t[key]);
    setHTML(`#${key}-stat .stat-value`,
        off ? `${intake} <small>${unit}</small>` : hasTargets ? `${intake} <small>/ ${fmt(g[key])} ${unit}</small>` : '0<small>/0</small>');
    setProgress(`#${key}-bar`, t[key], g[key], date, key);
    updateZoneDisplay(key, t[key], g[key], date, 'home');
    if (incomplete) setText('#fiber-zone', intake === '–' ? '' : 'Partial intake');
    const stat = document.querySelector(`#${key}-stat`);
    if (stat) stat.classList.toggle('cheat-over', !off && hasTargets && !incomplete && isCheatDay(date) && t[key] > g[key]);
    setText(`#${key}-remaining`, off || !hasTargets || incomplete ? '' : remainingLabel(date, delta, unit));
}

function renderHome() {
    if (!document.querySelector('#kcal-stat')) return;
    const date = selectedDate();
    const t = totals(date), g = getGoals(date);
    const hasTargets = g.kcal > 0;
    const off = showDayNotice(date);
    const needsFibre = (off || hasTargets) && !fiberComplete(date);
    for (const key of ['kcal', 'protein', 'carbs', 'fat', 'fiber']) {
        renderHomeNutrient(key, date, t, g, hasTargets, needsFibre);
    }
    const fibreDiaryLink = document.querySelector('#fiber-diary-link');
    if (fibreDiaryLink) fibreDiaryLink.hidden = !needsFibre;
    const homeSick = document.querySelector('#home-sick-status');
    if (homeSick) homeSick.hidden = !isSickDay(date);
    const homeCheat = document.querySelector('#home-cheat-status');
    if (homeCheat) homeCheat.hidden = off || !isCheatDay(date);
    document.querySelector('.stats.stats-four')?.classList.toggle('cheat-day-stats',
        isCheatDay(date) && !isSickDay(date));
    renderHomeWorkouts(date);
    const items = food().filter(x => x.date === date).slice(-5).reverse();
    setHTML('#home-meals',
        items.length
        ? items.map(x =>
        `<div class="meal-row"><div><strong>${esc(x.name)}</strong><small>${formatMealAmount(x)}
        · ${fmt(x.protein)} g protein · ${fmt(x.carbs
        || 0)} g carbohydrates</small></div><span class="tag">${fmt(x.kcal)} kcal</span></div>`)
        .join('') : '<div class="empty">No meals logged for this date.</div>');
    drawChart();
    renderCalorieBalance();
}


export {drawChart, refreshHomeWorkouts, renderCalorieBalance, renderHome};
