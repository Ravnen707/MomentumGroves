import {saveDialog} from "../modals/save-dialog.js";
import {ingredientRow, nutritionSummary, roundFoodAmount as round2} from "./ingredient-row.js?v=diary-units";
import {amountByUnit, foodUnit, unitLabel} from "./food-amount.js";
import {bindNutritionInputs, readNutrition, readManualIngredient, showMeasurement} from "./nutrition-inputs.js?v=manual-ingredients";
import {FOOD_KEY, write} from "../core/storage.js";
import {parseDecimal, fmt, setText} from "../core/utils.js";
import {servingMealItem, setupServingMeal} from "./serving-meal.js?v=typed-search";
import {
    customAmount, describeIngredient, manualDrink, manualTotals, suggestedMealName,
    nutritionTotals, portion, portionNutrition, recipeAmount, recipeFactor, resolveNutrition
} from "../tracking/nutrition-runtime.js";

function ingredientMode(item) {
    if (item.entryMode === 'recipe' || item.entryMode === 'recipe-custom') return 'recipe';
    if (item.entryMode === 'manual') return 'manual';
    if (!item.per100g && ['Manual entry', 'Manuel registrering'].includes(item.source)) return 'manual';
    if (!item.per100g && !item.source && item.type !== 'drink') return 'manual';
    return 'search';
}

function searchUrl(source, query) {
    if (source === 'recipes') return '/api/library/recipes';
    const endpoint = source === 'frida' ? '/api/foods/search?q=' : '/api/library/foods?q=';
    return endpoint + encodeURIComponent(query);
}

