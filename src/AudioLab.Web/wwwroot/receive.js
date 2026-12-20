// D124. The browser can deliver a structured-cloned File to Blazor's InputFile without copying it through JSON.
window.audioLabReceive = (() => {
    let sender, origin, id, picker, deadline, timer;
    let state = 'idle';

    function reply(status) {
        sender.postMessage({ type: 'audiolab/' + status, id }, origin);
    }

    function finish(status) {
        if (state === 'idle' || state === 'done') return;
        state = 'done';
        clearTimeout(timer);
        window.removeEventListener('message', receive);
        reply(status);
        sender = null;
        picker.value = '';
        picker.dispatchEvent(new Event('change'));
    }

    function receive(event) {
        if (!event.isTrusted || event.source !== sender || event.origin !== origin || event.data?.id !== id) return;
        if (event.data.type === 'audiolab/cancel' && state !== 'importing') {
            finish('cancelled');
            return;
        }
        if (state !== 'waiting' || event.data.type !== 'audiolab/file') return;
        const file = event.data.file;
        if (!(file instanceof File) || !file.size || file.size > 128 * 1024 * 1024 ||
            !/^[^\\/\x00-\x1f\x7f\u202a-\u202e\u2066-\u2069]{1,180}\.(wav|mp3|flac|m4a|ogg)$/i.test(file.name)) {
            finish('unsupported');
            return;
        }
        const selection = new DataTransfer();
        selection.items.add(file);
        picker.files = selection.files;
        state = 'pending';
        picker.dispatchEvent(new Event('change'));
        reply('received');
    }

    return {
        listen() {
            if (!window.opener || state !== 'idle' || window.top !== window ||
                location.hostname !== '127.0.0.1' || location.pathname !== '/') return;
            const fragment = new URLSearchParams(location.hash.slice(1));
            id = fragment.get('audioLab');
            origin = fragment.get('from');
            if (!/^[0-9a-f]{32}$/.test(id) || !/^https?:\/\//.test(origin)) return;
            try {
                if (new URL(origin).origin !== origin) return;
            } catch { return; }
            history.replaceState(history.state, '', location.pathname + location.search);
            picker = document.getElementById('audio-inbox');
            sender = window.opener;
            state = 'waiting';
            deadline = Date.now() + 300000;
            timer = setTimeout(() => finish('expired'), 300000);
            window.addEventListener('message', receive);
            reply('ready');
        },
        source() { return state === 'pending' ? origin : ''; },
        take() {
            if (state !== 'pending' || Date.now() >= deadline) return false;
            clearTimeout(timer);
            state = 'importing';
            reply('importing');
            return true;
        },
        finish
    };
})();
