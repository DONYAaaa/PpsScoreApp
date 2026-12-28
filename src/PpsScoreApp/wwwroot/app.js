window.downloadFile = (filename, contentType, base64) => {
    const link = document.createElement('a');
    link.href = `data:${contentType};base64,${base64}`;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
};

document.addEventListener('click', event => {
    const button = event.target.closest('[data-password-toggle]');
    if (!button) return;

    const input = document.getElementById(button.getAttribute('aria-controls'));
    if (!(input instanceof HTMLInputElement)) return;

    const show = input.type === 'password';
    input.type = show ? 'text' : 'password';
    button.textContent = show ? 'Скрыть пароль' : 'Показать пароль';
});

document.addEventListener('click', event => {
    const button = event.target.closest('[data-sheet-panel-toggle]');
    if (!button) return;

    const expand = button.getAttribute('aria-expanded') === 'false';
    button.setAttribute('aria-expanded', String(expand));
    button.textContent = expand ? 'Скрыть панель' : 'Показать панель';
});
