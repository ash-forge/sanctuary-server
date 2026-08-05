document.querySelectorAll('.nav-item').forEach(btn => {
    btn.addEventListener('click', () => {
        document.querySelectorAll('.nav-item').forEach(b => b.classList.remove('active'));
        document.querySelectorAll('.tab-page').forEach(p => p.classList.remove('active'));
        btn.classList.add('active');
        const tabId = 'tab-' + btn.getAttribute('data-tab');
        const page = document.getElementById(tabId);
        if (page) page.classList.add('active');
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

function sendMessage() {
    const input = document.getElementById('chatInput');
    const text = input.value.trim();
    if (!text) return;

    const history = document.getElementById('messageHistory');
    
    // User message
    const userDiv = document.createElement('div');
    userDiv.className = 'msg-bubble user';
    userDiv.innerHTML = `<div class="msg-author">You</div><div class="msg-text">${escapeHtml(text)}</div><div class="msg-time">Just now</div>`;
    history.appendChild(userDiv);
    input.value = '';
    history.scrollTop = history.scrollHeight;

    // Simulate direct response or backend stream
    setTimeout(() => {
        const asstDiv = document.createElement('div');
        asstDiv.className = 'msg-bubble assistant';
        asstDiv.innerHTML = `<div class="msg-author">Riley Jensen</div><div class="msg-text">I've got you. All your data and interactions stay 100% offline right here on your hardware.</div><div class="msg-time">Just now</div>`;
        history.appendChild(asstDiv);
        history.scrollTop = history.scrollHeight;
    }, 600);
}

function escapeHtml(str) {
    return str.replace(/[&<>"']/g, function(m) {
        return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#039;' }[m];
    });
}
