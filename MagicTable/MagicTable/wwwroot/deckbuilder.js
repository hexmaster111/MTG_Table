// Deck builder, shared by the phone (full screen) and the table (inside a seat, rotated with it).
//
//   const builder = openDeckBuilder(hostElement, { deckUuid, format, keyboard, draftKey, onSaved, onClose });
//
// deckUuid: edit a saved deck (omit for a new one). format: lobby GameFormat, for copy-limit/legality hints.
// keyboard: show an on-screen keyboard (the table: the OS keyboard doesn't rotate for the far side).
// draftKey: keep the deck in progress in localStorage under this key (one per builder: the phone, each table seat),
// so a page refresh doesn't lose it. While the builder is open the draft says so (open: true): the page reopens it
// on load. Unsaved changes are restored the next time the builder opens on the same deck; the Close button
// (after "close without saving?") throws them away.

import { esc, getJson, postJson, putJson } from '/common.js';
import { attachKeyboard } from '/keyboard.js';

export const thumb = (artUuid, back = false) => `/art/V1/thumb/${artUuid}${back ? '/back' : ''}`;

const PAGE = 40;
const COLORS = ['W', 'U', 'B', 'R', 'G', 'C'];
const FILTER_TYPES = ['Creature', 'Instant', 'Sorcery', 'Artifact', 'Enchantment', 'Planeswalker', 'Land'];
const GROUP_ORDER = ['Creature', 'Planeswalker', 'Battle', 'Instant', 'Sorcery', 'Artifact', 'Enchantment', 'Land', 'Other', 'Unknown'];
const FORMAT = {
    Commander: { size: 100, copies: 1 },
    Standard: { size: 60, copies: 4 },
};

// {2}{U}{U} -> mana symbols
export function manaHtml(text) {
    return esc(text).replace(/\{([^}]+)\}/g, (_, sym) => {
        const color = sym.match(/[WUBRGC]/)?.[0] ?? 'N';
        return `<i class="pip pip-${color}">${sym.replace('/', '')}</i>`;
    });
}

function groupOf(card) {
    if (!card) return 'Unknown';
    const front = card.type.split(' // ')[0];
    if (front.includes('Land')) return 'Land';
    return GROUP_ORDER.find(t => front.includes(t)) ?? 'Other';
}

const draftStorageKey = key => `deckDraft:${key}`;

/** The saved draft for `key`: { deckUuid, name, entries, dirty, open }, or null. */
export function loadDraft(key) {
    try {
        return key ? JSON.parse(localStorage.getItem(draftStorageKey(key))) : null;
    } catch {
        return null;
    }
}

