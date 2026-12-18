let cards = [];
let activeCard = null;
let activeConversationId = null;
let cachedCardThreads = [];
let activeTab = 'chat';
let momentsSubTab = 'photos';
let vaultState = { hasPin: false, isLocked: false };
let activeAudioEl = null;
let currentFilter = 'all';
let rosterArchetypeFilter = 'all';
let userProfileCache = null;
let isChatStreaming = false;
let lastChatSyncSig = '';
let lastGallerySyncSig = '';

// ── Toast & Universal Inline Modals (zero alert/confirm/prompt) ────────────
function showToast(message, type = 'info', durationMs = 3400) {
    const container = document.getElementById('toastContainer');
    if (!container) return;
    const toast = document.createElement('div');
    toast.className = `toast ${type}`;
    const icon = type === 'success' ? '✅' : type === 'error' ? '⚠️' : '✨';
    toast.innerHTML = `<span>${icon}</span><span>${escapeHtml(message)}</span>`;
    container.appendChild(toast);
    setTimeout(() => {
        toast.style.opacity = '0';
        toast.style.transform = 'translateY(8px)';
        toast.style.transition = 'opacity 0.2s, transform 0.2s';
        setTimeout(() => toast.remove(), 220);
    }, durationMs);
}

function closeSanctuaryModal() {
    const el = document.getElementById('sanctuaryModal');
    if (el) el.style.display = 'none';
}

function openSanctuaryModal({ title, bodyHtml, actions = [], wide = false }) {
    const modal = document.getElementById('sanctuaryModal');
    const box = document.getElementById('sanctuaryModalBox');
    const titleEl = document.getElementById('sanctuaryModalTitle');
    const bodyEl = document.getElementById('sanctuaryModalBody');
    const actEl = document.getElementById('sanctuaryModalActions');
    if (!modal || !box || !titleEl || !bodyEl || !actEl) return;

    box.className = wide ? 'modal-box wide' : 'modal-box';
    titleEl.textContent = title;
    bodyEl.innerHTML = bodyHtml;
    actEl.innerHTML = '';

    actions.forEach(a => {
        const btn = document.createElement('button');
        btn.className = a.className || 'btn btn-outline';
        btn.textContent = a.label;
        btn.onclick = () => a.onClick?.();
        actEl.appendChild(btn);
    });

    modal.style.display = 'flex';
}

function openConfirmModal(title, message, confirmLabel, onConfirm, danger = false) {
    openSanctuaryModal({
        title,
        bodyHtml: `<p style="font-size:13.5px; color:var(--text-soft); line-height:1.55;">${escapeHtml(message)}</p>`,
        actions: [
            { label: 'Cancel', className: 'btn btn-outline', onClick: closeSanctuaryModal },
            {
                label: confirmLabel,
                className: danger ? 'btn btn-danger-outline' : 'btn btn-primary',
                onClick: async () => {
                    closeSanctuaryModal();
                    await onConfirm();
                }
            }
        ]
    });
}

function openPromptModal({ title, label, value = '', placeholder = '', isPassword = false, multiline = false, confirmLabel = 'Save', onConfirm }) {
    const inputId = 'sanctuaryModalField';
    const fieldHtml = multiline
        ? `<textarea id="${inputId}" class="field-textarea" rows="5" placeholder="${escapeAttr(placeholder)}">${escapeHtml(value)}</textarea>`
        : `<input id="${inputId}" type="${isPassword ? 'password' : 'text'}" class="field-input" style="width:100%;" value="${escapeAttr(value)}" placeholder="${escapeAttr(placeholder)}" autocomplete="off" />`;

    openSanctuaryModal({
        title,
        bodyHtml: `
            <div class="field-group">
                <label>${escapeHtml(label)}</label>
                ${fieldHtml}
            </div>
        `,
        actions: [
            { label: 'Cancel', className: 'btn btn-outline', onClick: closeSanctuaryModal },
            {
                label: confirmLabel,
                className: 'btn btn-primary',
                onClick: async () => {
                    const val = document.getElementById(inputId)?.value ?? '';
                    closeSanctuaryModal();
                    await onConfirm(val);
                }
            }
        ]
    });

    setTimeout(() => {
        const f = document.getElementById(inputId);
        if (f) {
            f.focus();
            if (!multiline) {
                f.addEventListener('keydown', (e) => {
                    if (e.key === 'Enter') {
                        const val = f.value ?? '';
                        closeSanctuaryModal();
                        onConfirm(val);
                    }
                });
            }
        }
    }, 40);
}

function openLightbox(src, caption = '') {
    if (!src) return;
    const lb = document.getElementById('photoLightbox');
    const img = document.getElementById('lightboxImg');
    const cap = document.getElementById('lightboxCaption');
    if (!lb || !img) return;
    img.src = src;
    img.alt = caption || 'Full preview';
    if (cap) {
        if (caption) {
            cap.textContent = caption;
            cap.style.display = 'block';
        } else {
            cap.textContent = '';
            cap.style.display = 'none';
        }
    }
    lb.style.display = 'flex';
}

function closeLightbox() {
    const lb = document.getElementById('photoLightbox');
    if (lb) lb.style.display = 'none';
}

document.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        const layout = document.getElementById('appLayout');
        if (layout?.classList.contains('roster-collapsed')) {
            toggleRosterPane();
        }
        if (window.innerWidth <= 860) openMobileSidebar();
        setTimeout(() => document.getElementById('sidebarCompanionSearch')?.focus(), 40);
        return;
    }
    if (e.key === 'Escape') {
        const lb = document.getElementById('photoLightbox');
        if (lb && lb.style.display !== 'none') {
            closeLightbox();
            return;
        }
        closeSanctuaryModal();
        closeMobileSidebar();
    }
});

// ── Dual-Rail Navigation, Collapsible Roster & Mobile Drawer ───────────────
function openMobileSidebar() {
    document.getElementById('mainSidebar')?.classList.add('open');
    document.getElementById('sidebarOverlay')?.classList.add('show');
}

function closeMobileSidebar() {
    document.getElementById('mainSidebar')?.classList.remove('open');
    document.getElementById('sidebarOverlay')?.classList.remove('show');
}

function toggleRosterPane() {
    const layout = document.getElementById('appLayout');
    if (!layout) return;
    const collapsed = layout.classList.toggle('roster-collapsed');
    try { localStorage.setItem('sanctuary_roster_collapsed', collapsed ? '1' : '0'); } catch {}
    const icon = document.getElementById('rosterToggleIcon');
    if (icon) icon.textContent = collapsed ? '◨' : '◧';
}

function restoreRosterPreference() {
    try {
        if (localStorage.getItem('sanctuary_roster_collapsed') === '1' && window.innerWidth > 860) {
            document.getElementById('appLayout')?.classList.add('roster-collapsed');
            const icon = document.getElementById('rosterToggleIcon');
            if (icon) icon.textContent = '◨';
        }
    } catch {}
}

function switchTab(tab) {
    if (!tab) return;
    closeMobileSidebar();
    activeTab = tab;

    document.querySelectorAll('.nav-item[data-tab]').forEach(el => {
        el.classList.toggle('active', el.getAttribute('data-tab') === tab);
    });
    document.querySelectorAll('.tab-page').forEach(p => p.classList.remove('active'));
    document.getElementById('tab-' + tab)?.classList.add('active');

    if (tab === 'moments') loadMoments();
    if (tab === 'partner') loadPartnerWorkspace();
    if (tab === 'matrix' && !matrixData) loadFantasyMatrix();
    if (tab === 'loras') loadInstalledLoras();
    if (tab === 'settings') { checkHealth(); loadLocalLlmModels(); loadSovereignModelHub(false); pollModelDownloads(); }
}

function openQuickCreate() {
    switchTab('lounge');
    setTimeout(() => document.getElementById('customFantasyInput')?.focus(), 80);
}

function setRosterFilter(key) {
    rosterArchetypeFilter = key;
    document.querySelectorAll('#rosterMiniFilters .mini-filter').forEach(b => {
        b.classList.toggle('active', b.getAttribute('data-rf') === key);
    });
    renderCompanionPills();
}

function openStatusTab() {
    switchTab('settings');
}

// ── Initialization ─────────────────────────────────────────────────────────
document.addEventListener('DOMContentLoaded', async () => {
    restoreRosterPreference();
    setupNavigation();
    setupAutoResizeTextarea();
    setupDropZone();

    const locked = await checkVaultStatus();
    if (!locked) {
        await loadCards();
        await loadFantasyMatrix();
    }
    await checkHealth();
    startCrossDeviceSync();
});

function startCrossDeviceSync() {
    setInterval(async () => {
        if (document.hidden || vaultState.isLocked || isChatStreaming || !activeCard) return;
        try {
            if (activeTab === 'chat') {
                const convId = getActiveConversationId();
                const resp = await fetch(`/api/chat/history/${encodeURIComponent(convId)}`);
                if (resp.status === 423) { showVaultLockOverlay(); return; }
                if (!resp.ok) return;
                const list = await resp.json();
                const sig = JSON.stringify((list || []).map(m => [m.id, m.role, m.content, m.imageUrl, m.activeSwipeIndex, (m.swipes || []).length]));
                if (sig !== lastChatSyncSig && lastChatSyncSig !== '') {
                    lastChatSyncSig = sig;
                    renderChatList(list);
                } else if (lastChatSyncSig === '') {
                    lastChatSyncSig = sig;
                }
            } else if (activeTab === 'moments') {
                const galResp = await fetch(`/api/partner/gallery/${encodeURIComponent(activeCard.id)}`);
                if (!galResp.ok) return;
                const gallery = await galResp.json();
                const sig = JSON.stringify((gallery || []).map(g => [g.id, g.imageUrl]));
                if (sig !== lastGallerySyncSig) {
                    lastGallerySyncSig = sig;
                    await loadMoments();
                }
            }
        } catch {}
    }, 3500);
}

