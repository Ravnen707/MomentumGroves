(() => {
    'use strict';

    const endpoint = '/Admin/api/web-update';
    const notice = document.getElementById('web-update-notice');
    const form = document.getElementById('web-actions');
    const status = document.getElementById('web-status');
    const progress = document.getElementById('web-progress');
    const active = new Set(['checking', 'downloading', 'validating', 'installing']);
    let latest;
    let timer;
    let restarting = false;
    let retries = 0;
    let claimedVersion;

    async function showSuccess(data) {
        if (claimedVersion === data.current) return;
        claimedVersion = data.current;
        try {
            const body = new FormData(form || document.getElementById('web-acknowledgement'));
            body.set('command', 'acknowledge');
            body.set('version', data.current);
            const response = await fetch(endpoint, {method: 'POST', body});
            if (response.status === 409) return;
            if (response.status !== 202) throw new Error('Could not acknowledge the installation.');

            const toast = document.createElement('div');
            toast.id = 'web-installation-toast';
            toast.setAttribute('role', 'status');
            document.body.append(toast);
            toast.textContent = data.installation;
            const dismiss = () => {
                toast.remove();
                window.removeEventListener('pagehide', dismiss);
            };
            window.addEventListener('pagehide', dismiss);
            setTimeout(dismiss, 4000);
        } catch (error) {
            claimedVersion = undefined;
            console.warn('Web installation notification unavailable.', error);
        }
    }

    function display(data) {
        latest = data.available;
        const installation = notice || document.getElementById('web-installation');
        const blocked = data.recoveryRequired;
        const success = data.installationSeverity === 'success';
        installation.dataset.installationSeverity = success ? '' : data.installationSeverity || '';
        installation.textContent = success ? '' : data.installation || '';
        if (success && data.installation) {
            void showSuccess(data);
        }
        if (notice) {
            notice.hidden = !latest && !installation.textContent;
            if (latest && !blocked && data.installationSeverity !== 'error') {
                notice.textContent = `Web ${latest} available · Open Admin`;
            }
            return;
        }

        document.getElementById('web-version').textContent = data.current;
        status.textContent = data.message;
        progress.hidden = data.progress == null;
        progress.value = data.progress || 0;
        for (const button of form.querySelectorAll('button')) {
            button.disabled = (blocked && button.value !== 'check') || active.has(data.state) || data.state === 'disabled';
            if (button.value === 'check') {
                button.hidden = data.state === 'ready';
            } else {
                button.hidden = data.state !== (button.value === 'download' ? 'available' : 'ready');
            }
            if (button.value === 'download') {
                button.textContent = `Download Web ${latest}`;
            }
        }
    }

    async function refresh() {
        const response = await fetch(endpoint, {cache: 'no-store'});
        if (!response.ok) {
            throw new Error('Could not retrieve the web update status.');
        }
        const data = await response.json();
        if (form && restarting && data.state !== 'installing' && data.current !== document.getElementById('web-version').textContent) {
            location.reload();
            return;
        }
        restarting = data.state === 'installing';
        retries = 0;
        display(data);
        if (active.has(data.state)) {
            timer = setTimeout(requestRefresh, 1000);
        }
    }

    function handleRefreshFailure() {
        if (status) {
            status.textContent = restarting ? 'Waiting for Web to restart…' : 'Cannot reach Web. Reload to check the update status.';
        }
        if (restarting && retries++ < 120) {
            timer = setTimeout(requestRefresh, 1500);
        } else if (restarting && status) {
            status.textContent = 'Restart unconfirmed. Check the console and Windows.md before reopening Web.';
        }
    }

    form?.addEventListener('submit', async event => {
        event.preventDefault();
        const command = event.submitter?.value;
        if (!command || event.submitter.disabled) {
            return;
        }
        clearTimeout(timer);
        const body = new FormData(form);
        body.set('command', command);
        body.set('version', latest || '');
        form.querySelectorAll('button').forEach(button => button.disabled = true);
        restarting = command === 'install';
        try {
            const response = await fetch(endpoint, {method: 'POST', body});
            if (!response.ok && response.status !== 409) {
                status.textContent = 'Request rejected. Reload Admin and try again.';
                return;
            }
        } catch {
            if (!restarting) {
                status.textContent = 'Cannot reach Web. Reload Admin to check the status.';
                return;
            }
        }
        await refresh().catch(handleRefreshFailure);
    });

    function requestRefresh() {
        refresh().catch(handleRefreshFailure);
    }

    requestRefresh();
})();
