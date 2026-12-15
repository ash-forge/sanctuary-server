let cards = [];
let activeCard = null;
let activeTab = 'chat';
let momentsSubTab = 'photos';
let vaultState = { hasPin: false, isLocked: false };
let activeAudioEl = null;

function openMobileSidebar() {
    document.getElementById('mainSidebar')?.classList.add('open');
    document.getElementById('sidebarOverlay')?.classList.add('show');
}

function closeMobileSidebar() {
    document.getElementById('mainSidebar')?.classList.remove('open');
    document.getElementById('sidebarOverlay')?.classList.remove('show');
}

function openStatusTab() {
    document.querySelector('[data-tab="settings"]')?.click();
    checkHealth();
}

document.addEventListener('DOMContentLoaded', async () => {
    setupNavigation();
    const locked = await checkVaultStatus();
    if (!locked) {
        await loadCards();
        await loadFantasyMatrix();
    }
    await checkHealth();
});

function setupNavigation() {
    document.querySelectorAll('.nav-item').forEach(btn => {
        btn.addEventListener('click', () => {
            closeMobileSidebar();
            const tab = btn.getAttribute('data-tab');
            if (!tab) return;
            document.querySelectorAll('.nav-item').forEach(b => b.classList.remove('active'));
            document.querySelectorAll('.tab-page').forEach(p => p.classList.remove('active'));
            btn.classList.add('active');
            activeTab = tab;
            const page = document.getElementById('tab-' + activeTab);
            if (page) page.classList.add('active');

            if (activeTab === 'moments') loadMoments();
            if (activeTab === 'partner') loadCompanionMemories();
            if (activeTab === 'matrix' && !matrixData) loadFantasyMatrix();
            if (activeTab === 'loras') loadInstalledLoras();
            if (activeTab === 'settings') checkHealth();
        });
    });

    document.getElementById('sendBtn')?.addEventListener('click', sendMessage);
    document.getElementById('chatInput')?.addEventListener('keydown', (e) => {
        if (e.key === 'Enter' && !e.shiftKey) {
            e.preventDefault();
            sendMessage();
        }
    });
}

async function loadCards() {
    try {
        const resp = await fetch('/api/cards');
        cards = await resp.json();
        if (!cards || cards.length === 0) {
            cards = [{ id: 'default_card', name: 'Riley Jensen', tagline: 'Devoted Virtual Partner', visualAnchor: '1girl, athletic tomboy', voiceModel: 'af_bella' }];
        }
        if (!activeCard) activeCard = cards[0];

        renderCompanionPills();
        renderLoungeCards();
        updateActiveCompanionHeader();
        await loadChatHistory();
    } catch (e) {
        console.error('Failed to load cards:', e);
    }
}

function renderCompanionPills() {
    const container = document.getElementById('companionPillsList');
    if (!container) return;
    container.innerHTML = '';

    cards.forEach(c => {
        const isCurrent = activeCard && activeCard.id === c.id;
        const div = document.createElement('div');
        div.className = `companion-pill ${isCurrent ? 'active' : ''}`;
        div.innerHTML = `
            <div class="companion-avatar-tiny">${c.name.charAt(0)}</div>
            <div>
                <div style="font-weight:600; font-size:13px; color:#fff;">${escapeHtml(c.name)}</div>
                <div style="font-size:10px; color:#94a3b8;">${escapeHtml(c.tagline || 'Companion')}</div>
            </div>
        `;
        div.onclick = () => selectCompanion(c);
        container.appendChild(div);
    });
}

let currentFilter = 'all';

function getCompanionArchetype(c) {
    const text = ((c.description || '') + ' ' + (c.visualAnchor || '') + ' ' + (c.name || '')).toLowerCase();
    if (text.includes('twin') || text.includes('sisters') || text.includes('duo') || text.includes('2girls')) return { key: 'twins', label: '👯‍♀️ Twins & Duos', color: '#f43f5e' };
    if (text.includes('futa') || text.includes('intersex') || text.includes('herm')) return { key: 'futa', label: '🍆 Futa & Intersex', color: '#a855f7' };
    if (text.includes('kitsune') || text.includes('fox') || text.includes('cat') || text.includes('neko') || text.includes('kemono') || text.includes('wolf')) return { key: 'kemono', label: '🦊 Kitsune & Neko', color: '#f59e0b' };
    if (text.includes('succubus') || text.includes('demon') || text.includes('vampire') || text.includes('horns')) return { key: 'demon', label: '🧛‍♀️ Vampire & Demon', color: '#ef4444' };
    if (text.includes('dragon') || text.includes('monster') || text.includes('scaled') || text.includes('lamia')) return { key: 'dragon', label: '🐉 Dragon & Monster', color: '#f97316' };
    if (text.includes('elf') || text.includes('mermaid') || text.includes('siren') || text.includes('angel')) return { key: 'mythic', label: '🧝‍♀️ Elf & Siren', color: '#14b8a6' };
    if (text.includes('alien') || text.includes('android') || text.includes('cyborg') || text.includes('extraterrestrial') || text.includes('gynoid')) return { key: 'scifi', label: '👽 Alien & Sci-Fi', color: '#06b6d4' };
    if (text.includes('tomboy') || text.includes('mechanic')) return { key: 'human', label: '🔧 Tomboy Partner', color: '#10b981' };
    if (text.includes('hacker') || text.includes('cyber')) return { key: 'human', label: '💻 Hacker Partner', color: '#6366f1' };
    return { key: 'human', label: '💖 Virtual Partner', color: '#ec4899' };
}

function filterLounge(filterKey) {
    currentFilter = filterKey;
    document.querySelectorAll('.chip').forEach(ch => ch.classList.remove('active-chip'));
    const target = document.getElementById('filter-' + filterKey);
    if (target) target.classList.add('active-chip');
    renderLoungeCards();
}

async function createCustomFantasy() {
    const input = document.getElementById('customFantasyInput');
    const concept = input.value.trim();
    if (!concept) return;

    const btn = document.getElementById('btnCreateFantasy');
    btn.disabled = true;
    btn.innerText = 'Manifesting Fantasy... ✨';

    try {
        const resp = await fetch('/api/cards/generate-fantasy', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ concept })
        });
        const data = await resp.json();
        if (data.ok && data.card) {
            input.value = '';
            await loadCards();
            selectCompanion(data.card);
            document.querySelector('[data-tab="chat"]').click();
        } else {
            alert('Generation error: ' + (data.error || 'Failed to create fantasy companion.'));
        }
    } catch (e) {
        alert('Network error: ' + e.message);
    } finally {
        btn.disabled = false;
        btn.innerText = 'Generate Fantasy ✨';
    }
}

