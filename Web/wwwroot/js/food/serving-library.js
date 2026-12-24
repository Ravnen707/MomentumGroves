import {saveDialog} from '../modals/save-dialog.js';
import {parseDecimal} from '../core/utils.js';
import {initializeNutritionRuntime} from '../tracking/nutrition-runtime.js';
import {formatNutritionInput} from './nutrition-inputs.js?v=manual-ingredients';
import {nutritionSummary} from './ingredient-row.js?v=diary-units';
import {
    debounceSearch, deleteServing, libraryRequest, resultButton, saveServing, scaleNutrition, searchServings, servingNutrition
} from './serving-data.js?v=my-servings';

const list = document.querySelector('#library-serving-list');
const search = document.querySelector('#library-serving-search');
const status = document.querySelector('#library-serving-status');
const dialog = document.querySelector('#serving-editor-dialog');
const form = document.querySelector('#serving-editor-form');
const sourceResults = document.querySelector('#serving-source-results');
const sourceSelection = document.querySelector('#serving-source-selection');
const preview = document.querySelector('#serving-editor-preview');
const message = document.querySelector('#serving-editor-message');
const saveButton = form.querySelector('[type="submit"]');
const input = name => form.elements.namedItem(name);
try {
    await initializeNutritionRuntime();
} catch (error) {
    status.textContent = 'Could not load serving calculations. ' + error.message;
    throw error;
}
let editingId;
let selected;
let editorGeneration = 0;

const loadServings = debounceSearch(async current => {
    list.replaceChildren();
    try {
        const servings = await searchServings(search.value);
        if (!current()) return;
        status.textContent = servings.length ? '' : 'No saved servings found.';
        for (const serving of servings) {
            const row = document.createElement('div');
            row.className = 'library-item';
            const details = document.createElement('div');
            const name = document.createElement('strong');
            const weight = document.createElement('small');
            name.textContent = serving.name;
            weight.textContent = `${serving.weight} ${serving.sourceName == null ? 'unit unknown' : serving.unit} · ${serving.sourceName ?? 'Source unavailable'}`;
            details.append(name, weight);
            const actions = document.createElement('div');
            actions.className = 'library-actions';
            const edit = resultButton('Edit', () => openEditor(serving));
            edit.className = 'btn secondary';
            const remove = resultButton('Delete', async () => {
                if (!confirm(`Delete "${serving.name}"?`)) return;
                remove.disabled = true;
                try {
                    await deleteServing(serving.id);
                    loadServings(0);
                } catch (error) {
                    status.textContent = error.message;
                    remove.disabled = false;
                }
            });
            remove.className = 'btn danger';
            actions.append(edit, remove);
            row.append(details, actions);
            list.append(row);
        }
    } catch (error) {
        if (current()) status.textContent = error.message;
    }
});

const loadSources = debounceSearch(async current => {
    const source = input('source').value;
    const query = input('search').value.trim();
    const recipes = source === 'recipes';
    try {
        const url = recipes ? '/api/library/recipes' : '/api/library/foods?q=' + encodeURIComponent(query);
        const items = await libraryRequest(url);
        if (!current()) return;
        const eligible = items.filter(item => recipes
            ? item.mealWeightInGrams > 0 && item.ingredients?.length && item.name.toLowerCase().includes(query.toLowerCase())
            : ['g', 'ml'].includes(item.unit));
        sourceResults.replaceChildren(...eligible.map(item => resultButton(recipes ? item.name : `${item.name} · ${item.unit}`, () => {
            const unit = recipes ? 'g' : item.unit;
            if (selected?.unit !== unit) input('weight').value = '';
            editorGeneration++;
            selected = {
                name: item.name, foodId: recipes ? null : item.id, recipeId: recipes ? item.id : null,
                unit, nutrition: item, weight: recipes ? item.mealWeightInGrams : 100
            };
            message.textContent = '';
            updatePreview();
        })));
        if (!eligible.length) sourceResults.textContent = 'No matching sources with a supported unit.';
    } catch (error) {
        if (current()) sourceResults.textContent = error.message;
    }
});

function updatePreview() {
    document.querySelector('#serving-unit').textContent = selected?.unit ?? 'g or ml';
    sourceSelection.textContent = selected ? `Selected: ${selected.name}` : 'Choose an ingredient or recipe.';
    const weight = parseDecimal(input('weight').value);
    const nutrition = selected && Number.isFinite(weight) && weight > 0
        ? scaleNutrition(selected.nutrition, weight / selected.weight) : null;
    const valid = nutrition && Object.values(nutrition).every(value => value === null || Number.isFinite(value));
    const weightError = selected && !valid && input('weight').value ? 'Enter a valid serving quantity greater than zero.' : '';
    preview.textContent = valid ? nutritionSummary(nutrition, formatNutritionInput) : weightError;
    saveButton.disabled = !valid;
}

async function openEditor(serving = null) {
    const current = ++editorGeneration;
    editingId = serving?.id;
    selected = null;
    form.reset();
    input('source').value = serving?.recipeId != null ? 'recipes' : 'foods';
    input('name').value = serving?.name ?? '';
    input('weight').value = serving?.weight ?? '';
    document.querySelector('#serving-editor-heading').textContent = serving ? 'Edit serving' : 'Create serving';
    message.textContent = '';
    sourceResults.replaceChildren();
    updatePreview();
    dialog.showModal();
    loadSources(0);
    if (!serving) return;
    try {
        const nutrition = await servingNutrition(serving.id);
        if (current !== editorGeneration || !dialog.open) return;
        if (nutrition.unit !== serving.unit) throw new Error('Source changed. Reopen this serving.');
        let source = nutrition;
        if (serving.foodId != null) {
            const foods = await libraryRequest('/api/library/foods?q=' + encodeURIComponent(serving.sourceName));
            if (current !== editorGeneration || !dialog.open) return;
            source = foods.find(food => food.id === serving.foodId && food.unit === serving.unit);
            if (!source) throw new Error('Select the source food again.');
        }
        selected = {...serving, name: serving.sourceName, nutrition: source, weight: serving.foodId != null ? 100 : nutrition.weight};
        updatePreview();
    } catch (error) {
        if (current === editorGeneration && dialog.open) message.textContent = error.message;
    }
}

search.addEventListener('input', () => loadServings());
input('search').addEventListener('input', () => {
    sourceResults.replaceChildren();
    loadSources();
});
input('source').addEventListener('change', () => {
    editorGeneration++;
    selected = null;
    input('search').value = '';
    sourceResults.replaceChildren();
    updatePreview();
    loadSources(0);
});
input('weight').addEventListener('input', event => {
    event.target.value = event.target.value.replace(/^(\d*[.,]\d{2})\d+$/, '$1');
    updatePreview();
});
document.querySelector('#create-serving').addEventListener('click', () => openEditor());
document.querySelector('#cancel-serving-editor').addEventListener('click', () => dialog.close());
dialog.addEventListener('close', () => loadSources(null));
form.addEventListener('submit', async event => {
    event.preventDefault();
    if (!selected) return;
    const name = input('name').value.trim();
    if (!name) {
        message.textContent = 'Enter a serving name.';
        input('name').focus();
        return;
    }
    const current = editorGeneration;
    const saved = await saveDialog(dialog, saveButton, message, async report => {
        try {
            await saveServing(editingId, {
                name, unit: selected.unit, weight: parseDecimal(input('weight').value), foodId: selected.foodId, recipeId: selected.recipeId
            });
            return true;
        } catch (error) {
            report(error.message);
            return false;
        }
    }, () => current === editorGeneration);
    if (saved) loadServings(0);
});
loadServings(0);
