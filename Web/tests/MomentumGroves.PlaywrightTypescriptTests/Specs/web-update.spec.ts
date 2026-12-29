import { expect, test, type Page } from '@playwright/test';

// The isolated Web host omits the Windows-only controls. Exercise the shipped
// updater script and styles without contacting a release feed or installing files.
async function updatePages(page: Page) {
    await page.route(/\/fixture\/(dashboard|admin)$/, route => {
        const admin = route.request().url().endsWith('/admin');
        const controls = admin
            ? `<section class="admin-shell"><main class="admin-main"><section class="admin-card">
                 <span id="web-version"></span><output id="web-installation" data-status-message></output>
                 <output id="web-status" class="status" data-status-message></output>
                 <progress id="web-progress" max="100" hidden></progress>
                 <form id="web-actions"><button value="download">Download</button></form>
               </section></main></section>`
            : `<form id="web-acknowledgement" hidden></form>
               <a id="web-update-notice" hidden></a><h1>Dashboard</h1>`;
        return route.fulfill({ contentType: 'text/html', body: `<!doctype html>
            <link rel="stylesheet" href="/css/${admin ? 'admin' : 'site'}.css">
            <link rel="stylesheet" href="/css/web-update.css">
            <script defer src="/js/admin/web-update.js"></script><body>${controls}</body>` });
    });
}

test('installation success overlays the dashboard for four seconds and cannot replay', async ({ page }) => {
    await updatePages(page);
    await page.clock.install({ time: new Date('2026-01-01T10:00:00Z') });
    await page.clock.pauseAt(new Date('2026-01-01T10:01:00Z'));
    let claims = 0;
    await page.route('/Admin/api/web-update', route => {
        const request = route.request();
        if (request.method() === 'POST') {
            const body = request.postDataBuffer()?.toString();
            expect(body).toContain('acknowledge');
            expect(body).toContain('2.0.1');
            return route.fulfill({ status: ++claims === 1 ? 202 : 409 });
        }
        // Even a stale status response must not authorize a second notification.
        return route.fulfill({ json: { current: '2.0.1', state: 'idle', installationSeverity: 'success',
            installation: 'Web 2.0.1 installed successfully.', message: 'Up to date' } });
    });
    await page.goto('/fixture/dashboard');
    const toast = page.getByRole('status');
    await expect(toast).toHaveText('Web 2.0.1 installed successfully.');
    await expect(toast).toHaveCSS('position', 'fixed');
    await expect(page.locator('#web-update-notice')).toBeHidden();
    const heading = page.getByRole('heading');
    const before = await heading.boundingBox();
    await page.clock.runFor(3999);
    await expect(toast).toBeVisible();
    await page.clock.runFor(1);
    await expect(toast).toHaveCount(0);
    expect(await heading.boundingBox()).toEqual(before);
    for (const target of ['reload', 'admin', 'dashboard']) {
        const refused = page.waitForResponse(response => response.status() === 409 &&
            response.url().endsWith('/Admin/api/web-update'));
        if (target === 'reload') {
            await page.reload();
        } else {
            await page.goto('/fixture/' + target);
        }
        await refused;
        await expect(page.locator('#web-installation-toast')).toHaveCount(0);
        await expect(page.getByText('Web 2.0.1 installed successfully.')).toHaveCount(0);
    }
});

test('Admin shows success once while polling and keeps the next update available', async ({ page }) => {
    await updatePages(page);
    await page.clock.install();
    let claims = 0;
    await page.route('/Admin/api/web-update', route => {
        if (route.request().method() === 'POST') {
            claims++;
            return route.fulfill({ status: 202 });
        }
        return route.fulfill({ json: {
            current: '2.0.1', state: claims ? 'available' : 'checking', available: '2.0.2',
            installationSeverity: 'success', installation: 'Installation complete.', message: 'Checking'
        } });
    });
    await page.goto('/fixture/admin');
    const toast = page.locator('#web-installation-toast');
    await expect(toast).toHaveText('Installation complete.');
    await expect(page.locator('#web-installation')).toBeHidden();
    await page.clock.runFor(1000);
    await expect(page.getByRole('button', { name: 'Download Web 2.0.2' })).toBeEnabled();
    await page.clock.runFor(4000);
    await expect(toast).toHaveCount(0);
    expect(claims).toBe(1);
});

test('download progress aligns with both edges of the status box', async ({ page }) => {
    await updatePages(page);
    await page.route('/Admin/api/web-update', route => route.fulfill({ json: {
        state: 'downloading', current: '2.0.0', message: 'Downloading…', progress: 35
    } }));
    await page.goto('/fixture/admin');
    const progress = page.getByRole('progressbar');
    await expect(progress).toHaveJSProperty('value', 35);
    for (const width of [1200, 390]) {
        await page.setViewportSize({ width, height: 800 });
        const box = await page.locator('#web-status').boundingBox();
        expect(box).not.toBeNull();
        expect(await progress.boundingBox()).toMatchObject({ x: box!.x, width: box!.width });
    }
});

for (const severity of ['warning', 'error']) {
    test(`installation ${severity} remains visible and blocks downloads`, async ({ page }) => {
        await updatePages(page);
        await page.clock.install();
        await page.route('/Admin/api/web-update', route => route.fulfill({ json: {
            current: '2.0.1', state: 'available', available: '2.0.2', recoveryRequired: true,
            installationSeverity: severity, installation: 'Check the installation.', message: 'Update available'
        } }));
        await page.goto('/fixture/admin');
        const message = page.locator('#web-installation');
        await expect(message).toHaveText('Check the installation.');
        await page.clock.runFor(5000);
        await expect(message).toBeVisible();
        await expect(page.getByRole('button')).toBeDisabled();
        await expect(page.locator('#web-installation-toast')).toHaveCount(0);
    });
}