async function handleCardFileUpload(files) {
    if (!files || files.length === 0) return;
    const file = files[0];
    const dropZone = document.getElementById('cardDropZone');
    if (dropZone) dropZone.innerHTML = `<div style="font-size: 15px; color: #c084fc; font-weight: 700;">✨ Analyzing & Ingesting "${escapeHtml(file.name)}"...</div>`;

    const formData = new FormData();
    formData.append('file', file);

    try {
        const resp = await fetch('/api/cards/upload', {
            method: 'POST',
            body: formData
        });
        const data = await resp.json();
        if (data.ok && data.card) {
            await loadCards();
            selectCompanion(data.card);
            document.querySelector('[data-tab="chat"]').click();
        } else {
            alert('Import error: ' + (data.error || 'Failed to parse card metadata.'));
        }
    } catch (e) {
        alert('Network error during card upload: ' + e.message);
    } finally {
        if (dropZone) {
            dropZone.innerHTML = `
                <div style="font-size: 16px; font-weight: 700; margin-bottom: 4px; color: #c084fc;">📥 Drag & Drop Any Character Card (.PNG or .JSON)</div>
                <div style="font-size: 12px; color: var(--text-muted);">Supports all Tavern V1/V2/V3, Chub, SillyTavern, JanitorAI, & custom archetypes. Click or drop to import instantly.</div>
                <input type="file" id="cardFileInput" accept=".png,.json,.card" style="display: none;" onchange="handleCardFileUpload(this.files)" />
            `;
        }
    }
}

function renderLoungeCards() {
    const grid = document.getElementById('loungeCardsGrid');
    if (!grid) return;
    grid.innerHTML = '';

    const filteredCards = cards.filter(c => {
        if (currentFilter === 'all') return true;
        const arch = getCompanionArchetype(c);
        return arch.key === currentFilter;
    });

    if (filteredCards.length === 0) {
        grid.innerHTML = `<div style="grid-column: 1/-1; color: var(--text-muted); text-align: center; padding: 30px;">No companions found for this fantasy category. Import one via the Tavern Importer!</div>`;
        return;
    }

    filteredCards.forEach(c => {
        const arch = getCompanionArchetype(c);
        const cardDiv = document.createElement('div');
        cardDiv.className = 'card-hero';
        
        const avatar = document.createElement('div');
        avatar.className = 'card-avatar-lg';
        avatar.textContent = c.name ? c.name.charAt(0) : '💖';

        const topRow = document.createElement('div');
        topRow.style.cssText = 'display:flex; justify-content:space-between; align-items:center; margin-bottom:6px;';
        
        const nameH3 = document.createElement('h3');
        nameH3.style.cssText = 'font-size:18px; font-weight:700; color:#fff;';
        nameH3.textContent = c.name;

        const badge = document.createElement('span');
        badge.style.cssText = `background:rgba(236,72,153,0.2); color:${arch.color}; border:1px solid ${arch.color}66; font-size:10px; font-weight:bold; padding:3px 8px; border-radius:8px;`;
        badge.textContent = arch.label;

        topRow.appendChild(nameH3);
        topRow.appendChild(badge);

        const tagP = document.createElement('p');
        tagP.style.cssText = 'font-size:12px; color:#94a3b8; margin-bottom:12px;';
        tagP.textContent = c.tagline || 'Virtual Partner';

        const descP = document.createElement('p');
        descP.style.cssText = 'font-size:13px; color:#cbd5e1; line-height:1.5; margin-bottom:16px;';
        const descText = (c.description || '').substring(0, 110);
        descP.textContent = descText + (descText.length >= 110 ? '...' : '');

        const actionsDiv = document.createElement('div');
        actionsDiv.style.display = 'flex';
        actionsDiv.style.gap = '10px';

        const chatBtn = document.createElement('button');
        chatBtn.className = 'btn btn-primary';
        chatBtn.style.flex = '1';
        chatBtn.textContent = '💬 Chat Now';
        chatBtn.onclick = () => startChatWith(c.id);

        actionsDiv.appendChild(chatBtn);

        cardDiv.appendChild(avatar);
        cardDiv.appendChild(topRow);
        cardDiv.appendChild(tagP);
        cardDiv.appendChild(descP);
        cardDiv.appendChild(actionsDiv);

        grid.appendChild(cardDiv);
    });
}

function selectCompanion(c) {
    activeCard = c;
    closeMobileSidebar();
    renderCompanionPills();
    updateActiveCompanionHeader();
    loadChatHistory();
    if (activeTab === 'partner') loadCompanionMemories();
}

function startChatWith(cardId) {
    const found = cards.find(x => x.id === cardId);
    if (found) {
        selectCompanion(found);
        document.querySelector('[data-tab="chat"]').click();
    }
}

function updateCompanionAtmosphere(card) {
    if (!card) return;
    const arch = getCompanionArchetype(card);
    const layout = document.querySelector('.app-layout');
    if (!layout) return;

    const gradients = {
        twins: 'radial-gradient(circle at 80% 20%, rgba(245, 158, 11, 0.18), transparent 45%), radial-gradient(circle at 20% 80%, rgba(225, 29, 72, 0.15), transparent 45%)',
        futa: 'radial-gradient(circle at 80% 20%, rgba(168, 85, 247, 0.20), transparent 45%), radial-gradient(circle at 20% 80%, rgba(236, 72, 153, 0.15), transparent 45%)',
        kemono: 'radial-gradient(circle at 80% 20%, rgba(245, 158, 11, 0.18), transparent 45%), radial-gradient(circle at 20% 80%, rgba(234, 88, 12, 0.14), transparent 45%)',
        demon: 'radial-gradient(circle at 80% 20%, rgba(239, 68, 68, 0.20), transparent 45%), radial-gradient(circle at 20% 80%, rgba(147, 51, 234, 0.16), transparent 45%)',
        dragon: 'radial-gradient(circle at 80% 20%, rgba(249, 115, 22, 0.20), transparent 45%), radial-gradient(circle at 20% 80%, rgba(220, 38, 38, 0.16), transparent 45%)',
        mythic: 'radial-gradient(circle at 80% 20%, rgba(20, 184, 166, 0.18), transparent 45%), radial-gradient(circle at 20% 80%, rgba(99, 102, 241, 0.16), transparent 45%)',
        scifi: 'radial-gradient(circle at 80% 20%, rgba(6, 182, 212, 0.20), transparent 45%), radial-gradient(circle at 20% 80%, rgba(139, 92, 246, 0.16), transparent 45%)',
        human: 'radial-gradient(circle at 80% 20%, rgba(236, 72, 153, 0.16), transparent 45%), radial-gradient(circle at 20% 80%, rgba(139, 92, 246, 0.14), transparent 45%)'
    };

    layout.style.background = gradients[arch.key] || gradients.human;
}