function setupNavigation() {
    document.querySelectorAll('.nav-item[data-tab]').forEach(btn => {
        btn.addEventListener('click', () => {
            const tab = btn.getAttribute('data-tab');
            if (tab) switchTab(tab);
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

function setupAutoResizeTextarea() {
    const ta = document.getElementById('chatInput');
    if (!ta) return;
    ta.addEventListener('input', () => {
        ta.style.height = 'auto';
        ta.style.height = Math.min(ta.scrollHeight, 120) + 'px';
    });
}

// ── Archetypes & Avatars ───────────────────────────────────────────────────
function getCompanionArchetype(c) {
    const text = ((c.description || '') + ' ' + (c.visualAnchor || '') + ' ' + (c.name || '')).toLowerCase();
    if (text.includes('twin') || text.includes('sisters') || text.includes('duo') || text.includes('2girls'))
        return { key: 'twins', label: '👯‍♀️ Twins & Duos', color: '#f43f5e', grad: 'linear-gradient(135deg, #f43f5e, #f59e0b)' };
    if (text.includes('futa') || text.includes('intersex') || text.includes('herm'))
        return { key: 'futa', label: '🍆 Futa & Intersex', color: '#a855f7', grad: 'linear-gradient(135deg, #9333ea, #ec4899)' };
    if (text.includes('kitsune') || text.includes('fox') || text.includes('cat') || text.includes('neko') || text.includes('kemono') || text.includes('wolf'))
        return { key: 'kemono', label: '🦊 Kitsune & Neko', color: '#f59e0b', grad: 'linear-gradient(135deg, #f59e0b, #ea580c)' };
    if (text.includes('succubus') || text.includes('demon') || text.includes('vampire') || text.includes('horns'))
        return { key: 'demon', label: '🧛‍♀️ Vampire & Demon', color: '#ef4444', grad: 'linear-gradient(135deg, #dc2626, #9333ea)' };
    if (text.includes('dragon') || text.includes('monster') || text.includes('scaled') || text.includes('lamia'))
        return { key: 'dragon', label: '🐉 Dragon & Monster', color: '#f97316', grad: 'linear-gradient(135deg, #f97316, #dc2626)' };
    if (text.includes('elf') || text.includes('mermaid') || text.includes('siren') || text.includes('angel'))
        return { key: 'mythic', label: '🧝‍♀️ Elf & Siren', color: '#14b8a6', grad: 'linear-gradient(135deg, #14b8a6, #6366f1)' };
    if (text.includes('alien') || text.includes('android') || text.includes('cyborg') || text.includes('extraterrestrial') || text.includes('gynoid'))
        return { key: 'scifi', label: '👽 Alien & Sci-Fi', color: '#06b6d4', grad: 'linear-gradient(135deg, #06b6d4, #8b5cf6)' };
    if (text.includes('tomboy') || text.includes('mechanic'))
        return { key: 'human', label: '🔧 Tomboy Partner', color: '#10b981', grad: 'linear-gradient(135deg, #10b981, #0ea5e9)' };
    if (text.includes('hacker') || text.includes('cyber'))
        return { key: 'human', label: '💻 Hacker Partner', color: '#6366f1', grad: 'linear-gradient(135deg, #6366f1, #ec4899)' };
    return { key: 'human', label: '💖 Virtual Partner', color: '#ec4899', grad: 'linear-gradient(135deg, #8b5cf6, #ec4899)' };
}

function hasValidAvatarUrl(card) {
    const p = (card?.avatarPath || '').trim();
    if (!p || p === '/images/default_avatar.png' || p === 'null' || p === 'undefined') return false;
    return p.startsWith('/') || p.startsWith('http://') || p.startsWith('https://') || p.startsWith('data:image/');
}

function getInitials(name) {
    if (!name) return '💖';
    const parts = name.trim().split(/\s+/);
    if (parts.length >= 2) return (parts[0][0] + parts[1][0]).toUpperCase();
    return name.trim().charAt(0).toUpperCase();
}

function populateAvatarEl(el, card) {
    if (!el || !card) return;
    const arch = getCompanionArchetype(card);
    el.style.background = arch.grad;
    const initials = getInitials(card.name);

    const clearPreviewTrigger = () => {
        el.classList.remove('avatar-clickable');
        el.removeAttribute('title');
        el.removeAttribute('role');
        el.onclick = null;
    };

    if (hasValidAvatarUrl(card)) {
        const avatarUrl = card.avatarPath.trim();
        const label = card.name || 'Companion';
        el.innerHTML = '';
        const img = document.createElement('img');
        img.src = avatarUrl;
        img.alt = label;
        img.onerror = () => {
            el.innerHTML = '';
            el.textContent = initials;
            clearPreviewTrigger();
        };
        el.appendChild(img);
        el.classList.add('avatar-clickable');
        el.title = `View ${label}'s portrait`;
        el.setAttribute('role', 'button');
        el.onclick = (e) => {
            e.stopPropagation();
            openLightbox(avatarUrl, label);
        };
    } else {
        el.textContent = initials;
        clearPreviewTrigger();
    }
}

// ── Cards & Sidebar ────────────────────────────────────────────────────────
const RECENT_CHATS_STORAGE_KEY = 'sanctuary_recent_chats_v1';

function loadRecentChatsCache() {
    try {
        const raw = localStorage.getItem(RECENT_CHATS_STORAGE_KEY);
        const parsed = raw ? JSON.parse(raw) : {};
        return (parsed && typeof parsed === 'object') ? parsed : {};
    } catch {
        return {};
    }
}

function saveRecentChatsCache(map) {
    try {
        localStorage.setItem(RECENT_CHATS_STORAGE_KEY, JSON.stringify(map || {}));
    } catch {}
}

function parseChatTimestampMs(val) {
    if (!val) return 0;
    if (typeof val === 'number') return Number.isFinite(val) ? val : 0;
    let s = String(val).trim();
    if (!s) return 0;
    // Handle SQLite-style "YYYY-MM-DD HH:mm:ss" as UTC
    if (/^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}/.test(s) && !s.endsWith('Z') && !s.includes('+')) {
        s = s.replace(' ', 'T') + 'Z';
    }
    const ms = Date.parse(s);
    return Number.isFinite(ms) ? ms : 0;
}

function formatRelativeChatTime(val) {
    const ms = parseChatTimestampMs(val);
    if (!ms) return '';
    const diffSec = Math.max(0, Math.floor((Date.now() - ms) / 1000));
    if (diffSec < 60) return 'now';
    const diffMin = Math.floor(diffSec / 60);
    if (diffMin < 60) return `${diffMin}m`;
    const diffHr = Math.floor(diffMin / 60);
    if (diffHr < 24) return `${diffHr}h`;
    const diffDay = Math.floor(diffHr / 24);
    if (diffDay < 7) return `${diffDay}d`;
    return new Date(ms).toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
}

function isCardActiveChat(card) {
    if (!card) return false;
    return (Number(card.userMessageCount) || 0) > 0 || parseChatTimestampMs(card.lastChatAt) > 0;
}

function mergeCardsWithRecentCache(cardList) {
    const cache = loadRecentChatsCache();
    let cacheDirty = false;
    const serverReportsActivity = cardList.some(c => Object.prototype.hasOwnProperty.call(c, 'userMessageCount'));

    cardList.forEach(c => {
        const cached = cache[c.id];
        const srvCount = Number(c.userMessageCount) || 0;
        const srvMs = parseChatTimestampMs(c.lastChatAt);

        if (srvCount > 0 || srvMs > 0) {
            const bestMs = Math.max(srvMs, parseChatTimestampMs(cached?.lastChatAt));
            const bestCount = Math.max(srvCount, Number(cached?.userMessageCount) || 0);
            c.userMessageCount = bestCount;
            c.lastChatAt = bestMs ? new Date(bestMs).toISOString() : c.lastChatAt;
            if (!cached || bestMs !== parseChatTimestampMs(cached.lastChatAt) || bestCount !== (Number(cached.userMessageCount) || 0)) {
                cache[c.id] = { lastChatAt: c.lastChatAt, userMessageCount: bestCount };
                cacheDirty = true;
            }
        } else if (serverReportsActivity) {
            // Backend authoritatively reports 0 user turns (e.g. after reset) — clear stale browser cache
            c.userMessageCount = 0;
            c.lastChatAt = null;
            if (cached) {
                delete cache[c.id];
                cacheDirty = true;
            }
        } else if (cached && ((Number(cached.userMessageCount) || 0) > 0 || parseChatTimestampMs(cached.lastChatAt) > 0)) {
            c.userMessageCount = Number(cached.userMessageCount) || 1;
            c.lastChatAt = cached.lastChatAt;
        }
    });

    if (cacheDirty) saveRecentChatsCache(cache);
    return cardList;
}

function sortCardsActiveFirst(cardList) {
    const indexed = cardList.map((c, idx) => ({ c, idx }));
    indexed.sort((a, b) => {
        const aActive = isCardActiveChat(a.c) ? 1 : 0;
        const bActive = isCardActiveChat(b.c) ? 1 : 0;
        if (aActive !== bActive) return bActive - aActive;
        if (aActive && bActive) {
            const diff = parseChatTimestampMs(b.c.lastChatAt) - parseChatTimestampMs(a.c.lastChatAt);
            if (diff !== 0) return diff;
        }
        return a.idx - b.idx;
    });
    return indexed.map(x => x.c);
}

function markCompanionActiveChat(cardId, tsIso = null, explicitUserCount = null) {
    if (!cardId) return;
    const target = cards.find(c => c.id === cardId);
    const iso = tsIso || new Date().toISOString();
    const newMs = parseChatTimestampMs(iso) || Date.now();
    const normalizedIso = new Date(newMs).toISOString();

    if (target) {
        const curMs = parseChatTimestampMs(target.lastChatAt);
        target.lastChatAt = new Date(Math.max(curMs, newMs)).toISOString();
        target.userMessageCount = explicitUserCount != null
            ? Math.max(Number(explicitUserCount) || 0, 1)
            : Math.max((Number(target.userMessageCount) || 0) + 1, 1);
    }

    const cache = loadRecentChatsCache();
    const prev = cache[cardId];
    const bestMs = Math.max(parseChatTimestampMs(prev?.lastChatAt), newMs);
    const bestCount = explicitUserCount != null
        ? Math.max(Number(explicitUserCount) || 0, 1)
        : Math.max((Number(prev?.userMessageCount) || 0) + 1, Number(target?.userMessageCount) || 1);
    cache[cardId] = { lastChatAt: new Date(bestMs).toISOString(), userMessageCount: bestCount };
    saveRecentChatsCache(cache);
    renderCompanionPills();
}

function clearCompanionActiveChat(cardId) {
    if (!cardId) return;
    const target = cards.find(c => c.id === cardId);
    if (target) {
        target.userMessageCount = 0;
        target.lastChatAt = null;
    }
    const cache = loadRecentChatsCache();
    if (cache[cardId]) {
        delete cache[cardId];
        saveRecentChatsCache(cache);
    }
    renderCompanionPills();
}

async function loadCards() {
    try {
        const resp = await fetch('/api/cards');
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        cards = await resp.json();
        if (!cards || cards.length === 0) {
            cards = [{ id: 'default_card', name: 'Riley Jensen', tagline: 'Devoted Virtual Partner', visualAnchor: '1girl, athletic tomboy', voiceModel: 'af_bella' }];
        }
        mergeCardsWithRecentCache(cards);
        cards = sortCardsActiveFirst(cards);

        const params = new URLSearchParams(window.location.search);
        const requestedId = params.get('card');
        if (requestedId) {
            const match = cards.find(c => c.id === requestedId);
            if (match) activeCard = match;
            window.history.replaceState({}, '', '/');
        }
        if (activeCard) {
            const refreshed = cards.find(c => c.id === activeCard.id);
            activeCard = refreshed || cards[0];
        } else {
            activeCard = cards[0];
        }

        renderCompanionPills();
        renderLoungeCards();
        updateActiveCompanionHeader();
        await loadChatHistory();
    } catch (e) {
        console.error('Failed to load cards:', e);
        showToast('Could not load companions from Sanctuary.', 'error');
    }
}

function renderCompanionPills() {
    const container = document.getElementById('companionPillsList');
    const countBadge = document.getElementById('companionCountBadge');
    const query = (document.getElementById('sidebarCompanionSearch')?.value || '').toLowerCase().trim();
    if (!container) return;
    container.innerHTML = '';

    if (countBadge) countBadge.textContent = String(cards.length);

    const visible = cards.filter(c => {
        if (rosterArchetypeFilter !== 'all' && getCompanionArchetype(c).key !== rosterArchetypeFilter) {
            return false;
        }
        if (!query) return true;
        return (c.name || '').toLowerCase().includes(query) ||
            (c.tagline || '').toLowerCase().includes(query) ||
            (c.description || '').toLowerCase().includes(query);
    });

    if (visible.length === 0) {
        container.innerHTML = '<div style="font-size:12px; color:var(--text-muted); padding:14px 8px; text-align:center;">No matching companions.</div>';
        return;
    }

    const sortedVisible = sortCardsActiveFirst(visible);
    const activeGroup = sortedVisible.filter(isCardActiveChat);
    const otherGroup = sortedVisible.filter(c => !isCardActiveChat(c));

    const buildPill = (c, isActiveChat) => {
        const isCurrent = activeCard && activeCard.id === c.id;
        const div = document.createElement('div');
        div.className = `companion-pill ${isCurrent ? 'active' : ''} ${isActiveChat ? 'has-active-chat' : ''}`.trim();

        const av = document.createElement('div');
        av.className = 'companion-avatar-tiny';
        populateAvatarEl(av, c);

        const timeLabel = isActiveChat ? formatRelativeChatTime(c.lastChatAt) : '';
        const meta = document.createElement('div');
        meta.className = 'companion-pill-meta';
        meta.innerHTML = `
            <div class="companion-pill-head">
                <div class="companion-pill-name">${escapeHtml(c.name)}</div>
                ${timeLabel ? `<span class="companion-pill-time">${escapeHtml(timeLabel)}</span>` : ''}
            </div>
            <div class="companion-pill-tag">${escapeHtml(c.tagline || 'Companion')}</div>
        `;

        const infoBtn = document.createElement('button');
        infoBtn.className = 'companion-pill-info';
        infoBtn.textContent = 'ℹ';
        infoBtn.title = `View ${c.name}'s profile`;
        infoBtn.onclick = (e) => {
            e.stopPropagation();
            openCompanionBioModal(c);
        };

        div.appendChild(av);
        div.appendChild(meta);
        div.appendChild(infoBtn);
        div.onclick = () => selectCompanion(c);
        return div;
    };

    if (activeGroup.length > 0) {
        const activeHdr = document.createElement('div');
        activeHdr.className = 'roster-section-header active-chats-hdr';
        activeHdr.innerHTML = `<span>💬 Active Chats</span><span class="roster-section-count">${activeGroup.length}</span>`;
        container.appendChild(activeHdr);
        activeGroup.forEach(c => container.appendChild(buildPill(c, true)));

        if (otherGroup.length > 0) {
            const otherHdr = document.createElement('div');
            otherHdr.className = 'roster-section-header';
            otherHdr.innerHTML = `<span>✨ Companions</span><span>${otherGroup.length}</span>`;
            container.appendChild(otherHdr);
        }
    }

    otherGroup.forEach(c => container.appendChild(buildPill(c, false)));
}

function filterLounge(filterKey) {
    currentFilter = filterKey;
    document.querySelectorAll('#loungeFilterChips .chip').forEach(ch => ch.classList.remove('active-chip'));
    const target = document.getElementById('filter-' + filterKey);
    if (target) target.classList.add('active-chip');
    renderLoungeCards();
}

async function createCustomFantasy() {
    const input = document.getElementById('customFantasyInput');
    const concept = input.value.trim();
    if (!concept) {
        showToast('Describe a fantasy concept first!', 'info');
        input.focus();
        return;
    }

    const btn = document.getElementById('btnCreateFantasy');
    const rpMode = document.getElementById('forgeRpMode')?.value || 'FantasyRpg';
    const generatePortrait = document.getElementById('forgeAutoPortrait')?.checked !== false;
    btn.disabled = true;
    btn.innerText = 'Forging... ✨';

    try {
        const resp = await fetch('/api/cards/generate-fantasy', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ concept, rpMode, generatePortrait })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (data.ok && data.card) {
            input.value = '';
            await loadCards();
            selectCompanion(data.card);
            document.querySelector('[data-tab="chat"]').click();
            const loreCnt = (data.lorebooks || []).length;
            const pNote = data.portraitUrl ? ' + portrait' : '';
            showToast(`Forged ${data.card.name} (${loreCnt} lorebook${loreCnt === 1 ? '' : 's'}${pNote}) in 64-bit HMB!`, 'success');
        } else {
            showToast(data.error || 'Failed to generate companion.', 'error');
        }
    } catch (e) {
        showToast('Network error: ' + e.message, 'error');
    } finally {
        btn.disabled = false;
        btn.innerText = 'Forge Fantasy ✨';
    }
}

async function handleCardFileUpload(files) {
    if (!files || files.length === 0) return;
    const file = files[0];
    const dropZone = document.getElementById('cardDropZone');
    if (dropZone) {
        dropZone.innerHTML = `<div style="font-size: 14.5px; color: #c084fc; font-weight: 700;">✨ Analyzing &amp; Ingesting "${escapeHtml(file.name)}"...</div>`;
    }

    const formData = new FormData();
    formData.append('file', file);

    try {
        const resp = await fetch('/api/cards/upload', { method: 'POST', body: formData });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (data.ok && data.card) {
            await loadCards();
            selectCompanion(data.card);
            document.querySelector('[data-tab="chat"]').click();
            showToast(`Imported "${data.card.name}" into 64-bit HMB!`, 'success');
        } else {
            showToast(data.error || 'Failed to parse card metadata.', 'error');
        }
    } catch (e) {
        showToast('Upload error: ' + e.message, 'error');
    } finally {
        if (dropZone) {
            dropZone.innerHTML = `
                <div style="font-size: 15px; font-weight: 700; margin-bottom: 3px; color: #c084fc;">📥 Drag &amp; Drop Character Card (.PNG or .JSON)</div>
                <div style="font-size: 12px; color: var(--text-muted);">Supports Tavern V1/V2/V3, Chub, SillyTavern &amp; Sanctuary specs. Click or drop to import directly into 64-bit HMB.</div>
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
        return getCompanionArchetype(c).key === currentFilter;
    });

    if (filteredCards.length === 0) {
        grid.innerHTML = `<div class="empty-state">No companions in this category yet. Generate one above or import a Tavern PNG/JSON card!</div>`;
        return;
    }

    filteredCards.forEach(c => {
        const arch = getCompanionArchetype(c);
        const cardDiv = document.createElement('div');
        cardDiv.className = 'card-hero interactive';
        cardDiv.onclick = (e) => {
            if (e.target.closest('button')) return;
            startChatWith(c.id);
        };

        const top = document.createElement('div');
        top.className = 'lounge-card-top';

        const avatar = document.createElement('div');
        avatar.className = 'card-avatar-lg';
        populateAvatarEl(avatar, c);

        const titles = document.createElement('div');
        titles.className = 'lounge-card-titles';
        titles.innerHTML = `
            <div class="lounge-card-name">${escapeHtml(c.name)}</div>
            <div class="lounge-card-tagline">${escapeHtml(c.tagline || 'Virtual Partner')}</div>
        `;
        top.appendChild(avatar);
        top.appendChild(titles);

        const badge = document.createElement('span');
        badge.className = 'archetype-pill';
        badge.style.cssText = `background:${arch.color}22; color:${arch.color}; border:1px solid ${arch.color}55;`;
        badge.textContent = arch.label;

        const descP = document.createElement('p');
        descP.className = 'lounge-card-desc';
        descP.textContent = c.description || 'Private sovereign companion stored locally in 64-bit HMB.';

        const actionsDiv = document.createElement('div');
        actionsDiv.style.cssText = 'display:flex; gap:8px; margin-top:auto;';

        const chatBtn = document.createElement('button');
        chatBtn.className = 'btn btn-primary';
        chatBtn.style.flex = '1';
        chatBtn.textContent = '💬 Chat Now';
        chatBtn.onclick = () => startChatWith(c.id);

        const bioBtn = document.createElement('button');
        bioBtn.className = 'btn btn-outline';
        bioBtn.textContent = 'ℹ️ Bio';
        bioBtn.onclick = () => openCompanionBioModal(c);

        actionsDiv.appendChild(chatBtn);
        actionsDiv.appendChild(bioBtn);

        cardDiv.appendChild(top);
        cardDiv.appendChild(badge);
        cardDiv.appendChild(descP);
        cardDiv.appendChild(actionsDiv);

        grid.appendChild(cardDiv);
    });
}

function openCompanionBioModal(card = activeCard) {
    if (!card) return;
    const arch = getCompanionArchetype(card);
    openSanctuaryModal({
        title: `${card.name}`,
        wide: true,
        bodyHtml: `
            <div style="display:flex; align-items:center; gap:14px; flex-wrap:wrap; margin-bottom:6px;">
                <div class="card-avatar-lg" id="bioModalAvatar"></div>
                <div style="display:flex; flex-direction:column; gap:6px; min-width:0; flex:1;">
                    <div style="display:flex; align-items:center; gap:8px; flex-wrap:wrap;">
                        <span class="archetype-pill" style="margin:0; background:${arch.color}22; color:${arch.color}; border:1px solid ${arch.color}55;">${escapeHtml(arch.label)}</span>
                        <span class="source-pill">🔊 ${escapeHtml(card.voiceModel || 'af_heart')}</span>
                    </div>
                    ${card.tagline ? `<div style="font-size:14px; font-weight:600; color:#f9a8d4;">${escapeHtml(card.tagline)}</div>` : ''}
                </div>
            </div>
            <div class="field-group">
                <label>Description</label>
                <div style="font-size:13px; color:var(--text-soft); line-height:1.55; background:rgba(0,0,0,0.3); padding:10px 12px; border-radius:10px;">${escapeHtml(card.description || '—')}</div>
            </div>
            ${card.personality ? `
            <div class="field-group">
                <label>Personality</label>
                <div style="font-size:13px; color:var(--text-soft); line-height:1.5; background:rgba(0,0,0,0.3); padding:10px 12px; border-radius:10px;">${escapeHtml(card.personality)}</div>
            </div>` : ''}
            ${card.scenario ? `
            <div class="field-group">
                <label>Scenario</label>
                <div style="font-size:13px; color:var(--text-soft); line-height:1.5; background:rgba(0,0,0,0.3); padding:10px 12px; border-radius:10px;">${escapeHtml(card.scenario)}</div>
            </div>` : ''}
            ${card.visualAnchor ? `
            <div class="field-group">
                <label>Visual Anchor (SD Prompt)</label>
                <div style="font-size:12px; font-family:monospace; color:#cbd5e1; background:rgba(0,0,0,0.35); padding:9px 12px; border-radius:10px;">${escapeHtml(card.visualAnchor)}</div>
            </div>` : ''}
        `,
        actions: [
            { label: '🧠 Edit in HMB Studio', className: 'btn btn-outline', onClick: () => { window.location.href = '/database.html'; } },
            { label: '💬 Chat', className: 'btn btn-primary', onClick: () => { closeSanctuaryModal(); startChatWith(card.id); } },
            { label: 'Close', className: 'btn btn-outline', onClick: closeSanctuaryModal }
        ]
    });
    populateAvatarEl(document.getElementById('bioModalAvatar'), card);
}

function getActiveConversationId() {
    if (activeConversationId) return activeConversationId;
    return activeCard ? `session_${activeCard.id}` : 'session_default_card';
}

function selectCompanion(c) {
    activeCard = c;
    activeConversationId = `session_${c.id}`;
    closeMobileSidebar();
    renderCompanionPills();
    updateActiveCompanionHeader();
    loadChatThreadsAndStyle();
    loadChatHistory();
    if (activeTab === 'partner') loadPartnerWorkspace();
    if (activeTab === 'moments') loadMoments();
}

function startChatWith(cardId) {
    const found = cards.find(x => x.id === cardId);
    if (found) {
        selectCompanion(found);
        document.querySelector('[data-tab="chat"]')?.click();
    }
}

function updateCompanionAtmosphere(card) {
    if (!card) return;
    const arch = getCompanionArchetype(card);
    const layout = document.querySelector('.app-layout');
    if (!layout) return;

    const gradients = {
        twins: 'radial-gradient(circle at 80% 18%, rgba(245, 158, 11, 0.16), transparent 45%), radial-gradient(circle at 20% 82%, rgba(225, 29, 72, 0.14), transparent 45%)',
        futa: 'radial-gradient(circle at 80% 18%, rgba(168, 85, 247, 0.18), transparent 45%), radial-gradient(circle at 20% 82%, rgba(236, 72, 153, 0.14), transparent 45%)',
        kemono: 'radial-gradient(circle at 80% 18%, rgba(245, 158, 11, 0.16), transparent 45%), radial-gradient(circle at 20% 82%, rgba(234, 88, 12, 0.13), transparent 45%)',
        demon: 'radial-gradient(circle at 80% 18%, rgba(239, 68, 68, 0.18), transparent 45%), radial-gradient(circle at 20% 82%, rgba(147, 51, 234, 0.15), transparent 45%)',
        dragon: 'radial-gradient(circle at 80% 18%, rgba(249, 115, 22, 0.18), transparent 45%), radial-gradient(circle at 20% 82%, rgba(220, 38, 38, 0.15), transparent 45%)',
        mythic: 'radial-gradient(circle at 80% 18%, rgba(20, 184, 166, 0.16), transparent 45%), radial-gradient(circle at 20% 82%, rgba(99, 102, 241, 0.15), transparent 45%)',
        scifi: 'radial-gradient(circle at 80% 18%, rgba(6, 182, 212, 0.18), transparent 45%), radial-gradient(circle at 20% 82%, rgba(139, 92, 246, 0.15), transparent 45%)',
        human: 'radial-gradient(circle at 80% 18%, rgba(139, 92, 246, 0.15), transparent 45%), radial-gradient(circle at 20% 82%, rgba(236, 72, 153, 0.13), transparent 45%)'
    };

    layout.style.background = gradients[arch.key] || gradients.human;
}

function updateActiveCompanionHeader() {
    if (!activeCard) return;
    const arch = getCompanionArchetype(activeCard);
    populateAvatarEl(document.getElementById('headerAvatar'), activeCard);
    document.getElementById('headerName').textContent = activeCard.name;
    document.getElementById('headerStatus').innerHTML = `<span style="color:${arch.color}; font-weight:700;">${escapeHtml(arch.label)}</span> · 💖 Sovereign Local Bond`;
    updateCompanionAtmosphere(activeCard);
}

// ── Chat History, SSE Streaming, Swipes, Threads, Forks & Director OOC ─────
async function loadChatThreadsAndStyle() {
    if (!activeCard) return;
    try {
        const [tResp, rpResp] = await Promise.all([
            fetch(`/api/chat/threads/${encodeURIComponent(activeCard.id)}`),
            fetch(`/api/partner/rp-state/${encodeURIComponent(activeCard.id)}`)
        ]);
        if (tResp.ok) {
            const tData = await tResp.json();
            cachedCardThreads = tData.threads || [];
            renderChatThreadSelect();
        }
        if (rpResp.ok) {
            const rpData = await rpResp.json();
            const styleSel = document.getElementById('chatWritingStyle');
            if (styleSel && rpData.config?.writingStyle) {
                styleSel.value = rpData.config.writingStyle;
            }
        }
    } catch {}
}

function renderChatThreadSelect() {
    const sel = document.getElementById('chatThreadSelect');
    const delBtn = document.getElementById('btnDeleteThread');
    if (!sel) return;
    const currentId = getActiveConversationId();
    sel.innerHTML = '';
    const list = cachedCardThreads.length > 0
        ? cachedCardThreads
        : [{ id: `session_${activeCard?.id || 'default_card'}`, title: 'Main Story', isMain: true, messageCount: 0 }];

    for (const t of list) {
        const opt = document.createElement('option');
        opt.value = t.id;
        const icon = t.isMain ? '📖' : '🌿';
        const cnt = t.messageCount ? ` (${t.messageCount})` : '';
        opt.textContent = `${icon} ${t.title}${cnt}`;
        sel.appendChild(opt);
    }
    if (list.some(t => t.id === currentId)) {
        sel.value = currentId;
    } else if (list.length > 0) {
        activeConversationId = list[0].id;
        sel.value = list[0].id;
    }
    const activeThread = list.find(t => t.id === sel.value);
    if (delBtn) delBtn.style.display = activeThread && !activeThread.isMain ? 'inline-flex' : 'none';
}

function switchChatThread(convId) {
    if (!convId) return;
    activeConversationId = convId;
    renderChatThreadSelect();
    loadChatHistory();
}

function createNewChatThread() {
    if (!activeCard) return;
    openPromptModal({
        title: `New Story Thread with ${activeCard.name}`,
        label: 'Thread Title (optional)',
        value: '',
        placeholder: 'e.g. Moonspire Heist, Tavern Encounter, Alternate Ending',
        confirmLabel: '✨ Start Thread',
        onConfirm: async (title) => {
            try {
                const resp = await fetch('/api/chat/threads', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ cardId: activeCard.id, title: (title || '').trim() || null })
                });
                if (resp.status === 423) { showVaultLockOverlay(); return; }
                const data = await resp.json();
                if (resp.ok && data.ok) {
                    cachedCardThreads = data.threads || [];
                    activeConversationId = data.conversationId;
                    renderChatThreadSelect();
                    await loadChatHistory();
                    showToast('Started a fresh story thread!', 'success');
                }
            } catch (e) {
                showToast('Thread error: ' + e.message, 'error');
            }
        }
    });
}

function deleteActiveBranchThread() {
    const convId = getActiveConversationId();
    if (!activeCard || convId.startsWith('session_')) return;
    openConfirmModal(
        'Delete Story Branch',
        'Permanently delete this alternate timeline branch? Your Main Story and HMB memories stay intact.',
        '🗑 Delete Branch',
        async () => {
            try {
                const resp = await fetch(`/api/chat/threads/${encodeURIComponent(convId)}`, { method: 'DELETE' });
                if (resp.status === 423) { showVaultLockOverlay(); return; }
                activeConversationId = `session_${activeCard.id}`;
                await loadChatThreadsAndStyle();
                await loadChatHistory();
                showToast('Story branch deleted.', 'info');
            } catch (e) {
                showToast('Delete branch error: ' + e.message, 'error');
            }
        },
        true
    );
}

async function forkFromMessage(messageId) {
    if (!activeCard || !messageId) return;
    try {
        const resp = await fetch('/api/chat/fork', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                conversationId: getActiveConversationId(),
                cardId: activeCard.id,
                messageId
            })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (resp.ok && data.ok) {
            cachedCardThreads = data.threads || [];
            activeConversationId = data.conversationId;
            renderChatThreadSelect();
            await loadChatHistory();
            showToast(data.message || 'Branched timeline!', 'success');
        } else {
            showToast(data.error || 'Could not fork timeline.', 'error');
        }
    } catch (e) {
        showToast('Fork error: ' + e.message, 'error');
    }
}

async function selectMessageSwipe(messageId, targetIndex) {
    try {
        const resp = await fetch('/api/chat/swipe', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ messageId, index: targetIndex })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        if (resp.ok) {
            await loadChatHistory();
        }
    } catch (e) {
        showToast('Swipe error: ' + e.message, 'error');
    }
}

async function changeWritingStyle(style) {
    if (!activeCard) return;
    try {
        const resp = await fetch('/api/partner/rp-config', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: activeCard.id, mode: '', writingStyle: style })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        if (resp.ok) showToast(`Writing style set to ${style}`, 'success', 2000);
    } catch {}
}

function toggleDirectorWhisper() {
    const bar = document.getElementById('directorWhisperBar');
    const btn = document.getElementById('btnDirectorToggle');
    if (!bar) return;
    const visible = bar.style.display !== 'none';
    bar.style.display = visible ? 'none' : 'flex';
    if (btn) btn.classList.toggle('active', !visible);
    if (!visible) document.getElementById('directorWhisperInput')?.focus();
}

function clearDirectorWhisper() {
    const inp = document.getElementById('directorWhisperInput');
    if (inp) inp.value = '';
}

async function continueLastReply() {
    if (!activeCard || isChatStreaming) return;
    const btn = document.getElementById('btnContinueReply');
    if (btn) { btn.disabled = true; btn.textContent = '⏳ Writing…'; }
    isChatStreaming = true;
    try {
        const directorNote = document.getElementById('directorWhisperInput')?.value.trim() || null;
        const writingStyle = document.getElementById('chatWritingStyle')?.value || null;
        const resp = await fetch('/api/chat/continue', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                conversationId: getActiveConversationId(),
                cardId: activeCard.id,
                directorNote,
                writingStyle
            })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (resp.ok && data.ok) {
            if (directorNote) clearDirectorWhisper();
            await loadChatHistory();
            showToast('Continued narration seamlessly!', 'success', 2000);
        } else {
            showToast(data.error || 'Could not continue narration.', 'error');
        }
    } catch (e) {
        showToast('Continue error: ' + e.message, 'error');
    } finally {
        isChatStreaming = false;
        if (btn) { btn.disabled = false; btn.textContent = '▶ Continue'; }
    }
}

function renderChatList(list) {
    const history = document.getElementById('messageHistory');
    if (!history) return;
    history.innerHTML = '';
    if (!list || list.length === 0) {
        renderAssistantMessage(activeCard?.firstMsg || `Hey! I'm right here with you. What's on your mind? ❤️`, null, null, false, null, 0);
    } else {
        list.forEach((msg, idx) => {
            const isLast = idx === list.length - 1;
            if (msg.role === 'user') {
                renderUserMessage(msg.content, msg.id);
            } else {
                renderAssistantMessage(msg.content, msg.imageUrl, msg.id, isLast, msg.swipes || null, msg.activeSwipeIndex || 0);
            }
        });
    }
    history.scrollTop = history.scrollHeight;
}

async function loadChatHistory() {
    if (!activeCard) return;
    const history = document.getElementById('messageHistory');
    history.innerHTML = '<div style="color:var(--text-muted); font-size:12px; text-align:center; padding:12px;">Loading private conversation from 64-bit HMB...</div>';

    try {
        const convId = getActiveConversationId();
        const resp = await fetch(`/api/chat/history/${encodeURIComponent(convId)}`);
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const list = await resp.json();
        lastChatSyncSig = JSON.stringify((list || []).map(m => [m.id, m.role, m.content, m.imageUrl, m.activeSwipeIndex, (m.swipes || []).length]));
        renderChatList(list);
        if (Array.isArray(list) && activeCard) {
            const userMsgs = list.filter(m => String(m.role || '').toLowerCase() === 'user');
            if (userMsgs.length > 0) {
                const latestMsg = list[list.length - 1];
                const ts = latestMsg?.createdAt || userMsgs[userMsgs.length - 1]?.createdAt || new Date().toISOString();
                markCompanionActiveChat(activeCard.id, ts, userMsgs.length);
            }
        }
    } catch {
        history.innerHTML = '<div style="color:var(--text-muted); font-size:13px; text-align:center; padding:20px;">Standby. Ready to chat privately on your hardware.</div>';
    }
}

function formatNarrativeText(text) {
    if (!text) return '';
    let clean = text.replace(/\r\n/g, '\n').replace(/\\n/g, '\n').replace(/<pause>/g, '');
    let safe = clean
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;');

    safe = safe.replace(/"([^"]+)"/g, '<span class="quote-text">"$1"</span>');
    safe = safe.replace(/“([^”]+)”/g, '<span class="quote-text">“$1”</span>');
    safe = safe.replace(/\*\*([^*]+)\*\*:/g, '<div class="speaker-tag">👯‍♀️ $1</div>');
    safe = safe.replace(/\*([^*]+)\*/g, '<span class="action-text">*$1*</span>');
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

        const forkBtn = document.createElement('button');
        forkBtn.className = 'msg-mini-btn';
        forkBtn.textContent = '🌿';
        forkBtn.title = 'Fork alternate timeline from here';
        forkBtn.onclick = () => forkFromMessage(messageId);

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

        actions.appendChild(forkBtn);
        actions.appendChild(editBtn);
        actions.appendChild(delBtn);
        header.appendChild(actions);
    }

    const body = document.createElement('div');
    body.className = 'msg-text';
    body.innerHTML = escapeHtml(text).replace(/\n/g, '<br>');

    div.appendChild(header);
    div.appendChild(body);
    history.appendChild(div);
    history.scrollTop = history.scrollHeight;
    return div;
}

function renderAssistantMessage(text, imageUrl, messageId = null, allowRegen = false, swipes = null, activeSwipeIndex = 0, renderJobId = null) {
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

    if (messageId && Array.isArray(swipes) && swipes.length > 1) {
        const nav = document.createElement('span');
        nav.className = 'swipe-nav';
        const prevBtn = document.createElement('button');
        prevBtn.textContent = '‹';
        prevBtn.title = 'Previous take';
        prevBtn.disabled = activeSwipeIndex <= 0;
        prevBtn.onclick = () => selectMessageSwipe(messageId, activeSwipeIndex - 1);

        const counter = document.createElement('span');
        counter.textContent = `${activeSwipeIndex + 1}/${swipes.length}`;

        const nextBtn = document.createElement('button');
        nextBtn.textContent = '›';
        nextBtn.title = 'Next take';
        nextBtn.disabled = activeSwipeIndex >= swipes.length - 1;
        nextBtn.onclick = () => selectMessageSwipe(messageId, activeSwipeIndex + 1);

        nav.appendChild(prevBtn);
        nav.appendChild(counter);
        nav.appendChild(nextBtn);
        actions.appendChild(nav);
    }

    const voiceBtn = document.createElement('button');
    voiceBtn.className = 'msg-voice-btn';
    voiceBtn.textContent = '▶ Voice';
    voiceBtn.title = 'Play 100% offline neural voice';
    voiceBtn.onclick = () => playVoiceText(text, voiceBtn);
    actions.appendChild(voiceBtn);

    if (allowRegen) {
        const regenBtn = document.createElement('button');
        regenBtn.className = 'msg-mini-btn';
        regenBtn.textContent = '↻ New Take';
        regenBtn.title = 'Generate alternate swipe take (preserves previous takes)';
        regenBtn.onclick = () => regenerateLastReply();
        actions.appendChild(regenBtn);
    }

    if (messageId) {
        const forkBtn = document.createElement('button');
        forkBtn.className = 'msg-mini-btn';
        forkBtn.textContent = '🌿';
        forkBtn.title = 'Fork alternate timeline from here';
        forkBtn.onclick = () => forkFromMessage(messageId);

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

        actions.appendChild(forkBtn);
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
        selfieDiv.onclick = () => openLightbox(imageUrl);
        const img = document.createElement('img');
        img.src = imageUrl;
        img.alt = 'Companion moment';
        img.onerror = () => selfieDiv.remove();
        selfieDiv.appendChild(img);
        div.appendChild(selfieDiv);
    } else if (renderJobId) {
        const pendingDiv = document.createElement('div');
        pendingDiv.className = 'msg-selfie-pending';
        pendingDiv.innerHTML = '<span>🎨</span><span>Rendering consistent scene asynchronously on haven-diff-server…</span>';
        div.appendChild(pendingDiv);
        pollAsyncSceneRender(renderJobId, div, pendingDiv);
    }

    history.appendChild(div);
    history.scrollTop = history.scrollHeight;
    return div;
}

async function pollAsyncSceneRender(jobId, bubbleDiv, pendingDiv) {
    for (let attempt = 0; attempt < 90; attempt++) {
        await new Promise(r => setTimeout(r, 850));
        if (!document.body.contains(pendingDiv)) return;
        try {
            const resp = await fetch(`/api/chat/render/${encodeURIComponent(jobId)}`);
            if (!resp.ok) continue;
            const job = await resp.json();
            if (job.status === 'completed' && job.imageUrl) {
                const selfieDiv = document.createElement('div');
                selfieDiv.className = 'msg-selfie';
                selfieDiv.onclick = () => openLightbox(job.imageUrl);
                const img = document.createElement('img');
                img.src = job.imageUrl;
                img.alt = 'Rendered scene';
                selfieDiv.appendChild(img);
                pendingDiv.replaceWith(selfieDiv);
                const hist = document.getElementById('messageHistory');
                if (hist) hist.scrollTop = hist.scrollHeight;
                return;
            }
            if (job.status === 'failed') {
                pendingDiv.textContent = '⚠️ Scene render unavailable right now.';
                setTimeout(() => pendingDiv.remove(), 3500);
                return;
            }
        } catch {}
    }
    if (document.body.contains(pendingDiv)) pendingDiv.remove();
}

async function sendMessage() {
    const input = document.getElementById('chatInput');
    const sendBtn = document.getElementById('sendBtn');
    const text = input.value.trim();
    if (!text || !activeCard) return;

    const userBubble = renderUserMessage(text);
    markCompanionActiveChat(activeCard.id);
    input.value = '';
    input.style.height = 'auto';
    if (sendBtn) sendBtn.disabled = true;
    isChatStreaming = true;

    const history = document.getElementById('messageHistory');
    const streamDiv = document.createElement('div');
    streamDiv.className = 'msg-bubble assistant';
    streamDiv.innerHTML = `
        <div class="msg-header"><span class="msg-author">${escapeHtml(activeCard.name)}</span><span style="font-size:11px; color:var(--text-muted);">streaming locally…</span></div>
        <div class="msg-text"><em style="color:#f472b6;">thinking privately on your hardware…</em></div>
    `;
    history.appendChild(streamDiv);
    history.scrollTop = history.scrollHeight;

    const bodyEl = streamDiv.querySelector('.msg-text');
    let streamedText = '';

    const directorNote = document.getElementById('directorWhisperInput')?.value.trim() || null;
    const writingStyle = document.getElementById('chatWritingStyle')?.value || null;
    const convId = getActiveConversationId();
    if (directorNote) clearDirectorWhisper();

    try {
        const resp = await fetch('/api/chat/stream', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                conversationId: convId,
                cardId: activeCard.id,
                message: text,
                directorNote,
                writingStyle
            })
        });

        if (resp.status === 423) { streamDiv.remove(); showVaultLockOverlay(); return; }
        if (!resp.ok || !resp.body) throw new Error(`HTTP ${resp.status}`);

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
        renderAssistantMessage(replyText, finalEvent?.selfieUrl || null, finalEvent?.messageId || null, true, finalEvent?.swipes || null, finalEvent?.activeSwipeIndex || 0, finalEvent?.renderJobId || null);
        if (finalEvent?.currentOutfit) syncLiveOutfitUi(finalEvent.currentOutfit);
    } catch {
        try {
            const resp = await fetch('/api/chat/send', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    conversationId: convId,
                    cardId: activeCard.id,
                    message: text,
                    directorNote,
                    writingStyle
                })
            });
            if (resp.status === 423) { streamDiv.remove(); showVaultLockOverlay(); return; }
            const data = await resp.json();
            streamDiv.remove();
            renderAssistantMessage(data.reply, data.selfieUrl, data.messageId, true, data.swipes || null, data.activeSwipeIndex || 0, data.renderJobId || null);
            if (data.currentOutfit) syncLiveOutfitUi(data.currentOutfit);
        } catch (err2) {
            streamDiv.remove();
            showToast('Chat error: ' + err2.message, 'error');
        }
    } finally {
        isChatStreaming = false;
        if (sendBtn) sendBtn.disabled = false;
        try {
            const syncResp = await fetch(`/api/chat/history/${encodeURIComponent(convId)}`);
            if (syncResp.ok) {
                const synced = await syncResp.json();
                lastChatSyncSig = JSON.stringify((synced || []).map(m => [m.id, m.role, m.content, m.imageUrl, m.activeSwipeIndex, (m.swipes || []).length]));
            }
            loadChatThreadsAndStyle();
        } catch {}
    }
}

function confirmResetChat() {
    if (!activeCard) return;
    openConfirmModal(
        'Reset Private Chat',
        `Clear all chat messages with ${activeCard.name}? Her 64-bit HMB cognitive memories and character card will remain intact.`,
        '🧹 Clear Chat',
        async () => {
            try {
                const resp = await fetch(`/api/chat/reset/${encodeURIComponent(activeCard.id)}`, { method: 'POST' });
                if (resp.status === 423) { showVaultLockOverlay(); return; }
                clearCompanionActiveChat(activeCard.id);
                await loadChatHistory();
                showToast(`Started a fresh chat with ${activeCard.name}.`, 'success');
            } catch (e) {
                showToast('Reset error: ' + e.message, 'error');
            }
        },
        true
    );
}

async function regenerateLastReply() {
    if (!activeCard) return;
    showToast('Generating new alternate take…', 'info', 2000);
    try {
        const directorNote = document.getElementById('directorWhisperInput')?.value.trim() || null;
        const writingStyle = document.getElementById('chatWritingStyle')?.value || null;
        const resp = await fetch('/api/chat/regenerate', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                conversationId: getActiveConversationId(),
                cardId: activeCard.id,
                directorNote,
                writingStyle
            })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (data.ok) {
            if (directorNote) clearDirectorWhisper();
            await loadChatHistory();
            if (Array.isArray(data.swipes) && data.swipes.length > 1) {
                showToast(`Take ${data.activeSwipeIndex + 1} / ${data.swipes.length} ready — swipe ‹ › anytime!`, 'success', 2400);
            }
        } else {
            showToast(data.error || 'Could not regenerate response.', 'error');
        }
    } catch (e) {
        showToast('Regenerate error: ' + e.message, 'error');
    }
}

function deleteChatMessage(messageId) {
    openConfirmModal(
        'Delete Message',
        'Remove this message permanently from your local 64-bit HMB conversation history?',
        '🗑 Delete',
        async () => {
            try {
                const resp = await fetch(`/api/chat/message/${messageId}`, { method: 'DELETE' });
                if (resp.status === 423) { showVaultLockOverlay(); return; }
                await loadChatHistory();
                showToast('Message deleted.', 'success');
            } catch (e) {
                showToast('Delete error: ' + e.message, 'error');
            }
        },
        true
    );
}

function editChatMessage(messageId, currentContent) {
    openPromptModal({
        title: 'Edit Message',
        label: 'Message Content',
        value: currentContent,
        multiline: true,
        confirmLabel: '💾 Save Edit',
        onConfirm: async (updated) => {
            if (!updated || !updated.trim()) return;
            try {
                const resp = await fetch(`/api/chat/message/${messageId}`, {
                    method: 'PUT',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ content: updated.trim() })
                });
                if (resp.status === 423) { showVaultLockOverlay(); return; }
                await loadChatHistory();
                showToast('Message updated.', 'success');
            } catch (e) {
                showToast('Edit error: ' + e.message, 'error');
            }
        }
    });
}

function sendActionChip(chipText) {
    const input = document.getElementById('chatInput');
    if (input) input.value = chipText;
    sendMessage();
}

// ── Offline Voice & Instant Selfie ─────────────────────────────────────────
let activeVoiceSeq = 0;
let activeVoiceAbort = null;
let activeVoiceBtnEl = null;
let activeVoiceBtnOrigLabel = null;

function stopVoicePlayback() {
    activeVoiceSeq++;
    if (activeVoiceAbort) {
        try { activeVoiceAbort.abort(); } catch {}
        activeVoiceAbort = null;
    }
    if (activeAudioEl) {
        try {
            activeAudioEl.onended = null;
            activeAudioEl.onerror = null;
            activeAudioEl.pause();
            activeAudioEl.src = '';
        } catch {}
        activeAudioEl = null;
    }
    if ('speechSynthesis' in window) {
        try { window.speechSynthesis.cancel(); } catch {}
    }
    if (activeVoiceBtnEl) {
        activeVoiceBtnEl.disabled = false;
        activeVoiceBtnEl.textContent = activeVoiceBtnOrigLabel || '▶ Voice';
        activeVoiceBtnEl = null;
        activeVoiceBtnOrigLabel = null;
    }
}

function splitSpeechChunks(text, maxChars = 240) {
    const normalized = String(text || '').replace(/\s+/g, ' ').trim();
    if (!normalized) return [];
    if (normalized.length <= maxChars) return [normalized];

    // Split on sentence boundaries while keeping punctuation attached
    const sentences = normalized.match(/[^.!?]+(?:[.!?]+["”’)]*|\s*$)/g) || [normalized];
    const chunks = [];
    let cur = '';

    const pushHardSplit = (seg) => {
        let rest = seg.trim();
        while (rest.length > maxChars) {
            let cut = rest.lastIndexOf(', ', maxChars);
            if (cut < Math.floor(maxChars * 0.45)) cut = rest.lastIndexOf('; ', maxChars);
            if (cut < Math.floor(maxChars * 0.45)) cut = rest.lastIndexOf(' ', maxChars);
            if (cut < 40) cut = maxChars;
            else cut += 1;
            chunks.push(rest.slice(0, cut).trim());
            rest = rest.slice(cut).trim();
        }
        if (rest) cur = rest;
    };

    for (const rawS of sentences) {
        const s = rawS.trim();
        if (!s) continue;
        if (!cur) {
            if (s.length <= maxChars) cur = s;
            else pushHardSplit(s);
        } else if ((cur.length + 1 + s.length) <= maxChars) {
            cur += ' ' + s;
        } else {
            chunks.push(cur);
            cur = '';
            if (s.length <= maxChars) cur = s;
            else pushHardSplit(s);
        }
    }
    if (cur) chunks.push(cur);
    return chunks.filter(Boolean);
}

async function playVoiceText(rawText, btnEl = null, voiceOverride = null) {
    // Clicking the currently active Voice button acts as a clean Stop toggle
    if (btnEl && activeVoiceBtnEl === btnEl) {
        stopVoicePlayback();
        return;
    }

    const clean = String(rawText || '')
        .replace(/\[(?:SELFIE|REMEMBER|SCENE|OUTFIT):[^\]]*\]/gi, ' ')
        .replace(/\*.*?\*/g, ' ')
        .replace(/\(.*?\)/g, ' ')
        .replace(/<pause>/gi, ' ')
        .replace(/\s+/g, ' ')
        .trim();
    if (!clean) return;

    stopVoicePlayback();

    const mySeq = activeVoiceSeq;
    const controller = new AbortController();
    activeVoiceAbort = controller;

    const origLabel = btnEl ? btnEl.textContent : '▶ Voice';
    if (btnEl) {
        activeVoiceBtnEl = btnEl;
        activeVoiceBtnOrigLabel = origLabel;
        btnEl.disabled = true;
        btnEl.textContent = '⏳ Voice…';
    }

    const voiceId = voiceOverride || activeCard?.voiceModel || null;
    const cardId = activeCard?.id || null;
    const chunks = splitSpeechChunks(clean, 240);

    const requestChunk = async (chunkText) => {
        const resp = await fetch('/api/voice/tts', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            signal: controller.signal,
            body: JSON.stringify({ text: chunkText, voice: voiceId, cardId })
        });
        if (!resp.ok) throw new Error(`HTTP ${resp.status}`);
        const data = await resp.json();
        if (!data.ok || !data.audioUrl) throw new Error(data.error || 'No audio returned');
        return data;
    };

    const playAudioUrl = (url) => new Promise((resolve, reject) => {
        if (mySeq !== activeVoiceSeq) { resolve(false); return; }
        const audio = new Audio(url);
        activeAudioEl = audio;
        audio.onended = () => {
            if (activeAudioEl === audio) activeAudioEl = null;
            resolve(true);
        };
        audio.onerror = () => {
            if (activeAudioEl === audio) activeAudioEl = null;
            reject(new Error('Audio element playback failed'));
        };
        const p = audio.play();
        if (p && typeof p.catch === 'function') {
            p.catch(err => {
                if (activeAudioEl === audio) activeAudioEl = null;
                reject(err);
            });
        }
    });

    let notifiedEngine = false;
    let playedAnyNeural = false;

    try {
        let nextPromise = requestChunk(chunks[0]);

        for (let i = 0; i < chunks.length; i++) {
            if (mySeq !== activeVoiceSeq) return;
            const data = await nextPromise;
            if (mySeq !== activeVoiceSeq) return;

            // Prefetch the next sentence chunk immediately while this chunk plays!
            nextPromise = (i + 1 < chunks.length) ? requestChunk(chunks[i + 1]) : null;

            if (!notifiedEngine) {
                notifiedEngine = true;
                if (data.engine && typeof syncVoiceEngineCardUi === 'function') {
                    if (data.isNeural) {
                        playedAnyNeural = true;
                        loadSovereignVoices();
                    } else if (typeof showToast === 'function') {
                        showToast(`Playing via ${data.engine} fallback — click Start haven-voice for 24 kHz neural speech.`, 'info', 4000);
                    }
                }
                if (btnEl && mySeq === activeVoiceSeq) {
                    btnEl.disabled = false;
                    btnEl.textContent = '⏹ Stop';
                }
            }

            await playAudioUrl(data.audioUrl);
        }

        if (mySeq === activeVoiceSeq) stopVoicePlayback();
        return;
    } catch (err) {
        if (mySeq !== activeVoiceSeq || err?.name === 'AbortError') return;
        console.warn('[sanctuary-voice] Neural TTS playback error:', err);
        if (mySeq === activeVoiceSeq) stopVoicePlayback();
        // Do NOT drop into robotic browser speechSynthesis mid-reply if neural chunks already started playing
        if (playedAnyNeural) return;
    }

    if (mySeq === activeVoiceSeq && 'speechSynthesis' in window) {
        window.speechSynthesis.cancel();
        const utterance = new SpeechSynthesisUtterance(clean);
        utterance.rate = 1.0;
        utterance.pitch = 1.05;
        window.speechSynthesis.speak(utterance);
    }
}

function syncLiveOutfitUi(newOutfit) {
    if (!newOutfit) return;
    const badge = document.getElementById('activeOutfitBadge');
    const input = document.getElementById('wardrobeInput');
    if (badge) badge.textContent = `Active: ${newOutfit}`;
    if (input) input.value = newOutfit;
    if (typeof showToast === 'function') showToast(`👗 Visual attire synced: ${newOutfit}`, 'info', 3400);
}

async function triggerInstantSelfie() {
    if (!activeCard) return;
    showToast(`Rendering local portrait for ${activeCard.name} via haven-diff-server…`, 'info', 4500);
    try {
        const resp = await fetch('/api/partner/request-selfie', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                cardId: activeCard.id,
                outfit: '',
                setting: ''
            })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (resp.ok && data.ok && data.url) {
            switchTab('chat');
            await loadChatHistory();
            lastGallerySyncSig = '';
            showToast('Selfie saved to Chat & Private Moments!', 'success');
        } else {
            showToast(data.error || `Portrait generation failed (HTTP ${resp.status})`, 'error', 5000);
        }
    } catch (e) {
        showToast('Selfie request error: ' + e.message, 'error');
    }
}

// ── Moments & Secret Diary ─────────────────────────────────────────────────
async function loadMoments() {
    if (!activeCard) return;
    const photosContainer = document.getElementById('momentsPhotosView');
    const diaryContainer = document.getElementById('momentsDiaryView');

    try {
        const galResp = await fetch(`/api/partner/gallery/${encodeURIComponent(activeCard.id)}`);
        const gallery = await galResp.json();
        photosContainer.innerHTML = '';

        if (!gallery || gallery.length === 0) {
            photosContainer.innerHTML = '<div class="empty-state">📸 No photos generated for this companion yet. Tap <b>📷 Selfie</b> in the top bar or ask for one in chat!</div>';
        } else {
            gallery.forEach(item => {
                const div = document.createElement('div');
                div.className = 'photo-item';
                div.onclick = () => openLightbox(item.imageUrl);
                div.innerHTML = `
                    <img src="${escapeAttr(item.imageUrl)}" alt="${escapeAttr(item.caption || 'Moment')}" />
                    <p>${escapeHtml(item.caption || 'Captured moment')}</p>
                `;
                photosContainer.appendChild(div);
            });
        }

        const diaryResp = await fetch(`/api/partner/diary/${encodeURIComponent(activeCard.id)}`);
        const diary = await diaryResp.json();
        diaryContainer.innerHTML = '';

        if (!diary || diary.length === 0) {
            diaryContainer.innerHTML = '<div class="empty-state">📖 No secret diary entries logged yet. Keep chatting and her private thoughts will appear here.</div>';
        } else {
            diary.forEach(entry => {
                const div = document.createElement('div');
                div.className = 'panel-card';
                div.innerHTML = `
                    <h4 style="color:#f472b6; font-size:14px; margin-bottom:6px;">📖 ${escapeHtml(activeCard.name)}'s Diary</h4>
                    <p style="font-size:13.5px; color:#e2e8f0; line-height:1.6;">${escapeHtml(entry.content || entry)}</p>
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

// ── Partner, Wardrobe, Voice, Profile & 64-Bit HMB Memory ──────────────────
async function loadPartnerWorkspace() {
    if (!activeCard) return;

    populateAvatarEl(document.getElementById('partnerAvatarLg'), activeCard);
    const nameEl = document.getElementById('partnerStatusName');
    if (nameEl) nameEl.textContent = activeCard.name;

    const voiceSel = document.getElementById('partnerVoiceSelect');
    if (voiceSel && activeCard.voiceModel) {
        voiceSel.value = activeCard.voiceModel;
    }

    await Promise.all([
        loadPartnerStatus(),
        loadRoleplayState(),
        loadSovereignVoices(),
        loadPartnerVisualIdentity(),
        loadPartnerWardrobe(),
        loadCompanionMemories(),
        loadUserProfile()
    ]);
}

let cachedSanctuaryLoras = [];

function onPartnerLoraSelected() {
    const sel = document.getElementById('partnerLoraSelect');
    const trigIn = document.getElementById('partnerLoraTriggersInput');
    const wt = document.getElementById('partnerLoraWeight');
    const wtVal = document.getElementById('partnerLoraWeightVal');
    if (!sel) return;
    const chosen = cachedSanctuaryLoras.find(l => (l.fileName || l.name) === sel.value);
    if (!chosen) return;
    if (trigIn && chosen.suggestedTriggerWords) {
        trigIn.value = chosen.suggestedTriggerWords;
    }
    if (wt && typeof chosen.defaultWeight === 'number' && chosen.defaultWeight > 0) {
        wt.value = String(chosen.defaultWeight);
        if (wtVal) wtVal.textContent = Number(chosen.defaultWeight).toFixed(2);
    }
    if (chosen.compatible === false) {
        showToast(`Warning: ${chosen.fileName} is ${chosen.baseModel || 'incompatible'} and does not match the active checkpoint!`, 'error');
    }
}

async function loadPartnerVisualIdentity() {
    if (!activeCard) return;
    const sel = document.getElementById('partnerLoraSelect');
    const secSel = document.getElementById('partnerSecondaryLoraSelect');
    const wt = document.getElementById('partnerLoraWeight');
    const wtVal = document.getElementById('partnerLoraWeightVal');
    const secWt = document.getElementById('partnerSecondaryLoraWeight');
    const secWtVal = document.getElementById('partnerSecondaryLoraWeightVal');
    const trigIn = document.getElementById('partnerLoraTriggersInput');
    const autoChk = document.getElementById('partnerAutoMatchLorasChk');
    const anchorIn = document.getElementById('partnerVisualAnchorInput');
    const badge = document.getElementById('partnerLoraLockBadge');

    if (anchorIn) anchorIn.value = activeCard.visualAnchor || '';
    if (trigIn) trigIn.value = activeCard.loraTriggers || '';
    if (autoChk) autoChk.checked = activeCard.autoMatchLoras !== false;

    const w = typeof activeCard.loraWeight === 'number' && activeCard.loraWeight > 0 ? activeCard.loraWeight : 0.85;
    if (wt) wt.value = String(w);
    if (wtVal) wtVal.textContent = Number(w).toFixed(2);

    const sw = typeof activeCard.secondaryLoraWeight === 'number' && activeCard.secondaryLoraWeight > 0 ? activeCard.secondaryLoraWeight : 0.6;
    if (secWt) secWt.value = String(sw);
    if (secWtVal) secWtVal.textContent = Number(sw).toFixed(2);

    if (badge) {
        const parts = [];
        if (activeCard.loraModel) parts.push(`${activeCard.loraModel}@${Number(w).toFixed(2)}`);
        if (activeCard.secondaryLoraModel) parts.push(`${activeCard.secondaryLoraModel}@${Number(sw).toFixed(2)}`);
        badge.textContent = parts.length ? `🔒 ${parts.join(' + ')}` : 'No LoRA Locked';
    }

    if (!sel) return;
    try {
        const resp = await fetch('/api/loras');
        if (!resp.ok) return;
        const loras = await resp.json();
        cachedSanctuaryLoras = Array.isArray(loras) ? loras : [];

        const populate = (targetSel, emptyLabel, selectedVal) => {
            if (!targetSel) return;
            targetSel.innerHTML = `<option value="">${emptyLabel}</option>`;
            for (const l of cachedSanctuaryLoras) {
                const fname = l.fileName || l.name;
                if (!fname) continue;
                const opt = document.createElement('option');
                opt.value = fname;
                const bm = l.baseModel ? `[${l.baseModel}]` : '';
                const compatTag = l.compatible === false ? '⚠ ' : '✓ ';
                const trigHint = l.suggestedTriggerWords ? ` · trig: ${l.suggestedTriggerWords}` : '';
                opt.textContent = `${compatTag}${bm} ${l.name || fname}${trigHint}`;
                targetSel.appendChild(opt);
            }
            if (selectedVal) {
                if (!Array.from(targetSel.options).some(o => o.value === selectedVal)) {
                    const customOpt = document.createElement('option');
                    customOpt.value = selectedVal;
                    customOpt.textContent = `${selectedVal} (saved)`;
                    targetSel.appendChild(customOpt);
                }
                targetSel.value = selectedVal;
            }
        };

        populate(sel, 'None (Prompt Auto-Match Only)', activeCard.loraModel);
        populate(secSel, 'None', activeCard.secondaryLoraModel);

        // If card has a locked LoRA with empty triggers, display its detected safetensors trigger in placeholder
        if (trigIn && !trigIn.value && activeCard.loraModel) {
            const match = cachedSanctuaryLoras.find(l => (l.fileName || l.name) === activeCard.loraModel);
            if (match?.suggestedTriggerWords) {
                trigIn.placeholder = `Auto trigger: ${match.suggestedTriggerWords}`;
            }
        }
    } catch {}
}

async function savePartnerVisualIdentity() {
    if (!activeCard) return;
    const loraModel = document.getElementById('partnerLoraSelect')?.value || null;
    const loraWeight = parseFloat(document.getElementById('partnerLoraWeight')?.value || '0.85');
    const secondaryLoraModel = document.getElementById('partnerSecondaryLoraSelect')?.value || null;
    const secondaryLoraWeight = parseFloat(document.getElementById('partnerSecondaryLoraWeight')?.value || '0.6');
    const loraTriggers = document.getElementById('partnerLoraTriggersInput')?.value.trim() || null;
    const autoMatchLoras = document.getElementById('partnerAutoMatchLorasChk')?.checked ?? true;
    const visualAnchor = document.getElementById('partnerVisualAnchorInput')?.value.trim() || activeCard.visualAnchor || '';
    const updatedCard = {
        ...activeCard,
        loraModel: loraModel || null,
        loraWeight,
        secondaryLoraModel: secondaryLoraModel || null,
        secondaryLoraWeight,
        loraTriggers,
        autoMatchLoras,
        visualAnchor
    };
    try {
        const resp = await fetch('/api/cards', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(updatedCard)
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (resp.ok && data.ok) {
            activeCard = data.card || updatedCard;
            const idx = cards.findIndex(c => c.id === activeCard.id);
            if (idx >= 0) cards[idx] = activeCard;
            const badge = document.getElementById('partnerLoraLockBadge');
            if (badge) {
                const parts = [];
                if (activeCard.loraModel) parts.push(`${activeCard.loraModel}@${Number(activeCard.loraWeight || 0.85).toFixed(2)}`);
                if (activeCard.secondaryLoraModel) parts.push(`${activeCard.secondaryLoraModel}@${Number(activeCard.secondaryLoraWeight || 0.6).toFixed(2)}`);
                badge.textContent = parts.length ? `🔒 ${parts.join(' + ')}` : 'No LoRA Locked';
            }
            showToast(activeCard.loraModel ? `Locked LoRA stack onto ${activeCard.name}!` : 'Visual anchor saved!', 'success');
        }
    } catch (e) {
        showToast('Save visuals error: ' + e.message, 'error');
    }
}

function syncVoiceEngineCardUi(vInfo) {
    const badge = document.getElementById('partnerVoiceEngineBadge');
    const actRow = document.getElementById('partnerVoiceEngineActionRow');
    if (!badge || !vInfo) return;

    const isNeural = !!vInfo.isNeural;
    const installed = !!vInfo.installed;
    const canStart = !!vInfo.canStart;
    const managed = !!vInfo.managed;
    const engine = vInfo.engine || 'offline';

    if (isNeural) {
        badge.textContent = `🟢 ${engine} · 24 kHz Neural`;
        badge.style.color = '#34d399';
        badge.style.borderColor = 'rgba(52, 211, 153, 0.45)';
        if (actRow) {
            if (managed) {
                actRow.style.display = 'flex';
                actRow.innerHTML = `<button class="btn btn-outline" style="padding:5px 11px;font-size:11.5px;" onclick="controlSanctuaryEngine('voice','stop',this,'haven-voice')">⏹ Stop haven-voice</button>`;
            } else {
                actRow.style.display = 'none';
                actRow.innerHTML = '';
            }
        }
    } else if (canStart) {
        badge.textContent = `🟡 Fallback (${engine}) · haven-voice standby`;
        badge.style.color = '#fbbf24';
        badge.style.borderColor = 'rgba(251, 191, 36, 0.45)';
        if (actRow) {
            actRow.style.display = 'flex';
            actRow.innerHTML = `
                <div style="display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;width:100%;padding:9px 12px;border-radius:10px;background:rgba(251,191,36,0.08);border:1px solid rgba(251,191,36,0.32);">
                    <span style="font-size:12px;color:#fde68a;"><strong>haven-voice</strong> (Kokoro-82M 24 kHz Neural) is installed locally and ready to turn on.</span>
                    <button class="btn btn-primary" style="padding:5px 12px;font-size:12px;" onclick="controlSanctuaryEngine('voice','start',this,'haven-voice')">▶ Start haven-voice</button>
                </div>`;
        }
    } else {
        badge.textContent = installed ? `🟡 ${engine}` : `⚪ Fallback (${engine})`;
        badge.style.color = '#94a3b8';
        badge.style.borderColor = '';
        if (actRow) {
            actRow.style.display = 'none';
            actRow.innerHTML = '';
        }
    }
}

async function loadSovereignVoices() {
    const voiceSel = document.getElementById('partnerVoiceSelect');
    if (!voiceSel) return;
    try {
        const resp = await fetch('/api/voice/voices');
        if (!resp.ok) return;
        const data = await resp.json();
        syncVoiceEngineCardUi(data);
        const voices = data.voices || [];
        if (voices.length === 0) return;

        const targetVal = activeCard?.voiceModel || voiceSel.value;
        voiceSel.innerHTML = '';
        for (const v of voices) {
            const opt = document.createElement('option');
            opt.value = v.id;
            opt.textContent = v.engine && v.engine !== 'studio-default'
                ? `${v.name} [${v.engine}]`
                : v.name;
            voiceSel.appendChild(opt);
        }
        if (targetVal) {
            if (!voices.some(v => v.id === targetVal)) {
                const customOpt = document.createElement('option');
                customOpt.value = targetVal;
                customOpt.textContent = `${targetVal} [custom]`;
                voiceSel.insertBefore(customOpt, voiceSel.firstChild);
            }
            voiceSel.value = targetVal;
        }
    } catch {}
}

async function loadRoleplayState() {
    if (!activeCard) return;
    try {
        const resp = await fetch(`/api/partner/rp-state/${encodeURIComponent(activeCard.id)}`);
        if (!resp.ok) return;
        const data = await resp.json();
        const cfg = data.config || {};
        const affect = data.affect || {};
        const chron = data.chronicle || {};

        const modeSel = document.getElementById('rpModeSelect');
        const budgetSel = document.getElementById('rpContextBudget');
        const locIn = document.getElementById('rpLocationInput');
        const actIn = document.getElementById('rpActivityInput');
        const noteIn = document.getElementById('rpAuthorsNoteInput');
        const depthSel = document.getElementById('rpNoteDepth');
        const autoSum = document.getElementById('rpAutoSummarize');
        const affectBadge = document.getElementById('rpAffectBadge');
        const chapCount = document.getElementById('rpChapterCount');
        const chronPrev = document.getElementById('rpChroniclePreview');

        if (modeSel && cfg.mode) modeSel.value = cfg.mode;
        if (budgetSel && cfg.contextBudgetTokens) budgetSel.value = String(cfg.contextBudgetTokens);
        if (locIn) locIn.value = cfg.location || '';
        if (actIn) actIn.value = cfg.activity || '';
        if (noteIn) noteIn.value = cfg.authorsNote || '';
        if (depthSel && cfg.authorsNoteDepth != null) depthSel.value = String(cfg.authorsNoteDepth);
        if (autoSum) autoSum.checked = cfg.autoSummarize !== false;

        if (affectBadge && affect.primaryMood) {
            const v = typeof affect.valence === 'number' ? affect.valence.toFixed(2) : '0.00';
            const a = typeof affect.arousal === 'number' ? affect.arousal.toFixed(2) : '0.40';
            affectBadge.textContent = `✨ ${affect.primaryMood} (V:${v} A:${a})`;
        }
        if (chapCount) {
            const c = chron.chapterCount || 0;
            chapCount.textContent = `(${c} chapter${c === 1 ? '' : 's'})`;
        }
        if (chronPrev) {
            chronPrev.textContent = chron.rollingSummary
                ? chron.rollingSummary
                : 'No chapter summaries distilled yet. As long chats overflow your context window, Sanctuary automatically distills past chapters into your 64-bit .hmb vault.';
        }

        renderLorebookList(data.lorebooks || []);
    } catch {}
}

async function saveRoleplayConfig() {
    if (!activeCard) return;
    const payload = {
        cardId: activeCard.id,
        mode: document.getElementById('rpModeSelect')?.value || 'FantasyRpg',
        contextBudgetTokens: parseInt(document.getElementById('rpContextBudget')?.value || '3500', 10),
        location: document.getElementById('rpLocationInput')?.value.trim() || '',
        activity: document.getElementById('rpActivityInput')?.value.trim() || '',
        authorsNote: document.getElementById('rpAuthorsNoteInput')?.value.trim() || '',
        authorsNoteDepth: parseInt(document.getElementById('rpNoteDepth')?.value || '2', 10),
        autoSummarize: !!document.getElementById('rpAutoSummarize')?.checked
    };
    try {
        const resp = await fetch('/api/partner/rp-config', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(payload)
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (resp.ok && data.ok) {
            showToast(data.message || 'RP configuration saved!', 'success');
            await loadPartnerStatus();
            await loadRoleplayState();
        } else {
            showToast(data.error || 'Failed to save RP configuration.', 'error');
        }
    } catch (e) {
        showToast('RP config error: ' + e.message, 'error');
    }
}

async function summarizeCurrentChapter() {
    if (!activeCard) return;
    const btn = document.getElementById('btnSummarizeChapter');
    if (btn) { btn.disabled = true; btn.textContent = '⏳ Distilling…'; }
    try {
        const resp = await fetch(`/api/partner/summarize/${encodeURIComponent(activeCard.id)}`, { method: 'POST' });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (resp.ok && data.ok) {
            showToast(data.message || 'Chapter distilled into 64-bit .hmb!', 'success');
            await loadRoleplayState();
            await loadCompanionMemories();
        } else {
            showToast(data.error || 'Summary failed.', 'error');
        }
    } catch (e) {
        showToast('Summarize error: ' + e.message, 'error');
    } finally {
        if (btn) { btn.disabled = false; btn.textContent = '📜 Summarize Chapter Now'; }
    }
}

function renderLorebookList(entries) {
    const list = document.getElementById('lorebookList');
    const badge = document.getElementById('lorebookCountBadge');
    if (badge) badge.textContent = `${entries.length} entr${entries.length === 1 ? 'y' : 'ies'}`;
    if (!list) return;
    if (!entries.length) {
        list.innerHTML = '<p style="font-size: 12px; color: var(--text-muted);">No world lore entries yet. Add factions, locations, magic rules, or secrets above.</p>';
        return;
    }
    list.innerHTML = entries.map(e => {
        const kws = (e.keywords || []).join(', ');
        const tag = e.constant ? '📌 Always Active' : `🔑 ${escapeHtml(kws || 'none')}`;
        return `<div style="display:flex; justify-content:space-between; align-items:flex-start; gap:10px; padding:8px 10px; border-radius:8px; background:rgba(15,23,42,0.5); border:1px solid var(--border);">
            <div style="min-width:0; flex:1;">
                <div style="font-size:12.5px; font-weight:700; color:#e2e8f0;">${escapeHtml(e.title || 'World Lore')} <span style="font-size:11px; color:#a78bfa; font-weight:500;">· ${tag}</span></div>
                <div style="font-size:12px; color:var(--text-soft); margin-top:2px;">${escapeHtml(e.content)}</div>
            </div>
            <button class="btn btn-outline" style="padding:3px 8px; font-size:11px;" onclick="deleteLorebookEntry('${escapeAttr(e.id)}')">✕</button>
        </div>`;
    }).join('');
}

async function addLorebookEntry() {
    if (!activeCard) return;
    const title = document.getElementById('loreTitleInput')?.value.trim() || '';
    const kwRaw = document.getElementById('loreKeywordsInput')?.value.trim() || '';
    const content = document.getElementById('loreContentInput')?.value.trim() || '';
    const constant = !!document.getElementById('loreConstantCheck')?.checked;
    if (!content) { showToast('Enter lore content first.', 'info'); return; }
    const keywords = kwRaw.split(',').map(s => s.trim()).filter(Boolean);
    try {
        const resp = await fetch('/api/partner/lorebook', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: activeCard.id, title, keywords, content, constant, recursive: true, scanDepth: 4 })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (resp.ok && data.ok) {
            document.getElementById('loreTitleInput').value = '';
            document.getElementById('loreKeywordsInput').value = '';
            document.getElementById('loreContentInput').value = '';
            document.getElementById('loreConstantCheck').checked = false;
            showToast('World lore entry saved to 64-bit .hmb!', 'success');
            await loadRoleplayState();
        }
    } catch (e) {
        showToast('Lorebook error: ' + e.message, 'error');
    }
}

async function deleteLorebookEntry(id) {
    try {
        const resp = await fetch(`/api/partner/lorebook/${encodeURIComponent(id)}`, { method: 'DELETE' });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        await loadRoleplayState();
        showToast('Lore entry removed.', 'info');
    } catch (e) {
        showToast('Delete lore error: ' + e.message, 'error');
    }
}

async function loadPartnerStatus() {
    if (!activeCard) return;
    try {
        const resp = await fetch(`/api/partner/status/${encodeURIComponent(activeCard.id)}`);
        if (!resp.ok) return;
        const data = await resp.json();
        const stageEl = document.getElementById('partnerStatusStage');
        const actEl = document.getElementById('partnerCurrentActivity');
        if (stageEl && data.relationship?.stage) stageEl.textContent = data.relationship.stage;
        if (actEl && data.currentActivity) actEl.textContent = `✨ ${data.currentActivity}`;
        highlightMoodButton(data.relationship?.activeMood || 'CozyCaring');
    } catch {}
}

function highlightMoodButton(mood) {
    document.querySelectorAll('#moodButtonsGroup [data-mood]').forEach(btn => {
        btn.classList.toggle('active-option', btn.getAttribute('data-mood') === mood);
    });
}

async function setMood(mood) {
    if (!activeCard) return;
    try {
        const resp = await fetch('/api/partner/mood', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: activeCard.id, mood })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        highlightMoodButton(mood);
        showToast(`${activeCard.name}'s mood set to ${mood}`, 'success');
    } catch (e) {
        showToast('Mood error: ' + e.message, 'error');
    }
}

async function loadPartnerWardrobe() {
    if (!activeCard) return;
    const container = document.getElementById('wardrobePresetsList');
    const badge = document.getElementById('activeOutfitBadge');
    const input = document.getElementById('wardrobeInput');
    if (!container) return;

    try {
        const resp = await fetch(`/api/partner/wardrobe/${encodeURIComponent(activeCard.id)}`);
        if (!resp.ok) return;
        const data = await resp.json();
        const activeCustom = data.activeCustomOutfit || '';
        if (badge) badge.textContent = activeCustom ? `Wearing: ${activeCustom.slice(0, 32)}${activeCustom.length > 32 ? '…' : ''}` : 'Default Outfit';
        if (input && activeCustom) input.value = activeCustom;

        container.innerHTML = '';
        (data.presets || []).forEach(p => {
            const btn = document.createElement('button');
            const isSel = activeCustom && activeCustom.toLowerCase() === (p.promptDescription || '').toLowerCase();
            btn.className = `btn btn-outline ${isSel ? 'active-option' : ''}`;
            btn.style.cssText = 'padding: 7px 12px; font-size: 12px;';
            btn.textContent = p.name;
            btn.onclick = () => selectPresetOutfit(p.id, p.name);
            container.appendChild(btn);
        });
    } catch {}
}

async function selectPresetOutfit(outfitId, outfitName) {
    if (!activeCard) return;
    try {
        const resp = await fetch('/api/partner/wardrobe/select', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: activeCard.id, outfitId })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        await loadPartnerWardrobe();
        showToast(`Outfit set: ${outfitName}`, 'success');
    } catch (e) {
        showToast('Outfit error: ' + e.message, 'error');
    }
}

async function saveWardrobe() {
    if (!activeCard) return;
    const input = document.getElementById('wardrobeInput');
    const val = input.value.trim();
    if (!val) { showToast('Enter an outfit description first.', 'info'); return; }

    try {
        const resp = await fetch('/api/partner/wardrobe/custom', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: activeCard.id, customOutfitText: val })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        await loadPartnerWardrobe();
        showToast(`Saved outfit: "${val}"`, 'success');
    } catch (e) {
        showToast('Wardrobe error: ' + e.message, 'error');
    }
}

function testPartnerVoice() {
    const voice = document.getElementById('partnerVoiceSelect')?.value || 'af_heart';
    const name = activeCard?.name || 'Sanctuary';
    playVoiceText(`Hey, it's ${name}. Everything here is running privately on your own machine.`, null, voice);
}

async function savePartnerVoice() {
    if (!activeCard) return;
    const voice = document.getElementById('partnerVoiceSelect')?.value || 'af_heart';
    const updatedCard = { ...activeCard, voiceModel: voice };
    try {
        const resp = await fetch('/api/cards', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(updatedCard)
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (data.ok) {
            activeCard.voiceModel = voice;
            showToast(`Saved ${activeCard.name}'s offline voice (${voice})`, 'success');
        } else {
            showToast('Could not save voice.', 'error');
        }
    } catch (e) {
        showToast('Voice save error: ' + e.message, 'error');
    }
}

async function sendGift(giftName) {
    if (!activeCard) return;
    try {
        const resp = await fetch('/api/partner/send-gift', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ cardId: activeCard.id, giftName })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        switchTab('chat');
        await loadChatHistory();
        showToast(`Sent ${giftName} to ${activeCard.name}!`, 'success');
    } catch (e) {
        showToast('Gift error: ' + e.message, 'error');
    }
}

const PROFILE_GENDER_PRESETS = [
    '', 'Male', 'Female', 'Non-Binary', 'Transgender Woman',
    'Transgender Man', 'Genderfluid', 'Agender', 'Prefer not to say'
];

const PROFILE_GENDER_DEFAULT_PRONOUNS = {
    'Male': 'he/him',
    'Transgender Man': 'he/him',
    'Female': 'she/her',
    'Transgender Woman': 'she/her',
    'Non-Binary': 'they/them',
    'Genderfluid': 'they/them',
    'Agender': 'they/them'
};

function onProfileGenderChange() {
    const sel = document.getElementById('profGenderSelect');
    const customEl = document.getElementById('profGenderCustom');
    const pronounsEl = document.getElementById('profPronouns');
    if (!sel) return;

    const val = sel.value;
    if (customEl) {
        customEl.style.display = val === '__custom__' ? '' : 'none';
        if (val === '__custom__') customEl.focus();
    }

    // Auto-suggest matching pronouns when empty or still matching a prior auto-filled preset
    if (pronounsEl && PROFILE_GENDER_DEFAULT_PRONOUNS[val]) {
        const cur = pronounsEl.value.trim().toLowerCase();
        if (!cur || cur === 'he/him' || cur === 'she/her' || cur === 'they/them') {
            pronounsEl.value = PROFILE_GENDER_DEFAULT_PRONOUNS[val];
        }
    } else if (pronounsEl && (val === '' || val === 'Prefer not to say')) {
        const cur = pronounsEl.value.trim().toLowerCase();
        if (cur === 'he/him' || cur === 'she/her' || cur === 'they/them') {
            pronounsEl.value = '';
        }
    }
}

function getSelectedProfileGender() {
    const sel = document.getElementById('profGenderSelect');
    const customEl = document.getElementById('profGenderCustom');
    if (!sel) return '';
    if (sel.value === '__custom__') return customEl?.value.trim() || '';
    return sel.value;
}

function applyProfileGenderToForm(genderVal) {
    const sel = document.getElementById('profGenderSelect');
    const customEl = document.getElementById('profGenderCustom');
    if (!sel) return;
    const g = (genderVal || '').trim();
    if (PROFILE_GENDER_PRESETS.includes(g)) {
        sel.value = g;
        if (customEl) {
            customEl.value = '';
            customEl.style.display = 'none';
        }
    } else {
        sel.value = '__custom__';
        if (customEl) {
            customEl.value = g;
            customEl.style.display = '';
        }
    }
}

async function loadUserProfile() {
    try {
        const resp = await fetch('/api/profile');
        if (!resp.ok) return;
        const p = await resp.json();
        userProfileCache = p;
        const setVal = (id, val) => { const el = document.getElementById(id); if (el) el.value = val || ''; };
        setVal('profUserName', p.userName);
        setVal('profNickname', p.userNickname);
        applyProfileGenderToForm(p.gender);
        setVal('profPronouns', p.pronouns || PROFILE_GENDER_DEFAULT_PRONOUNS[(p.gender || '').trim()] || '');
        setVal('profHobbies', p.hobbies);
        setVal('profFoods', p.favoriteFoods);
        setVal('profLoveLang', p.loveLanguage);
        setVal('profNotes', p.customNotes);
    } catch {}
}

async function saveUserProfile() {
    const getVal = (id) => document.getElementById(id)?.value.trim() || '';
    const payload = {
        ...(userProfileCache || { id: 'default_user' }),
        userName: getVal('profUserName') || 'User',
        userNickname: getVal('profNickname') || 'babe',
        gender: getSelectedProfileGender(),
        pronouns: getVal('profPronouns'),
        hobbies: getVal('profHobbies'),
        favoriteFoods: getVal('profFoods'),
        loveLanguage: getVal('profLoveLang'),
        customNotes: getVal('profNotes')
    };
    try {
        const resp = await fetch('/api/profile', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(payload)
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (data.ok) {
            userProfileCache = data.profile;
            showToast('Your sovereign profile was saved to 64-bit HMB!', 'success');
        }
    } catch (e) {
        showToast('Profile save error: ' + e.message, 'error');
    }
}

// ── 64-Bit HMB Cognitive Memories & Semantic Search ────────────────────────
async function loadCompanionMemories() {
    if (!activeCard) return;
    const list = document.getElementById('companionMemoriesList');
    const clearBtn = document.getElementById('btnClearHmbSearch');
    if (clearBtn) clearBtn.style.display = 'none';
    if (!list) return;
    try {
        const resp = await fetch(`/api/memories/${encodeURIComponent(activeCard.id)}`);
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        const items = data.memories || [];
        if (items.length === 0) {
            list.innerHTML = '<div class="empty-state" style="padding:18px;">No HMB cognitive anchors saved for this companion yet. Commit one above or mention personal details in chat!</div>';
            return;
        }
        list.innerHTML = '';
        items.forEach(m => {
            const row = document.createElement('div');
            row.className = 'memory-item';
            row.innerHTML = `
                <div style="flex:1; min-width:0;">
                    <span style="font-size:10px; text-transform:uppercase; color:#c084fc; font-weight:700; margin-right:6px;">[${escapeHtml(m.category || 'EPISODIC')}]</span>
                    <span style="color:#e2e8f0;">${escapeHtml(m.fact)}</span>
                </div>
                <button class="msg-mini-btn danger" onclick="deleteCompanionMemory(${m.id})" title="Remove anchor">🗑</button>
            `;
            list.appendChild(row);
        });
    } catch (e) {
        list.innerHTML = `<p style="font-size:12px; color:#f87171;">Failed to load HMB memories: ${escapeHtml(e.message)}</p>`;
    }
}

async function addCompanionMemory() {
    if (!activeCard) return;
    const input = document.getElementById('newMemoryInput');
    const catEl = document.getElementById('newMemoryCategory');
    const fact = input?.value.trim() || '';
    const category = catEl?.value || 'EMOTIONAL';
    if (!fact) return;
    try {
        const resp = await fetch(`/api/memories/${encodeURIComponent(activeCard.id)}`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ fact, category })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        if (input) input.value = '';
        await loadCompanionMemories();
        showToast('Memory anchor committed to 64-bit HMB!', 'success');
    } catch (e) {
        showToast('Memory commit error: ' + e.message, 'error');
    }
}

async function deleteCompanionMemory(id) {
    try {
        const resp = await fetch(`/api/memories/${id}`, { method: 'DELETE' });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        await loadCompanionMemories();
        showToast('Memory anchor removed.', 'info');
    } catch (e) {
        showToast('Delete error: ' + e.message, 'error');
    }
}

async function searchHmbMemories() {
    if (!activeCard) return;
    const q = document.getElementById('hmbSemanticQuery')?.value.trim() || '';
    if (!q) { loadCompanionMemories(); return; }
    const list = document.getElementById('companionMemoriesList');
    const clearBtn = document.getElementById('btnClearHmbSearch');
    if (clearBtn) clearBtn.style.display = 'inline-flex';
    if (!list) return;

    try {
        const resp = await fetch(`/api/hmb/search?q=${encodeURIComponent(q)}&cardId=${encodeURIComponent(activeCard.id)}&topK=10`);
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        const matches = data.matches || [];
        if (matches.length === 0) {
            list.innerHTML = `<div class="empty-state" style="padding:18px;">No semantic vector matches found for "${escapeHtml(q)}".</div>`;
            return;
        }
        list.innerHTML = '';
        matches.forEach(m => {
            const row = document.createElement('div');
            row.className = 'memory-item';
            row.innerHTML = `
                <div style="flex:1; min-width:0;">
                    <span style="font-size:10px; text-transform:uppercase; color:#c084fc; font-weight:700; margin-right:6px;">[${escapeHtml(m.category)}]</span>
                    <span style="color:#e2e8f0;">${escapeHtml(m.content)}</span>
                </div>
                <span class="source-pill">sim ${Number(m.similarity || 0).toFixed(2)}</span>
            `;
            list.appendChild(row);
        });
    } catch (e) {
        showToast('HMB search error: ' + e.message, 'error');
    }
}

function clearHmbSearch() {
    const qEl = document.getElementById('hmbSemanticQuery');
    if (qEl) qEl.value = '';
    loadCompanionMemories();
}

// ── LoRA & Diffusion Studio ────────────────────────────────────────────────
async function loadBaseModels() {
    const list = document.getElementById('baseModelsList');
    const badge = document.getElementById('activeBaseModelBadge');
    if (!list) return;

    try {
        const resp = await fetch('/api/sd/models');
        const data = await resp.json();
        if (badge) badge.textContent = data.activeModel || 'Standby';

        list.innerHTML = '';
        const models = data.models || [];
        if (models.length === 0) {
            list.innerHTML = '<div style="font-size:12.5px; color:var(--text-muted);">No local diffusion checkpoints found yet in ~/HavenSuite/models/diffusion/.</div>';
            return;
        }

        models.forEach(m => {
            const btn = document.createElement('button');
            const isActive = m.isActive;
            btn.className = isActive ? 'btn btn-primary' : 'btn btn-outline';
            btn.style.cssText = 'padding: 8px 14px; font-size: 12.5px; flex-wrap: wrap;';
            const sizeGb = (m.fileSizeBytes / (1024 * 1024 * 1024)).toFixed(2);
            btn.innerHTML = `<span>${isActive ? '🟢' : '⚪'} <b>${escapeHtml(m.displayName)}</b></span> <span style="opacity:0.78; font-size:11px;">(${escapeHtml(m.modelType)} · ${sizeGb} GB)</span>`;
            if (!isActive) {
                btn.onclick = () => switchBaseModel(m.fileName);
            }
            list.appendChild(btn);
        });
    } catch (e) {
        list.innerHTML = `<div style="color: var(--text-muted); font-size: 12px;">Failed to load base models: ${escapeHtml(e.message)}</div>`;
    }
}

function switchBaseModel(modelFileName) {
    openConfirmModal(
        'Hot-Swap Diffusion Checkpoint',
        `Switch the local diffusion base model to "${modelFileName}"? This hot-swaps the sidecar in a few seconds.`,
        '⚡ Hot-Swap',
        async () => {
            const badge = document.getElementById('activeBaseModelBadge');
            if (badge) badge.textContent = '⚡ Hot-swapping…';
            try {
                const resp = await fetch('/api/sd/switch-model', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ modelFileName })
                });
                const data = await resp.json();
                if (data.ok) {
                    showToast(data.message || 'Checkpoint switched!', 'success');
                } else {
                    showToast(data.error || 'Model switch failed.', 'error');
                }
            } catch (e) {
                showToast('Network error: ' + e.message, 'error');
            } finally {
                await loadBaseModels();
            }
        }
    );
}

async function loadInstalledLoras() {
    await loadBaseModels();

    const grid = document.getElementById('lorasGrid');
    const countPill = document.getElementById('loraCountPill');
    if (!grid) return;
    grid.innerHTML = '<div class="empty-state">Scanning local LoRA folders…</div>';

    try {
        const resp = await fetch('/api/loras');
        const loras = await resp.json();
        if (countPill) countPill.textContent = `${(loras || []).length} LoRA${(loras || []).length === 1 ? '' : 's'}`;

        if (!loras || loras.length === 0) {
            grid.innerHTML = '<div class="empty-state">No LoRAs found yet in ~/HavenSuite/models/loras or local SD folders. Download one above!</div>';
            return;
        }

        grid.innerHTML = '';
        loras.forEach(l => {
            const card = document.createElement('div');
            card.className = 'card-hero';
            card.style.borderColor = 'rgba(236, 72, 153, 0.28)';

            const sizeMb = (l.fileSizeBytes / (1024 * 1024)).toFixed(1);

            card.innerHTML = `
                <div style="display: flex; justify-content: space-between; align-items: flex-start; gap: 10px; margin-bottom: 8px;">
                    <h3 style="font-size: 14.5px; font-weight: 700; color: #fff; word-break: break-word; min-width: 0;">${escapeHtml(l.name)}</h3>
                    <span class="size-pill">${sizeMb} MB</span>
                </div>
                <div style="display:flex; align-items:center; gap:6px; flex-wrap:wrap; margin-bottom:8px;">
                    <span style="font-size: 12px; color: #a78bfa; font-weight: 600;">🎯 ${escapeHtml(l.targetArchetype)}</span>
                    ${l.source ? `<span class="source-pill">${escapeHtml(l.source)}</span>` : ''}
                </div>
                ${l.suggestedTriggerWords ? `<div style="font-size: 11px; color: var(--text-muted); margin-bottom: 10px; font-family: monospace; line-height: 1.4;">Triggers: ${escapeHtml(l.suggestedTriggerWords)}</div>` : ''}
                <div style="display: flex; justify-content: space-between; align-items: center; margin-top: auto; padding-top: 8px; border-top: 1px solid var(--border-glass);">
                    <span style="font-size: 12px; color: var(--text-muted);">Weight: <b style="color:#fff;">${l.defaultWeight}</b></span>
                    <button class="btn btn-outline" style="padding: 5px 11px; font-size: 11.5px;" onclick="copyLoraTag('${escapeAttr(l.name)}', ${l.defaultWeight})">Copy Tag 📋</button>
                </div>
            `;
            grid.appendChild(card);
        });
    } catch (e) {
        grid.innerHTML = `<div class="empty-state" style="color:#fca5a5;">Error loading LoRAs: ${escapeHtml(e.message)}</div>`;
    }
}

function copyLoraTag(name, weight) {
    const tag = `<lora:${name}:${weight}>`;
    navigator.clipboard?.writeText(tag);
    showToast(`Copied ${tag} to clipboard!`, 'success');
}

async function downloadNewLora() {
    const urlInput = document.getElementById('loraDownloadUrl');
    const nameInput = document.getElementById('loraCustomName');
    const btn = document.getElementById('btnDownloadLora');

    const url = urlInput.value.trim();
    const name = nameInput.value.trim();
    if (!url) { showToast('Enter an HTTPS LoRA download URL first.', 'info'); return; }

    btn.disabled = true;
    btn.innerText = 'Downloading… ⏳';

    try {
        const resp = await fetch('/api/loras/download', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ url, customName: name })
        });
        const data = await resp.json();
        if (data.ok) {
            showToast('LoRA downloaded and installed locally!', 'success');
            urlInput.value = '';
            nameInput.value = '';
            await loadInstalledLoras();
        } else {
            showToast(data.error || 'Download failed.', 'error');
        }
    } catch (e) {
        showToast('Network error: ' + e.message, 'error');
    } finally {
        btn.disabled = false;
        btn.innerText = 'Download LoRA 🚀';
    }
}

