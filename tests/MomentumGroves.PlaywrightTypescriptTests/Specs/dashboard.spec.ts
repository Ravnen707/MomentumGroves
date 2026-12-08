import { expect, test } from '@playwright/test';
import { clickLink, verifyHeading, verifyUrl } from '../Helper/playwrightMethodsHelper';

test('dashboard renders its logo and opens the targets calculator', async ({ page }) => {
    const response = await page.goto('/');
    expect(response?.status()).toBe(200);
    await verifyHeading(page, 'Your daily overview');
    const logo = page.getByRole('img', { name: 'Momentum Groves dashboard', exact: true });
    await expect(logo).toBeVisible();
    await expect(logo).toHaveAttribute('src', /^\/Logo\/MomentumGrovesLogo\.png(?:\?|$)/);
    await expect(logo).toHaveJSProperty('complete', true);
    expect(await logo.evaluate(image => (image as HTMLImageElement).naturalWidth)).toBeGreaterThan(0);

    await clickLink(page, 'Adjust my targets');
    await verifyUrl(page, '/BodyMetrics');
    await verifyHeading(page, 'Calculate your daily targets');
});
