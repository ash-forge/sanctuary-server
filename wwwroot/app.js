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
                conversationId: 'session_default_card',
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

async function saveProfileData() {
    const payload = {
        userName: document.getElementById('profName').value,
        userNickname: document.getElementById('profNickname').value,
        gender: document.getElementById('profGender').value,
        loveLanguage: document.getElementById('profLoveLang').value,
        hobbies: document.getElementById('profHobbies').value,
        favoriteFoods: document.getElementById('profFoods').value,
        comfortStyle: document.getElementById('profComfort').value,
        customNotes: document.getElementById('profNotes').value
    };

    try {
        const resp = await fetch('/api/profile', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(payload)
        });
        const data = await resp.json();
        if (data.ok) alert('👤 Profile Vault saved successfully!');
    } catch (e) {
        alert('Failed to save profile: ' + e.message);
    }
}

async function loadPartnerStatus() {
    try {
        const resp = await fetch('/api/partner/status/default_card');
        const data = await resp.json();
        if (data.greeting) document.getElementById('partnerGreetingText').innerText = data.greeting;
        if (data.currentActivity) document.getElementById('partnerActivityText').innerText = 'Status: ' + data.currentActivity;
    } catch (e) {}
}

async function requestQuickSelfie() {
    alert('⏳ Requesting instant partner selfie via Stable Diffusion...');
    try {
        const resp = await fetch('/api/partner/request-selfie', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: 'default_card', outfit: 'casual comfortable clothes', setting: 'cozy bedroom' })
        });
        const data = await resp.json();
        if (data.ok && data.url) {
            alert('✨ Partner selfie rendered: ' + data.url);
        } else {
            alert('Selfie error: ' + (data.error || 'Failed to render'));
        }
    } catch (e) {
        alert('Selfie error: ' + e.message);
    }
}

async function sendVirtualGift(giftName) {
    try {
        const resp = await fetch('/api/partner/send-gift', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: 'default_card', giftName })
        });
        const data = await resp.json();
        if (data.ok) alert(data.reply);
    } catch (e) {
        alert('Gift error: ' + e.message);
    }
}

async function saveCustomOutfit() {
    const text = document.getElementById('customOutfitInput').value.trim();
    if (!text) return alert('Please enter an outfit description.');

    try {
        const resp = await fetch('/api/partner/wardrobe/custom', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: 'default_card', customOutfitText: text })
        });
        const data = await resp.json();
        if (data.ok) alert('👗 Active outfit set to: ' + data.customOutfit);
    } catch (e) {
        alert('Failed to set outfit: ' + e.message);
    }
}

async function fetchDailyFortune() {
    try {
        const resp = await fetch('/api/partner/fortune');
        const data = await resp.json();
        if (data.ok) {
            document.getElementById('gameResultBox').style.display = 'block';
            document.getElementById('gameTitle').innerText = '🔮 Daily Partner Fortune';
            document.getElementById('gameContent').innerHTML = `<strong>Fortune:</strong> ${data.fortune}<br><br><strong>Lucky Number:</strong> ${data.luckyNumber}<br><strong>Partner Mood:</strong> ${data.todayMood}`;
        }
    } catch (e) {
        alert('Fortune error: ' + e.message);
    }
}

async function fetchWouldYouRather() {
    try {
        const resp = await fetch('/api/partner/minigames/would-you-rather');
        const data = await resp.json();
        if (data.ok && data.question) {
            document.getElementById('gameResultBox').style.display = 'block';
            document.getElementById('gameTitle').innerText = '🎮 Would You Rather?';
            document.getElementById('gameContent').innerHTML = `<strong>Option A:</strong> ${data.question.optionA}<br><strong>Option B:</strong> ${data.question.optionB}`;
        }
    } catch (e) {
        alert('Game error: ' + e.message);
    }
}

async function fetchTruthOrDare() {
    try {
        const resp = await fetch('/api/partner/minigames/truth-or-dare');
        const data = await resp.json();
        if (data.ok && data.prompt) {
            document.getElementById('gameResultBox').style.display = 'block';
            document.getElementById('gameTitle').innerText = '😏 Truth or Dare';
            document.getElementById('gameContent').innerHTML = `<strong>${data.partnerMessage}</strong><br><br>${data.prompt}`;
        }
    } catch (e) {
        alert('Game error: ' + e.message);
    }
}

async function uploadVrmModelFile(event) {
    const file = event.target.files[0];
    if (!file) return;

    const formData = new FormData();
    formData.append('file', file);
    formData.append('cardId', 'default_card');

    try {
        const resp = await fetch('/api/avatar/upload', {
            method: 'POST',
            body: formData
        });
        const data = await resp.json();
        if (data.ok) {
            alert('💃 3D VRM Model uploaded successfully! Companion avatar will auto-update.');
        } else {
            alert('Upload failed: ' + (data.error || 'Unknown error'));
        }
    } catch (e) {
        alert('Upload network error: ' + e.message);
    }
}

function escapeHtml(str) {
    return str.replace(/[&<>"']/g, function(m) {
        return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#039;' }[m];
    });
}

let lastMsgCount = 0;
async function syncChatHistory() {
    try {
        const resp = await fetch('/api/chat/history/session_default_card');
        if (!resp.ok) return;
        const messages = await resp.json();
        if (messages.length !== lastMsgCount) {
            lastMsgCount = messages.length;
            const history = document.getElementById('messageHistory');
            if (!history) return;
            history.innerHTML = '';
            messages.forEach(msg => {
                const isUser = msg.role === 'user';
                const div = document.createElement('div');
                div.className = `msg-bubble ${isUser ? 'user' : 'assistant'}`;
                let html = `<div class="msg-author">${isUser ? 'You' : 'Riley Jensen'}</div><div class="msg-text">${escapeHtml(msg.content)}</div>`;
                if (msg.imageUrl) {
                    html += `<div class="msg-selfie"><img src="${msg.imageUrl}" style="max-width:100%; border-radius:12px; margin-top:8px;" /></div>`;
                }
                html += `<div class="msg-time">${new Date(msg.createdAt).toLocaleTimeString([], {hour: '2-digit', minute:'2-digit'})}</div>`;
                div.innerHTML = html;
                history.appendChild(div);
            });
            history.scrollTop = history.scrollHeight;
        }
    } catch (e) {}
}

setInterval(syncChatHistory, 3000);
document.addEventListener('DOMContentLoaded', syncChatHistory);