export function openDeckBuilder(host, { deckUuid = null, format = 'Commander', keyboard = false, draftKey = null, onSaved, onClose } = {}) {
    const rules = FORMAT[format] ?? FORMAT.Commander;
    // Unsaved changes to some other deck: go back to those unless the player really wants them gone.
    let draft = loadDraft(draftKey);
    if (draft?.dirty && (draft.deckUuid ?? null) !== (deckUuid ?? null)) {
        if (confirm(`You have unsaved changes to ${draft.name ? `"${draft.name}"` : 'a new deck'}. Go back to them?\n\nCancel throws them away.`))
            deckUuid = draft.deckUuid ?? null;
        else draft = null;
    }
    if (!draft?.dirty || (draft.deckUuid ?? null) !== (deckUuid ?? null)) draft = null;
    const st = {
        deckUuid,
        entries: [], // { name, count, artUuid, card }; the same card can appear once per art
        dirty: false,
        q: '', colors: new Set(), types: new Set(),
        results: [], total: 0, searching: false, seq: 0,
        tab: 'search',
        preview: null, // { card, artUuid, back, printings, showPrintings, from: 'results'|'deck', pos, loadingMore }
    };
    const printingsCache = new Map();

    host.hidden = false;
    host.innerHTML = `
<div class="db" data-view="search">
    <header class="db-head">
        <input class="db-name" placeholder="Deck name" maxlength="60" ${keyboard ? 'inputmode="none"' : ''}>
        <span class="db-saved muted"></span>
        <button data-act="save" class="primary">Save</button>
        <button data-act="save-copy" hidden>Save copy</button>
        <button data-act="close">Close</button>
    </header>
    <nav class="db-tabs">
        <button data-tab="search">Search</button>
        <button data-tab="deck">Deck <span class="db-tab-count"></span></button>
    </nav>
    <div class="db-body">
        <section class="db-search">
            <input class="db-q" type="search" placeholder="Search name or text, t:creature mv<=3 id:wu s:dmu a:mschf"
                   autocomplete="off" ${keyboard ? 'inputmode="none"' : ''}>
            <div class="db-filters">
                ${COLORS.map(c => `<button data-color="${c}" title="Color identity"><i class="pip pip-${c}">${c}</i></button>`).join('')}
                ${FILTER_TYPES.map(t => `<button data-type="${t}">${t}</button>`).join('')}
            </div>
            <div class="db-found muted"></div>
            <div class="db-results"></div>
        </section>
        <section class="db-deck">
            <div class="db-stats"></div>
            <div class="db-list"></div>
        </section>
    </div>
    <div class="db-preview" hidden></div>
    <div class="db-kb" hidden></div>
</div>`;

    const root = host.querySelector('.db');
    const q = sel => root.querySelector(sel);
    const nameInput = q('.db-name'), searchInput = q('.db-q');

    // ---- Deck edits ----

    const total = () => st.entries.reduce((n, e) => n + e.count, 0);
    const countOf = name => st.entries.filter(e => e.name === name).reduce((n, e) => n + e.count, 0);
    const findEntry = (name, artUuid) => st.entries.find(e => e.name === name && (!artUuid || e.artUuid === artUuid));

    function change(card, artUuid, delta) {
        let entry = findEntry(card.name, artUuid);
        if (!entry) {
            if (delta < 0) return;
            entry = { name: card.name, count: 0, artUuid: artUuid ?? card.artUuid, card };
            st.entries.push(entry);
        }
        entry.count += delta;
        if (entry.count <= 0) st.entries.splice(st.entries.indexOf(entry), 1);
        edited();
    }

    function setArt(card, fromArt, toArt) {
        const entry = findEntry(card.name, fromArt);
        if (entry && fromArt !== toArt) {
            const other = findEntry(card.name, toArt);
            if (other) {
                other.count += entry.count;
                st.entries.splice(st.entries.indexOf(entry), 1);
            } else {
                entry.artUuid = toArt;
            }
            edited();
        }
    }

    function edited() {
        st.dirty = true;
        q('.db-saved').textContent = '';
        renderDeck();
        renderBadges();
        renderPreview();
        saveDraft();
    }

    // ---- Draft (see the top of the file) ----

    function saveDraft(open = true) {
        if (!draftKey) return;
        try {
            localStorage.setItem(draftStorageKey(draftKey), JSON.stringify({
                deckUuid: st.deckUuid, name: nameInput.value, open, dirty: st.dirty,
                entries: st.dirty ? st.entries : [], // a saved deck is reloaded from the server
            }));
        } catch { /* storage full or blocked: carry on without a draft */ }
    }

    const clearDraft = () => draftKey && localStorage.removeItem(draftStorageKey(draftKey));

    // ---- Search ----

    let timer;

    function search(more = false) {
        clearTimeout(timer);
        timer = setTimeout(async () => {
            const seq = ++st.seq;
            st.searching = true;
            const params = new URLSearchParams({
                q: st.q,
                colors: [...st.colors].join(''),
                types: [...st.types].join(','),
                offset: more ? st.results.length : 0,
                limit: PAGE,
            });
            let ok = false;
            try {
                const res = await getJson(`/api/V1/cards/search?${params}`);
                if (seq !== st.seq) return;
                st.results = more ? st.results.concat(res.cards) : res.cards;
                st.total = res.total;
                if (!more) q('.db-results').scrollTop = 0;
                ok = true;
            } finally {
                if (seq === st.seq) st.searching = false;
                // "Next" ran off the end of the loaded results: carry on to the first new card.
                const p = st.preview;
                if (more && p?.loadingMore) {
                    p.loadingMore = false;
                    ok ? step(+1) : renderPreview();
                }
            }
            renderResults();
        }, more ? 0 : 200);
    }

    // ---- Render ----

    function renderHeader() {
        q('[data-act="save-copy"]').hidden = !st.deckUuid;
        q('.db-tab-count').textContent = `(${total()})`;
        root.dataset.view = st.tab;
        root.querySelectorAll('.db-tabs [data-tab]').forEach(b => b.classList.toggle('active', b.dataset.tab === st.tab));
    }

    function renderResults() {
        q('.db-found').textContent = st.total === 0 ? 'No cards match.'
            : `${st.total.toLocaleString()} card${st.total === 1 ? '' : 's'}${st.q || st.colors.size || st.types.size ? '' : ' · most played first'}`;
        q('.db-results').innerHTML = st.results.map((c, i) => `
            <div class="db-card" data-result="${i}" data-name="${esc(c.name)}">
                <span class="db-card-name">${esc(c.name)}</span>
                <img loading="lazy" src="${thumb(c.artUuid)}" alt="" onerror="this.remove()">
                <span class="db-badge"></span>
                <button class="db-add" data-add="${i}" aria-label="Add ${esc(c.name)}">+</button>
            </div>`).join('')
            + (st.results.length < st.total ? '<button class="db-more" data-act="more">More cards</button>' : '');
        renderBadges();
    }

    function renderBadges() {
        root.querySelectorAll('.db-results .db-card').forEach(el => {
            const n = countOf(st.results[+el.dataset.result]?.name);
            const badge = el.querySelector('.db-badge');
            badge.textContent = n || '';
            badge.hidden = !n;
        });
    }

    function problems(entry) {
        const c = entry.card;
        if (!c) return 'Unknown card';
        const out = [];
        const legality = c.legal[format.toLowerCase()];
        if (legality !== 'Legal') out.push(`${legality ?? 'Not legal'} in ${format}`);
        if (!c.unlimited && countOf(c.name) > rules.copies) out.push(`More than ${rules.copies} cop${rules.copies === 1 ? 'y' : 'ies'}`);
        return out.join(' · ');
    }

    // Entry indexes grouped by type, then by mana value and name: the order the deck list shows.
    function deckGroups() {
        const groups = new Map(GROUP_ORDER.map(g => [g, []]));
        st.entries.forEach((e, i) => groups.get(groupOf(e.card)).push(i));
        for (const idx of groups.values())
            idx.sort((a, b) => (st.entries[a].card?.manaValue ?? 0) - (st.entries[b].card?.manaValue ?? 0)
                || st.entries[a].name.localeCompare(st.entries[b].name));
        return groups;
    }

    function renderDeck() {
        renderHeader();
        const n = total();
        const nonLand = st.entries.filter(e => groupOf(e.card) !== 'Land');
        const curve = Array(8).fill(0);
        for (const e of nonLand) curve[Math.min(7, Math.floor(e.card?.manaValue ?? 0))] += e.count;
        const peak = Math.max(1, ...curve);
        const lands = n - nonLand.reduce((s, e) => s + e.count, 0);

        q('.db-stats').innerHTML = `
            <div class="db-total ${n === rules.size ? 'good' : ''}"><b>${n}</b> / ${rules.size} cards · ${lands} land${lands === 1 ? '' : 's'}</div>
            <div class="db-curve" title="Mana curve (non-land)">
                ${curve.map((c, mv) => `<div><span style="height:${(c / peak) * 100}%"></span><small>${mv === 7 ? '7+' : mv}</small><em>${c || ''}</em></div>`).join('')}
            </div>`;

        if (!st.entries.length) {
            q('.db-list').innerHTML = `<p class="muted">Tap a card to look at it, or + to add it.</p>`;
            return;
        }

        q('.db-list').innerHTML = [...deckGroups()].filter(([, idx]) => idx.length).map(([group, idx]) => {
            const count = idx.reduce((s, i) => s + st.entries[i].count, 0);
            return `<h4>${group} (${count})</h4>` + idx.map(i => {
                const e = st.entries[i];
                const issue = problems(e);
                return `<div class="db-row ${issue ? 'warn' : ''}" data-entry="${i}" title="${esc(issue)}">
                    <button data-act="dec" aria-label="Remove one">−</button>
                    <b>${e.count}</b>
                    <button data-act="inc" aria-label="Add one">+</button>
                    <span class="db-row-name" data-act="open">${esc(e.name)}${issue ? ' ⚠' : ''}</span>
                    <span class="db-row-cost">${manaHtml(e.card?.manaCost?.split(' // ')[0])}</span>
                </div>`;
            }).join('');
        }).join('');
    }

    function renderPreview() {
        const box = q('.db-preview');
        const p = st.preview;
        box.hidden = !p;
        if (!p) return;
        const c = p.card;
        const here = findEntry(c.name, p.artUuid)?.count ?? 0;
        const all = countOf(c.name);
        const stats = [c.power != null && `${c.power}/${c.toughness}`, c.loyalty != null && `Loyalty ${c.loyalty}`].filter(Boolean);
        const issue = all ? problems({ card: c }) : (c.legal[format.toLowerCase()] === 'Legal' ? '' : `Not legal in ${format}`);
        const nav = previewNav(p);

        // Re-rendering replaces the art strip and text; keep where the player had scrolled to.
        const stripScroll = box.querySelector('.db-printings')?.scrollLeft ?? 0;
        const hadArts = !!box.querySelector('.db-printings [data-art]');
        const descScroll = box.querySelector('.db-preview-desc')?.scrollTop ?? 0;
        const boxScroll = box.scrollTop;
        const focused = box.contains(document.activeElement) && document.activeElement.dataset.act;

        box.innerHTML = `
        <div class="db-preview-inner">
            <div class="db-preview-art">
                <img src="${thumb(p.artUuid, p.back)}" alt="${esc(c.name)}">
                <div class="db-nav">
                    <button data-act="prev" aria-label="Previous card" ${nav.prev < 0 ? 'disabled' : ''}>‹ Prev</button>
                    <span class="muted">${nav.i < 0 ? '–' : nav.i + 1} / ${nav.of}</span>
                    ${c.doubleFaced ? `<button data-act="flip">Flip ↻</button>` : ''}
                    <button data-act="next" aria-label="Next card" ${nav.hasNext ? '' : 'disabled'}>${p.loadingMore ? 'Loading…' : 'Next ›'}</button>
                </div>
            </div>
            <div class="db-preview-info">
                <div class="db-preview-desc">
                    <h3>${esc(c.name)} <span class="db-cost">${manaHtml(c.manaCost)}</span></h3>
                    <div class="muted">${esc(c.type)}</div>
                    <p class="db-text">${manaHtml(c.text ?? '').replace(/\n/g, '<br>')}</p>
                    ${stats.length ? `<div>${stats.join(' · ')}</div>` : ''}
                    ${issue ? `<div class="db-warn">⚠ ${esc(issue)}</div>` : ''}
                </div>
                ${p.showPrintings ? `<div class="db-printings">${(p.printings ?? []).map(pr => `
                    <button data-art="${pr.artUuid}" class="${pr.artUuid === p.artUuid ? 'selected' : ''}" title="${esc(pr.setName)} #${esc(pr.number)}${pr.artist ? ` · art by ${esc(pr.artist)}` : ''}">
                        <img loading="lazy" src="${thumb(pr.artUuid)}" alt=""><span>${esc(pr.setCode)} ${esc(pr.number)}</span>
                    </button>`).join('') || '<span class="muted">Loading…</span>'}</div>` : ''}
                <div class="db-preview-controls">
                    <div class="db-qty">
                        <button data-act="preview-dec" ${here ? '' : 'disabled'}>−</button>
                        <b>${here}</b>
                        <button data-act="preview-inc" class="primary">+ Add</button>
                        ${all !== here ? `<span class="muted">(${all} total)</span>` : ''}
                    </div>
                    <button data-act="printings" ${c.printingCount > 1 ? '' : 'disabled'}>${c.printingCount <= 1 ? 'Only one art'
                        : p.showPrintings ? 'Hide arts' : `Change art (${c.printingCount})`}</button>
                    <button data-act="close-preview">Done</button>
                </div>
            </div>
        </div>`;

        const strip = box.querySelector('.db-printings');
        // The arts just appeared: start with the chosen one in the middle. (offsetLeft, not screen
        // positions: on the table the builder may be rotated.)
        const chosen = strip?.querySelector('.selected');
        if (strip) strip.scrollLeft = !hadArts && chosen ? chosen.offsetLeft - (strip.clientWidth - chosen.offsetWidth) / 2 : stripScroll;
        box.querySelector('.db-preview-desc').scrollTop = descScroll;
        box.scrollTop = boxScroll;
        if (focused) box.querySelector(`[data-act="${focused}"]:not(:disabled)`)?.focus({ preventScroll: true });
    }

    // from: which list Prev/Next steps through, the search results or the deck (in list order); pos: index in it.
    function openPreview(card, artUuid, from, pos = 0) {
        st.preview = { card, artUuid: artUuid ?? findEntry(card.name)?.artUuid ?? card.artUuid, back: false, showPrintings: false, from, pos };
        q('.db-preview').innerHTML = ''; // a new card starts scrolled to the top
        renderPreview();
    }

    const deckCards = () => [...deckGroups().values()].flat().map(i => st.entries[i]).filter(e => e.card);

    // Where the previewed card sits in its list. The deck can change under the preview (a card removed,
    // re-sorted), so look it up again each time; a card no longer in the deck keeps its old slot.
    function previewNav(p) {
        const list = p.from === 'deck' ? deckCards() : st.results;
        const i = p.from === 'deck' ? list.findIndex(e => e.name === p.card.name && e.artUuid === p.artUuid) : p.pos;
        if (i >= 0) p.pos = i;
        const next = i >= 0 ? i + 1 : p.pos;
        const more = p.from === 'results' && st.results.length < st.total;
        return {
            list, i, next,
            prev: (i >= 0 ? i : p.pos) - 1,
            hasNext: next < list.length || more,
            of: p.from === 'deck' ? list.length : st.total,
        };
    }

    function step(delta) {
        const p = st.preview;
        if (!p || p.loadingMore) return;
        const { list, prev, next } = previewNav(p);
        const to = delta < 0 ? prev : next;
        if (to < 0) return;
        if (to >= list.length) {
            if (p.from === 'results' && st.results.length < st.total) {
                p.loadingMore = true;
                renderPreview();
                search(true);
            }
            return;
        }
        const item = list[to];
        const hadFocus = q('.db-preview').contains(document.activeElement);
        if (p.from === 'deck') openPreview(item.card, item.artUuid, 'deck', to);
        else openPreview(item, null, 'results', to);
        // Keep focus on the button so tapping it (or the arrow keys) keeps stepping.
        if (hadFocus) q(`.db-preview [data-act="${delta < 0 ? 'prev' : 'next'}"]:not(:disabled)`)?.focus({ preventScroll: true });
    }

    async function showPrintings() {
        const p = st.preview;
        p.showPrintings = !p.showPrintings;
        renderPreview();
        if (!p.showPrintings || p.printings) return;
        const name = p.card.name;
        if (!printingsCache.has(name)) printingsCache.set(name, await getJson(`/api/V1/cards/printings?${new URLSearchParams({ name })}`));
        if (st.preview === p) {
            p.printings = printingsCache.get(name);
            renderPreview();
        }
    }

    // ---- On-screen keyboard (table) ----

    if (keyboard)
        attachKeyboard(root, q('.db-kb'), {
            isTarget: el => el === nameInput || el === searchInput,
            symbols: [':', '<', '>', '=', '"'], // search syntax
            autoShift: el => el === nameInput && !nameInput.value,
        });

    // ---- Events ----

    searchInput.addEventListener('input', () => {
        st.q = searchInput.value.trim();
        search();
    });
    searchInput.addEventListener('keydown', e => e.key === 'Enter' && searchInput.blur());
    nameInput.addEventListener('input', () => {
        st.dirty = true;
        q('.db-saved').textContent = '';
        saveDraft();
    });

    root.addEventListener('click', e => {
        const t = e.target;
        const resultEl = t.closest('[data-result]');
        const result = resultEl && st.results[+resultEl.dataset.result];
        const entryEl = t.closest('[data-entry]');
        const entry = entryEl && st.entries[+entryEl.dataset.entry];
        const act = t.closest('[data-act]')?.dataset.act;

        if (t.closest('[data-add]')) return change(result, null, +1);
        if (result) return openPreview(result, null, 'results', +resultEl.dataset.result);

        if (entry && act === 'inc') return change(entry.card ?? entry, entry.artUuid, +1);
        if (entry && act === 'dec') return change(entry.card ?? entry, entry.artUuid, -1);
        if (entry && act === 'open') return entry.card ? openPreview(entry.card, entry.artUuid, 'deck') : undefined;

        const tab = t.closest('.db-tabs [data-tab]')?.dataset.tab;
        if (tab) {
            st.tab = tab;
            return renderHeader();
        }

        const color = t.closest('[data-color]')?.dataset.color;
        const type = t.closest('[data-type]')?.dataset.type;
        if (color || type) {
            const set = color ? st.colors : st.types;
            const v = color ?? type;
            set.has(v) ? set.delete(v) : set.add(v);
            t.closest('button').classList.toggle('on', set.has(v));
            return search();
        }

        const p = st.preview;
        const art = t.closest('[data-art]')?.dataset.art;
        if (p && art) {
            setArt(p.card, p.artUuid, art);
            p.artUuid = art;
            p.back = false;
            return renderPreview();
        }
        if (p && t === q('.db-preview')) return closePreview(); // tapped the dimmed backdrop

        switch (act) {
            case 'more': return search(true);
            case 'save': return save(false);
            case 'save-copy': return save(true);
            case 'close': return close();
            case 'close-preview': return closePreview();
            case 'prev': return step(-1);
            case 'next': return step(+1);
            case 'flip': p.back = !p.back; return renderPreview();
            case 'printings': return showPrintings();
            case 'preview-inc': return change(p.card, p.artUuid, +1);
            case 'preview-dec': return change(p.card, p.artUuid, -1);
        }
    });

    // Arrow keys step through cards too (once a preview button has focus, e.g. after tapping Next).
    root.addEventListener('keydown', e => {
        if (!st.preview || e.target.matches('input')) return;
        if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
            e.preventDefault();
            step(e.key === 'ArrowLeft' ? -1 : +1);
        } else if (e.key === 'Escape') {
            closePreview();
        }
    });

    function closePreview() {
        st.preview = null;
        renderPreview();
    }

    // ---- Save / close ----

    async function save(copy) {
        const name = nameInput.value.trim();
        if (!name) {
            alert('Give the deck a name first.');
            nameInput.focus();
            return;
        }
        const body = {
            name: copy ? `${name} (copy)`.slice(0, 60) : name,
            cards: st.entries.map(e => ({ name: e.name, count: e.count, artUuid: e.artUuid })),
        };
        const info = st.deckUuid && !copy
            ? await putJson(`/api/V1/decks/${st.deckUuid}`, body)
            : await postJson('/api/V1/decks/new', body);
        st.deckUuid = info.deckUuid;
        nameInput.value = info.name;
        st.dirty = false;
        q('.db-saved').textContent = copy ? 'Saved a copy ✓' : 'Saved ✓';
        renderHeader();
        saveDraft();
        onSaved?.(info);
    }

    function close(force = false) {
        if (!force && st.dirty && !confirm('Close without saving your changes?')) return;
        // Forced (the phone's back button): keep unsaved changes for next time. Otherwise they're gone.
        if (force && st.dirty) saveDraft(false);
        else clearDraft();
        clearTimeout(timer);
        st.seq++;
        host.innerHTML = '';
        host.hidden = true;
        onClose?.();
    }

    // ---- Start ----

    renderDeck();
    search();
    if (draft) {
        nameInput.value = draft.name ?? '';
        st.entries = draft.entries ?? [];
        st.dirty = true;
        st.tab = 'deck';
        q('.db-saved').textContent = 'Unsaved changes restored';
        renderDeck();
        saveDraft();
    } else if (deckUuid) {
        nameInput.placeholder = 'Loading…';
        getJson(`/api/V1/decks/${deckUuid}`).then(deck => {
            nameInput.value = deck.name;
            nameInput.placeholder = 'Deck name';
            st.entries = deck.cards.map(c => ({ name: c.name, count: c.count, artUuid: c.artUuid, card: c.card }));
            st.tab = 'deck';
            renderDeck();
            renderBadges();
        });
        saveDraft();
    } else {
        saveDraft();
    }

    return { close };
}