function updateActiveCompanionHeader() {
    if (!activeCard) return;
    const arch = getCompanionArchetype(activeCard);
    document.getElementById('headerAvatar').innerText = activeCard.name.charAt(0);
    document.getElementById('headerName').innerText = activeCard.name;
    document.getElementById('headerStatus').innerHTML = `<span style="color:${arch.color}; font-weight:700;">${arch.label}</span> • 💖 100% Unconstrained Devotion`;
    updateCompanionAtmosphere(activeCard);
}

async function loadChatHistory() {
    if (!activeCard) return;
    const history = document.getElementById('messageHistory');
    history.innerHTML = '<div style="color:var(--text-muted); font-size:12px; text-align:center; padding:10px;">Loading private conversation...</div>';

    try {
        const resp = await fetch(`/api/chat/history/session_${activeCard.id}`);
        const list = await resp.json();
        history.innerHTML = '';

        if (!list || list.length === 0) {
            if (activeCard.firstMsg) {
                renderAssistantMessage(activeCard.firstMsg, null, null);
            } else {
                renderAssistantMessage(`Hey babe! I'm right here with you. What's on your mind? ❤️`, null, null);
            }
        } else {
            list.forEach((msg, idx) => {
                const isLast = idx === list.length - 1;
                if (msg.role === 'user') {
                    renderUserMessage(msg.content, msg.id);
                } else {
                    renderAssistantMessage(msg.content, msg.imageUrl, msg.id, isLast);
                }
            });
        }
        history.scrollTop = history.scrollHeight;
    } catch (e) {
        history.innerHTML = '<div style="color:var(--text-muted);">Standby. Ready to chat.</div>';
    }
}

function formatNarrativeText(text) {
    if (!text) return '';
    let clean = text.replace(/\r\n/g, '\n').replace(/\\n/g, '\n').replace(/<pause>/g, '');

    // Escape basic HTML characters (except quotes which we format next)
    let safe = clean
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;');

    // 1. Format spoken dialogue in quotes FIRST (so inserted HTML attributes aren't matched)
    safe = safe.replace(/"([^"]+)"/g, '<span class="quote-text">"$1"</span>');
    safe = safe.replace(/“([^”]+)”/g, '<span class="quote-text">“$1”</span>');

    // 2. Format multi-companion speaker headers **Name**:
    safe = safe.replace(/\*\*([^*]+)\*\*:/g, '<div class="speaker-tag">👯‍♀️ $1</div>');

    // 3. Format sensory prose & actions in asterisks *action*
    safe = safe.replace(/\*([^*]+)\*/g, '<span class="action-text">*$1*</span>');

    // 4. Format newlines into distinct paragraphs
    safe = safe.replace(/\n\n+/g, '<br><br>').replace(/\n/g, '<br>');

    return safe;
}

function renderUserMessage(text, messageId = null) {
    const history = document.getElementById('messageHistory');
    const div = document.createElement('div');
    div.className = 'msg-bubble user';
    if (messageId) div.dataset.msgId = messageId;

    const header = document.createElement('div');
    header.className = 'msg-header';
    const author = document.createElement('span');
    author.className = 'msg-author';
    author.textContent = 'You';
    header.appendChild(author);

    if (messageId) {
        const actions = document.createElement('div');
        actions.className = 'msg-actions';

        const editBtn = document.createElement('button');
        editBtn.className = 'msg-mini-btn';
        editBtn.textContent = '✏️';
        editBtn.title = 'Edit message';
        editBtn.onclick = () => editChatMessage(messageId, text);

        const delBtn = document.createElement('button');
        delBtn.className = 'msg-mini-btn danger';
        delBtn.textContent = '🗑';
        delBtn.title = 'Delete message';
        delBtn.onclick = () => deleteChatMessage(messageId);

        actions.appendChild(editBtn);
        actions.appendChild(delBtn);
        header.appendChild(actions);
    }

    const body = document.createElement('div');
    body.className = 'msg-text';
    body.innerHTML = escapeHtml(text);

    div.appendChild(header);
    div.appendChild(body);
    history.appendChild(div);
    history.scrollTop = history.scrollHeight;
    return div;
}

function renderAssistantMessage(text, imageUrl, messageId = null, allowRegen = false) {
    const history = document.getElementById('messageHistory');
    const div = document.createElement('div');
    div.className = 'msg-bubble assistant';
    if (messageId) div.dataset.msgId = messageId;

    const header = document.createElement('div');
    header.className = 'msg-header';

    const authorSpan = document.createElement('span');
    authorSpan.className = 'msg-author';
    authorSpan.textContent = activeCard ? activeCard.name : 'Partner';

    const actions = document.createElement('div');
    actions.className = 'msg-actions';

    const voiceBtn = document.createElement('button');
    voiceBtn.className = 'msg-voice-btn';
    voiceBtn.textContent = '▶ Voice';
    voiceBtn.title = 'Play 100% offline neural voice';
    voiceBtn.onclick = () => playVoiceText(text, voiceBtn);
    actions.appendChild(voiceBtn);

    if (allowRegen) {
        const regenBtn = document.createElement('button');
        regenBtn.className = 'msg-mini-btn';
        regenBtn.textContent = '↻ Regen';
        regenBtn.title = 'Regenerate response';
        regenBtn.onclick = () => regenerateLastReply();
        actions.appendChild(regenBtn);
    }

    if (messageId) {
        const editBtn = document.createElement('button');
        editBtn.className = 'msg-mini-btn';
        editBtn.textContent = '✏️';
        editBtn.title = 'Edit response';
        editBtn.onclick = () => editChatMessage(messageId, text);

        const delBtn = document.createElement('button');
        delBtn.className = 'msg-mini-btn danger';
        delBtn.textContent = '🗑';
        delBtn.title = 'Delete message';
        delBtn.onclick = () => deleteChatMessage(messageId);

        actions.appendChild(editBtn);
        actions.appendChild(delBtn);
    }

    header.appendChild(authorSpan);
    header.appendChild(actions);

    const bodyDiv = document.createElement('div');
    bodyDiv.className = 'msg-text';
    bodyDiv.innerHTML = formatNarrativeText(text);

    div.appendChild(header);
    div.appendChild(bodyDiv);

    if (imageUrl && imageUrl !== 'null' && imageUrl !== 'undefined' && imageUrl.trim() !== '' && !imageUrl.endsWith('/null')) {
        const selfieDiv = document.createElement('div');
        selfieDiv.className = 'msg-selfie';
        const img = document.createElement('img');
        img.src = imageUrl;
        img.onerror = () => selfieDiv.remove();
        selfieDiv.appendChild(img);
        div.appendChild(selfieDiv);
    }

    history.appendChild(div);
    history.scrollTop = history.scrollHeight;
    return div;
}

