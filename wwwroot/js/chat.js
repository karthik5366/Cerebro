(() => {
    document.addEventListener('DOMContentLoaded', () => {
        const root = document.getElementById('chatRoot');
        const chatBox = document.getElementById('chatBox');
        const messagesContainer = document.getElementById('messagesContainer');
        const typingIndicator = document.getElementById('typingIndicator');
        const userMsgInput = document.getElementById('userMsgInput');
        const sendBtn = document.getElementById('sendBtn');
        const form = document.getElementById('chatAjaxForm');

        if (!root || !chatBox || !messagesContainer || !typingIndicator || !userMsgInput || !sendBtn || !form) {
            return;
        }

        const docId = root.dataset.docId;

        function scrollToBottom() {
            chatBox.scrollTop = chatBox.scrollHeight;
        }

        function appendUserMessage(text) {
            const wrapper = document.createElement('div');
            wrapper.className = 'd-flex gap-3 mb-4 justify-content-end';

            const bubble = document.createElement('div');
            bubble.className = 'chat-bubble-user chat-bubble-max p-3 shadow-sm';

            const label = document.createElement('strong');
            label.textContent = 'You:';

            const body = document.createElement('div');
            body.className = 'mt-1';
            body.textContent = text;

            bubble.appendChild(label);
            bubble.appendChild(body);
            wrapper.appendChild(bubble);
            messagesContainer.appendChild(wrapper);
            scrollToBottom();
        }

        function appendAiMessage(rawMarkdown) {
            const wrapper = document.createElement('div');
            wrapper.className = 'd-flex gap-3 mb-4';

            const avatar = document.createElement('div');
            avatar.className = 'bg-primary text-white rounded-circle d-flex align-items-center justify-content-center chat-avatar';
            avatar.textContent = '🧠';

            const bubble = document.createElement('div');
            bubble.className = 'chat-bubble-ai chat-bubble-max p-3 shadow-sm';

            const label = document.createElement('strong');
            label.className = 'text-primary';
            label.textContent = 'Cerebro:';

            const body = document.createElement('div');
            body.className = 'mt-2 markdown-body';

            if (typeof marked !== 'undefined' && typeof DOMPurify !== 'undefined') {
                // DOMPurify sanitization against XSS injection
                body.innerHTML = DOMPurify.sanitize(marked.parse(rawMarkdown));
            } else {
                body.classList.add('chat-pre-wrap');
                body.textContent = rawMarkdown;
            }

            bubble.appendChild(label);
            bubble.appendChild(body);
            wrapper.appendChild(avatar);
            wrapper.appendChild(bubble);
            messagesContainer.appendChild(wrapper);
            scrollToBottom();
        }

        async function handleChatSubmit(event) {
            if (event) {
                event.preventDefault();
            }

            const msg = userMsgInput.value.trim();
            if (!msg) {
                return;
            }

            appendUserMessage(msg);
            userMsgInput.value = '';
            userMsgInput.disabled = true;
            sendBtn.disabled = true;
            typingIndicator.classList.remove('d-none');
            scrollToBottom();

            try {
                const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
                const response = await fetch(`?handler=SendMessage&id=${encodeURIComponent(docId)}`, {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'RequestVerificationToken': token || ''
                    },
                    body: JSON.stringify({ message: msg })
                });

                const data = await response.json();
                typingIndicator.classList.add('d-none');

                if (response.ok && data.success) {
                    appendAiMessage(data.reply);
                } else {
                    appendAiMessage(`⚠️ **Error:** ${data.error || 'Failed to get response'}`);
                }
            } catch {
                typingIndicator.classList.add('d-none');
                appendAiMessage('⚠️ **Network Error:** Could not reach AI service.');
            } finally {
                userMsgInput.disabled = false;
                sendBtn.disabled = false;
                userMsgInput.focus();
                scrollToBottom();
            }
        }

        form.addEventListener('submit', handleChatSubmit);

        document.querySelectorAll('[data-quick-prompt]').forEach((button) => {
            button.addEventListener('click', () => {
                userMsgInput.value = button.dataset.quickPrompt || '';
                handleChatSubmit();
            });
        });
    });
})();
