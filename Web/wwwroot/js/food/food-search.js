import {ingredientRow, nutritionSummary, roundFoodAmount as round2} from "./ingredient-row.js?v=diary-units";
import {amountByUnit, foodUnit, unitLabel} from "./food-amount.js";
import {formatNutritionInput, limitNutritionInputPrecision, readManualIngredient} from "./nutrition-inputs.js?v=manual-ingredients";
import {FOOD_KEY, write} from "../core/storage.js";
import {parseDecimal, fmt, setText} from "../core/utils.js";
import {servingMealItem, setupServingMeal} from "./serving-meal.js?v=typed-search";
import {scaleNutrition} from "./serving-data.js?v=my-servings";

function setupFoodSearch(picker, food, refresh) {
    const dialog = document.querySelector('#food-dialog');
    const form = document.querySelector('#food-form');
    const search = document.querySelector('#food-search');
    const results = document.querySelector('#food-search-results');
    const status = document.querySelector('#food-search-status');
    const warning = document.querySelector('#food-warning');
    const list = document.querySelector('#food-ingredient-list');
    const addButton = document.querySelector('#food-add-ingredient');
    const saveButton = document.querySelector('#food-save-meal');
    const fields = ['kcal', 'protein', 'carbs', 'fat', 'fiber'];
    if (!dialog || !form || !search || !results || !list || !addButton || !saveButton) {
        return;
    }

    const foodPicker = dialog.querySelector('#food-source-picker');
    const tabs = dialog.querySelector('.food-source-tabs');
    const sourceButtons = [...tabs.querySelectorAll('[data-food-source]')];
    const setActiveTab = source => sourceButtons.forEach(button => {
        const active = button.dataset.foodSource === source;
        button.classList.toggle('active', active);
        button.setAttribute('aria-pressed', String(active));
    });
    dialog.addEventListener('close', () => {
        if (!dialog.open) servingMeal.hide();
    });
    limitNutritionInputPrecision(form);
    const amountInput = form.elements.namedItem('grams');
    const unitInput = form.elements.namedItem('unit');
    let debounce = null;
    let abort = null;
    let searchNumber = 0;
    let ingredients = [];
    let currentSource = '';
    let searchSource = 'frida';
    let currentMode = 'search';
    let editingEntry = null;
    let adjustingItem = null;
    let selectedRecipe = null;
    let selectedFoodPer100 = null;
    let selectedUnit = 'g';
    let measurementUnit = 'g';
    let pieceAmount = null;
    let customizedRecipeIngredients = null;
    let recipeAmountBeforeCustomization = null;
    let recipeWeightFactor = 1;
    const number = key => parseDecimal(form.elements.namedItem(key).value);
    const mealName = dialog.querySelector('#food-meal-name');
    const servingMeal = setupServingMeal(dialog, item => {ingredients.push(item);
        if (!mealName.value.trim()) mealName.value = item.name;
        renderSummary();
    });

    function recipeMeasurement(recipe) {
        if (recipe.mealWeightInGrams > 0) {
            return {grams: recipe.mealWeightInGrams, unit: 'g'};
        }
        const amounts = amountByUnit((recipe.ingredients ?? []).map(item => ({...item, grams: item.amount})));
        if (amounts.size === 1) {
            const [[unit, grams]] = amounts;
            if (grams > 0) return {grams, unit};
        }
        return {grams: 1, unit: 'pc'};
    }

    function recipePortions(amount, unit) {
        return unit === 'pc' ? amount : amount / selectedRecipe.recipeFinishedWeight;
    }

    function convertRecipeAmount(amount, nextUnit) {
        const portions = amount > 0 ? recipePortions(amount, selectedUnit) : 1;
        return nextUnit === 'pc' ? portions : portions * selectedRecipe.recipeFinishedWeight;
    }

    function setUnitOptions() {
        for (const option of unitInput.options) {
            option.disabled = currentMode !== 'manual' && option.value !== measurementUnit && option.value !== 'pc';
        }
        unitInput.value = selectedUnit;
    }

    function activeIngredient() {
        if (form.hidden) {
            return null;
        }
        if (currentMode === 'manual' && !adjustingItem) {
            const item = readManualIngredient(form);
            return item && {...item, source: 'Manual entry', entryMode: 'manual'};
        }
        const name = form.elements.namedItem('name').value.trim();
        const grams = number('grams');
        if (!name || !Number.isFinite(grams) || grams <= 0) {
            return null;
        }
        const per100g = {};
        for (const key of fields) {
            const raw = form.elements.namedItem(key).value;
            if (key === 'fiber' && raw === '') {
                per100g[key] = null;
                continue;
            }
            const entered = parseDecimal(raw);
            if (!Number.isFinite(entered) || entered < 0) {
                return null;
            }
            const original = adjustingItem?.[key];
            const unchanged = original != null && selectedUnit === foodUnit(adjustingItem)
                && grams === Number(adjustingItem.grams) && entered === parseDecimal(formatNutritionInput(original));
            if (currentMode === 'search') {
                per100g[key] = unchanged ? Number(original) * 100 / grams : selectedFoodPer100[key];
            } else {
                per100g[key] = unchanged ? Number(original) : entered;
            }
        }
        return currentMode === 'recipe' && customizedRecipeIngredients
            ? {
                name, grams, unit: selectedUnit, source: currentSource, entryMode: 'recipe-custom',
                recipeFinishedWeight: selectedRecipe.recipeFinishedWeight,
                recipeMeasurementUnit: measurementUnit,
                recipeIngredients: selectedRecipe.recipeIngredients.map(ingredient => ({...ingredient})),
                ingredientItems: customizedRecipeIngredients.map(ingredient => ({
                    name: ingredient.name, grams: ingredient.grams, unit: ingredient.unit || 'g',
                    source: currentSource,
                    per100g: {...ingredient.per100g},
                    ...Object.fromEntries(fields.map(key => [key, ingredient.per100g[key] == null
                        ? null : ingredient.per100g[key] * ingredient.grams / 100]))
                })),
                ...Object.fromEntries(fields.map(key => [key, per100g[key]]))
            }
            : currentMode === 'recipe'
                ? {
                    name, grams, unit: selectedUnit, source: currentSource, entryMode: 'recipe',
                    recipeFinishedWeight: selectedRecipe.recipeFinishedWeight,
                    recipeMeasurementUnit: measurementUnit,
                    recipeIngredients: selectedRecipe.recipeIngredients.map(ingredient => ({...ingredient})),
                    ...Object.fromEntries(fields.map(key => [key, per100g[key]]))
                }
                : currentMode === 'manual'
                    ? {
                        name, grams, unit: selectedUnit, source: 'Manual entry', entryMode: 'manual',
                        ...Object.fromEntries(fields.map(key => [key, per100g[key]]))
                    }
                    : {
                        name, grams, unit: selectedUnit, per100g, source: currentSource, entryMode: 'search',
                        measurementUnit, pieceAmount,
                        ...Object.fromEntries(fields.map(key => [key,
                            per100g[key] === null ? null : per100g[key] * grams / 100]))
                    };
    }

    // Ingredient customization is independent from proportional recipe portions.
    function setRecipeCustomizationVisible(visible) {
        const panel = document.querySelector('#food-recipe-customization');
        const button = document.querySelector('#food-customize-recipe');
        panel.hidden = !visible;
        if (!visible) {
            document.querySelector('#food-recipe-ingredient-list').replaceChildren();
        }
        button.hidden = !selectedRecipe;
        button.textContent = visible ? 'Use standard portion' : 'Adjust ingredients';
        setUnitOptions();
    }

    function recipeIngredientTotals() {
        const values = customizedRecipeIngredients || [];
        const grams = values.every(ingredient => foodUnit(ingredient) === selectedUnit)
            ? values.reduce((total, ingredient) => total + ingredient.grams, 0) * recipeWeightFactor
            : number('grams');
        const totals = Object.fromEntries(fields.map(key => [key,
            key === 'fiber' && !values.some(ingredient => ingredient.per100g[key] != null)
                ? null
                : values.reduce((total, ingredient) => total + (ingredient.per100g[key] || 0) * ingredient.grams / 100,
                    0)
        ]));
        return {grams, ...totals};
    }

    function updateCustomizedRecipe() {
        const totals = recipeIngredientTotals();
        form.elements.namedItem('grams').value = round2(totals.grams);
        for (const key of fields) {
            form.elements.namedItem(key).value = formatNutritionInput(totals[key]);
        }
        const notes = document.querySelector('#food-meal-notes');
        if (!adjustingItem) {
            notes.value = customizedRecipeIngredients.map(ingredient =>
                `${ingredient.name} - ${fmt(ingredient.grams)} ${unitLabel(foodUnit(ingredient), ingredient.grams)}`).join(' | ');
        }
    }

    function renderRecipeCustomization() {
        const container = document.querySelector('#food-recipe-ingredient-list');
        container.replaceChildren();
        for (const ingredient of customizedRecipeIngredients) {
            const label = document.createElement('label');
            label.className = 'food-recipe-ingredient';
            const name = document.createElement('span');
            name.textContent = ingredient.name;
            const amount = document.createElement('input');
            amount.type = 'text';
            amount.inputMode = 'decimal';
            amount.value = round2(ingredient.grams);
            amount.setAttribute('aria-label', `Amount for ${ingredient.name} (${unitLabel(foodUnit(ingredient))})`);
            const unit = document.createElement('span');
            unit.textContent = unitLabel(foodUnit(ingredient));
            amount.addEventListener('input', () => {
                const value = parseDecimal(amount.value);
                if (!Number.isFinite(value) || value <= 0) {
                    amount.setCustomValidity('Enter an amount greater than 0.');
                    return;
                }
                amount.setCustomValidity('');
                ingredient.grams = value;
                updateCustomizedRecipe();
            });
            label.append(name, amount, unit);
            container.append(label);
        }
    }

    function resetRecipeCustomization() {
        customizedRecipeIngredients = null;
        setRecipeCustomizationVisible(false);
        if (selectedRecipe) {
            const finishedWeight = Number(selectedRecipe.recipeFinishedWeight);
            const originals = selectedRecipe.recipeIngredients ?? [];
            if (adjustingItem?.entryMode === 'recipe-custom' && (finishedWeight > 0 || selectedUnit === 'pc') && originals.length) {
                for (const key of fields) {
                    selectedRecipe[key] = key === 'fiber' && !originals.some(part => part[key] != null)
                        ? null
                        : originals.reduce((total, part) => total + Number(part[key] ?? 0) * Number(part.amount) / 100,
                            0)
                        * recipePortions(Number(selectedRecipe.grams), foodUnit(selectedRecipe));
                }
            }
            form.elements.namedItem('grams').readOnly = false;
            setUnitOptions();
            amountInput.value = recipeAmountBeforeCustomization ?? selectedRecipe.grams;
            if (adjustingItem) {
                recalculate();
                return;
            }
            const notes = document.querySelector('#food-meal-notes');
            notes.value = (selectedRecipe.recipeIngredients || []).map(ingredient =>
                `${ingredient.name} - ${fmt(ingredient.amount)} ${unitLabel(foodUnit(ingredient), ingredient.amount)}`).join(' | ');
            recalculate();
        }
    }

    function recalculate() {
        if (selectedFoodPer100) {
            const grams = number('grams');
            if (!(grams > 0)) {
                return;
            }
            const totals = scaleNutrition(selectedFoodPer100, grams / 100);
            for (const key of fields) {
                form.elements.namedItem(key).value = formatNutritionInput(totals[key]);
            }
            return;
        }
        if (currentMode !== 'recipe' || !selectedRecipe || customizedRecipeIngredients) {
            return;
        }
        const grams = number('grams');
        if (!Number.isFinite(grams) || grams <= 0) {
            return;
        }
        const ratio = recipePortions(grams, selectedUnit) / recipePortions(selectedRecipe.grams, foodUnit(selectedRecipe));
        const totals = scaleNutrition(selectedRecipe, ratio);
        for (const key of fields) {
            form.elements.namedItem(key).value = formatNutritionInput(totals[key]);
        }
    }

    function renderSummary() {
        list.replaceChildren();
        for (const [index, item] of ingredients.entries()) {
            const {row, amount, unit, nutrition} = ingredientRow(item, () => {
                if (adjustingItem === item) document.querySelector('#food-cancel-selection').click();
                ingredients.splice(index, 1);
                renderSummary();
            });
            if (item.servingBasis) {
                amount.type = 'number';
                amount.min = '1';
                amount.step = '1';
                amount.required = true;
                amount.value = item.servingQuantity;
                amount.setAttribute('aria-label', `Number of servings for ${item.name}`);
                unit.textContent = item.servingQuantity === 1 ? 'serving' : 'servings';
                amount.addEventListener('input', () => {
                    const updated = servingMealItem(item.servingBasis, amount.valueAsNumber);
                    amount.setCustomValidity(updated ? '' : 'Enter a valid number of servings.');
                    if (!updated) return;
                    Object.assign(item, updated);
                    unit.textContent = item.servingQuantity === 1 ? 'serving' : 'servings';
                    nutrition.textContent = `${fmt(item.grams)} g · ${nutritionSummary(item)}`;
                });
                nutrition.textContent = `${fmt(item.grams)} g · ${nutritionSummary(item)}`;
                list.append(row);
                continue;
            }
            amount.addEventListener('input', () => {
                const grams = parseDecimal(amount.value);
                const valid = Number.isFinite(grams) && grams > 0;
                amount.setCustomValidity(valid ? '' : 'Enter an amount greater than 0.');
                if (!valid) return;

                const ratio = grams / item.grams;
                for (const key of fields) {
                    if (item[key] != null) item[key] = Number(item[key]) * ratio;
                }
                if (item.entryMode === 'recipe-custom') {
                    item.ingredientItems = item.ingredientItems.map(part => ({
                        ...part,
                        grams: part.grams * ratio,
                        ...Object.fromEntries(fields.map(key => [key, part[key] == null ? null : part[key] * ratio]))
                    }));
                }
                item.grams = grams;
                unit.textContent = unitLabel(foodUnit(item), grams);
                nutrition.textContent = nutritionSummary(item);
            });
            const edit = document.createElement('button');
            edit.type = 'button';
            edit.className = 'btn secondary';
            edit.textContent = 'Edit nutrition';
            edit.setAttribute('aria-label', `Edit nutrition for ${item.name}`);
            edit.addEventListener('click', () => {
                adjustingItem = item;
                choose(item);
            });
            row.insertBefore(edit, row.lastElementChild);
            list.append(row);
        }
        setText('#food-ingredient-count', `${ingredients.length} added`);
    }


    function choose(item) {
        addButton.textContent = adjustingItem ? 'Update item' : 'Add to meal';
        selectedUnit = foodUnit(item);
        measurementUnit = item.recipeMeasurementUnit ?? item.measurementUnit ?? selectedUnit;
        pieceAmount = item.pieceAmount ?? null;
        form.hidden = false;
        form.elements.namedItem('name').value = item.name ?? '';
        amountInput.value = item.grams ?? 100;
        selectedRecipe = (item.entryMode === 'recipe' || item.entryMode === 'recipe-custom')
            ? {...item, entryMode: 'recipe'} : null;
        customizedRecipeIngredients = null;
        recipeAmountBeforeCustomization = null;
        recipeWeightFactor = 1;
        form.elements.namedItem('grams').readOnly = false;
        setRecipeCustomizationVisible(false);
        currentMode = (item.entryMode === 'recipe' || item.entryMode === 'recipe-custom')
            ? 'recipe' : item.entryMode === 'manual' || (['Manual entry',
                'Manuel registrering'].includes(item.source) && !item.per100g) || (item.type !== 'drink' && !item.per100g
                && !item.source) ? 'manual' : 'search';
        setUnitOptions();
        selectedFoodPer100 = currentMode === 'search' || (currentMode === 'manual' && selectedUnit === 'pc')
            ? Object.fromEntries(fields.map(key => [key,
                item.per100g?.[key] ?? (item[key] == null ? null : Number(item[key]) * 100 / Number(item.grams || 100))
            ]))
            : null;
        const per100Heading = document.querySelector('#food-value-heading');
        if (per100Heading) {
            per100Heading.textContent = currentMode === 'recipe'
                ? 'Nutrition for selected amount' : currentMode === 'manual'
                    ? 'Total nutrition' : 'Nutrition for selected amount';
        }
        for (const key of fields) {
            const value = currentMode === 'search' && !adjustingItem
                ? selectedFoodPer100[key] == null ? null : selectedFoodPer100[key] * Number(item.grams || 100) / 100
                : item[key];
            form.elements.namedItem(key).value = formatNutritionInput(value);
        }
        currentSource = ({
            'Manuel registrering': 'Manual entry', 'Mine opskrifter': 'My Recipes',
            'Mine fødevarer': 'My Foods'
        })[item.source] || item.source || 'Manual entry';
        if (!adjustingItem && ['My Recipes', 'Mine opskrifter'].includes(item.source)) {
            document.querySelector('#food-meal-name').value = item.name ?? '';
            const recipeIngredients = Array.isArray(item.recipeIngredients) ? item.recipeIngredients : [];
            document.querySelector('#food-meal-notes').value = recipeIngredients.map(ingredient =>
                `${ingredient.name} - ${fmt(ingredient.amount)} ${unitLabel(foodUnit(ingredient), ingredient.amount)}`).join(' | ');
        }
        setText('#food-source', `Source: ${currentSource}.`);
        warning.textContent = '';
        results.replaceChildren();
        document.querySelector('#food-editor-heading').textContent = currentMode === 'manual'
            ? 'Create food manually' : 'Selected food';
        if (item.entryMode === 'recipe-custom' && Array.isArray(item.ingredientItems)) {
            customizedRecipeIngredients = item.ingredientItems.map(ingredient => ({
                name: ingredient.name,
                unit: ingredient.unit || 'g',
                grams: Number(ingredient.grams),
                per100g: {...ingredient.per100g}
            }));
            const rawWeight = customizedRecipeIngredients.reduce((sum, ingredient) => sum + ingredient.grams, 0);
            if (rawWeight > 0) recipeWeightFactor = Number(item.grams) / rawWeight;
            form.elements.namedItem('grams').readOnly = true;
            setRecipeCustomizationVisible(true);
            renderRecipeCustomization();
        } else if (!adjustingItem) {
            recalculate();
        }
        form.scrollIntoView({behavior: 'smooth', block: 'nearest'});
    }

    function open(item = null, {edit = false} = {}) {
        clearTimeout(debounce);
        abort?.abort();
        searchNumber++;
        ingredients = [];
        editingEntry = edit ? item : null;
        adjustingItem = null;
        document.querySelector('#food-dialog-heading').textContent = edit ? 'Edit entry' : 'Create meal';
        foodPicker.hidden = false;
        setActiveTab(searchSource);
        servingMeal.hide();
        saveButton.textContent = edit ? 'Save changes' : 'Save meal';
        currentSource = '';
        currentMode = 'search';
        selectedRecipe = null;
        selectedFoodPer100 = null;
        customizedRecipeIngredients = null;
        form.elements.namedItem('grams').readOnly = false;
        setRecipeCustomizationVisible(false);
        search.value = '';
        form.reset();
        form.hidden = true;
        results.replaceChildren();
        warning.textContent = '';
        status.textContent = '';
        document.querySelector('#food-meal-name').value = '';
        document.querySelector('#food-meal-notes').value = '';
        renderSummary();
        dialog.showModal();
        if (item) {
            document.querySelector('#food-meal-name').value = item.name ?? '';
            document.querySelector('#food-meal-notes').value = item.notes ?? '';
            if (item.servingBasis) {
                const {name, grams, kcal, protein, carbs, fat, fiber, servingBasis, servingQuantity} = item;
                ingredients = [{name, grams, unit: 'g', kcal, protein, carbs, fat, fiber, servingBasis, servingQuantity}];
                renderSummary();
            } else if (item.entryMode === 'recipe' || item.entryMode === 'recipe-custom') {
                const {id, date, type, notes, ingredients: description, ...recipe} = item;
                ingredients = [recipe];
                renderSummary();
            } else if (Array.isArray(item.ingredientItems) && item.ingredientItems.length) {
                ingredients = item.ingredientItems.map(entry => ({...entry}));
                renderSummary();
            } else if (edit) {
                const {id, date, type, notes, ingredients: description, ...ingredient} = item;
                ingredients = [{
                    ...ingredient,
                    carbs: ingredient.carbs ?? 0,
                    ...(description ? {description} : {})
                }];
                renderSummary();
                adjustingItem = ingredients[0];
                choose(adjustingItem);
            } else {
                choose(item);
            }
        } else {
            search.focus();
        }
    }

    document.querySelector('#open-food').addEventListener('click', () => open());
    document.querySelector('#close-food').addEventListener('click', () => dialog.close());
    document.querySelector('#cancel-food').addEventListener('click', () => dialog.close());
    document.querySelector('#food-manual').addEventListener('click', () => {
        adjustingItem = null;
        choose({
            name: search.value.trim() || 'New food',
            grams: 100,
            source: 'Manual entry',
            kcal: null, protein: null, carbs: null, fat: null, fiber: null
        });
    });
    amountInput.addEventListener('input', recalculate);
    unitInput.addEventListener('change', () => {
        const nextUnit = unitInput.value;
        const amount = number('grams');
        if (selectedRecipe) {
            const nextAmount = convertRecipeAmount(amount, nextUnit);
            if (customizedRecipeIngredients) {
                recipeAmountBeforeCustomization = convertRecipeAmount(recipeAmountBeforeCustomization ?? amount, nextUnit);
                const rawAmount = customizedRecipeIngredients.reduce((sum, ingredient) => sum + ingredient.grams, 0);
                recipeWeightFactor = nextAmount / rawAmount;
            }
            amountInput.value = Number(nextAmount.toPrecision(12));
        } else if (currentMode === 'search') {
            const toPieces = nextUnit === 'pc';
            if (toPieces) pieceAmount = amount > 0 ? amount : 100;
            for (const key of fields) {
                if (selectedFoodPer100[key] == null) continue;
                selectedFoodPer100[key] *= toPieces ? pieceAmount : 1 / pieceAmount;
            }
            amountInput.value = toPieces ? 1 : Number((amount * pieceAmount).toPrecision(12));
        } else {
            selectedFoodPer100 = null;
            if (nextUnit === 'pc') {
                amountInput.value = 1;
                selectedFoodPer100 = Object.fromEntries(fields.map(key => {
                    const raw = form.elements.namedItem(key).value;
                    const value = parseDecimal(raw);
                    return [key, raw.trim() && Number.isFinite(value) && value >= 0 ? value * 100 : null];
                }));
            }
        }
        selectedUnit = nextUnit;
        if (currentMode !== 'manual') recalculate();
    });
    for (const key of fields) {
        form.elements.namedItem(key).addEventListener('input', () => {
            if (!selectedFoodPer100) {
                return;
            }
            const grams = number('grams');
            const raw = form.elements.namedItem(key).value;
            if (key === 'fiber' && raw.trim() === '') {
                selectedFoodPer100[key] = null;
                return;
            }
            const value = parseDecimal(raw);
            if (grams > 0 && Number.isFinite(value) && value >= 0) {
                selectedFoodPer100[key] = value * 100 / grams;
            }
        });
    }
    document.querySelector('#food-customize-recipe').addEventListener('click', () => {
        if (!selectedRecipe) {
            return;
        }
        if (customizedRecipeIngredients) {
            resetRecipeCustomization();
            return;
        }
        const originals = selectedRecipe.recipeIngredients || [];
        if (!originals.length) {
            warning.textContent = 'This recipe has no ingredients to adjust.';
            return;
        }
        const amount = number('grams');
        if (!Number.isFinite(amount) || amount <= 0) {
            warning.textContent = 'Enter an amount greater than 0.';
            return;
        }
        const portion = recipePortions(amount, selectedUnit);
        recipeAmountBeforeCustomization = amount;
        customizedRecipeIngredients = originals.map(ingredient => ({
            name: ingredient.name,
            unit: ingredient.unit,
            grams: Number(ingredient.amount) * portion,
            per100g: Object.fromEntries(fields.map(key => [key,
                ingredient[key] == null ? null : Number(ingredient[key])]))
        }));
        const rawWeight = customizedRecipeIngredients.reduce((sum, ingredient) => sum + ingredient.grams, 0);
        recipeWeightFactor = rawWeight > 0 ? amount / rawWeight : 1;
        form.elements.namedItem('grams').readOnly = true;
        setRecipeCustomizationVisible(true);
        renderRecipeCustomization();
        updateCustomizedRecipe();
    });
    document.querySelector('#food-cancel-selection').addEventListener('click', () => {
        form.hidden = true;
        form.reset();
        adjustingItem = null;
        selectedRecipe = null;
        selectedFoodPer100 = null;
        customizedRecipeIngredients = null;
        form.elements.namedItem('grams').readOnly = false;
        setRecipeCustomizationVisible(false);
        warning.textContent = '';
    });
    addButton.addEventListener('click', () => {
        warning.textContent = '';
        if (form.hidden || !form.reportValidity()) {
            warning.textContent = 'Choose a food and enter all nutritional values.';
            return;
        }
        if (customizedRecipeIngredients?.some(ingredient => !Number.isFinite(ingredient.grams)
            || ingredient.grams <= 0)) {
            warning.textContent = 'Check ingredient amounts.';
            return;
        }
        const item = activeIngredient();
        if (!item) {
            warning.textContent = 'Check the name, amount and all four nutritional values.';
            return;
        }
        const updatingIngredient = adjustingItem !== null;
        if (adjustingItem) {
            const index = ingredients.indexOf(adjustingItem);
            ingredients[index] = {...item, ...(adjustingItem.description ? {description: adjustingItem.description} : {})};
            adjustingItem = null;
        } else {
            ingredients.push(item);
        }
        form.hidden = true;
        form.reset();
        currentSource = '';
        currentMode = 'search';
        selectedRecipe = null;
        selectedFoodPer100 = null;
        customizedRecipeIngredients = null;
        form.elements.namedItem('grams').readOnly = false;
        setRecipeCustomizationVisible(false);
        search.value = '';
        results.replaceChildren();
        status.textContent = updatingIngredient ? `${item.name} updated.` : `${item.name} added. Search for another item.`;
        renderSummary();
        search.focus();
    });
    sourceButtons.forEach(button => {
        button.addEventListener('click', () => {
            const source = button.dataset.foodSource;
            clearTimeout(debounce);
            abort?.abort();
            searchNumber++;
            adjustingItem = null;
            form.hidden = true;
            setActiveTab(source);
            foodPicker.hidden = source === 'servings';
            if (source === 'servings') {
                servingMeal.open();
                return;
            }
            servingMeal.hide();
            searchSource = source;
            search.value = '';
            results.replaceChildren();
            status.textContent = '';
            search.focus();
        });
    });
    searchSource = 'library';
    setActiveTab(searchSource);
    search.addEventListener('input', scheduleSearch);

    function scheduleSearch() {
        clearTimeout(debounce);
        abort?.abort();
        const current = ++searchNumber;
        const source = searchSource;
        const q = search.value.trim();
        // Keep the current ingredient visible while the user searches again.
        results.replaceChildren();
        if (!q) {
            status.textContent = '';
            return;
        }
        if (source !== 'recipes' && q.length < 2) {
            status.textContent = 'Enter at least 2 characters.';
            return;
        }
        status.textContent = 'Searching…';
        debounce = setTimeout(async () => {
            if (current !== searchNumber) {
                return;
            }
            abort = new AbortController();
            try {
                const url = source === 'frida' ? '/api/foods/search?q=' + encodeURIComponent(q)
                    : source === 'recipes' ? '/api/library/recipes'
                        : '/api/library/foods?q=' + encodeURIComponent(q);
                const response = await fetch(url, {signal: abort.signal});
                const payload = await response.json();
                if (current !== searchNumber) {
                    return;
                }
                if (!response.ok) {
                    throw Error(payload.message || 'Search is unavailable.');
                }
                const items = (Array.isArray(payload) ? payload : []).filter(item =>
                    source !== 'recipes' || item.name.toLowerCase().includes(q.toLowerCase()));
                for (const item of items) {
                    const button = document.createElement('button');
                    button.type = 'button';
                    button.className = 'drink-result';
                    button.textContent = item.name + ' · ' + (source === 'recipes'
                        ? 'Recipe' : source === 'library' ? 'My Foods' : item.source);
                    button.addEventListener('click', () => {
                        adjustingItem = null;
                        if (source === 'recipes') {
                            const {grams, unit} = recipeMeasurement(item);
                            choose({
                                name: item.name,
                                grams, unit,
                                source: 'My Recipes',
                                entryMode: 'recipe',
                                recipeFinishedWeight: unit === 'pc' ? null : grams,
                                recipeMeasurementUnit: unit,
                                recipeIngredients: item.ingredients,
                                kcal: item.kcal,
                                protein: item.protein,
                                carbs: item.carbs,
                                fat: item.fat,
                                fiber: item.fiber
                            });
                        } else if (source === 'library') {
                            // The library API returns nutrition per 100 g/ml. Preserve it
                            // as the canonical source and display totals for the chosen amount.
                            const nutrition = Object.fromEntries(fields.map(key => [
                                key, item[key] ?? item[key[0].toUpperCase() + key.slice(1)] ?? null
                            ]));
                            if (fields.slice(0, 4).some(key => nutrition[key] == null)) {
                                status.textContent = 'The food data returned by the API is missing nutritional values.';
                                return;
                            }
                            choose({
                                name: item.name, grams: 100, unit: item.unit, source: 'My Foods', entryMode: 'search',
                                per100g: nutrition
                            });
                        } else {
                            choose(item);
                        }
                    });
                    results.append(button);
                }
                status.textContent = source === 'recipes'
                    ? (items.length ? `${items.length} recipes found.` : 'No recipes found.')
                    : (items.length ? `${items.length} foods found.` : 'No foods found. You can create one manually.');
            } catch (error) {
                if (current !== searchNumber || error.name === 'AbortError') {
                    return;
                }
                status.textContent = error.message || 'Search is unavailable. Use manual entry.';
            }
        }, 450);
    }
    saveButton.addEventListener('click', async () => {
        warning.textContent = '';
        if (!form.hidden || servingMeal.hasSelection()) {
            warning.textContent = 'Add the selected item to the list before saving.';
            return;
        }
        if ([...list.querySelectorAll('input')].some(input => !input.reportValidity())) return;
        const all = [...ingredients];
        if (!all.length) {
            warning.textContent = 'Add at least one item before saving the meal.';
            return;
        }
        const sum = key => key === 'fiber' && !all.some(item => item.fiber != null) ? null : all.reduce((total,
                                                                                                         item) => total + (Number(item[key]) || 0), 0);
        const nameInput = document.querySelector('#food-meal-name');
        const name = nameInput.value.trim();
        if (!name) {
            warning.textContent = 'Enter a meal name.';
            nameInput.focus();
            return;
        }
        if (name.length > 200) {
            warning.textContent = 'Meal name must be 200 characters or fewer.';
            return;
        }
        const amounts = amountByUnit(all);
        const unit = amounts.size === 1 ? amounts.keys().next().value : null;
        // Retain the existing amount field and keep different units distinct in ingredientItems.
        const grams = unit ? amounts.get(unit) : (amounts.get('g') ?? 0);
        const item = {
            id: editingEntry?.id ?? crypto.randomUUID(), date: editingEntry?.date ?? picker.value, name, type: 'food',
            grams, unit,
            notes: document.querySelector('#food-meal-notes').value.trim(),
            ingredients: all.map(entry => entry.description || `${entry.name} (${fmt(entry.grams)} ${unitLabel(foodUnit(entry), entry.grams)})`).join(', '),
            ingredientItems: all,
            per100g: unit && unit !== 'pc' && grams > 0 ? Object.fromEntries(fields.map(key => [
                key, sum(key) === null ? null : sum(key) * 100 / grams])) : undefined,
            ...Object.fromEntries(fields.map(key => [key, sum(key) === null ? null : Number(sum(key).toFixed(3))]))
        };
        let entries = food();
        if (editingEntry) {
            const index = entries.findIndex(entry => String(entry.id) === String(editingEntry.id));
            if (index < 0) {
                warning.textContent = 'This entry is no longer in the diary.';
                return;
            }
            const {
                entryMode, recipeFinishedWeight, recipeMeasurementUnit, recipeIngredients, servingBasis, servingQuantity, ...existing
            } = entries[index];
            entries = entries.map((entry, position) => position === index ? {...existing, ...item} : entry);
        } else {
            entries = [...entries, item];
        }
        saveButton.disabled = true;
        try {
            if (!await write(FOOD_KEY, entries)) {
                warning.textContent = 'Save not confirmed. Close this dialog and check the page message before trying again.';
                return;
            }
            dialog.close();
            refresh();
        } finally {
            saveButton.disabled = false;
        }
    });
    renderSummary();
    return open;
}

export {setupFoodSearch};