async function sendMessage() {
    const input = document.getElementById('chatInput');
    const sendBtn = document.getElementById('sendBtn');
    const text = input.value.trim();
    if (!text || !activeCard) return;

    const userBubble = renderUserMessage(text);
    input.value = '';
    if (sendBtn) sendBtn.disabled = true;

    const history = document.getElementById('messageHistory');
    const streamDiv = document.createElement('div');
    streamDiv.className = 'msg-bubble assistant';
    streamDiv.innerHTML = `
        <div class="msg-header"><span class="msg-author">${escapeHtml(activeCard.name)}</span><span style="font-size:11px; color:var(--text-muted);" class="stream-status">streaming…</span></div>
        <div class="msg-text"><em style="color:#f472b6;">thinking privately on your hardware…</em></div>
    `;
    history.appendChild(streamDiv);
    history.scrollTop = history.scrollHeight;

    const bodyEl = streamDiv.querySelector('.msg-text');
    let streamedText = '';

    try {
        const resp = await fetch('/api/chat/stream', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                conversationId: `session_${activeCard.id}`,
                cardId: activeCard.id,
                message: text
            })
        });

        if (resp.status === 423) {
            streamDiv.remove();
            showVaultLockOverlay();
            return;
        }

        if (!resp.ok || !resp.body) {
            throw new Error(`HTTP ${resp.status}`);
        }

        const reader = resp.body.getReader();
        const decoder = new TextDecoder();
        let sseBuf = '';
        let finalEvent = null;

        while (true) {
            const { value, done } = await reader.read();
            if (done) break;
            sseBuf += decoder.decode(value, { stream: true });

            const frames = sseBuf.split('\n\n');
            sseBuf = frames.pop() || '';

            for (const frame of frames) {
                const line = frame.split('\n').find(l => l.startsWith('data:'));
                if (!line) continue;
                try {
                    const evt = JSON.parse(line.slice(5).trim());
                    if (evt.type === 'meta' && evt.userMessageId && userBubble) {
                        userBubble.dataset.msgId = evt.userMessageId;
                    } else if (evt.type === 'token' && evt.token) {
                        streamedText += evt.token;
                        bodyEl.innerHTML = formatNarrativeText(streamedText);
                        history.scrollTop = history.scrollHeight;
                    } else if (evt.type === 'done') {
                        finalEvent = evt;
                    }
                } catch {}
            }
        }

        streamDiv.remove();
        const replyText = finalEvent?.reply || streamedText || "I'm right here with you.";
        renderAssistantMessage(replyText, finalEvent?.selfieUrl || null, finalEvent?.messageId || null, true);
    } catch (e) {
        // Fallback to classic /api/chat/send
        try {
            const resp = await fetch('/api/chat/send', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    conversationId: `session_${activeCard.id}`,
                    cardId: activeCard.id,
                    message: text
                })
            });
            if (resp.status === 423) {
                streamDiv.remove();
                showVaultLockOverlay();
                return;
            }
            const data = await resp.json();
            streamDiv.remove();
            renderAssistantMessage(data.reply, data.selfieUrl, data.messageId, true);
        } catch (err2) {
            streamDiv.remove();
            alert('Network error: ' + err2.message);
        }
    } finally {
        if (sendBtn) sendBtn.disabled = false;
    }
}

async function regenerateLastReply() {
    if (!activeCard) return;
    try {
        const resp = await fetch('/api/chat/regenerate', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                conversationId: `session_${activeCard.id}`,
                cardId: activeCard.id
            })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (data.ok) {
            await loadChatHistory();
        } else {
            alert(data.error || 'Could not regenerate response.');
        }
    } catch (e) {
        alert('Regenerate error: ' + e.message);
    }
}

async function deleteChatMessage(messageId) {
    if (!confirm('Delete this message from your local history?')) return;
    try {
        const resp = await fetch(`/api/chat/message/${messageId}`, { method: 'DELETE' });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        await loadChatHistory();
    } catch (e) {
        alert('Delete error: ' + e.message);
    }
}

async function editChatMessage(messageId, currentContent) {
    const updated = prompt('Edit message:', currentContent);
    if (updated === null || !updated.trim()) return;
    try {
        const resp = await fetch(`/api/chat/message/${messageId}`, {
            method: 'PUT',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ content: updated.trim() })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        await loadChatHistory();
    } catch (e) {
        alert('Edit error: ' + e.message);
    }
}

function sendActionChip(chipText) {
    document.getElementById('chatInput').value = chipText;
    sendMessage();
}

async function playVoiceText(rawText, btnEl = null) {
    const clean = rawText.replace(/\*.*?\*/g, '').replace(/\(.*?\)/g, '').replace(/<pause>/g, '').trim();
    if (!clean) return;

    if (activeAudioEl) {
        activeAudioEl.pause();
        activeAudioEl = null;
    }

    const origLabel = btnEl ? btnEl.textContent : null;
    if (btnEl) { btnEl.disabled = true; btnEl.textContent = '⏳ Voice…'; }

    try {
        const resp = await fetch('/api/voice/tts', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                text: clean,
                voice: activeCard?.voiceModel || null,
                cardId: activeCard?.id || null
            })
        });
        if (resp.ok) {
            const data = await resp.json();
            if (data.ok && data.audioUrl) {
                activeAudioEl = new Audio(data.audioUrl);
                activeAudioEl.play();
                if (btnEl) { btnEl.disabled = false; btnEl.textContent = origLabel; }
                return;
            }
        }
    } catch {}

    if (btnEl) { btnEl.disabled = false; btnEl.textContent = origLabel; }

    // 100% offline browser fallback if no local TTS engine is running
    if ('speechSynthesis' in window) {
        window.speechSynthesis.cancel();
        const utterance = new SpeechSynthesisUtterance(clean);
        utterance.rate = 1.0;
        utterance.pitch = 1.05;
        window.speechSynthesis.speak(utterance);
    }
}

