export async function saveDialog(dialog, button, message, save, isCurrent = () => true) {
    if (!dialog.open || dialog.inert || button.disabled) return false;
    const preventCancel = event => event.preventDefault();
    dialog.addEventListener('cancel', preventCancel);
    button.disabled = true;
    dialog.inert = true;
    message.textContent = '';
    try {
        const saved = await save(error => {
            if (isCurrent()) message.textContent = error;
        });
        if (!isCurrent() || !dialog.open) return saved;
        if (!saved) {
            message.textContent ||= 'Save not confirmed. Check the page message before trying again.';
            return false;
        }
        dialog.close();
        return true;
    } finally {
        dialog.inert = false;
        if (isCurrent()) button.disabled = false;
        dialog.removeEventListener('cancel', preventCancel);
    }
}
