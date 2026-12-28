(() => {
    document.addEventListener('DOMContentLoaded', () => {
        document.querySelectorAll('form[data-confirm]').forEach((form) => {
            form.addEventListener('submit', (event) => {
                const message = form.dataset.confirm || 'Are you sure?';
                if (!window.confirm(message)) {
                    event.preventDefault();
                }
            });
        });

        document.querySelectorAll('[data-action="print"]').forEach((button) => {
            button.addEventListener('click', () => {
                window.print();
            });
        });
    });
})();
