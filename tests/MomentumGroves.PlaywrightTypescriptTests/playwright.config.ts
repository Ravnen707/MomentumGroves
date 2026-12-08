import { defineConfig, devices } from '@playwright/test';

const baseURL = process.env.MOMENTUMGROVES_TEST_ORIGIN;
if (!baseURL || !/^http:\/\/127\.0\.0\.1:[1-9][0-9]{0,4}$/.test(baseURL)) {
    throw new Error('Use npm test to start the isolated MomentumGroves test host.');
}

export default defineConfig({
    testDir: './Specs',
    testMatch: '**/*.spec.ts',
    use: {
        ...devices['Desktop Chrome'],
        baseURL,
    },
});