async function triggerInstantSelfie() {
    if (!activeCard) return;
    try {
        const resp = await fetch('/api/partner/request-selfie', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                cardId: activeCard.id,
                outfit: 'cozy comfortable clothes',
                setting: 'cozy bedroom'
            })
        });
        const data = await resp.json();
        if (data.url) {
            renderAssistantMessage(data.message || "Here's a selfie for you babe! ❤️", data.url);
        }
    } catch (e) {
        alert('Selfie request error: ' + e.message);
    }
}

async function loadMoments() {
    if (!activeCard) return;
    const photosContainer = document.getElementById('momentsPhotosView');
    const diaryContainer = document.getElementById('momentsDiaryView');

    try {
        const galResp = await fetch(`/api/partner/gallery/${activeCard.id}`);
        const gallery = await galResp.json();
        photosContainer.innerHTML = '';

        if (!gallery || gallery.length === 0) {
            photosContainer.innerHTML = '<p style="color:var(--text-muted); font-size:13px;">No photos generated yet. Request a selfie in chat!</p>';
        } else {
            gallery.forEach(item => {
                const div = document.createElement('div');
                div.className = 'photo-item';
                div.innerHTML = `
                    <img src="${item.imageUrl}" alt="${escapeHtml(item.caption)}" />
                    <p>${escapeHtml(item.caption)}</p>
                `;
                photosContainer.appendChild(div);
            });
        }

        const diaryResp = await fetch(`/api/partner/diary/${activeCard.id}`);
        const diary = await diaryResp.json();
        diaryContainer.innerHTML = '';

        if (!diary || diary.length === 0) {
            diaryContainer.innerHTML = '<p style="color:var(--text-muted); font-size:13px;">No secret diary entries logged yet.</p>';
        } else {
            diary.forEach(entry => {
                const div = document.createElement('div');
                div.className = 'card-hero';
                div.innerHTML = `
                    <h4 style="color:#f472b6; font-size:14px; margin-bottom:6px;">📖 ${escapeHtml(activeCard.name)}'s Diary</h4>
                    <p style="font-size:13px; color:#e2e8f0; line-height:1.6;">${escapeHtml(entry.content || entry)}</p>
                `;
                diaryContainer.appendChild(div);
            });
        }
    } catch (e) {
        console.error('Failed to load moments:', e);
    }
}

function switchMomentsSubTab(mode) {
    momentsSubTab = mode;
    const pBtn = document.getElementById('btnShowPhotos');
    const dBtn = document.getElementById('btnShowDiary');
    const pView = document.getElementById('momentsPhotosView');
    const dView = document.getElementById('momentsDiaryView');

    if (mode === 'photos') {
        pBtn.className = 'btn btn-primary';
        dBtn.className = 'btn btn-outline';
        pView.style.display = 'grid';
        dView.style.display = 'none';
    } else {
        dBtn.className = 'btn btn-primary';
        pBtn.className = 'btn btn-outline';
        pView.style.display = 'none';
        dView.style.display = 'flex';
    }
}

async function setMood(mood) {
    if (!activeCard) return;
    try {
        await fetch('/api/partner/mood', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: activeCard.id, mood: mood })
        });
        alert(`Switched ${activeCard.name}'s mood to ${mood} ✨`);
    } catch (e) {
        alert('Mood error: ' + e.message);
    }
}

async function saveWardrobe() {
    if (!activeCard) return;
    const input = document.getElementById('wardrobeInput');
    const val = input.value.trim();
    if (!val) return;

    try {
        await fetch('/api/partner/wardrobe/custom', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: activeCard.id, customOutfitText: val })
        });
        alert(`Saved active wardrobe: "${val}" 👗`);
        input.value = '';
    } catch (e) {
        alert('Wardrobe error: ' + e.message);
    }
}

async function sendGift(giftName) {
    if (!activeCard) return;
    try {
        const resp = await fetch('/api/partner/send-gift', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: activeCard.id, giftName: giftName })
        });
        const data = await resp.json();
        renderUserMessage(`*Gives ${activeCard.name} ${giftName}*`);
        renderAssistantMessage(data.reply, null);
        playVoiceText(data.reply);
        document.querySelector('[data-tab="chat"]').click();
    } catch (e) {
        alert('Gift error: ' + e.message);
    }
}

async function loadBaseModels() {
    const list = document.getElementById('baseModelsList');
    const badge = document.getElementById('activeBaseModelBadge');
    if (!list) return;

    try {
        const resp = await fetch('/api/sd/models');
        const data = await resp.json();
        if (badge) badge.innerText = data.activeModel || 'Active';

        list.innerHTML = '';
        (data.models || []).forEach(m => {
            const btn = document.createElement('button');
            const isActive = m.isActive;
            btn.className = isActive ? 'btn btn-primary' : 'btn btn-outline';
            btn.style.cssText = 'padding: 8px 16px; font-size: 13px; display: flex; align-items: center; gap: 8px;';
            const sizeGb = (m.fileSizeBytes / (1024 * 1024 * 1024)).toFixed(2);
            btn.innerHTML = `<span>${isActive ? '🟢' : '⚪'} <b>${escapeHtml(m.displayName)}</b></span> <span style="opacity: 0.7; font-size: 11px;">(${m.modelType} • ${sizeGb} GB)</span>`;
            if (!isActive) {
                btn.onclick = () => switchBaseModel(m.fileName);
            }
            list.appendChild(btn);
        });
    } catch (e) {
        if (list) list.innerHTML = `<div style="color: var(--text-muted); font-size: 12px;">Failed to load base models: ${escapeHtml(e.message)}</div>`;
    }
}

async function switchBaseModel(modelFileName) {
    if (!confirm(`Switch base Stable Diffusion checkpoint to "${modelFileName}"? This will hot-swap sd-server in ~3 seconds.`)) return;

    const badge = document.getElementById('activeBaseModelBadge');
    if (badge) badge.innerText = '⚡ Hot-swapping model...';

    try {
        const resp = await fetch('/api/sd/switch-model', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ modelFileName })
        });
        const data = await resp.json();
        if (data.ok) {
            alert(data.message || 'Model switched successfully!');
            await loadBaseModels();
        } else {
            alert('Switch failed: ' + (data.error || 'Unknown error'));
            await loadBaseModels();
        }
    } catch (e) {
        alert('Network error: ' + e.message);
        await loadBaseModels();
    }
}

