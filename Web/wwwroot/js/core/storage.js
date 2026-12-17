import {localDate} from "./utils.js";

const FOOD_KEY = 'sunhed.food.v1', WORKOUT_KEY = 'sunhed.workouts.v1', DONE_KEY = 'sunhed.done.v1',
    PROFILE_KEY = 'sunhed.profile.v1', GOAL_KEY = 'sunhed.goal.v1', CHEAT_KEY = 'sunhed.cheat-days.v1',
    SICK_KEY = 'sunhed.sick-days.v1', FIBER_START_KEY = 'sunhed.fiber-start.v1';

const state = Object.create(null);
const trainingKey = 'sunhed.training-programs.v3';
let savedTrainingWeights = {};

function trainingWeights(programmes) {
    return Object.fromEntries((programmes?.groups ?? []).flatMap(group =>
        (group.programmes ?? []).flatMap(programme => (programme.exercises ?? [])
            .filter(exercise => exercise?.id)
            .map(exercise => [exercise.id, Number(exercise.kg) || 0]))));
}

const saveState = {pending: Promise.resolve(), ready: false};
const read = (key, fallback) => Object.prototype.hasOwnProperty.call(state, key) ? state[key] : fallback;
const failedNutritionKeys = new Set();
const pendingNutritionKeys = new Set();
const write = (key, value, onValidationError) => [FOOD_KEY, SICK_KEY, CHEAT_KEY].includes(key)
    ? saveNutrition({[key]: value}, onValidationError) : queueSave({[key]: value});

function saveNutrition(values, onValidationError) {
    const keys = Object.keys(values);
    if (keys.some(key => failedNutritionKeys.has(key))) {
        showDataError('Reload the page to check stored nutrition data before saving again.', true);
        return Promise.resolve(false);
    }
    if (keys.some(key => pendingNutritionKeys.has(key))) {
        showDataError('A nutrition save is still in progress. Wait for it before saving again.');
        return Promise.resolve(false);
    }
    const saved = queueSave(values, true, onValidationError);
    keys.forEach(key => pendingNutritionKeys.add(key));
    return saved.finally(() => keys.forEach(key => pendingNutritionKeys.delete(key)));
}

function getPendingSave() {
    return saveState.pending;
}

function saveUrl(key, nutrition) {
    if (nutrition) {
        return '/api/momentum-data/nutrition';
    }
    return key === trainingKey ? '/api/training/programmes' : '/api/momentum-data/' + encodeURIComponent(key);
}

function showSaveConflict(details, nutrition, keys) {
    if (nutrition) {
        keys.forEach(key => failedNutritionKeys.add(key));
    }
    showDataError(nutrition ? details.message + ' Your change was not saved.' : details.message, nutrition);
}

function queueSave(values, nutrition = false, onValidationError) {
    if (!saveState.ready) {
        throw new Error('The database is not ready.');
    }
    const keys = Object.keys(values);
    if (nutrition && keys.some(key => failedNutritionKeys.has(key))) {
        return Promise.resolve(false);
    }
    const [key] = keys;
    const snapshot = structuredClone(values);
    const body = JSON.stringify(nutrition ? Object.fromEntries(keys.map(key =>
        [key, {original: read(key, null), value: snapshot[key]}])) : snapshot[key]);
    if (!nutrition && key !== trainingKey) {
        Object.assign(state, snapshot);
    }
    saveState.pending = saveState.pending.catch(() => {
    }).then(async () => {
        const training = key === trainingKey;
        const url = saveUrl(key, nutrition);
        const response = await fetch(url, {
            method: 'PUT', headers: {'Content-Type': 'application/json'},
            body: training ? JSON.stringify({
                programmes: JSON.parse(body),
                originalWeights: savedTrainingWeights
            }) : body
        });
        if ((training || nutrition) && response.status === 409) {
            const details = await response.json();
            showSaveConflict(details, nutrition, keys);
            return false;
        }
        if (!response.ok) {
            const details = await response.json().catch(() => ({}));
            if (nutrition && response.status === 400) {
                const report = onValidationError ?? showDataError;
                report(details.message || 'Check the nutrition values and try again.');
                return false;
            }
            throw new Error('The database could not save the change (' + response.status + ').' +
                (details.message ? ' ' + details.message : ''));
        }
        if (nutrition || training) Object.assign(state, snapshot);
        if (training) savedTrainingWeights = trainingWeights(JSON.parse(body));
        return true;
    }).catch(error => {
        console.error('Database save failed:', error);
        if (nutrition) {
            keys.forEach(key => failedNutritionKeys.add(key));
            showDataError('Could not confirm the nutrition save. Reload to check the stored data before editing again.', true);
            return false;
        }
        showDataError('Could not save changes to the database. Check the Rider log and resolve the error ' +
            'before reloading the page.');
        return false;
    });
    return saveState.pending;
}

function showDataError(message, reload = false) {
    let box = document.querySelector('#momentum-data-error');
    if (!box) {
        box = document.createElement('div');
        box.id = 'momentum-data-error';
        box.setAttribute('role', 'alert');
        box.classList.add('momentum-data-error');
        document.body.prepend(box);
    }
    box.textContent = message;
    if (reload) {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'btn secondary';
        button.textContent = 'Reload page';
        button.addEventListener('click', () => location.reload());
        box.append(' ', button);
    }
}

async function initializeData() {
    const response = await fetch('/api/momentum-data', {cache: 'no-store'});
    if (!response.ok) {
        throw new Error('Could not load data from the database (' + response.status + ').');
    }
    Object.assign(state, await response.json());
    savedTrainingWeights = trainingWeights(state[trainingKey]);
    saveState.ready = true;
    if (!read(FIBER_START_KEY, null)) {
        const start = localDate();
        const saved = await fetch('/api/momentum-data/' + encodeURIComponent(FIBER_START_KEY), {
            method: 'PUT', headers: {'Content-Type': 'application/json'}, body: JSON.stringify(start)
        });
        if (!saved.ok) throw new Error('Could not save the fibre start date.');
        state[FIBER_START_KEY] = start;
    }
}


export {
    FOOD_KEY,
    state,
    getPendingSave,
    read,
    write,
    saveNutrition,
    showDataError,
    initializeData,
    WORKOUT_KEY,
    DONE_KEY,
    PROFILE_KEY,
    GOAL_KEY,
    CHEAT_KEY,
    SICK_KEY,
    FIBER_START_KEY
};
