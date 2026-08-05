document.querySelectorAll('.nav-item').forEach(btn => {
    btn.addEventListener('click', () => {
        document.querySelectorAll('.nav-item').forEach(b => b.classList.remove('active'));
        document.querySelectorAll('.tab-page').forEach(p => p.classList.remove('active'));
        btn.classList.add('active');
        const tabId = 'tab-' + btn.getAttribute('data-tab');
        const page = document.getElementById(tabId);
        if (page) page.classList.add('active');

        if (btn.getAttribute('data-tab') === 'avatar3d' && window.initVrmStage) {
            setTimeout(() => window.initVrmStage('vrmCanvas'), 100);
        }
    });
});

async function checkHealth() {
    try {
        const resp = await fetch('/api/health');
        const data = await resp.json();
        alert(`🏛️ Sanctuary Server Status:\n\nStatus: ${data.status}\nAI Engine: ${data.ai_status}\nVersion: ${data.version}`);
    } catch (e) {
        alert('Server unreachable: ' + e.message);
    }
}

document.getElementById('sendBtn')?.addEventListener('click', sendMessage);
document.getElementById('chatInput')?.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.shiftKey) {
        e.preventDefault();
        sendMessage();
    }
});

async function sendMessage() {
    const input = document.getElementById('chatInput');
    const text = input.value.trim();
    if (!text) return;

    const history = document.getElementById('messageHistory');
    const msgUuid = 'msg_' + Date.now() + '_' + Math.random().toString(36).substring(2, 7);
    
    // Render user message
    const userDiv = document.createElement('div');
    userDiv.className = 'msg-bubble user';
    userDiv.innerHTML = `<div class="msg-author">You</div><div class="msg-text">${escapeHtml(text)}</div><div class="msg-time">Just now</div>`;
    history.appendChild(userDiv);
    input.value = '';
    history.scrollTop = history.scrollHeight;

    // Render typing indicator
    const typingDiv = document.createElement('div');
    typingDiv.className = 'msg-bubble assistant typing';
    typingDiv.id = 'typingIndicator';
    typingDiv.innerHTML = `<div class="msg-author">Riley Jensen</div><div class="msg-text"><em>thinking...</em></div>`;
    history.appendChild(typingDiv);
    history.scrollTop = history.scrollHeight;

    try {
        const resp = await fetch('/api/chat/send', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                conversationId: 'default_session',
                cardId: 'default_card',
                message: text,
                messageUuid: msgUuid
            })
        });

        const data = await resp.json();
        typingDiv.remove();

        const asstDiv = document.createElement('div');
        asstDiv.className = 'msg-bubble assistant';
        let contentHtml = `<div class="msg-author">Riley Jensen</div><div class="msg-text">${escapeHtml(data.reply)}</div>`;
        if (data.selfieUrl) {
            contentHtml += `<div class="msg-selfie"><img src="${data.selfieUrl}" style="max-width:100%; border-radius:12px; margin-top:8px;" /></div>`;
        }
        contentHtml += `<div class="msg-time">Just now</div>`;
        asstDiv.innerHTML = contentHtml;

        history.appendChild(asstDiv);
        history.scrollTop = history.scrollHeight;
    } catch (e) {
        typingDiv.remove();
        alert('Chat error: ' + e.message);
    }
}

async function renderStudioPhoto() {
    const companionName = document.getElementById('studioCompanion').value;
    const outfit = document.getElementById('studioOutfit').value;
    const setting = document.getElementById('studioSetting').value;
    const pose = document.getElementById('studioPose').value;

    const preview = document.getElementById('studioPreview');
    const resultImg = document.getElementById('studioResultImg');
    const statusText = document.getElementById('studioStatusText') || document.createElement('p');
    statusText.id = 'studioStatusText';
    statusText.style.color = '#888';
    statusText.style.marginTop = '8px';

    preview.style.display = 'block';
    resultImg.style.display = 'none';
    statusText.innerHTML = '⏳ <em>Rendering offline 512x512 photo via local Stable Diffusion (takes ~30-45s)...</em>';
    if (!document.getElementById('studioStatusText')) preview.appendChild(statusText);

    try {
        const resp = await fetch('/api/studio/render', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ companionName, outfit, setting, pose })
        });
        const data = await resp.json();
        if (data.ok && data.url) {
            resultImg.src = data.url;
            resultImg.style.display = 'inline-block';
            statusText.innerHTML = '✨ <strong>Offline photo render complete!</strong>';
        } else {
            statusText.innerHTML = '❌ <span style="color:#ff4444;">Studio render failed: ' + (data.error || 'Unknown error') + '</span>';
        }
    } catch (e) {
        statusText.innerHTML = '❌ <span style="color:#ff4444;">Studio error: ' + e.message + '</span>';
    }
}

function escapeHtml(str) {
    return str.replace(/[&<>"']/g, function(m) {
        return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#039;' }[m];
    });
}
