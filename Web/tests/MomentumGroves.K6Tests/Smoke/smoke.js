import { check, group } from 'k6';
import http from 'k6/http';

const baseUrl = __ENV.MOMENTUMGROVES_TEST_ORIGIN;
if (!/^http:\/\/127\.0\.0\.1:[1-9][0-9]{0,4}$/.test(baseUrl ?? '')) {
    throw new Error('Use node tests/run-isolated-web-tests.mjs k6 to start the isolated test host.');
}

// Configure how the smoke test should be executed.
export const options = {
    vus: 1,
    iterations: 1,

    // Define the requirements for a successful test run.
    thresholds: {
        // Every check must pass.
        checks: ['rate==1'],

        // No HTTP requests should fail.
        http_req_failed: ['rate==0'],

        // One dashboard request and one logo request in this smoke scenario.
        http_reqs: ['count==2'],
    },
};

/**
 * Executes a smoke test against the MomentumGroves application.
 * Verifies basic availability, dashboard content and static resources.
 */
export default function smokeTest() {
    group('Dashboard availability', function () {
        // Send an HTTP GET request to the application's homepage.
        const response = http.get(`${baseUrl}/`, { redirects: 0, responseType: 'text' });

        // Verify that the application responds correctly.
        // If the request fails without a body, report a failed check and continue to the logo group.
        check(response, {
            'Dashboard returns HTTP 200': (result) => result.status === 200,
            'Dashboard returns HTML': (result) => result.headers['Content-Type']?.includes('text/html') === true,
            'Dashboard contains expected heading': (result) => result.body?.includes('<h1>Your daily overview</h1>') === true,
            // A failed connection can report zero duration, so require a successful response first.
            'Dashboard response time is below 1000ms': (result) => result.status === 200 && result.timings.duration < 1000,
        });
    });

    group('Static resource availability', function () {
        // Request the application logo as raw bytes without following redirects.
        const response = http.get(`${baseUrl}/Logo/MomentumGrovesLogo.png`, { redirects: 0, responseType: 'binary' });

        // Verify that the logo exists and is served correctly.
        // A binary body is an ArrayBuffer, so byteLength tells us how many bytes arrived.
        check(response, {
            'Logo returns HTTP 200': (result) => result.status === 200,
            'Logo is served as PNG': (result) => result.headers['Content-Type']?.includes('image/png') === true,
            'Logo response is not empty': (result) => (result.body?.byteLength ?? 0) > 0,
            'Logo response time is below 500ms': (result) => result.status === 200 && result.timings.duration < 500,
        });
    });
}
