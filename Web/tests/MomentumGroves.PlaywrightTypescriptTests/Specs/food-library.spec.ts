import { expect, test } from '@playwright/test';

test('correcting one nutritional field preserves the other measurements after a failed edit', async ({ page }) => {
    await page.goto('/FoodLibrary/Foods');
    await expect(page.locator('#library-food-count')).toHaveText('Showing 0 of 0 saved foods');
    const form = page.locator('#library-food-form');
    const save = form.locator('[type=submit]');
    const name = 'Measured breakfast';
    await form.locator('[name=name]').fill(name);
    await form.locator('[name=kcal]').fill('123.456');
    await form.locator('[name=protein]').fill('4.567');
    await form.locator('[name=carbs]').fill('10.123');
    await form.locator('[name=fat]').fill('2.3456');
    await form.locator('[name=fiber]').fill('1.234');
    await save.click();

    const row = page.locator('#library-food-list .library-item').filter({ hasText: name });
    await expect(row.locator('small')).toHaveText('123.46 kcal · P 4.57 · C 10.12 · F 2.35 · Fibre 1.23 / 100 g');
    await row.getByText('Edit', { exact: true }).click();
    const protein = form.locator('[name=protein]');
    await protein.fill('NaN');
    await save.click();
    await expect(page.locator('#library-food-message')).toContainText('nonnegative');
    await expect(protein).toHaveValue('NaN');
    await expect(row.locator('small')).toContainText('P 4.57');

    await protein.fill('');
    await save.click();
    await expect(row.locator('small')).toContainText('P 0 ·');
    await page.reload();
    await expect(row.locator('small')).toHaveText('123.46 kcal · P 0 · C 10.12 · F 2.35 · Fibre 1.23 / 100 g');
    const response = await page.request.get('/api/library/foods', { params: { q: name } });
    expect(response.ok()).toBe(true);
    expect(await response.json()).toEqual([expect.objectContaining({
        name, kcal: 123.456, protein: 0, carbs: 10.123, fat: 2.3456, fiber: 1.234
    })]);
});
