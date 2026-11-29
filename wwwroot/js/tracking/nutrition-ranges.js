import {getNutritionRanges} from "./nutrition-targets.js?v=personalised-nutrition-ranges";

const format = value => value.toLocaleString('en-GB', {maximumFractionDigits: 0});

function renderNutritionRanges() {
    const ranges = getNutritionRanges();
    const labels = {kcal: 'Calories', protein: 'Protein', carbs: 'Carbohydrates', fat: 'Fat', fiber: 'Fibre'};
    document.querySelector('#nutrition-range-rows').innerHTML = Object.entries(labels).map(([key, label]) => {
        if (!ranges) {
            return `<tr><td><strong>${label}</strong></td><td>No target</td><td>No target</td><td>No target</td><td>No target</td></tr>`;
        }

        const {low, good, high} = ranges[key];
        const unit = key === 'kcal' ? 'kcal' : 'g';
        const hasUpper = Number.isFinite(high);
        const goodRange = hasUpper ? `${format(low)}–${format(good)} ${unit}` : `At least ${format(low)} ${unit}`;
        const highRange = hasUpper ? `Over ${format(good)} to ${format(high)} ${unit}` : 'No high range';
        const upperRange = hasUpper ? `Over ${format(high)} ${unit}` : 'No upper target';
        return `<tr><td><strong>${label}</strong></td><td>Under ${format(low)} ${unit}</td>
            <td>${goodRange}</td><td>${highRange}</td><td>${upperRange}</td></tr>`;
    }).join('');
}

export {renderNutritionRanges};
