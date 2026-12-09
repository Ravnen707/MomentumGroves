import {bodyMassIndex} from './nutrition-runtime.js';

const categories = [
    {min: 0, max: 18.5, label: 'Underweight', color: '#78a9cf'},
    {min: 18.5, max: 25, label: 'Healthy weight', color: '#a6da7e'},
    {min: 25, max: 30, label: 'Overweight', color: '#f2c94c'},
    {min: 30, max: 35, label: 'Obesity class I', color: '#e3a347'},
    {min: 35, max: 40, label: 'Obesity class II', color: '#df805e'},
    {min: 40, max: Infinity, label: 'Obesity class III', color: '#e06c75'}
];

// Classify the unrounded adult BMI so rounding cannot change its category.
export function calculateBmi(weight, height) {
    weight = Number(weight);
    height = Number(height);
    if (!Number.isFinite(weight) || !Number.isFinite(height) || weight < 20 || weight > 500 || height < 100 || height > 250) {
        return null;
    }
    const value = bodyMassIndex(weight, height);
    return {value, category: categories.find(item => value >= item.min && value < item.max)};
}

// Draw an adult BMI gauge using a linear scale from 10 to 50, clamped at either end.
export function renderBmi(host, enabled, weight, height, source) {
    if (!host) {
        return;
    }
    host.hidden = !enabled;
    if (!enabled) {
        host.replaceChildren();
        return;
    }
    const result = calculateBmi(weight, height);
    if (!result) {
        host.textContent = 'Enter a valid weight and height to calculate BMI.';
        return;
    }
    const angle = value => Math.PI * (1 - (Math.max(10, Math.min(50, value)) - 10) / 40);
    const point = (value, radius) => [180 + radius * Math.cos(angle(value)), 160 - radius * Math.sin(angle(value))];
    const arcs = categories.map(item => {
        const a = point(item.min, 120), b = point(item.max, 120);
        return `<path d="M ${a.join(' ')} A 120 120 0 0 1 ${b.join(' ')}" stroke="${item.color}" opacity="${item === result.category ? 1 : .35}"/>`;
    }).join('');
    const ticks = [18.5, 25, 30, 35, 40].map(value => {
        const [x, y] = point(value, 96);
        return `<text x="${x}" y="${y}" text-anchor="middle" dominant-baseline="middle">${value}</text>`;
    }).join('');
    const [x, y] = point(result.value, 120);
    host.innerHTML = `
        <div class="bmi-card">
            <h2>Body mass index (BMI)</h2>
            <svg viewBox="0 0 360 185" role="img" aria-label="BMI gauge" class="bmi-gauge">
                <g fill="none" stroke-width="18">${arcs}</g>
                <g class="bmi-ticks">${ticks}</g>
                <circle cx="${x}" cy="${y}" r="7" fill="currentColor" stroke="var(--panel)" stroke-width="2"/>
                <text x="180" y="132" class="bmi-number" text-anchor="middle">${result.value.toFixed(2)}</text>
                <text x="180" y="153" text-anchor="middle" class="bmi-category" fill="${result.category.color}">${result.category.label}</text>
            </svg>
            <p class="muted tiny bmi-source"></p>
            <p class="muted tiny">Adult BMI is a screening estimate, not a diagnosis or direct measure of body fat.
                <a href="https://www.who.int/news-room/fact-sheets/detail/obesity-and-overweight">WHO reference</a>.</p>
        </div>`;
    host.querySelector('.bmi-source').textContent = source;
}