async function loadInstalledLoras() {
    await loadBaseModels();

    const grid = document.getElementById('lorasGrid');
    if (!grid) return;
    grid.innerHTML = '<div style="color: var(--text-muted); grid-column: 1/-1; padding: 20px; text-align: center;">Scanning models/lora-models/ ...</div>';

    try {
        const resp = await fetch('/api/loras');
        const loras = await resp.json();

        if (!loras || loras.length === 0) {
            grid.innerHTML = '<div style="color: var(--text-muted); grid-column: 1/-1; padding: 20px; text-align: center;">No LoRAs found in models/lora-models/. Download one above!</div>';
            return;
        }

        grid.innerHTML = '';
        loras.forEach(l => {
            const card = document.createElement('div');
            card.className = 'card-hero';
            card.style.border = '1px solid rgba(236, 72, 153, 0.3)';

            const sizeMb = (l.fileSizeBytes / (1024 * 1024)).toFixed(1);

            card.innerHTML = `
                <div style="display: flex; justify-content: space-between; align-items: flex-start; margin-bottom: 6px;">
                    <h3 style="font-size: 15px; font-weight: 700; color: #fff;">${escapeHtml(l.name)}</h3>
                    <span style="font-size: 11px; background: rgba(236, 72, 153, 0.2); color: #f472b6; padding: 2px 8px; border-radius: 8px;">${sizeMb} MB</span>
                </div>
                <div style="font-size: 12px; color: #a78bfa; font-weight: 600; margin-bottom: 6px;">🎯 ${escapeHtml(l.targetArchetype)}</div>
                ${l.suggestedTriggerWords ? `<div style="font-size: 11px; color: var(--text-muted); margin-bottom: 10px; font-family: monospace;">Triggers: ${escapeHtml(l.suggestedTriggerWords)}</div>` : ''}
                <div style="display: flex; justify-content: space-between; align-items: center; margin-top: 8px;">
                    <span style="font-size: 12px; color: var(--text-muted);">Default Weight: <b>${l.defaultWeight}</b></span>
                    <button class="btn btn-outline" style="padding: 4px 10px; font-size: 11px;" onclick="copyLoraTag('${escapeAttr(l.name)}', ${l.defaultWeight})">Copy Tag 📋</button>
                </div>
            `;
            grid.appendChild(card);
        });
    } catch (e) {
        grid.innerHTML = `<div style="color: #ef4444; grid-column: 1/-1;">Error loading LoRAs: ${escapeHtml(e.message)}</div>`;
    }
}

function copyLoraTag(name, weight) {
    const tag = `<lora:${name}:${weight}>`;
    navigator.clipboard.writeText(tag);
    alert(`Copied tag: ${tag} to clipboard! ✨`);
}

async function downloadNewLora() {
    const urlInput = document.getElementById('loraDownloadUrl');
    const nameInput = document.getElementById('loraCustomName');
    const btn = document.getElementById('btnDownloadLora');

    const url = urlInput.value.trim();
    const name = nameInput.value.trim();
    if (!url) {
        alert('Please enter a valid download URL.');
        return;
    }

    btn.disabled = true;
    btn.innerText = 'Downloading LoRA ⏳...';

    try {
        const resp = await fetch('/api/loras/download', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ url, customName: name })
        });
        const data = await resp.json();
        if (data.ok) {
            alert('🎉 LoRA downloaded and installed successfully!');
            urlInput.value = '';
            nameInput.value = '';
            await loadInstalledLoras();
        } else {
            alert('Download failed: ' + (data.error || 'Unknown error'));
        }
    } catch (e) {
        alert('Network error: ' + e.message);
    } finally {
        btn.disabled = false;
        btn.innerText = 'Download LoRA 🚀';
    }
}

async function importCardJson() {
    const raw = document.getElementById('importJsonText').value.trim();
    if (!raw) return;

    try {
        const parsed = JSON.parse(raw);
        const resp = await fetch('/api/cards/import-json', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(parsed)
        });
        const data = await resp.json();
        if (data.ok && data.card) {
            alert(`Successfully imported "${data.card.name}" into Sanctuary! ✨`);
            document.getElementById('importJsonText').value = '';
            await loadCards();
            document.querySelector('[data-tab="lounge"]').click();
        } else {
            alert('Import failed: ' + (data.error || 'Invalid format'));
        }
    } catch (e) {
        alert('JSON error: ' + e.message);
    }
}

async function checkHealth() {
    try {
        const resp = await fetch('/api/health');
        const data = await resp.json();
        const box = document.getElementById('statusBox');
        if (box) {
            const llmOk = data.llm?.healthy;
            const diffOk = data.diffusion?.available;
            const voiceOk = data.voice?.available;
            box.innerHTML = `
                <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:8px; margin-bottom:10px;">
                    <div>
                        <div style="font-size:16px; font-weight:800; color:#fff;">🏛️ ${escapeHtml(data.app || 'Project Sanctuary Server')}</div>
                        <div style="font-size:12px; color:#34d399; font-weight:600;">🛡️ ${escapeHtml(data.privacy || '100%-local-zero-telemetry')} · v${escapeHtml(data.version || '2.0.0')}</div>
                    </div>
                    <span style="font-size:11px; color:var(--text-muted);">${escapeHtml(data.timestamp || '')}</span>
                </div>
                <div class="status-grid">
                    <div class="status-tile">
                        <div class="status-tile-label">LLM Runtime</div>
                        <div class="status-tile-val" style="color:${llmOk ? '#34d399' : '#fbbf24'};">${llmOk ? '🟢 ' + escapeHtml(data.llm.engine) : '🟡 Standby'}</div>
                        <div class="status-tile-sub">${escapeHtml(data.llm?.activeModel || data.llm?.endpoint || 'Start haven-cpp or load GGUF')}</div>
                    </div>
                    <div class="status-tile">
                        <div class="status-tile-label">Diffusion / Selfies</div>
                        <div class="status-tile-val" style="color:${diffOk ? '#34d399' : '#fbbf24'};">${diffOk ? '🟢 ' + escapeHtml(data.diffusion.engine) : '🟡 Standby'}</div>
                        <div class="status-tile-sub">${escapeHtml(data.diffusion?.endpoint || 'haven-diff-server :1235')}</div>
                    </div>
                    <div class="status-tile">
                        <div class="status-tile-label">Offline Voice TTS</div>
                        <div class="status-tile-val" style="color:${voiceOk ? '#34d399' : '#94a3b8'};">🔇 Zero-Cloud · ${escapeHtml(data.voice?.engine || 'offline')}</div>
                        <div class="status-tile-sub">100% local synthesis — no cloud API calls</div>
                    </div>
                    <div class="status-tile">
                        <div class="status-tile-label">64-Bit HMB Storage</div>
                        <div class="status-tile-val" style="color:#c084fc;">🧠 ${escapeHtml(data.hmb?.format || 'HAVENMEM-64bit-v2')}</div>
                        <div class="status-tile-sub">${data.hmb ? `${data.hmb.totalRecords} records · ${data.hmb.cognitiveAnchors} cognitive anchors · ${(data.hmb.binaryBytes / 1024).toFixed(1)} KB (${escapeHtml(data.hmb.vaultFile)})` : 'Native 64-bit .hmb binary vault'}</div>
                    </div>
                    <div class="status-tile">
                        <div class="status-tile-label">Privacy Vault</div>
                        <div class="status-tile-val" style="color:${data.vault?.hasPin ? '#a78bfa' : '#94a3b8'};">${data.vault?.isLocked ? '🔒 Locked' : data.vault?.hasPin ? '🛡️ PIN Armed (Unlocked)' : '⚪ No PIN Set'}</div>
                        <div class="status-tile-sub">PBKDF2-SHA256 salted PIN lock</div>
                    </div>
                </div>
            `;
        }
        if (data.vault) {
            vaultState = data.vault;
            updateVaultBadgeUi();
        }
    } catch (e) {
        console.error(e);
    }
}

