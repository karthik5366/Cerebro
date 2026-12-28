(() => {
    function updateFilesList(input) {
        const hint = document.getElementById('filesHint');
        if (!hint || !input.files || input.files.length === 0) {
            return;
        }

        const names = Array.from(input.files).map((f) => f.name).join(', ');
        const strong = document.createElement('strong');
        strong.className = 'text-success';
        strong.textContent = `${input.files.length} file(s) selected: `;
        hint.textContent = '';
        hint.appendChild(strong);
        hint.appendChild(document.createTextNode(names));
    }

    function showLoaderIfValid(formId, message) {
        const form = document.getElementById(formId);
        const loadingText = document.getElementById('loadingText');
        const loadingOverlay = document.getElementById('loadingOverlay');
        if (!form || !loadingText || !loadingOverlay) {
            return;
        }

        // Only show loader when native browser form validation passes.
        if (form.checkValidity()) {
            loadingText.textContent = message;
            loadingOverlay.classList.remove('d-none');
        }
    }

    document.addEventListener('DOMContentLoaded', () => {
        const fileInput = document.getElementById('docFilesInput');
        if (fileInput) {
            fileInput.addEventListener('change', () => updateFilesList(fileInput));
        }

        document.querySelectorAll('button[data-loader-form][data-loader-message]').forEach((button) => {
            button.addEventListener('click', () => {
                showLoaderIfValid(button.dataset.loaderForm, button.dataset.loaderMessage);
            });
        });
    });
})();