function searchSummary(source, count) {
    if (source === 'recipes') return count ? `${count} recipes found.` : 'No recipes found.';
    return count ? `${count} foods found.` : 'No foods found. You can create one manually.';
}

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
    bindNutritionInputs(form);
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
    let manualBasis = null;
    let originalIngredients;
    let selectedRecipe = null;
    let selectedFoodPer100 = null;
    let selectedUnit = 'g';
    let measurementUnit = 'g';
    let pieceAmount = null;
    let customizedRecipeIngredients = null;
    let recipeAmountBeforeCustomization = null;
    let recipeRawAmount = 1;
    let customPortion = 1;
    const number = key => parseDecimal(form.elements.namedItem(key).value);
    const mealName = dialog.querySelector('#food-meal-name');
    const servingMeal = setupServingMeal(dialog, (item, original) => {
        if (original) Object.assign(original, item);
        else ingredients.push(item);
        mealName.value = suggestedMealName(mealName.value, item.name);
        renderSummary();
    });


    function recipePortions(amount, unit) {
        return unit === 'pc' ? amount : recipeAmount(amount, selectedRecipe.recipeFinishedWeight, true);
    }

    function convertRecipeAmount(amount, nextUnit) {
        if (nextUnit === selectedUnit) return amount;
        return recipeAmount(amount, selectedRecipe.recipeFinishedWeight, nextUnit === 'pc');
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
        const values = readNutrition(form, Boolean(adjustingItem));
        if (!values) return null;
        if (currentMode === 'recipe') return recipeEntry(name, grams, values);
        if (currentMode === 'manual') {
            return {name, grams, unit: selectedUnit, source: 'Manual entry', entryMode: 'manual', ...values};
        }
        const per100g = {...selectedFoodPer100};
        for (const key of fields) {
            if (values[key] != null && (per100g[key] == null || !Number.isFinite(Number(per100g[key])))) {
                per100g[key] = portion(values[key], 100, grams);
            }
        }
        if (!validAmounts(per100g)) return null;
        return {name, grams, unit: selectedUnit, per100g, source: currentSource, entryMode: 'search',
            measurementUnit, pieceAmount, ...values};
    }

    function validAmounts(values) {
        return fields.every(key => values[key] == null || Number.isFinite(Number(values[key])));
    }

    function recipeEntry(name, grams, values) {
        const recipe = {
            name, grams, unit: selectedUnit, source: currentSource,
            entryMode: customizedRecipeIngredients ? 'recipe-custom' : 'recipe',
            recipeFinishedWeight: selectedRecipe.recipeFinishedWeight,
            recipeMeasurementUnit: measurementUnit,
            recipeIngredients: selectedRecipe.recipeIngredients.map(ingredient => ({...ingredient}))
        };
        if (customizedRecipeIngredients) {
            recipe.ingredientItems = customizedRecipeIngredients.map(ingredient => ({
                name: ingredient.name, grams: ingredient.grams, unit: ingredient.unit || 'g',
                source: currentSource,
                per100g: {...ingredient.per100g},
                ...portionNutrition(ingredient.per100g, ingredient.grams)
            }));
            if (recipe.ingredientItems.some(ingredient => !validAmounts(ingredient))) return null;
        }
        return {...recipe, ...values};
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
        const grams = customAmount(customPortion, selectedUnit, recipeRawAmount,
            values.map(part => part.grams), values.map(part => foodUnit(part)));
        const totals = nutritionTotals(values.map(ingredient => ingredient.per100g), values.map(ingredient => ingredient.grams));
        return {grams, ...totals};
    }

    function updateCustomizedRecipe() {
        const totals = recipeIngredientTotals();
        form.elements.namedItem('grams').value = totals.grams;
        for (const key of fields) {
            showMeasurement(form.elements.namedItem(key), totals[key]);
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
                const totals = nutritionTotals(originals, originals.map(part => Number(part.amount)));
                const portions = recipePortions(Number(selectedRecipe.grams), foodUnit(selectedRecipe));
                Object.assign(selectedRecipe, portionNutrition(totals, portions, 1));
            }
            form.elements.namedItem('grams').readOnly = false;
            setUnitOptions();
            amountInput.value = recipeAmountBeforeCustomization ?? selectedRecipe.grams;
            recalculate();
        }
    }

    function recalculate() {
        if (currentMode === 'manual' && manualBasis) {
            const amount = number('grams');
            if (amount > 0) {
                const scaled = manualTotals(manualBasis, amount);
                amountInput.setCustomValidity(scaled ? '' : 'Check the portion size.');
                if (!scaled) return;
                for (const key of fields) showMeasurement(form.elements.namedItem(key), scaled[key]);
            }
            return;
        }
        if (selectedFoodPer100) {
            const grams = number('grams');
            if (!(grams > 0)) {
                return;
            }
            const totals = portionNutrition(selectedFoodPer100, grams);
            for (const key of fields) {
                showMeasurement(form.elements.namedItem(key), totals[key]);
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
        const ratio = recipeFactor(selectedRecipe, foodUnit(selectedRecipe), grams, selectedUnit);
        const totals = portionNutrition(selectedRecipe, ratio, 1);
        for (const key of fields) {
            showMeasurement(form.elements.namedItem(key), totals[key]);
        }
    }

    function updateTotals() {
        const invalid = list.querySelector('input:invalid');
        const totals = ingredients.length && !invalid ? nutritionTotals(ingredients) : null;
        setText('#food-meal-totals', totals && validAmounts(totals) ? nutritionSummary(totals)
            : ingredients.length ? 'Check ingredient amounts and nutrition.' : '');
    }

    list.addEventListener('input', updateTotals);

    function renderSummary() {
        list.replaceChildren();
        for (const [index, item] of ingredients.entries()) {
            const {row, amount, unit, nutrition} = ingredientRow(item, () => {
                if (adjustingItem === item) document.querySelector('#food-cancel-selection').click();
                if (servingMeal.isEditing(item)) servingMeal.open();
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
                    const updated = servingMealItem(item.servingBasis, amount.valueAsNumber, true);
                    amount.setCustomValidity(updated ? '' : 'Enter a valid number of servings.');
                    if (!updated) return;
                    Object.assign(item, updated);
                    unit.textContent = item.servingQuantity === 1 ? 'serving' : 'servings';
                    nutrition.textContent = `${fmt(item.grams)} ${unitLabel(foodUnit(item))} · ${nutritionSummary(item)}`;
                });
                nutrition.textContent = `${fmt(item.grams)} ${unitLabel(foodUnit(item))} · ${nutritionSummary(item)}`;
                const editServing = document.createElement('button');
                editServing.type = 'button';
                editServing.className = 'btn secondary';
                editServing.textContent = 'Edit nutrition';
                editServing.setAttribute('aria-label', `Edit nutrition for ${item.name}`);
                editServing.addEventListener('click', () => {
                    dialog.querySelector('[data-food-source="servings"]').click();
                    servingMeal.edit(item);
                });
                row.insertBefore(editServing, row.lastElementChild);
                list.append(row);
                continue;
            }
            const snapshot = {...item};
            amount.addEventListener('input', () => {
                const grams = parseDecimal(amount.value);
                const valid = Number.isFinite(grams) && grams > 0;
                amount.setCustomValidity(valid ? '' : 'Enter an amount greater than 0.');
                if (!valid) return;

                const ratio = recipeFactor(snapshot, foodUnit(snapshot), grams, foodUnit(snapshot));
                const totals = ingredientMode(item) === 'manual' ? manualTotals(snapshot, grams)
                    : item.per100g ? portionNutrition(item.per100g, grams) : portionNutrition(snapshot, ratio, 1);
                if (!totals || !validAmounts(totals)) {
                    amount.setCustomValidity('Check the portion size.');
                    return;
                }
                if (item.entryMode === 'recipe-custom') {
                    const parts = snapshot.ingredientItems.map(part => ({
                        ...part, grams: part.grams * ratio, ...(part.per100g
                            ? portionNutrition(part.per100g, part.grams * ratio) : portionNutrition(part, ratio, 1))
                    }));
                    if (parts.some(part => !Number.isFinite(part.grams) || part.grams <= 0 || !validAmounts(part))) {
                        amount.setCustomValidity('Check the ingredient amounts.');
                        return;
                    }
                    item.ingredientItems = parts;
                }
                Object.assign(item, totals);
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
                if (servingMeal.hasSelection()) {
                    warning.textContent = 'Finish or cancel the selected serving first.';
                    return;
                }
                adjustingItem = item;
                choose(item);
            });
            row.insertBefore(edit, row.lastElementChild);
            list.append(row);
        }
        updateTotals();
        setText('#food-ingredient-count', `${ingredients.length} added`);
    }


    function populateNutrition(item) {
        selectedFoodPer100 = null;
        if (currentMode === 'search') {
            selectedFoodPer100 = Object.fromEntries(fields.map(key => {
                const stored = item.per100g?.[key];
                if (stored != null) return [key, stored];
                return [key, portion(item[key], 100, Number(item.grams || 100))];
            }));
        }
        const heading = document.querySelector('#food-value-heading');
        if (heading) {
            heading.textContent = currentMode === 'manual' ? 'Total nutrition' : 'Nutrition for selected amount';
        }
        for (const key of fields) {
            let value = item[key];
            if (currentMode === 'search' && !adjustingItem) {
                const basis = selectedFoodPer100[key];
                value = portion(basis, Number(item.grams || 100));
            }
            showMeasurement(form.elements.namedItem(key), value ?? null);
        }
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
        recipeRawAmount = 1;
        form.elements.namedItem('grams').readOnly = false;
        setRecipeCustomizationVisible(false);
        currentMode = ingredientMode(item);
        amountInput.setCustomValidity('');
        manualBasis = currentMode === 'manual' && adjustingItem ? {...item} : null;
        setUnitOptions();
        populateNutrition(item);
        currentSource = ({
            'Manuel registrering': 'Manual entry', 'Mine opskrifter': 'My Recipes',
            'Mine fødevarer': 'My Foods'
        })[item.source] || item.source || 'Manual entry';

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
            customPortion = Number(item.grams);
            recipeRawAmount = rawWeight;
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
                ingredients = [{name, grams, unit: servingBasis.unit ?? item.unit ?? 'g', kcal, protein, carbs, fat, fiber, servingBasis, servingQuantity}];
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
        originalIngredients = edit ? JSON.stringify(ingredients) : null;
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
    function changeRecipeUnit(amount, nextUnit) {
        const nextAmount = convertRecipeAmount(amount, nextUnit);
        if (customizedRecipeIngredients) {
            const rawAmount = customizedRecipeIngredients.reduce((sum, ingredient) => sum + ingredient.grams, 0);
            recipeAmountBeforeCustomization = convertRecipeAmount(recipeAmountBeforeCustomization ?? amount, nextUnit);
            customPortion = nextAmount;
            recipeRawAmount = rawAmount;
        }
        amountInput.value = nextAmount;
    }

    function changeSearchUnit(amount, nextUnit) {
        const toPieces = nextUnit === 'pc';
        if (toPieces) pieceAmount = amount > 0 ? amount : 100;
        for (const key of fields) {
            if (selectedFoodPer100[key] == null) continue;
            selectedFoodPer100[key] = toPieces ? portion(selectedFoodPer100[key], pieceAmount, 1)
                : portion(selectedFoodPer100[key], 1, pieceAmount);
        }
        amountInput.value = toPieces ? 1 : amount * pieceAmount;
    }

    unitInput.addEventListener('change', () => {
        const nextUnit = unitInput.value;
        const amount = number('grams');
        if (selectedRecipe) {
            changeRecipeUnit(amount, nextUnit);
        } else if (currentMode === 'search') {
            changeSearchUnit(amount, nextUnit);
        } else if (nextUnit === 'pc') {
            amountInput.value = 1;
        }
        selectedUnit = nextUnit;
        recalculate();
    });
    for (const key of fields) {
        form.elements.namedItem(key).addEventListener('input', () => {
            const grams = number('grams');
            if (currentMode === 'manual') {
                manualBasis = null;
                if (!(grams > 0)) return;
                const entered = readNutrition(form, Boolean(adjustingItem));
                amountInput.setCustomValidity('');
                manualBasis = entered && {...entered, grams};
                return;
            }
            if (!selectedFoodPer100) return;
            const values = readNutrition(form, Boolean(adjustingItem));
            selectedFoodPer100[key] = grams > 0 && values ? portion(values[key], 100, grams) : NaN;
            if (!values || !(grams > 0)) return;
            for (const field of fields) {
                if (Number.isNaN(selectedFoodPer100[field])) selectedFoodPer100[field] = portion(values[field], 100, grams);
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
        customPortion = amount;
        customizedRecipeIngredients = originals.map(ingredient => ({
            name: ingredient.name,
            unit: ingredient.unit,
            grams: Number(ingredient.amount) * portion,
            per100g: Object.fromEntries(fields.map(key => [key,
                ingredient[key] == null ? null : Number(ingredient[key])]))
        }));
        const rawWeight = customizedRecipeIngredients.reduce((sum, ingredient) => sum + ingredient.grams, 0);
        recipeRawAmount = rawWeight;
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
            warning.textContent = 'Choose a food and enter a name and quantity.';
            return;
        }
        if ([...dialog.querySelectorAll('#food-recipe-ingredient-list input')].some(input => !input.reportValidity())
            || customizedRecipeIngredients?.some(ingredient => !Number.isFinite(ingredient.grams)
            || ingredient.grams <= 0)) {
            warning.textContent = 'Check ingredient amounts.';
            return;
        }
        const item = activeIngredient();
        if (!item) {
            warning.textContent = 'Check the name, amount and any entered nutrition values.';
            return;
        }
        const updatingIngredient = adjustingItem !== null;
        if (adjustingItem) {
            const index = ingredients.indexOf(adjustingItem);
            ingredients[index] = {...item, ...(adjustingItem.description ? {description: adjustingItem.description} : {})};
            adjustingItem = null;
        } else {
            ingredients.push(item);
            if (selectedRecipe) mealName.value = suggestedMealName(mealName.value, item.name);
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

    function selectResult(item, source) {
        adjustingItem = null;
        if (source === 'recipes') {
            const {measurementSize: grams, measurementUnit: unit} = item;
            if (!unit || !(grams > 0)) {
                status.textContent = 'This recipe has no usable measurement.';
                return;
            }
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
            const resolved = resolveNutrition(fields.map(key => String(nutrition[key] ?? '')));
            if (!resolved) {
                status.textContent = 'This food contains invalid nutrition values.';
                return;
            }
            choose({
                name: item.name, grams: 100, unit: item.unit, source: 'My Foods', entryMode: 'search',
                per100g: resolved
            });
        } else {
            choose(item);
        }
    }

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
                const url = searchUrl(source, q);
                const response = await fetch(url, {signal: abort.signal});
                const payload = await response.json();
                if (current !== searchNumber) {
                    return;
                }
                if (!response.ok) {
                    throw new Error(payload.message || 'Search is unavailable.');
                }
                const items = (Array.isArray(payload) ? payload : []).filter(item =>
                    source !== 'recipes' || item.name.toLowerCase().includes(q.toLowerCase()));
                for (const item of items) {
                    const button = document.createElement('button');
                    button.type = 'button';
                    button.className = 'drink-result';
                    const origin = source === 'library' ? 'My Foods' : item.source;
                    button.textContent = item.name + ' · ' + (source === 'recipes' ? 'Recipe' : origin);
                    button.addEventListener('click', () => selectResult(item, source));
                    results.append(button);
                }
                status.textContent = searchSummary(source, items.length);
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
        if (all.some(entry => !validAmounts(entry))) {
            warning.textContent = 'Check the nutrition values.';
            return;
        }
        const totals = nutritionTotals(all);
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
            ingredients: all.map(entry => entry.description || describeIngredient(entry)).join(', '),
            ingredientItems: all,
            per100g: unit && unit !== 'pc' && grams > 0 ? portionNutrition(totals, 100, grams) : undefined,
            ...totals
        };
        if (!Number.isFinite(grams) || !validAmounts(totals) || (item.per100g && !validAmounts(item.per100g))) {
            warning.textContent = 'Check the quantity and nutrition values.';
            return;
        }
        if (manualDrink(all) && all[0].per100g) {
            Object.assign(item, {type: 'drink', ml: grams, per100ml: all[0].per100g,
                ingredientItems: undefined, ingredients: undefined, per100g: undefined});
        }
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
            const replacement = originalIngredients === JSON.stringify(all)
                ? {...entries[index], name, notes: item.notes}
                : {...existing, ...item};
            entries = entries.map((entry, position) => position === index ? replacement : entry);
        } else {
            entries = [...entries, item];
        }
        if (await saveDialog(dialog, saveButton, warning, report => write(FOOD_KEY, entries, report))) {
            refresh();
        }
    });
    renderSummary();
    return open;
}

export {setupFoodSearch};
