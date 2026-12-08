// Deck builder, shared by the phone (full screen) and the table (inside a seat, rotated with it).
//
//   const builder = openDeckBuilder(hostElement, { deckUuid, format, keyboard, onSaved, onClose });
//
// deckUuid: edit a saved deck (omit for a new one). format: lobby GameFormat, for copy-limit/legality hints.
// keyboard: show an on-screen keyboard (the table: the OS keyboard doesn't rotate for the far side).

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

export function openDeckBuilder(host, { deckUuid = null, format = 'Commander', keyboard = false, onSaved, onClose } = {}) {
    const rules = FORMAT[format] ?? FORMAT.Commander;
    const st = {
        deckUuid,
        entries: [], // { name, count, artUuid, card }; the same card can appear once per art
        dirty: false,
        q: '', colors: new Set(), types: new Set(),
        results: [], total: 0, searching: false, seq: 0,
        tab: 'search',
        preview: null, // { card, artUuid, back, printings, showPrintings }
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
            <input class="db-q" type="search" placeholder="Search name or text, t:creature mv<=3 id:wu"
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
    }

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
            try {
                const res = await getJson(`/api/V1/cards/search?${params}`);
                if (seq !== st.seq) return;
                st.results = more ? st.results.concat(res.cards) : res.cards;
                st.total = res.total;
                if (!more) q('.db-results').scrollTop = 0;
            } finally {
                if (seq === st.seq) st.searching = false;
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

        const groups = new Map(GROUP_ORDER.map(g => [g, []]));
        st.entries.forEach((e, i) => groups.get(groupOf(e.card)).push(i));
        q('.db-list').innerHTML = [...groups].filter(([, idx]) => idx.length).map(([group, idx]) => {
            idx.sort((a, b) => (st.entries[a].card?.manaValue ?? 0) - (st.entries[b].card?.manaValue ?? 0)
                || st.entries[a].name.localeCompare(st.entries[b].name));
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

        // Re-rendering replaces the art strip; keep where the player had scrolled to.
        const stripScroll = box.querySelector('.db-printings')?.scrollLeft ?? 0;
        const boxScroll = box.scrollTop;

        box.innerHTML = `
        <div class="db-preview-inner">
            <div class="db-preview-art">
                <img src="${thumb(p.artUuid, p.back)}" alt="${esc(c.name)}">
                ${c.doubleFaced ? `<button data-act="flip">Flip ↻</button>` : ''}
            </div>
            <div class="db-preview-info">
                <h3>${esc(c.name)} <span class="db-cost">${manaHtml(c.manaCost)}</span></h3>
                <div class="muted">${esc(c.type)}</div>
                <p class="db-text">${manaHtml(c.text ?? '').replace(/\n/g, '<br>')}</p>
                ${stats.length ? `<div>${stats.join(' · ')}</div>` : ''}
                ${issue ? `<div class="db-warn">⚠ ${esc(issue)}</div>` : ''}
                <div class="db-qty">
                    <button data-act="preview-dec" ${here ? '' : 'disabled'}>−</button>
                    <b>${here}</b>${all !== here ? `<span class="muted">(${all} total)</span>` : ''}
                    <button data-act="preview-inc" class="primary">+ Add</button>
                </div>
                ${c.printingCount > 1 ? `<button data-act="printings">${p.showPrintings ? 'Hide arts' : `Change art (${c.printingCount})`}</button>` : ''}
                ${p.showPrintings ? `<div class="db-printings">${(p.printings ?? []).map(pr => `
                    <button data-art="${pr.artUuid}" class="${pr.artUuid === p.artUuid ? 'selected' : ''}" title="${esc(pr.setName)} #${esc(pr.number)}">
                        <img loading="lazy" src="${thumb(pr.artUuid)}" alt=""><span>${esc(pr.setCode)} ${esc(pr.number)}</span>
                    </button>`).join('') || '<span class="muted">Loading…</span>'}</div>` : ''}
                <button data-act="close-preview">Done</button>
            </div>
        </div>`;

        const strip = box.querySelector('.db-printings');
        if (strip) strip.scrollLeft = stripScroll;
        box.scrollTop = boxScroll;
    }

    function openPreview(card, artUuid) {
        st.preview = { card, artUuid: artUuid ?? findEntry(card.name)?.artUuid ?? card.artUuid, back: false, showPrintings: false };
        q('.db-preview').innerHTML = ''; // a new card starts scrolled to the top
        renderPreview();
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
    });

    root.addEventListener('click', e => {
        const t = e.target;
        const resultEl = t.closest('[data-result]');
        const result = resultEl && st.results[+resultEl.dataset.result];
        const entryEl = t.closest('[data-entry]');
        const entry = entryEl && st.entries[+entryEl.dataset.entry];
        const act = t.closest('[data-act]')?.dataset.act;

        if (t.closest('[data-add]')) return change(result, null, +1);
        if (result) return openPreview(result);

        if (entry && act === 'inc') return change(entry.card ?? entry, entry.artUuid, +1);
        if (entry && act === 'dec') return change(entry.card ?? entry, entry.artUuid, -1);
        if (entry && act === 'open') return entry.card ? openPreview(entry.card, entry.artUuid) : undefined;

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
            case 'flip': p.back = !p.back; return renderPreview();
            case 'printings': return showPrintings();
            case 'preview-inc': return change(p.card, p.artUuid, +1);
            case 'preview-dec': return change(p.card, p.artUuid, -1);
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
        onSaved?.(info);
    }

    function close(force = false) {
        if (!force && st.dirty && !confirm('Close without saving your changes?')) return;
        clearTimeout(timer);
        st.seq++;
        host.innerHTML = '';
        host.hidden = true;
        onClose?.();
    }

    // ---- Start ----

    renderDeck();
    search();
    if (deckUuid) {
        nameInput.placeholder = 'Loading…';
        getJson(`/api/V1/decks/${deckUuid}`).then(deck => {
            nameInput.value = deck.name;
            nameInput.placeholder = 'Deck name';
            st.entries = deck.cards.map(c => ({ name: c.name, count: c.count, artUuid: c.artUuid, card: c.card }));
            st.tab = 'deck';
            renderDeck();
            renderBadges();
        });
    }

    return { close };
}