// ── Privacy Vault PIN Lock ─────────────────────────────────────────────────
function showVaultLockOverlay() {
    const ov = document.getElementById('vaultLockOverlay');
    if (ov) {
        ov.style.display = 'flex';
        setTimeout(() => document.getElementById('vaultUnlockPin')?.focus(), 50);
    }
}

function hideVaultLockOverlay() {
    const ov = document.getElementById('vaultLockOverlay');
    if (ov) ov.style.display = 'none';
}

function updateVaultBadgeUi() {
    const el = document.getElementById('vaultStatusBadge');
    if (el) {
        el.innerHTML = vaultState.hasPin
            ? (vaultState.isLocked ? '🔒 <strong>Locked</strong>' : '🛡️ <strong>PIN Configured</strong> — click Lock Now anytime to lock private data.')
            : '⚪ <strong>No PIN configured yet</strong> — enter a 4+ character PIN below to enable instant vault lock.';
    }
}

async function checkVaultStatus() {
    try {
        const resp = await fetch('/api/vault/status');
        const data = await resp.json();
        vaultState = { hasPin: !!data.hasPin, isLocked: !!data.isLocked };
        updateVaultBadgeUi();
        if (vaultState.isLocked) {
            showVaultLockOverlay();
            return true;
        }
        hideVaultLockOverlay();
        return false;
    } catch {
        return false;
    }
}

async function saveVaultPin() {
    const cur = document.getElementById('vaultPinCurrent')?.value || '';
    const nw = document.getElementById('vaultPinNew')?.value || '';
    if (nw.trim().length < 4) { alert('PIN must be at least 4 characters.'); return; }
    const resp = await fetch('/api/vault/set-pin', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ pin: nw.trim(), currentPin: cur.trim() || null })
    });
    const data = await resp.json();
    if (data.ok) {
        document.getElementById('vaultPinCurrent').value = '';
        document.getElementById('vaultPinNew').value = '';
        await checkVaultStatus();
        await checkHealth();
        alert('🔐 Privacy Vault PIN saved!');
    } else {
        alert(data.error || 'Could not save PIN.');
    }
}

async function quickLockVault() {
    let pin = null;
    if (!vaultState.hasPin) {
        pin = prompt('Set a Privacy Vault PIN (at least 4 characters) to lock Sanctuary:');
        if (!pin || pin.trim().length < 4) return;
    }
    const resp = await fetch('/api/vault/lock', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ pin })
    });
    const data = await resp.json();
    if (data.ok) {
        vaultState = { hasPin: true, isLocked: true };
        updateVaultBadgeUi();
        showVaultLockOverlay();
    } else {
        alert(data.error || 'Failed to lock vault.');
    }
}

async function unlockVaultUi() {
    const input = document.getElementById('vaultUnlockPin');
    const err = document.getElementById('vaultUnlockErr');
    const pin = input?.value.trim() || '';
    if (!pin) { if (err) err.textContent = 'Enter your Privacy PIN.'; return; }
    if (err) err.textContent = '';

    const resp = await fetch('/api/vault/unlock', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ pin })
    });
    const data = await resp.json();
    if (data.ok) {
        if (input) input.value = '';
        vaultState = { hasPin: !!data.hasPin, isLocked: false };
        hideVaultLockOverlay();
        updateVaultBadgeUi();
        await loadCards();
        await loadFantasyMatrix();
        await checkHealth();
    } else {
        if (err) err.textContent = data.error || 'Incorrect PIN.';
    }
}

async function clearVaultPin() {
    const cur = document.getElementById('vaultPinCurrent')?.value.trim() || prompt('Enter your current PIN to remove Vault PIN protection:');
    if (!cur) return;
    const resp = await fetch('/api/vault/clear-pin', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ pin: cur })
    });
    const data = await resp.json();
    if (data.ok) {
        await checkVaultStatus();
        await checkHealth();
        alert('Privacy PIN removed.');
    } else {
        alert(data.error || 'Incorrect PIN.');
    }
}

// ── Per-Companion Private Memory Vault ─────────────────────────────────────
async function loadCompanionMemories() {
    if (!activeCard) return;
    const list = document.getElementById('companionMemoriesList');
    if (!list) return;
    try {
        const resp = await fetch(`/api/memories/${encodeURIComponent(activeCard.id)}`);
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        const items = data.memories || [];
        if (items.length === 0) {
            list.innerHTML = '<p style="font-size:12px; color:var(--text-muted);">No saved memories for this companion yet. Add one above or mention preferences in chat!</p>';
            return;
        }
        list.innerHTML = '';
        items.forEach(m => {
            const row = document.createElement('div');
            row.className = 'memory-item';
            row.innerHTML = `
                <div style="flex:1; min-width:0;">
                    <span style="font-size:10px; text-transform:uppercase; color:#c084fc; font-weight:700; margin-right:6px;">[${escapeHtml(m.category || 'fact')}]</span>
                    <span style="color:#e2e8f0;">${escapeHtml(m.fact)}</span>
                </div>
                <button class="msg-mini-btn danger" onclick="deleteCompanionMemory(${m.id})">🗑</button>
            `;
            list.appendChild(row);
        });
    } catch (e) {
        list.innerHTML = `<p style="font-size:12px; color:#f87171;">Failed to load memories: ${escapeHtml(e.message)}</p>`;
    }
}