// ── Tavern JSON Importer ───────────────────────────────────────────────────
async function importCardJson() {
    const raw = document.getElementById('importJsonText').value.trim();
    if (!raw) { showToast('Paste Tavern character JSON first.', 'info'); return; }

    try {
        const parsed = JSON.parse(raw);
        const resp = await fetch('/api/cards/import-json', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(parsed)
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (data.ok && data.card) {
            showToast(`Imported "${data.card.name}" into 64-bit HMB!`, 'success');
            document.getElementById('importJsonText').value = '';
            await loadCards();
            document.querySelector('[data-tab="lounge"]')?.click();
        } else {
            showToast(data.error || 'Invalid card JSON format.', 'error');
        }
    } catch (e) {
        showToast('JSON parse error: ' + e.message, 'error');
    }
}

// ── System Status & Local GGUF Registry ────────────────────────────────────
async function checkHealth() {
    try {
        const resp = await fetch('/api/health');
        const data = await resp.json();
        const box = document.getElementById('statusBox');
        if (box) {
            const llmOk = !!data.llm?.healthy;
            const llmCanStart = !!data.llm?.canStart;
            const llmInstalled = !!data.llm?.installed;
            const llmManaged = !!data.llm?.managed;
            const diffOk = !!data.diffusion?.available;
            const diffCanStart = !!data.diffusion?.canStart;
            const diffInstalled = !!data.diffusion?.installed;
            const diffManaged = !!data.diffusion?.managed;
            const voiceOk = !!data.voice?.available;
            const voiceNeural = !!data.voice?.isNeural;
            const voiceCanStart = !!data.voice?.canStart;
            const voiceInstalled = !!data.voice?.installed;
            const voiceManaged = !!data.voice?.managed;

            const llmActionHtml = llmOk
                ? (llmManaged ? `<div style="margin-top:8px;"><button class="btn btn-outline" style="padding:4px 10px;font-size:11.5px;" onclick="controlSanctuaryEngine('llm','stop',this,'haven.cpp')">⏹ Stop haven.cpp</button></div>` : '')
                : llmCanStart
                    ? `<div style="margin-top:8px;"><button class="btn btn-primary" style="padding:5px 12px;font-size:12px;" onclick="controlSanctuaryEngine('llm','start',this,'haven.cpp')">▶ Start haven.cpp</button></div>`
                    : `<div style="margin-top:8px;"><a class="btn btn-outline" style="padding:4px 10px;font-size:11.5px;text-decoration:none;" href="${escapeHtml(data.llm?.downloadUrl || 'https://github.com/ssfdre38/haven-cpp/releases')}" target="_blank" rel="noopener noreferrer">⬇ Get haven.cpp ↗</a></div>`;

            const diffActionHtml = diffOk
                ? (diffManaged ? `<div style="margin-top:8px;"><button class="btn btn-outline" style="padding:4px 10px;font-size:11.5px;" onclick="controlSanctuaryEngine('diffusion','stop',this,'haven-diffusion')">⏹ Stop haven-diffusion</button></div>` : '')
                : diffCanStart
                    ? `<div style="margin-top:8px;"><button class="btn btn-primary" style="padding:5px 12px;font-size:12px;" onclick="controlSanctuaryEngine('diffusion','start',this,'haven-diffusion')">▶ Start haven-diffusion</button></div>`
                    : `<div style="margin-top:8px;"><a class="btn btn-outline" style="padding:4px 10px;font-size:11.5px;text-decoration:none;" href="${escapeHtml(data.diffusion?.downloadUrl || 'https://github.com/ssfdre38/haven-diffusion-cpp/releases')}" target="_blank" rel="noopener noreferrer">⬇ Get haven-diffusion ↗</a></div>`;

            const voiceActionHtml = voiceNeural
                ? (voiceManaged ? `<div style="margin-top:8px;"><button class="btn btn-outline" style="padding:4px 10px;font-size:11.5px;" onclick="controlSanctuaryEngine('voice','stop',this,'haven-voice')">⏹ Stop haven-voice</button></div>` : '')
                : voiceCanStart
                    ? `<div style="margin-top:8px;"><button class="btn btn-primary" style="padding:5px 12px;font-size:12px;" onclick="controlSanctuaryEngine('voice','start',this,'haven-voice')">▶ Start haven-voice</button></div>`
                    : `<div style="margin-top:8px;"><a class="btn btn-outline" style="padding:4px 10px;font-size:11.5px;text-decoration:none;" href="${escapeHtml(data.voice?.downloadUrl || 'https://github.com/ssfdre38/haven-voice-cpp/releases')}" target="_blank" rel="noopener noreferrer">⬇ Get haven-voice ↗</a></div>`;

            box.innerHTML = `
                <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:8px; margin-bottom:10px;">
                    <div>
                        <div style="font-size:16px; font-weight:800; color:#fff;">🏛️ ${escapeHtml(data.app || 'Project Sanctuary Server')}</div>
                        <div style="font-size:12px; color:#34d399; font-weight:600;">🛡️ ${escapeHtml(data.privacy || '100%-local-zero-telemetry')} · v${escapeHtml(data.version || '2.1.0')}</div>
                    </div>
                    <span style="font-size:11px; color:var(--text-muted);">${escapeHtml(data.timestamp || '')}</span>
                </div>
                <div class="status-grid">
                    <div class="status-tile">
                        <div class="status-tile-label">LLM Runtime</div>
                        <div class="status-tile-val" style="color:${llmOk ? '#34d399' : '#fbbf24'};">${llmOk ? '🟢 ' + escapeHtml(data.llm.engine) : (llmInstalled ? '🟡 Offline (Installed)' : '⚪ Not Installed')}</div>
                        <div class="status-tile-sub">${escapeHtml(data.llm?.activeModel || data.llm?.endpoint || 'haven-cpp :11436')}</div>
                        ${llmActionHtml}
                    </div>
                    <div class="status-tile">
                        <div class="status-tile-label">Diffusion / Selfies</div>
                        <div class="status-tile-val" style="color:${diffOk ? '#34d399' : '#fbbf24'};">${diffOk ? '🟢 ' + escapeHtml(data.diffusion.engine) : (diffInstalled ? '🟡 Offline (Installed)' : '⚪ Not Installed')}</div>
                        <div class="status-tile-sub">${escapeHtml(data.diffusion?.endpoint || 'haven-diff-server :1235')}</div>
                        ${diffActionHtml}
                    </div>
                    <div class="status-tile">
                        <div class="status-tile-label">Neural Voice TTS</div>
                        <div class="status-tile-val" style="color:${voiceNeural ? '#34d399' : (voiceInstalled ? '#fbbf24' : '#94a3b8')};">${voiceNeural ? '🟢 ' + escapeHtml(data.voice.engine) + ' (24 kHz Neural)' : (voiceInstalled ? '🟡 Fallback · ' + escapeHtml(data.voice?.engine || 'offline') : (voiceOk ? '⚪ Fallback · ' + escapeHtml(data.voice?.engine || 'offline') : '⚪ Not Installed'))}</div>
                        <div class="status-tile-sub">${escapeHtml(voiceNeural ? (data.voice?.endpoint || 'haven-voice :11440') : (voiceInstalled ? 'haven-voice binary ready — click Start for 24 kHz neural speech' : '100% local synthesis — no cloud API calls'))}</div>
                        ${voiceActionHtml}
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
        if (data.voice && typeof syncVoiceEngineCardUi === 'function') {
            syncVoiceEngineCardUi(data.voice);
        }
        if (data.vault) {
            vaultState = data.vault;
            updateVaultBadgeUi();
        }

        // Update live Sovereign Rail & Roster Footer telemetry
        const llmHealthy = !!data.llm?.healthy;
        const railDot = document.getElementById('railHealthDot');
        const rosterPulse = document.getElementById('rosterEnginePulse');
        const engineName = document.getElementById('rosterEngineName');
        const hmbSub = document.getElementById('rosterHmbSummary');
        railDot?.classList.toggle('healthy', llmHealthy);
        rosterPulse?.classList.toggle('healthy', llmHealthy);
        if (engineName) {
            engineName.textContent = llmHealthy
                ? `${data.llm.engine}${data.llm.activeModel ? ' · ' + data.llm.activeModel : ''}`
                : 'Local LLM Standby';
        }
        if (hmbSub && data.hmb) {
            hmbSub.textContent = `HMB64 · ${data.hmb.totalRecords} rec · ${(data.hmb.binaryBytes / 1024).toFixed(1)} KB`;
        }

        // Quick-start buttons in the left roster sidebar when haven-cpp, haven-diffusion, or haven-voice is installed & offline
        const quickBox = document.getElementById('rosterEngineQuickActions');
        if (quickBox) {
            const btns = [];
            if (!data.llm?.healthy && data.llm?.canStart) {
                btns.push(`<button class="btn btn-primary" style="width:100%;padding:6px 10px;font-size:11.5px;" onclick="controlSanctuaryEngine('llm','start',this,'haven.cpp')">▶ Start haven.cpp</button>`);
            }
            if (!data.diffusion?.available && data.diffusion?.canStart) {
                btns.push(`<button class="btn btn-outline" style="width:100%;padding:6px 10px;font-size:11.5px;border-color:rgba(167,139,250,0.45);" onclick="controlSanctuaryEngine('diffusion','start',this,'haven-diffusion')">▶ Start haven-diffusion</button>`);
            }
            if (!data.voice?.isNeural && data.voice?.canStart) {
                btns.push(`<button class="btn btn-outline" style="width:100%;padding:6px 10px;font-size:11.5px;border-color:rgba(52,211,153,0.45);" onclick="controlSanctuaryEngine('voice','start',this,'haven-voice')">▶ Start haven-voice</button>`);
            }
            quickBox.style.display = btns.length ? 'flex' : 'none';
            quickBox.innerHTML = btns.join('');
        }

        // Diffusion Studio banner when haven-diff-server is offline
        const diffBanner = document.getElementById('diffusionEngineBanner');
        if (diffBanner) {
            if (data.diffusion?.available) {
                diffBanner.style.display = 'none';
                diffBanner.innerHTML = '';
            } else {
                diffBanner.style.display = '';
                diffBanner.innerHTML = data.diffusion?.canStart
                    ? `<div style="display:flex;justify-content:space-between;align-items:center;gap:12px;flex-wrap:wrap;">
                           <div><strong>🎨 haven-diffusion (:1235) is offline</strong><div style="font-size:12px;color:var(--text-muted);margin-top:2px;">Local binary detected — turn it on in 1 click to render live scenes &amp; portraits.</div></div>
                           <button class="btn btn-primary" onclick="controlSanctuaryEngine('diffusion','start',this,'haven-diffusion')">▶ Start haven-diffusion</button>
                       </div>`
                    : `<div style="display:flex;justify-content:space-between;align-items:center;gap:12px;flex-wrap:wrap;">
                           <div><strong>🎨 haven-diffusion (:1235) not detected</strong><div style="font-size:12px;color:var(--text-muted);margin-top:2px;">Install <code>haven-diff-server</code> into <code>~/HavenSuite/bin</code> or your PATH for local Diffusion rendering.</div></div>
                           <a class="btn btn-outline" style="text-decoration:none;" href="${escapeHtml(data.diffusion?.downloadUrl || 'https://github.com/ssfdre38/haven-diffusion-cpp/releases')}" target="_blank" rel="noopener noreferrer">⬇ Get haven-diffusion ↗</a>
                       </div>`;
            }
        }
    } catch (e) {
        console.error(e);
    }
}

async function controlSanctuaryEngine(engineKey, action, btn, label) {
    const orig = btn ? btn.textContent : '';
    if (btn) {
        btn.disabled = true;
        btn.textContent = action === 'start' ? `⏳ Starting ${label}…` : `⏳ Stopping ${label}…`;
    }
    try {
        const resp = await fetch(`/api/engines/${encodeURIComponent(engineKey)}/${action}`, { method: 'POST' });
        const data = await resp.json().catch(() => ({}));
        if (!resp.ok || !data.ok) {
            throw new Error(data.error || data.message || `HTTP ${resp.status}`);
        }
        if (typeof showToast === 'function') showToast(data.message || `${label} ${action} complete`, 'success');
        await checkHealth();
        if (engineKey === 'llm' && typeof loadLocalLlmModels === 'function') await loadLocalLlmModels();
        if (engineKey === 'diffusion' && typeof loadInstalledLoras === 'function') await loadInstalledLoras();
        if (engineKey === 'voice' && typeof loadSovereignVoices === 'function') await loadSovereignVoices();
    } catch (err) {
        if (typeof showToast === 'function') showToast(`Could not ${action} ${label}: ${err.message}`, 'error');
        if (btn) {
            btn.disabled = false;
            btn.textContent = orig;
        }
    }
}

let cachedLocalLlmModels = [];
let cachedLocalLlmEngine = 'standby';

function classifyLocalLlmFamily(name) {
    const lower = String(name || '').toLowerCase();
    if (lower.startsWith('haven-chat')) return '⚡ Haven Chat';
    if (lower.startsWith('gemma4.5') || lower.startsWith('gemma-4.5')) return '✨ Gemma 4.5';
    if (lower.startsWith('gemma4') || lower.startsWith('gemma-4')) return '🧠 Gemma 4';
    return '🌐 Other Local GGUFs';
}

async function loadLocalLlmModels() {
    const select = document.getElementById('localLlmModelSelect');
    const controls = document.getElementById('localLlmRegistryControls');
    const emptyEl = document.getElementById('localLlmModelsEmpty');
    const badge = document.getElementById('llmModelsCountBadge');
    if (!select) return;
    try {
        const resp = await fetch('/api/models');
        if (!resp.ok) return;
        const data = await resp.json();
        cachedLocalLlmModels = data.models || [];
        const hw = data.hardwareBackend ? ` · ${data.hardwareBackend}` : '';
        cachedLocalLlmEngine = `${data.activeEngine || 'standby'}${hw}`;
        if (badge) badge.textContent = `${cachedLocalLlmModels.length} GGUF${cachedLocalLlmModels.length === 1 ? '' : 's'}`;

        if (cachedLocalLlmModels.length === 0) {
            if (controls) controls.style.display = 'none';
            if (emptyEl) emptyEl.style.display = 'block';
            return;
        }
        if (controls) controls.style.display = 'flex';
        if (emptyEl) emptyEl.style.display = 'none';

        const activeModel = cachedLocalLlmModels.find(m => m.isActive);
        renderLocalLlmDropdown(activeModel ? activeModel.path : null);
    } catch {}
}

function renderLocalLlmDropdown(preferredPath = null) {
    const select = document.getElementById('localLlmModelSelect');
    const filterInput = document.getElementById('localLlmFilterInput');
    const matchBadge = document.getElementById('localLlmMatchCount');
    if (!select) return;

    const query = (filterInput?.value || '').trim().toLowerCase();
    const prevValue = select.value;
    const filtered = query
        ? cachedLocalLlmModels.filter(m =>
            (m.name || '').toLowerCase().includes(query) ||
            (m.source || '').toLowerCase().includes(query))
        : cachedLocalLlmModels;

    if (matchBadge) {
        matchBadge.textContent = query ? `${filtered.length} / ${cachedLocalLlmModels.length} shown` : '';
        matchBadge.style.display = query ? 'inline-flex' : 'none';
    }

    select.innerHTML = '';
    if (filtered.length === 0) {
        const opt = document.createElement('option');
        opt.value = '';
        opt.textContent = `No local GGUF matches "${filterInput?.value || ''}"`;
        select.appendChild(opt);
        updateSelectedLlmPreview();
        return;
    }

    const familyOrder = ['⚡ Haven Chat', '✨ Gemma 4.5', '🧠 Gemma 4', '🌐 Other Local GGUFs'];
    const grouped = new Map();
    for (const fam of familyOrder) grouped.set(fam, []);
    for (const m of filtered) {
        const fam = classifyLocalLlmFamily(m.name);
        if (!grouped.has(fam)) grouped.set(fam, []);
        grouped.get(fam).push(m);
    }

    for (const [fam, items] of grouped.entries()) {
        if (items.length === 0) continue;
        const grp = document.createElement('optgroup');
        grp.label = `${fam} (${items.length})`;
        for (const m of items) {
            const gb = (m.sizeBytes / (1024 * 1024 * 1024)).toFixed(2);
            const opt = document.createElement('option');
            opt.value = m.path;
            opt.textContent = `${m.isActive ? '🟢 ' : ''}${m.name} (${gb} GB)${m.isActive ? ' · Active' : ''}`;
            grp.appendChild(opt);
        }
        select.appendChild(grp);
    }

    // Choose best default selection: explicit preferredPath -> active -> previous selection -> first match
    const activeInFiltered = filtered.find(m => m.isActive)?.path;
    if (preferredPath && filtered.some(m => m.path === preferredPath)) {
        select.value = preferredPath;
    } else if (prevValue && filtered.some(m => m.path === prevValue)) {
        select.value = prevValue;
    } else if (activeInFiltered) {
        select.value = activeInFiltered;
    } else {
        select.value = filtered[0].path;
    }

    updateSelectedLlmPreview();
}

function updateSelectedLlmPreview() {
    const select = document.getElementById('localLlmModelSelect');
    const btn = document.getElementById('btnLoadSelectedLlm');
    const meta = document.getElementById('localLlmSelectedMeta');
    if (!select || !btn || !meta) return;

    const selected = cachedLocalLlmModels.find(m => m.path === select.value);
    if (!selected) {
        btn.disabled = true;
        btn.className = 'btn btn-outline model-load-btn';
        btn.textContent = 'Load Model';
        meta.innerHTML = '<span style="color: var(--text-muted);">No model selected.</span>';
        return;
    }

    const gb = (selected.sizeBytes / (1024 * 1024 * 1024)).toFixed(2);
    const parts = (selected.path || '').split(/[\\/]/);
    const shortPath = parts.length > 2 ? `...\\${parts[parts.length - 2]}\\${parts[parts.length - 1]}` : selected.path;

    meta.className = `model-meta-strip ${selected.isActive ? 'active' : ''}`;
    meta.innerHTML = `
        <span class="model-meta-pill ${selected.isActive ? 'live' : ''}">${selected.isActive ? `🟢 Active (${escapeHtml(cachedLocalLlmEngine)})` : '⚪ Ready to Load'}</span>
        <span class="model-meta-pill">${gb} GB</span>
        <span class="model-meta-pill">${escapeHtml(selected.source)}</span>
        <span class="model-meta-path" title="${escapeAttr(selected.path)}">${escapeHtml(shortPath)}</span>
    `;

    if (selected.isActive) {
        btn.disabled = true;
        btn.className = 'btn btn-outline model-load-btn';
        btn.textContent = '🟢 Active';
    } else {
        btn.disabled = false;
        btn.className = 'btn btn-primary model-load-btn';
        btn.textContent = '🚀 Load Model';
    }
}

async function loadSelectedLocalLlmModel() {
    const select = document.getElementById('localLlmModelSelect');
    const btn = document.getElementById('btnLoadSelectedLlm');
    if (!select) return;
    const selected = cachedLocalLlmModels.find(m => m.path === select.value);
    if (!selected || selected.isActive) return;

    if (btn) {
        btn.disabled = true;
        btn.textContent = '⏳ Loading...';
    }
    try {
        await selectLocalLlmModel(selected.path, selected.name);
    } finally {
        updateSelectedLlmPreview();
    }
}

async function selectLocalLlmModel(modelPath, modelName) {
    showToast(`Loading ${modelName} locally…`, 'info', 2500);
    try {
        const resp = await fetch('/api/models/select', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ modelPath })
        });
        const data = await resp.json();
        if (resp.ok && data.ok) {
            showToast(data.message || `Hot-swapped to ${modelName}`, 'success');
        } else {
            showToast(data.error || data.message || `Failed to load ${modelName}.`, 'error');
        }
        await loadLocalLlmModels();
        await checkHealth();
    } catch (e) {
        showToast('Model switch error: ' + e.message, 'error');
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
            ? (vaultState.isLocked ? '🔒 <strong>Locked</strong>' : '🛡️ <strong>PIN Configured</strong> — click Lock Now anytime to protect private data.')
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
    if (nw.trim().length < 4) { showToast('PIN must be at least 4 characters.', 'error'); return; }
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
        showToast('Privacy Vault PIN saved!', 'success');
    } else {
        showToast(data.error || 'Could not save PIN.', 'error');
    }
}

async function executeLockVault(pin) {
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
        showToast(data.error || 'Failed to lock vault.', 'error');
    }
}

async function quickLockVault() {
    if (!vaultState.hasPin) {
        openPromptModal({
            title: '🔐 Set Privacy Vault PIN',
            label: 'Enter a PIN (4+ characters) to lock Sanctuary:',
            placeholder: 'e.g. 1234',
            isPassword: true,
            confirmLabel: '🔒 Arm & Lock',
            onConfirm: async (pin) => {
                if (!pin || pin.trim().length < 4) {
                    showToast('PIN must be at least 4 characters.', 'error');
                    return;
                }
                await executeLockVault(pin.trim());
            }
        });
        return;
    }
    await executeLockVault(null);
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
        showToast('Sanctuary unlocked.', 'success');
    } else {
        if (err) err.textContent = data.error || 'Incorrect PIN.';
    }
}

async function clearVaultPin() {
    const curEl = document.getElementById('vaultPinCurrent');
    const curVal = curEl?.value.trim() || '';
    const doClear = async (pin) => {
        if (!pin) return;
        const resp = await fetch('/api/vault/clear-pin', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ pin })
        });
        const data = await resp.json();
        if (data.ok) {
            if (curEl) curEl.value = '';
            await checkVaultStatus();
            await checkHealth();
            showToast('Privacy PIN removed.', 'success');
        } else {
            showToast(data.error || 'Incorrect PIN.', 'error');
        }
    };

    if (curVal) {
        await doClear(curVal);
    } else {
        openPromptModal({
            title: 'Remove Privacy PIN',
            label: 'Confirm your current PIN to disable vault lock:',
            isPassword: true,
            confirmLabel: 'Remove PIN',
            onConfirm: doClear
        });
    }
}

// ── Inline Fantasy Matrix Tab ──────────────────────────────────────────────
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
    const render = (id, items, selected, fmt, onPick) => {
        const c = document.getElementById(id);
        if (!c || !items) return;
        c.innerHTML = '';
        items.forEach(item => {
            const div = document.createElement('div');
            div.className = `chip ${item.id === selected ? 'active-chip' : ''}`;
            div.innerHTML = fmt(item);
            div.onclick = () => { onPick(item.id); renderMatrixChips(); };
            c.appendChild(div);
        });
    };

    render('matrixSpeciesChips', matrixData.species, selectedSpecies, sp => `${sp.icon} ${escapeHtml(sp.name)}`, id => { selectedSpecies = id; });
    render('matrixBodyChips', matrixData.bodyTypes, selectedBodyType, bt => `✨ ${escapeHtml(bt.name)}`, id => { selectedBodyType = id; });
    render('matrixDynamicChips', matrixData.dynamics, selectedDynamic, d => `💖 ${escapeHtml(d.name)}`, id => { selectedDynamic = id; });
    render('matrixScenarioChips', matrixData.scenarios, selectedScenario, s => `🎬 ${escapeHtml(s.title)} (${escapeHtml(s.category)})`, id => { selectedScenario = id; });
    render('matrixWardrobeChips', matrixData.wardrobes, selectedWardrobe, w => `👗 ${escapeHtml(w.name)}`, id => { selectedWardrobe = id; });
}

async function buildFantasyFromMatrix() {
    const btn = document.getElementById('btnBuildMatrix');
    const customName = document.getElementById('matrixCustomName')?.value.trim() || '';
    if (btn) { btn.disabled = true; btn.textContent = '⏳ Manifesting…'; }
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
                customName
            })
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (data.ok && data.card) {
            await loadCards();
            selectCompanion(data.card);
            document.querySelector('[data-tab="chat"]')?.click();
            showToast(`Manifested ${data.card.name}!`, 'success');
        } else {
            showToast(data.error || 'Error building fantasy.', 'error');
        }
    } catch (e) {
        showToast('Network error: ' + e.message, 'error');
    } finally {
        if (btn) { btn.disabled = false; btn.textContent = '🚀 Manifest & Chat'; }
    }
}

async function randomizeFantasyMatrix() {
    showToast('Rolling random companion…', 'info', 2000);
    try {
        const resp = await fetch('/api/fantasy-matrix/randomize', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' }
        });
        if (resp.status === 423) { showVaultLockOverlay(); return; }
        const data = await resp.json();
        if (data.ok && data.card) {
            await loadCards();
            selectCompanion(data.card);
            document.querySelector('[data-tab="chat"]')?.click();
            showToast(`Rolled ${data.card.name}!`, 'success');
        }
    } catch (e) {
        showToast('Randomize error: ' + e.message, 'error');
    }
}

// ── Drag & Drop Card Import ────────────────────────────────────────────────
function setupDropZone() {
    const dropZone = document.getElementById('cardDropZone');
    if (!dropZone) return;
    ['dragenter', 'dragover'].forEach(evt => {
        dropZone.addEventListener(evt, (e) => {
            e.preventDefault();
            e.stopPropagation();
            dropZone.classList.add('drag-active');
        });
    });
    ['dragleave', 'drop'].forEach(evt => {
        dropZone.addEventListener(evt, (e) => {
            e.preventDefault();
            e.stopPropagation();
            dropZone.classList.remove('drag-active');
        });
    });
    dropZone.addEventListener('drop', (e) => {
        const files = e.dataTransfer?.files;
        if (files && files.length > 0) handleCardFileUpload(files);
    });
}

// ── Escaping Utilities ─────────────────────────────────────────────────────
function escapeHtml(str) {
    if (str === null || str === undefined) return '';
    return String(str).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

function escapeAttr(str) {
    if (str === null || str === undefined) return '';
    return String(str).replace(/'/g, "\\'").replace(/"/g, '&quot;').replace(/\n/g, ' ');
}

// ── Sovereign Model Hub (huggingface.co/haven-ai-companion & ssfdre38) ─────
let cachedHubCatalog = [];
let hubCategoryFilter = 'all';
let hubDownloadPollTimer = null;
const hubCompletedJobIds = new Set();

function formatBytesHuman(bytes) {
    const n = Number(bytes) || 0;
    if (n <= 0) return 'Unknown size';
    if (n >= 1073741824) return (n / 1073741824).toFixed(2) + ' GB';
    if (n >= 1048576) return (n / 1048576).toFixed(1) + ' MB';
    if (n >= 1024) return (n / 1024).toFixed(1) + ' KB';
    return n + ' B';
}

function openModelHubForCategory(cat) {
    switchTab('settings');
    setHubCategory(cat || 'all');
    setTimeout(() => {
        document.getElementById('sovereignModelHubCard')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }, 120);
}

function setHubCategory(cat) {
    hubCategoryFilter = cat || 'all';
    document.querySelectorAll('.hub-cat-btn').forEach(btn => {
        const active = btn.dataset.hubCat === hubCategoryFilter;
        btn.classList.toggle('btn-primary', active);
        btn.classList.toggle('btn-outline', !active);
    });
    renderSovereignModelHub();
}

async function loadSovereignModelHub(forceRefresh = false) {
    const badge = document.getElementById('hubModelCountBadge');
    const grid = document.getElementById('hubCatalogGrid');
    if (!grid) return;
    if (forceRefresh && badge) badge.textContent = 'Syncing HF…';

    try {
        const url = `/api/models/catalog?live=true${forceRefresh ? '&refresh=true' : ''}`;
        const resp = await fetch(url);
        if (!resp.ok) throw new Error(`HTTP ${resp.status}`);
        const data = await resp.json();
        cachedHubCatalog = data.models || [];
        if (badge) {
            const liveTag = data.syncedLive ? ' · HF Live' : ' · Curated';
            badge.textContent = `${cachedHubCatalog.length} models${liveTag}`;
        }
        renderSovereignModelHub();
    } catch (e) {
        if (badge) badge.textContent = 'Offline';
        grid.innerHTML = `<div style="color:#fda4af;font-size:12.5px;">Could not load model catalog: ${escapeHtml(e.message)}</div>`;
    }
}

function renderSovereignModelHub() {
    const grid = document.getElementById('hubCatalogGrid');
    if (!grid) return;
    const q = (document.getElementById('hubSearchInput')?.value || '').trim().toLowerCase();

    const items = cachedHubCatalog.filter(m => {
        if (hubCategoryFilter !== 'all' && m.category !== hubCategoryFilter) return false;
        if (!q) return true;
        return (m.name || '').toLowerCase().includes(q) ||
               (m.fileName || '').toLowerCase().includes(q) ||
               (m.repo || '').toLowerCase().includes(q) ||
               (m.description || '').toLowerCase().includes(q);
    });

    if (items.length === 0) {
        grid.innerHTML = '<div style="color:var(--text-muted);font-size:12.5px;padding:12px;">No matching models in this category.</div>';
        return;
    }

    grid.innerHTML = '';
    items.forEach(m => {
        const catIcon = m.category === 'diffusion' ? '🎨' : (m.category === 'lora' ? '✨' : '🤖');
        const card = document.createElement('div');
        card.style.cssText = 'padding:12px;border-radius:12px;background:rgba(15,23,42,0.62);border:1px solid rgba(148,163,184,0.16);display:flex;flex-direction:column;gap:8px;justify-content:space-between;';
        if (m.recommended) card.style.borderColor = 'rgba(56,189,248,0.42)';

        const badgeHtml = m.installed
            ? '<span style="padding:2px 8px;border-radius:999px;font-size:11px;font-weight:700;background:rgba(16,185,129,0.18);color:#6ee7b7;border:1px solid rgba(16,185,129,0.38);">Installed ✓</span>'
            : (m.badge ? `<span style="padding:2px 8px;border-radius:999px;font-size:11px;font-weight:600;background:rgba(139,92,246,0.16);color:#c4b5fd;border:1px solid rgba(139,92,246,0.32);">${escapeHtml(m.badge)}</span>` : '');

        card.innerHTML = `
            <div>
                <div style="display:flex;justify-content:space-between;align-items:flex-start;gap:8px;margin-bottom:4px;">
                    <div style="font-weight:700;font-size:13.5px;color:#f8fafc;line-height:1.25;">${catIcon} ${escapeHtml(m.name)}</div>
                    ${badgeHtml}
                </div>
                <div style="font-size:11.5px;color:#94a3b8;font-family:monospace;word-break:break-all;margin-bottom:6px;">${escapeHtml(m.fileName)}</div>
                <div style="font-size:12px;color:#cbd5e1;line-height:1.45;">${escapeHtml(m.description)}</div>
            </div>
            <div style="display:flex;justify-content:space-between;align-items:center;gap:8px;padding-top:8px;border-top:1px solid rgba(148,163,184,0.12);flex-wrap:wrap;">
                <div style="font-size:11.5px;color:#7dd3fc;font-weight:600;">${escapeHtml(formatBytesHuman(m.sizeBytes))} · <a href="${escapeAttr(m.repoUrl)}" target="_blank" rel="noopener" style="color:#94a3b8;text-decoration:underline;">${escapeHtml(m.author)} ↗</a></div>
                <button class="btn ${m.installed ? 'btn-outline' : 'btn-primary'}" style="padding:5px 11px;font-size:12px;" data-dl-btn="1">${m.installed ? '↻ Re-Download' : '⬇ Download'}</button>
            </div>
        `;
        const btn = card.querySelector('[data-dl-btn]');
        btn.addEventListener('click', () => startCatalogModelDownload(m));
        grid.appendChild(card);
    });
}

async function startCatalogModelDownload(m) {
    try {
        const resp = await fetch('/api/models/download', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ url: m.downloadUrl, category: m.category, fileName: m.fileName })
        });
        const data = await resp.json();
        if (!resp.ok || !data.ok) {
            showToast(data.error || 'Download could not start.', 'error');
            return;
        }
        showToast(`Downloading ${m.fileName} into HavenSuite/models/${m.category}…`, 'info', 3500);
        pollModelDownloads();
    } catch (e) {
        showToast('Download error: ' + e.message, 'error');
    }
}

async function startCustomModelDownload() {
    const urlInput = document.getElementById('customModelUrl');
    const catSelect = document.getElementById('customModelCategory');
    const url = (urlInput?.value || '').trim();
    const category = catSelect?.value || 'llm';
    if (!url) {
        showToast('Paste a direct HTTPS HuggingFace .gguf or .safetensors URL first.', 'error');
        return;
    }
    try {
        const resp = await fetch('/api/models/download', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ url, category })
        });
        const data = await resp.json();
        if (!resp.ok || !data.ok) {
            showToast(data.error || 'Download failed to start.', 'error');
            return;
        }
        if (urlInput) urlInput.value = '';
        showToast(`Started download: ${data.job?.fileName || 'model'}`, 'info', 3500);
        pollModelDownloads();
    } catch (e) {
        showToast('Download error: ' + e.message, 'error');
    }
}

async function cancelModelDownload(jobId) {
    try {
        await fetch(`/api/models/downloads/${encodeURIComponent(jobId)}/cancel`, { method: 'POST' });
        showToast('Download cancelled.', 'info');
        pollModelDownloads();
    } catch {}
}

async function pollModelDownloads() {
    const box = document.getElementById('hubDownloadsBox');
    if (!box) return;
    try {
        const resp = await fetch('/api/models/downloads');
        if (!resp.ok) return;
        const data = await resp.json();
        const jobs = data.jobs || [];
        const activeOrRecent = jobs.filter(j => j.status === 'starting' || j.status === 'downloading' || j.status === 'failed' || j.status === 'completed').slice(0, 5);

        if (activeOrRecent.length === 0) {
            box.style.display = 'none';
            if (hubDownloadPollTimer) { clearTimeout(hubDownloadPollTimer); hubDownloadPollTimer = null; }
            return;
        }

        let anyActive = false;
        let newlyCompleted = false;
        box.style.display = 'block';
        box.innerHTML = '';

        activeOrRecent.forEach(j => {
            if (j.status === 'starting' || j.status === 'downloading') anyActive = true;
            if (j.status === 'completed' && !hubCompletedJobIds.has(j.id)) {
                hubCompletedJobIds.add(j.id);
                newlyCompleted = true;
            }
            const pct = j.totalBytes > 0 ? Math.min(100, j.percent || 0) : (j.status === 'completed' ? 100 : 0);
            const speed = j.speedBytesPerSec > 0 ? ` · ${(j.speedBytesPerSec / 1048576).toFixed(1)} MB/s` : '';
            const row = document.createElement('div');
            row.style.cssText = 'margin-bottom:8px;padding-bottom:8px;border-bottom:1px solid rgba(148,163,184,0.12);';
            row.innerHTML = `
                <div style="display:flex;justify-content:space-between;align-items:center;gap:8px;font-size:12.5px;margin-bottom:4px;">
                    <span><strong>${escapeHtml(j.fileName)}</strong> <span style="color:#94a3b8;">(${escapeHtml(j.category)})</span></span>
                    <span style="color:${j.status === 'failed' ? '#fda4af' : (j.status === 'completed' ? '#6ee7b7' : '#7dd3fc')};font-weight:600;">
                        ${j.status === 'downloading' ? `${pct.toFixed(1)}% · ${escapeHtml(formatBytesHuman(j.bytesDownloaded))} / ${escapeHtml(formatBytesHuman(j.totalBytes))}${speed}` : escapeHtml(j.status.toUpperCase())}
                    </span>
                </div>
                <div style="height:6px;border-radius:999px;background:rgba(148,163,184,0.16);overflow:hidden;">
                    <div style="height:100%;width:${pct}%;background:${j.status === 'failed' ? '#fb7185' : (j.status === 'completed' ? '#10b981' : 'linear-gradient(90deg,#38bdf8,#a855f7)')};transition:width 0.3s;"></div>
                </div>
                ${j.error ? `<div style="font-size:11.5px;color:#fda4af;margin-top:4px;">${escapeHtml(j.error)}</div>` : ''}
            `;
            if (j.status === 'starting' || j.status === 'downloading') {
                const cancelBtn = document.createElement('button');
                cancelBtn.className = 'btn btn-danger-outline';
                cancelBtn.style.cssText = 'margin-top:6px;padding:3px 9px;font-size:11px;';
                cancelBtn.textContent = 'Cancel';
                cancelBtn.onclick = () => cancelModelDownload(j.id);
                row.appendChild(cancelBtn);
            }
            box.appendChild(row);
        });

        if (newlyCompleted) {
            showToast('Model download complete! Ready to load.', 'success', 4000);
            loadLocalLlmModels();
            loadInstalledLoras();
            loadSovereignModelHub(false);
            checkHealth();
        }

        if (hubDownloadPollTimer) clearTimeout(hubDownloadPollTimer);
        if (anyActive) {
            hubDownloadPollTimer = setTimeout(pollModelDownloads, 1500);
        }
    } catch {}
}
