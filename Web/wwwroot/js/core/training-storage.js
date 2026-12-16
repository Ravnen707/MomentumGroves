import {DONE_KEY, getPendingSave, read, state} from "./storage.js";
import {localDate, monday, shift} from "./utils.js";

export const PROGRAM_KEY = 'sunhed.training-programs.v3';
export const HISTORY_KEY = 'sunhed.training-history.v1';

export function readTrainingProgrammes() {
    const saved = read(PROGRAM_KEY, null) ?? read('sunhed.training-programs.v2', null);
    if (Array.isArray(saved?.groups)) return saved;

    const groups = [];
    if (Array.isArray(saved?.full) && saved.full.length) {
        groups.push({id: 'full', name: 'My programmes', programmes: saved.full});
    }
    if (Array.isArray(saved?.custom) && saved.custom.length) {
        groups.push({id: 'custom', name: 'My other programmes', programmes: saved.custom});
    }
    return {groups, dashboardGroupId: groups.find(group => group.id === 'full')?.id ?? null};
}

function weeklyCompletionKeys(date) {
    const start = monday(date).padStart(10, '0');
    const sunday = shift(start, 6).padStart(10, '0');
    const end = sunday.length > 10 ? '9999-12-31' : sunday;
    return Object.entries(read(DONE_KEY, {}))
        .filter(([key, completed]) => {
            const day = key.slice(0, 10);
            return completed && /^\d{4}-\d{2}-\d{2}:/.test(key) && day >= start && day <= end;
        })
        .map(([key]) => key);
}

export function completedProgrammesThisWeek(date = localDate()) {
    return new Set(weeklyCompletionKeys(date).map(key => key.slice(11)));
}

export function hasProgrammeCompletionId(programme) {
    const id = programme?.id;
    return typeof id === 'string' ? id.trim().length > 0 : typeof id === 'number' && id !== 0;
}

async function loadCompletion(options) {
    const response = await fetch('/api/training/completion', {cache: 'no-store', ...options});
    if (!response.ok) {
        const details = await response.json().catch(() => ({}));
        throw new Error(details.message || `Training completion request failed (${response.status}).`);
    }

    const {done, history} = await response.json();
    state[DONE_KEY] = done;
    state[HISTORY_KEY] = history;
}

export async function refreshTrainingCompletion() {
    await loadCompletion();
}

export async function setProgrammeCompleted(programmeId, completed, date) {
    await getPendingSave();
    await loadCompletion({
        method: 'PUT',
        headers: {'Content-Type': 'application/json'},
        body: JSON.stringify({programmeId, date, completed})
    });
}
