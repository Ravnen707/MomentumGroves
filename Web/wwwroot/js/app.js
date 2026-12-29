import {initializeData, getPendingSave, showDataError} from './core/storage.js';
import {setupDatePicker} from './core/selected-date.js';
import {drawChart, refreshHomeWorkouts, renderCalorieBalance, renderHome} from './home/dashboard.js?v=body-fat-estimate';
import {renderFood} from './food/food-diary.js?v=selected-diary-date';
import {renderTraining} from './tracking/training-programs.js?v=selected-date';
import {renderCalculator} from './tracking/nutrition-targets.js?v=body-fat-estimate';
import {renderNutritionRanges} from './tracking/nutrition-ranges.js?v=body-fat-estimate';
import {initializeNutritionRuntime} from './tracking/nutrition-runtime.js';

function setupNavigation() {
    document.querySelectorAll('nav a').forEach(link => {
        if (link.pathname === location.pathname) {
            link.classList.add('active');
        }
    });
}

function setupInfoDialogs() {
    document.querySelectorAll('[data-open-nutrition-zones]').forEach(button => {
        button.addEventListener('click', () => {
            renderNutritionRanges();
            document.querySelector('#nutrition-zones-dialog')?.showModal();
        });
    });
    document.querySelectorAll('[data-open-meals]').forEach(button => {
        button.addEventListener('click', () => document.querySelector('#home-meals-dialog')?.showModal());
    });
    document.querySelectorAll('[data-close-dialog]').forEach(button => {
        button.addEventListener('click', () => button.closest('dialog')?.close());
    });
}

async function start() {
    setupNavigation();
    setupDatePicker();
    document.querySelector('#reload-training')?.addEventListener('click', async event => {
        const button = event.currentTarget;
        button.disabled = true;
        document.activeElement?.blur();
        if (await getPendingSave() !== false) {
            location.reload();
        } else {
            button.disabled = false;
        }
    });
    if (document.querySelector('#home-workouts, #food-list, #training-days, #weight-form')) {
        window.addEventListener('pageshow', event => {
            if (event.persisted) {
                location.reload();
            }
        });
    }
    try {
        await initializeData();
    } catch (error) {
        console.error('Could not initialise SQLite:', error);
        showDataError('Could not load SQLite data. No entries have been changed. ' + error.message);
        return;
    }
    try {
        if (document.querySelector('#calculator-form, #training-days, #kcal-stat, #food-list, [data-open-nutrition-zones]')) {
            await initializeNutritionRuntime();
        }
        document.querySelector('#week-chart-metric')?.addEventListener('change', drawChart);
        document.querySelector('#balance-metric')?.addEventListener('change', renderCalorieBalance);
        renderHome();
        document.addEventListener('momentum-date-change', renderHome);
        if (document.querySelector('#home-workouts')) {
            document.addEventListener('momentum-date-change', refreshHomeWorkouts);
            document.addEventListener('visibilitychange', refreshHomeWorkouts);
            window.addEventListener('focus', refreshHomeWorkouts);
        }
        renderFood();
        setupInfoDialogs();
        renderTraining();
        renderCalculator();
    } catch (error) {
        console.error('Could not display the page:', error);
        showDataError('Error displaying the page: ' + error.message);
    }
}

start();
