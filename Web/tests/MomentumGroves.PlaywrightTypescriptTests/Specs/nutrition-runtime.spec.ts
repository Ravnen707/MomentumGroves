import { expect, test } from '@playwright/test';

test('the dashboard loads the matching Browser export for diary and recipe totals', async ({ page }) => {
    const boot = page.waitForRequest(request =>
        new URL(request.url()).pathname.endsWith('/nutrition-runtime/_framework/dotnet.js'));
    await page.goto('/');
    const entry = await page.locator('script[type="module"][src$="/app.js"]').evaluate(
        element => (element as HTMLScriptElement).src);
    const version = new URL(entry).pathname.split('/').at(-2);
    expect(version).toMatch(/^[a-f0-9]{64}$/);
    expect(new URL((await boot).url()).searchParams.get('v')).toBe(version);

    const result = await page.evaluate(async entryUrl => {
        const bridge = await import(new URL('./tracking/nutrition-runtime.js', entryUrl).href);
        await bridge.initializeNutritionRuntime();
        const runtime = Reflect.get(globalThis, 'getDotnetRuntime')(0);
        const assembly = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
        const nutrition = assembly.MomentumGroves.Browser.NutritionExports;
        const measurements = [100, 10, 20, 1, NaN, 20, 2, 4, 2, 3];
        const item = { kcal: 100, protein: 10, carbs: 20, fat: 1, fiber: null };
        return {
            diary: Array.from(nutrition.NutritionTotals(measurements, [])),
            recipe: Array.from(nutrition.NutritionTotals(measurements, [50, 200])),
            mismatched: Array.from(nutrition.NutritionTotals(measurements, [50])),
            unknown: bridge.nutritionTotals([item]),
            zero: bridge.nutritionTotals([{ ...item, fiber: 0 }], [25])
        };
    }, entry);
    expect(result.diary).toEqual([120, 12, 24, 3, 3]);
    expect(result.recipe).toEqual([90, 9, 18, 4.5, 6]);
    expect(result.mismatched).toEqual([]);
    expect(result.unknown).toEqual({ kcal: 100, protein: 10, carbs: 20, fat: 1, fiber: null });
    expect(result.zero).toEqual({ kcal: 25, protein: 2.5, carbs: 5, fat: 0.25, fiber: 0 });
});
