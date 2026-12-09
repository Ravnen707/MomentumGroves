import {renderCalculationTest} from './nutrition-targets.js?v=body-fat-estimate';
import {initializeNutritionRuntime} from './nutrition-runtime.js';
import {showDataError} from '../core/storage.js';

try {
    await initializeNutritionRuntime();
    renderCalculationTest();
} catch (error) {
    showDataError('Could not load the nutrition calculator. ' + error.message);
}
