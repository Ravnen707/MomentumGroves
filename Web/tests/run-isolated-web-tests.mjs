import { spawn } from 'node:child_process';
import { cp, mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';

const repository = fileURLToPath(new URL('../', import.meta.url));
const playwrightDirectory = join(repository, 'tests', 'MomentumGroves.PlaywrightTypescriptTests');
const [suite, ...testArguments] = process.argv.slice(2);
if (suite !== 'playwright' && suite !== 'k6') {
    throw new Error('Choose the playwright or k6 suite.');
}

const workspace = await mkdtemp(join(tmpdir(), 'momentum-web-tests-'));
const controller = new AbortController();
const interrupt = () => controller.abort(new Error('Test run interrupted.'));
process.once('SIGINT', interrupt);
process.once('SIGTERM', interrupt);
let server;
let runner;

try {
    const webRoot = join(workspace, 'wwwroot');
    for (const directory of ['css', 'js', 'Logo']) {
        await cp(join(repository, 'wwwroot', directory), join(webRoot, directory), { recursive: true });
    }

    const serverEnvironment = Object.fromEntries(Object.entries(process.env).filter(([name]) =>
        !/^(?:ASPNETCORE_|DOTNET_|KESTREL__|CONNECTIONSTRINGS__|SQLCONNSTR_|SQLAZURECONNSTR_|MYSQLCONNSTR_|CUSTOMCONNSTR_)/i.test(name)));
    const assembly = join(repository, 'bin', 'Debug', 'net10.0', 'MomentumGroves.dll');
    server = start(process.env.DOTNET_HOST_PATH || 'dotnet', [
        assembly, '--environment', 'Testing', '--contentRoot', workspace, '--webroot', webRoot,
        '--urls', 'http://127.0.0.1:0', '--ConnectionStrings:Supabase=', '--MobileSync:Port=0',
        '--MobileSync:Key=', '--Logging:LogLevel:Microsoft.Hosting.Lifetime=Information',
    ], { cwd: workspace, env: serverEnvironment, stdio: ['ignore', 'pipe', 'inherit'] });

    const origin = await listeningOrigin(server, AbortSignal.any([controller.signal, AbortSignal.timeout(30000)]));
    await initializeSqlite(origin, AbortSignal.any([controller.signal, AbortSignal.timeout(30000)]));
    controller.signal.throwIfAborted();
    const env = { ...process.env, MOMENTUMGROVES_TEST_ORIGIN: origin };

    if (suite === 'playwright') {
        runner = start(process.execPath, [join(playwrightDirectory, 'node_modules', '@playwright', 'test', 'cli.js'),
            'test', ...testArguments], { cwd: playwrightDirectory, env, stdio: 'inherit' });
    } else {
        const smoke = join(repository, 'tests', 'MomentumGroves.K6Tests', 'Smoke', 'smoke.js');
        runner = start(process.env.K6_EXECUTABLE || 'k6', ['run', ...testArguments, smoke],
            { cwd: repository, env, stdio: 'inherit' });
    }

    const outcome = await Promise.race([
        runner.finished,
        server.finished.then(() => ({ error: new Error('The isolated application exited during the tests.') })),
        new Promise(resolve => controller.signal.addEventListener('abort', () => resolve({ error: controller.signal.reason }),
            { once: true })),
    ]);
    if (outcome.error) {
        throw outcome.error;
    }
    process.exitCode = outcome.code ?? 1;
} finally {
    await stop(runner);
    await stop(server);
    process.removeListener('SIGINT', interrupt);
    process.removeListener('SIGTERM', interrupt);
    await rm(workspace, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
}

/** Starts a process and records its exit or spawn failure. */
function start(command, args, options) {
    const child = spawn(command, args, { ...options, windowsHide: true });
    const finished = new Promise(resolve => {
        child.once('error', error => resolve({ error }));
        child.once('close', code => resolve({ code }));
    });
    return { child, finished };
}

/** Waits for Kestrel to report the ephemeral loopback port it owns. */
async function listeningOrigin(server, signal) {
    const lines = createInterface({ input: server.child.stdout });
    return await new Promise((resolve, reject) => {
        lines.on('line', line => {
            const match = /Now listening on: (http:\/\/127\.0\.0\.1:[0-9]+)\s*$/.exec(line);
            if (match) {
                resolve(match[1]);
            }
        });
        server.finished.then(({ error }) => reject(error ?? new Error('The isolated application exited during startup.')));
        signal.addEventListener('abort', () => reject(signal.reason), { once: true });
    });
}

/** Uses the regular local setup endpoint to prepare the disposable databases. */
async function initializeSqlite(origin, signal) {
    const setup = await fetch(origin + '/database-setup', { redirect: 'error', signal });
    const html = await setup.text();
    const token = /name="__RequestVerificationToken"[^>]*value="([^"]+)"/.exec(html)?.[1];
    const cookie = setup.headers.getSetCookie().map(value => value.split(';', 1)[0]).join('; ');
    if (!setup.ok || !token || !cookie) {
        throw new Error('The isolated application did not provide its database setup form.');
    }

    const initialized = await fetch(origin + '/api/database-initialization/initialize', {
        method: 'POST',
        redirect: 'error',
        signal,
        headers: { Cookie: cookie },
        body: new URLSearchParams({ __RequestVerificationToken: token, showSetupModal: 'false' }),
    });
    if (!initialized.ok || (await initialized.json()).requiresLocalSetup !== false) {
        throw new Error('Could not initialize the isolated SQLite databases.');
    }
}

/** Stops a child before its temporary database and asset files are removed. */
async function stop(process) {
    if (process) {
        process.child.kill();
        await process.finished;
    }
}
