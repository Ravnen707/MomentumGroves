import {displayNutrition, initializeNutritionRuntime, nutritionTotals, portion, portionNutrition} from "../tracking/nutrition-runtime.js";
import {setupLibraryPages} from "./library-pages.js";
import {parseDecimal as number} from "../core/utils.js";
import {nutritionSummary} from "./ingredient-row.js";
import {
    bindNutritionInputs, readNutrition, showMeasurement, nutritionFields, readManualIngredient
} from "./nutrition-inputs.js?v=manual-ingredients";

try {
    await initializeNutritionRuntime();
} catch (error) {
    document.querySelector('#library-food-message, #library-recipe-message').textContent = 'Could not load nutrition calculations.';
    throw error;
}

(() => {
    const $ = (selector, root = document) => root.querySelector(selector);
    const el = (tag, text, className) => {
        const node = document.createElement(tag);
        if (text !== undefined) node.textContent = text;
        if (className) node.className = className;
        return node;
    };

    const fmt = value => displayNutrition(Number(value)).toLocaleString('en-GB', {maximumFractionDigits: 2});
    const request = async (url, options) => {
        const response = await fetch(url, options);
        if (!response.ok) {
            let message = 'The action could not be completed.';
            try {
                message = (await response.json()).message || message;
            } catch {
            }
            throw new Error(message);
        }
        return response.status === 204 ? null : response.json();
    };
    const send = (url, method, value) => request(url, {
        method,
        headers: {'Content-Type': 'application/json'},
        body: JSON.stringify(value)
    });
    const foodPage = $('#library-foods');
    const recipePage = $('#library-recipes');

    if (foodPage) {
        const form = $('#library-food-form');
        bindNutritionInputs(form);
        const search = $('#library-food-search');
        const savedSearch = $('#library-saved-search');
        const moreButton = $('#library-food-more');
        const counter = $('#library-food-count');
        const results = $('#library-frida-results');
        const list = $('#library-food-list');
        const message = $('#library-food-message');
        let editId = null;
        let editVersion = null;
        const foodUrl = (id, version) => `/api/library/foods/${id}` +
            (version ? `?version=${encodeURIComponent(version)}` : '');
        let searchSequence = 0;
        const fill = food => {
            editId = food.id || null;
            editVersion = food.version;
            form.elements.namedItem('name').value = food.name ?? '';
            form.elements.namedItem('unit').value = food.unit ?? '';
            for (const key of ['kcal', 'protein', 'carbs', 'fat', 'fiber']) {
                showMeasurement(form.elements.namedItem(key), food[key]);
            }
            $('#library-food-heading').textContent = editId ? 'Edit food' : 'Create food manually';
            form.scrollIntoView({behavior: 'smooth', block: 'start'});
        };
        const reset = () => {
            editId = null;
            editVersion = null;
            form.reset();
            $('#library-food-heading').textContent = 'Create food manually';
        };
        const appendFoods = saved => {
            for (const food of saved) {
                const row = el('div', undefined, 'library-item');
                const details = el('div');
                details.append(el('strong', food.name), el('small',
                    `${fmt(food.kcal)} kcal · P ${fmt(food.protein)} · C ${fmt(food.carbs)} · F ${fmt(
                    food.fat)} · Fibre ${food.fiber == null ? '–' : fmt(food.fiber)} / 100 ${food.unit}`));
                const edit = el('button', 'Edit', 'btn secondary');
                edit.type = 'button';
                edit.onclick = () => fill(food);
                const remove = el('button', 'Delete', 'btn danger');
                remove.type = 'button';
                remove.onclick = async () => {
                    if (!confirm(`Delete ${food.name}?`)) return;
                    try {
                        await request(foodUrl(food.id, food.version), {method: 'DELETE'});
                        await reload();
                    } catch (error) {
                        message.textContent = error.message;
                    }
                };
                row.append(details, edit, remove);
                list.append(row);
            }
            if (!list.childElementCount) list.append(el('p', 'No saved foods found.', 'muted'));
        };
        let timeout;
        search.addEventListener('input', () => {
            results.replaceChildren();
            clearTimeout(timeout);
            const query = search.value.trim();
            const seq = ++searchSequence;
            if (query.length < 2) return;
            timeout = setTimeout(async () => {
                try {
                    const foods = await request('/api/foods/search?q=' + encodeURIComponent(query));
                    if (seq !== searchSequence) return;
                    results.append(el('h3', 'Results from DTU Frida'));
                    for (const food of foods) {
                        const button = el('button', `${food.name} · ${fmt(food.kcal ?? 0)} kcal / 100 g`,
                            'library-result-button');
                        button.type = 'button';
                        button.onclick = () => fill({
                            ...food,
                            unit: 'g',
                            kcal: food.kcal ?? 0,
                            protein: food.protein ?? 0,
                            carbs: food.carbs ?? 0,
                            fat: food.fat ?? 0
                        });
                        results.append(button);
                    }
                } catch (error) {
                    message.textContent = error.message;
                }
            }, 350);
        });
        const reload = setupLibraryPages({
            library: 'foods', search: savedSearch, list, more: moreButton, status: message, counter, append: appendFoods
        });
        $('#library-food-reset').onclick = reset;
        form.addEventListener('submit', async event => {
            event.preventDefault();
            const nutrition = readNutrition(form);
            if (!nutrition) {
                message.textContent = 'Enter nonnegative nutrition values or leave fields blank.';
                return;
            }
            const value = {name: form.elements.namedItem('name').value, unit: form.elements.namedItem('unit').value, ...nutrition};
            try {
                await send(editId ? foodUrl(editId, editVersion) : '/api/library/foods', editId ? 'PUT' : 'POST',
                    value);
                reset();
                if (await reload()) message.textContent = 'Food saved.';
            } catch (error) {
                message.textContent = error.message;
            }
        });
        reload();
    }

    if (recipePage) {
        const recipeDate = new Intl.DateTimeFormat('da-DK', {
            timeZone: 'Europe/Copenhagen',
            dateStyle: 'short',
            timeStyle: 'short'
        });
        const form = $('#library-recipe-form');
        const recipeName = form.elements.namedItem('name');
        const ingredientsRoot = $('#library-recipe-ingredients');
        const search = $('#library-recipe-search');
        const results = $('#library-recipe-food-results');
        const list = $('#library-recipe-list');
        const savedSearch = $('#library-saved-recipe-search');
        const message = $('#library-recipe-message');
        const moreButton = $('#library-recipe-more');
        const manualDialog = $('#food-dialog');
        const manualForm = $('#food-form', manualDialog);
        const manualWarning = $('#recipe-manual-warning');
        const manualInput = key => manualForm.elements.namedItem(key);
        bindNutritionInputs(manualForm);
        let foods = [], ingredients = [], editId = null;
        let manualItem = null;
        let enterWholeRecipe = false;
        const ingredientFood = item => item.manualFood ?? item.savedFood;
        const wholeRecipeNutrition = () => ingredients.length === 1 && ingredients[0].manualFood ? ingredients[0] : null;

        const openManual = (item, wholeRecipe) => {
            manualItem = item;
            enterWholeRecipe = wholeRecipe;
            manualForm.reset();
            manualWarning.textContent = '';
            const food = item?.manualFood;
            manualInput('name').value = wholeRecipe ? recipeName.value.trim() : food.name;
            manualInput('grams').value = item?.amount ?? 100;
            manualInput('unit').value = food?.unit ?? 'g';
            for (const key of nutritionFields) {
                showMeasurement(manualInput(key), portion(food?.[key], item?.amount));
            }
            $('#food-editor-heading', manualDialog).textContent = wholeRecipe ? 'Enter recipe nutrition' : 'Edit manual ingredient';
            $('#food-add-ingredient', manualDialog).textContent = wholeRecipe ? 'Apply nutrition' : 'Update ingredient';
            manualDialog.showModal();
        };
        function manualNutrition(entered) {
            const {name, grams: amount, unit} = entered;
            const manualFood = {name, unit};
            for (const key of nutritionFields) {
                const previous = manualItem?.manualFood[key];
                const unchanged = previous != null && amount === manualItem.amount && unit === manualItem.manualFood.unit
                    && entered[key] === portion(previous, amount);
                manualFood[key] = unchanged ? previous : portion(entered[key], 100, amount);
            }
            return manualFood;
        }

        const addManual = () => {
            if (!manualForm.reportValidity()) return;
            const entered = readManualIngredient(manualForm);
            if (!entered) {
                manualWarning.textContent = 'Check the name, amount and any entered nutrition values.';
                return;
            }

            const {name, grams: amount} = entered;
            const manualFood = manualNutrition(entered);
            if (nutritionFields.some(key => manualFood[key] != null && !Number.isFinite(manualFood[key]))) {
                manualWarning.textContent = 'Check that the amount and nutritional values can be used together.';
                return;
            }
            if (enterWholeRecipe) {
                if (!manualItem && ingredients.length
                    && !confirm('Replace the ingredients in this draft with the total nutrition you entered?')) return;
                ingredients = [{amount, manualFood}];
                recipeName.value = name;
                search.value = '';
            } else {
                Object.assign(manualItem, {amount, manualFood});
            }
            manualDialog.close();
            renderIngredients();
            renderSearch();
        };
        $('#food-manual').onclick = () => openManual(wholeRecipeNutrition(), true);
        $('#food-cancel-selection', manualDialog).onclick = () => manualDialog.close();
        $('#food-add-ingredient', manualDialog).onclick = addManual;
        manualForm.addEventListener('submit', event => {
            event.preventDefault();
            addManual();
        });
        manualInput('unit').addEventListener('change', () => {
            if (manualInput('unit').value === 'pc') manualInput('grams').value = 1;
        });

        const reset = () => {
            editId = null;
            ingredients = [];
            form.reset();
            search.value = '';
            $('#library-recipe-heading').textContent = 'Create recipe';
            renderIngredients();
            renderSearch();
        };
        const renderIngredients = () => {
            ingredientsRoot.replaceChildren();
            for (const item of ingredients) {
                const food = ingredientFood(item);
                if (!food) continue;
                const row = el('div', undefined, 'library-item');
                const details = el('div');
                const nutrition = el('small');
                details.append(el('strong', food.name), nutrition);
                const showNutrition = () => {
                    nutrition.textContent = item.amount > 0
                        ? nutritionSummary(portionNutrition(food, item.amount), fmt)
                        : '';
                };
                showNutrition();
                const input = el('input');
                input.type = 'text';
                input.inputMode = 'decimal';
                input.min = '0.001';
                input.step = 'any';
                input.value = item.amount;
                input.setAttribute('aria-label', `Amount ${food.name} (${food.unit})`);
                input.oninput = () => {
                    item.amount = number(input.value);
                    showNutrition();
                    preview();
                };
                const unit = el('span', food.unit, 'muted');
                const remove = el('button', '✕', 'btn secondary');
                remove.type = 'button';
                remove.onclick = () => {
                    ingredients = ingredients.filter(x => x !== item);
                    renderIngredients();
                    renderSearch();
                };
                row.classList.add('library-ingredient-row');
                row.append(details, input, unit, remove);
                if (item.manualFood) {
                    const editManual = el('button', 'Edit nutrition', 'btn secondary');
                    editManual.type = 'button';
                    editManual.setAttribute('aria-label', `Edit nutrition for ${food.name}`);
                    editManual.onclick = () => openManual(item, item === wholeRecipeNutrition());
                    row.append(editManual);
                }
                ingredientsRoot.append(row);
            }
            if (!ingredients.length) ingredientsRoot.append(el('p', 'No ingredients selected.', 'muted'));
            preview();
        };
        const preview = () => {
            const weight = number(form.elements.namedItem('finishedWeight').value);
            const measured = ingredients.filter(item => Number.isFinite(item.amount) && item.amount > 0);
            const amounts = nutritionTotals(measured.map(ingredientFood), measured.map(item => item.amount));
            const totals = key => amounts[key];
            const nutrients = {kcal: ' kcal', protein: ' g', carbs: ' g', fat: ' g'};
            for (const [key, suffix] of Object.entries(nutrients)) {
                const field = $(`#recipe-live-${key}`);
                if (field) field.textContent = `${fmt(totals(key))}${suffix}`;
            }
            const fiber = $('#recipe-live-fiber');
            const hasFiber = ingredients.some(item => {
                const food = ingredientFood(item);
                return food && food.fiber !== null && food.fiber !== undefined && Number.isFinite(Number(food.fiber));
            });
            if (fiber && hasFiber) {
                const partial = ingredients.some(item => ingredientFood(item)?.fiber == null);
                fiber.textContent = fmt(totals('fiber')) + (partial ? ' g (partial)' : ' g');
            } else if (fiber) {
                fiber.textContent = 'Not specified';
            }
            const totalWeight = $('#recipe-live-weight');
            if (totalWeight) {
                totalWeight.textContent = ingredients.every(item => ingredientFood(item).unit === 'g')
                    ? `${fmt(ingredients.reduce((sum, item) => sum + (Math.max(item.amount, 0)), 0))} g`
                    : 'Not specified';
            }
            const node = $('#library-recipe-preview');
            if (!ingredients.length || (!(weight > 0) && !wholeRecipeNutrition())) {
                node.textContent = 'Waiting for ingredients and meal weight';
                node.classList.remove('ready');
                return;
            }
            const total = totals;
            node.textContent =
                `Ready to use · ${fmt(total('kcal'))} kcal total · P ${fmt(total('protein'))} · C ${fmt(total(
                'carbs'))} · F ${fmt(total('fat'))}`;
            node.classList.add('ready');
        };
        const renderSearch = () => {
            results.replaceChildren();
            search.disabled = wholeRecipeNutrition() !== null;
            if (search.disabled) return;
            const query = search.value.trim().toLowerCase();
            if (!query) return;
            for (const food of foods.filter(x => x.name.toLowerCase().includes(query)
                && !ingredients.some(i => i.foodId === x.id)).slice(0, 15)) {
                const button = el('button', `${food.name} (per 100 ${food.unit})`, 'library-result-button');
                button.type = 'button';
                button.onclick = () => {
                    ingredients.push({foodId: food.id, amount: 100, savedFood: food});
                    search.value = '';
                    renderIngredients();
                    renderSearch();
                };
                results.append(button);
            }
        };
        const edit = recipe => {
            editId = recipe.id;
            form.elements.namedItem('name').value = recipe.name;
            form.elements.namedItem('finishedWeight').value = recipe.finishedWeight ?? '';
            ingredients = recipe.ingredients.map(item => item.foodId == null
                ? {
                    amount: item.amount,
                    manualFood: Object.fromEntries(['name', 'unit', ...nutritionFields].map(key => [key, item[key]]))
                }
                : {foodId: item.foodId, amount: item.amount, savedFood: item});
            $('#library-recipe-heading').textContent = 'Edit recipe';
            renderIngredients();
            renderSearch();
            form.scrollIntoView({behavior: 'smooth', block: 'start'});
        };
        const appendRecipes = recipes => {
            for (const recipe of recipes) {
                const row = el('div', undefined, 'library-item');
                const info = el('div');
                info.append(el('strong', recipe.name), el('small',
                    recipe.finishedWeight
                    ? `${fmt(recipe.finishedWeight)} g meal · ${fmt(recipe.kcal)} kcal total · P ${fmt(
                    recipe.protein)} · C ${fmt(recipe.carbs)} · F ${fmt(recipe.fat)}` : 'Waiting for finished weight'));
                const created = el('time', recipeDate.format(new Date(recipe.createdUtc)));
                created.dateTime = recipe.createdUtc;
                const creationDetails = el('small', 'Created ');
                creationDetails.append(created, ' Copenhagen time');
                info.append(creationDetails);
                const editButton = el('button', 'Edit', 'btn secondary');
                editButton.type = 'button';
                editButton.onclick = () => edit(recipe);
                const cloneButton = el('button', 'Clone', 'btn secondary');
                cloneButton.type = 'button';
                cloneButton.onclick = () => {
                    edit({...recipe, id: null, name: `${recipe.name} – kopi`, finishedWeight: null});
                    editId = null;
                    $('#library-recipe-heading').textContent = 'New recipe (clone)';
                };
                const deleteButton = el('button', 'Delete', 'btn danger');
                deleteButton.type = 'button';
                deleteButton.onclick = async () => {
                    if (!confirm(`Delete ${recipe.name}?`)) return;
                    try {
                        await request(`/api/library/recipes/${recipe.id}`, {method: 'DELETE'});
                        await reload();
                    } catch (error) {
                        message.textContent = error.message;
                    }
                };
                row.append(info, editButton, cloneButton, deleteButton);
                list.append(row);
            }
            if (!list.childElementCount) {
                const empty = savedSearch.value.trim() ? 'No matching recipes found.' : 'No recipes saved yet.';
                list.append(el('p', empty, 'muted'));
            }
        };
        const reload = setupLibraryPages({
            library: 'recipes', search: savedSearch, list, more: moreButton, status: message, append: appendRecipes
        });
        search.addEventListener('input', renderSearch);
        form.elements.namedItem('finishedWeight').addEventListener('input', preview);
        $('#library-recipe-reset').onclick = reset;
        $('#library-recipe-clone').onclick = () => {
            if (!form.elements.namedItem('name').value.trim() || !ingredients.length) {
                message.textContent = 'Enter the recipe name and ingredients first.';
                return;
            }
            editId = null;
            form.elements.namedItem('name').value = `${form.elements.namedItem('name').value.trim()} – kopi`;
            form.elements.namedItem('finishedWeight').value = '';
            $('#library-recipe-heading').textContent = 'New recipe (clone)';
            form.requestSubmit();
        };
        form.addEventListener('submit', async event => {
            event.preventDefault();
            if (!ingredients.length || ingredients.some(x => !Number.isFinite(x.amount) || x.amount <= 0)) {
                message.textContent = 'Choose ingredients and valid amounts.';
                return;
            }
            const weight = form.elements.namedItem('finishedWeight').value.trim();
            const finishedWeight = weight ? number(weight) : null;
            if (finishedWeight !== null && (!Number.isFinite(finishedWeight) || finishedWeight <= 0)) {
                message.textContent = 'Enter a positive meal weight or leave it blank.';
                return;
            }
            const manualRecipe = wholeRecipeNutrition();
            const value = {
                name: recipeName.value,
                finishedWeight,
                ingredients: ingredients.map(item => ({
                    foodId: item.foodId,
                    amount: item.amount,
                    manualFood: item === manualRecipe ? {...item.manualFood, name: recipeName.value} : item.manualFood
                }))
            };
            try {
                await send(editId ? `/api/library/recipes/${editId}` : '/api/library/recipes', editId ? 'PUT' : 'POST',
                    value);
                reset();
                if (await reload()) message.textContent = 'Recipe saved.';
            } catch (error) {
                message.textContent = error.message;
            }
        });
        request('/api/library/foods').then(items => {
            foods = items;
            renderIngredients();
            renderSearch();
        }).catch(error => message.textContent = error.message);
        reload();
        renderIngredients();
    }
})();