async function addCompanionMemory() {
    if (!activeCard) return;
    const input = document.getElementById('newMemoryInput');
    const catEl = document.getElementById('newMemoryCategory');
    const fact = input?.value.trim() || '';
    const category = catEl?.value || 'EMOTIONAL';
    if (!fact) return;
    const resp = await fetch(`/api/memories/${encodeURIComponent(activeCard.id)}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ fact, category })
    });
    if (resp.status === 423) { showVaultLockOverlay(); return; }
    if (input) input.value = '';
    await loadCompanionMemories();
}

async function deleteCompanionMemory(id) {
    const resp = await fetch(`/api/memories/${id}`, { method: 'DELETE' });
    if (resp.status === 423) { showVaultLockOverlay(); return; }
    await loadCompanionMemories();
}

let matrixData = null;
let selectedSpecies = 'futa';
let selectedBodyType = 'petite';
let selectedDynamic = 'flustered_tsundere';
let selectedScenario = 'caught_roommate';
let selectedWardrobe = 'oversized_hoodie_bottomless';

async function loadFantasyMatrix() {
    try {
        const resp = await fetch('/api/fantasy-matrix');
        matrixData = await resp.json();
        renderMatrixChips();
    } catch (e) {
        console.error('Failed to load fantasy matrix:', e);
    }
}

function renderMatrixChips() {
    if (!matrixData) return;

    // 1. Species
    const spContainer = document.getElementById('matrixSpeciesChips');
    if (spContainer) {
        spContainer.innerHTML = '';
        matrixData.species.forEach(sp => {
            const div = document.createElement('div');
            div.className = `chip ${sp.id === selectedSpecies ? 'active-chip' : ''}`;
            div.innerHTML = `${sp.icon} ${escapeHtml(sp.name)}`;
            div.onclick = () => { selectedSpecies = sp.id; renderMatrixChips(); };
            spContainer.appendChild(div);
        });
    }

    // 2. Body Types
    const bodyContainer = document.getElementById('matrixBodyChips');
    if (bodyContainer) {
        bodyContainer.innerHTML = '';
        matrixData.bodyTypes.forEach(bt => {
            const div = document.createElement('div');
            div.className = `chip ${bt.id === selectedBodyType ? 'active-chip' : ''}`;
            div.innerHTML = `✨ ${escapeHtml(bt.name)}`;
            div.onclick = () => { selectedBodyType = bt.id; renderMatrixChips(); };
            bodyContainer.appendChild(div);
        });
    }

    // 3. Dynamics
    const dynContainer = document.getElementById('matrixDynamicChips');
    if (dynContainer) {
        dynContainer.innerHTML = '';
        matrixData.dynamics.forEach(dyn => {
            const div = document.createElement('div');
            div.className = `chip ${dyn.id === selectedDynamic ? 'active-chip' : ''}`;
            div.innerHTML = `💖 ${escapeHtml(dyn.name)}`;
            div.onclick = () => { selectedDynamic = dyn.id; renderMatrixChips(); };
            dynContainer.appendChild(div);
        });
    }

    // 4. Scenarios
    const scenContainer = document.getElementById('matrixScenarioChips');
    if (scenContainer) {
        scenContainer.innerHTML = '';
        matrixData.scenarios.forEach(sc => {
            const div = document.createElement('div');
            div.className = `chip ${sc.id === selectedScenario ? 'active-chip' : ''}`;
            div.innerHTML = `🎬 ${escapeHtml(sc.title)} (${escapeHtml(sc.category)})`;
            div.onclick = () => { selectedScenario = sc.id; renderMatrixChips(); };
            scenContainer.appendChild(div);
        });
    }

    // 5. Wardrobes
    const wardContainer = document.getElementById('matrixWardrobeChips');
    if (wardContainer) {
        wardContainer.innerHTML = '';
        matrixData.wardrobes.forEach(wd => {
            const div = document.createElement('div');
            div.className = `chip ${wd.id === selectedWardrobe ? 'active-chip' : ''}`;
            div.innerHTML = `👗 ${escapeHtml(wd.name)}`;
            div.onclick = () => { selectedWardrobe = wd.id; renderMatrixChips(); };
            wardContainer.appendChild(div);
        });
    }
}

async function buildFantasyFromMatrix() {
    const customName = document.getElementById('matrixCustomName')?.value.trim() || '';
    try {
        const resp = await fetch('/api/fantasy-matrix/build', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                speciesId: selectedSpecies,
                bodyTypeId: selectedBodyType,
                scenarioId: selectedScenario,
                dynamicId: selectedDynamic,
                wardrobeId: selectedWardrobe,
                customName: customName
            })
        });
        const data = await resp.json();
        if (data.ok && data.card) {
            await loadCards();
            selectCompanion(data.card);
            document.querySelector('[data-tab="chat"]').click();
        } else {
            alert('Error building fantasy: ' + (data.error || 'Unknown error'));
        }
    } catch (e) {
        alert('Network error: ' + e.message);
    }
}

async function randomizeFantasyMatrix() {
    try {
        const resp = await fetch('/api/fantasy-matrix/randomize', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' }
        });
        const data = await resp.json();
        if (data.ok && data.card) {
            await loadCards();
            selectCompanion(data.card);
            document.querySelector('[data-tab="chat"]').click();
        }
    } catch (e) {
        alert('Randomize error: ' + e.message);
    }
}

function escapeHtml(str) {
    if (!str) return '';
    return str.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

function escapeAttr(str) {
    if (!str) return '';
    return str.replace(/'/g, "\\'").replace(/"/g, '&quot;').replace(/\n/g, ' ');
}

// Setup universal drag and drop for Tavern / Chub cards
document.addEventListener('DOMContentLoaded', () => {
    const dropZone = document.getElementById('cardDropZone');
    if (dropZone) {
        ['dragenter', 'dragover'].forEach(evt => {
            dropZone.addEventListener(evt, (e) => {
                e.preventDefault();
                e.stopPropagation();
                dropZone.style.borderColor = 'var(--secondary)';
                dropZone.style.background = 'rgba(236, 72, 153, 0.15)';
            });
        });

        ['dragleave', 'drop'].forEach(evt => {
            dropZone.addEventListener(evt, (e) => {
                e.preventDefault();
                e.stopPropagation();
                dropZone.style.borderColor = 'rgba(139, 92, 246, 0.4)';
                dropZone.style.background = 'rgba(139, 92, 246, 0.05)';
            });
        });

        dropZone.addEventListener('drop', (e) => {
            const dt = e.dataTransfer;
            const files = dt.files;
            if (files && files.length > 0) {
                handleCardFileUpload(files);
            }
        });
    }
});

