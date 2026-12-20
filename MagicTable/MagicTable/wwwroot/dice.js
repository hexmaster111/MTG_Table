// Dice and coins thrown onto the table. The table throws each new roll (GameSnapshot.Roll) in from the spot on the
// edge where that player sits (table.js works it out from where they touch their seat), into a dice box that appears
// in front of them: they bounce off its far wall and come to rest turned to face them. The box stays until someone
// taps it (or the next roll replaces it). The phone flicks the dice up off the top of its screen as the roll is sent, so it
// looks like they left the phone and landed on the table. The dice tray (phone actions, the table's player menu)
// picks what to roll: a kind of die and how many.
import { esc, t, th } from '/common.js';

const reduced = () => matchMedia('(prefers-reduced-motion: reduce)').matches;
const rand = (a, b) => a + Math.random() * (b - a);

// ---- Dice tray ----

export const DIE_KINDS = [2, 4, 6, 8, 10, 12, 20, 100]; // 2: a coin
export const MAX_DICE = 30; // RollAction.MaxCount

// What the tray is set to, remembered on this device.
const tray = (() => {
    try {
        const s = JSON.parse(localStorage.getItem('diceTray') ?? '{}');
        return { sides: DIE_KINDS.includes(s.sides) ? s.sides : 6, count: Math.min(MAX_DICE, Math.max(1, s.count | 0 || 1)) };
    } catch { return { sides: 6, count: 1 }; }
})();
const saveTray = () => localStorage.setItem('diceTray', JSON.stringify(tray));

const kindLabel = sides => sides === 2 ? t('dice.coin') : `d${sides}`;
const rollLabel = ({ sides, count }) => sides !== 2 ? t('dice.roll', { count, sides }) : count === 1 ? t('dice.flipOne') : t('dice.flipMany', { count });

/** The tray: a button per kind of die, how many (−/+), and the roll button. Clicks go to diceTrayClick. */
export function diceTrayHtml() {
    return `<div class="dice-tray">
        <div class="dice-kinds">${DIE_KINDS.map(s => `<button data-dice-sides="${s}" class="${s === tray.sides ? 'on' : ''}">${esc(kindLabel(s))}</button>`).join('')}</div>
        <div class="dice-go">
            <span class="stepper" data-stepper="dice-count" data-stepper-quiet>
                <span class="muted small">${th('dice.count')}</span>
                <button data-dice-step="-1" data-step="-1"${tray.count <= 1 ? ' disabled' : ''}>−</button>
                <b class="dice-count">${tray.count}</b>
                <button data-dice-step="1" data-step="1"${tray.count >= MAX_DICE ? ' disabled' : ''}>+</button>
            </span>
            <button class="primary" data-dice-roll>${esc(rollLabel(tray))}</button>
        </div></div>`;
}

export const DICE_TRAY_SELECTOR = '[data-dice-sides],[data-dice-step],[data-dice-roll]';

/** A click in the tray: redraws it for a change, and returns { sides, count } when it is time to roll. */
export function diceTrayClick(el) {
    if (el.dataset.diceRoll !== undefined) return { ...tray };
    if (el.dataset.diceSides) tray.sides = +el.dataset.diceSides;
    if (el.dataset.diceStep) tray.count = Math.min(MAX_DICE, Math.max(1, tray.count + +el.dataset.diceStep));
    saveTray();
    const box = el.closest('.dice-tray');
    if (box) box.outerHTML = diceTrayHtml();
    return null;
}

// ---- Dice ----

// Which cells of a 3×3 grid hold a pip, for each face of a d6.
const PIPS = { 1: [4], 2: [2, 6], 3: [2, 4, 6], 4: [0, 2, 6, 8], 5: [0, 2, 4, 6, 8], 6: [0, 2, 3, 5, 6, 8] };

const kindOf = sides => sides === 2 ? 'coin' : DIE_KINDS.includes(sides) ? `d${sides}` : 'd20';

function faceHtml(sides, value) {
    if (sides === 2) return `<span>${esc(t(value === 1 ? 'dice.heads' : 'dice.tails'))}</span>`;
    if (sides === 6) return Array.from({ length: 9 }, (_, i) => `<i${PIPS[value].includes(i) ? ' class="pip"' : ''}></i>`).join('');
    return `<span>${value}</span>`;
}

function dieEl(sides, value) {
    const el = document.createElement('div');
    el.className = `die-throw ${kindOf(sides)}`;
    el.innerHTML = `<div class="die-shadow"></div><div class="die-body"><div class="die-face">${faceHtml(sides, value)}</div></div>`;
    return el;
}

function layer() {
    let l = document.getElementById('dice-layer');
    if (!l) {
        l = document.createElement('div');
        l.id = 'dice-layer';
        document.body.append(l);
    }
    return l;
}

// ---- Stats under the dice: the ways card abilities look at a roll (total, even/odd, highest, matching...).
// Each chip that counts dice is a button: tapping it lights up those dice. ----

const FILTERS = {
    even: v => v % 2 === 0,
    odd: v => v % 2 === 1,
    heads: v => v === 1,
    tails: v => v === 2,
};
const filterFn = (key, results) =>
    FILTERS[key] ?? (key === 'high' ? (v => v === Math.max(...results)) : key === 'low' ? (v => v === Math.min(...results))
        : key.startsWith('v') ? (v => v === +key.slice(1)) : () => false);

/** The stats panel's HTML for a roll, or '' when there's nothing to add to what the dice show. */
export function diceStatsHtml(sides, results) {
    const n = results.length;
    const chip = (text, filter, cls = '') => filter
        ? `<button class="dice-chip ${cls}" data-dice-filter="${filter}">${esc(text)}</button>`
        : `<span class="dice-chip ${cls}">${esc(text)}</span>`;
    const chips = [];
    let total = '';
    if (sides === 2) {
        if (n < 2) return '';
        const heads = results.filter(FILTERS.heads).length;
        chips.push(chip(t('dice.headsCount', { count: heads }), heads && 'heads'), chip(t('dice.tailsCount', { count: n - heads }), heads < n && 'tails'));
    } else {
        if (n > 1) total = `<div class="dice-total"><span>${esc(t('dice.total', { total: results.reduce((a, b) => a + b, 0) }))}</span></div>`;
        const even = results.filter(FILTERS.even).length;
        if (n === 1) chips.push(chip(t(even ? 'dice.isEven' : 'dice.isOdd')));
        else chips.push(chip(t('dice.even', { count: even }), even && 'even'), chip(t('dice.odd', { count: n - even }), even < n && 'odd'));
        if (sides === 20 && results.includes(20)) chips.push(chip(t('dice.nat20'), n > 1 && 'v20', 'crit'));
        if (sides === 20 && results.includes(1)) chips.push(chip(t('dice.nat1'), n > 1 && 'v1', 'fumble'));
        if (n > 1) {
            const hi = Math.max(...results), lo = Math.min(...results);
            chips.push(chip(t('dice.high', { value: hi }), 'high'));
            if (lo !== hi) chips.push(chip(t('dice.low', { value: lo }), 'low'));
            const counts = new Map();
            for (const v of results) counts.set(v, (counts.get(v) ?? 0) + 1);
            const same = [...counts].filter(([, c]) => c > 1).sort((a, b) => b[1] - a[1] || b[0] - a[0]);
            for (const [v, c] of same) chips.push(chip(t('dice.same', { count: c, value: v }), `v${v}`));
            if (!same.length) chips.push(chip(t('dice.allDifferent')));
        }
    }
    return `${total}<div class="dice-chips">${chips.join('')}</div>`;
}

// A stat chip: light up the dice it counts (again: back to all).
function filterDice(box, chipEl) {
    const key = chipEl.classList.contains('on') ? null : chipEl.dataset.diceFilter;
    for (const c of box.querySelectorAll('[data-dice-filter]')) c.classList.toggle('on', c === chipEl && !!key);
    const dice = [...box.querySelectorAll('.die-throw')];
    const match = key && filterFn(key, dice.map(d => +d.dataset.value));
    for (const d of dice) {
        d.classList.toggle('picked', !!key && match(+d.dataset.value));
        d.classList.toggle('dim', !!key && !match(+d.dataset.value));
    }
}

// Tapping the dice box (or anything in it) puts it away; tapping a stat chip lights up the dice it counts.
function dismiss(e) {
    const box = e.currentTarget;
    if (!box.classList.contains('boxed')) return;
    e.stopPropagation();
    const chipEl = e.target.closest('[data-dice-filter]');
    if (chipEl) return filterDice(box, chipEl);
    putAwayDice();
    box.onDismissed?.();
}

/** Is a roll out on this page? */
export const diceShown = () => !!document.getElementById('dice-layer')?.classList.contains('boxed');

/** Clear the dice box away (tapped here, or put away on another table). */
export function putAwayDice() {
    const box = document.getElementById('dice-layer');
    if (!box?.classList.contains('boxed')) return;
    box.classList.remove('boxed');
    const going = [...box.children];
    for (const el of going) el.animate([{ opacity: 1, scale: '1' }, { opacity: 0, scale: '0.92' }], { duration: 250, fill: 'forwards' });
    setTimeout(() => going.forEach(el => el.remove()), 250);
}

/**
 * Throw `roll` (a RollView: seat, sides, results) onto the table.
 * @param {number} fromX where along their edge the roller sits (screen x)
 * @param {DOMRect} seatRect the roller's seat on screen: the dice land inside it, on the side nearest the middle
 * @param {boolean} far the roller sits at the top edge (their seat is drawn upside down)
 */
export function throwDice(roll, fromX, seatRect, far, onDismissed = null) {
    const box = layer();
    box.replaceChildren(); // a new roll sweeps the last one off the table
    box.classList.add('boxed');
    box.onclick = dismiss;
    box.onDismissed = onDismissed;

    const W = innerWidth, H = innerHeight;
    const results = roll.results;
    const n = results.length;
    const size = Math.min(H * 0.09, W * 0.07) * (n > 6 ? Math.max(0.5, Math.sqrt(6 / n)) : 1);
    box.style.setProperty('--die', `${size}px`);
    const dir = far ? 1 : -1; // which way the dice travel on screen: down from the top edge, up from the bottom
    const perRow = Math.min(n, n > 12 ? 10 : 6);
    const rows = Math.ceil(n / perRow);
    const gap = size * 1.35;
    const statSize = Math.max(size, H * 0.06); // the stats stay readable however small the dice get
    box.style.setProperty('--stat', `${statSize}px`);

    // The box, in front of the roller and short of the middle line, kept inside their seat. k measures depth into
    // the box from its far wall (nearest the middle) back toward the roller: room to bounce off the far wall, the rows
    // of dice, then the total.
    const statsHtml = diceStatsHtml(roll.sides, results);
    const sidePad = size * 0.5, wall = size * 0.22;
    const boxW = Math.max((perRow - 1) * gap + size + 2 * sidePad, statsHtml ? statSize * 4.2 : 0);
    // The stats are laid out first, to make room for them in the box.
    let stats = null, nearPad = size * 0.6;
    if (statsHtml) {
        stats = document.createElement('div');
        stats.className = 'dice-stats';
        stats.innerHTML = statsHtml;
        stats.style.width = `${boxW - sidePad}px`;
        box.append(stats);
        nearPad = stats.offsetHeight + statSize * 0.5;
    }
    const farPad = size * 0.9;
    const depth = farPad + (rows - 1) * gap + size + nearPad;
    const edge = boxW / 2 + wall + size * 0.2;
    const mx = Math.min(seatRect.right - edge, Math.max(seatRect.left + edge, fromX));
    const farWall = (far ? seatRect.bottom : seatRect.top) - dir * (H * 0.03 + wall);
    const yAt = k => farWall - dir * k;
    const rowY = row => yAt(farPad + size / 2 + row * gap);
    const rest0 = far ? 180 : 0;

    const tray = document.createElement('div');
    tray.className = 'dice-box';
    const top = Math.min(yAt(0), yAt(depth));
    Object.assign(tray.style, { left: `${mx - boxW / 2 - wall}px`, top: `${top - wall}px`, width: `${boxW + 2 * wall}px`, height: `${depth + 2 * wall}px` });
    box.prepend(tray);
    if (!reduced()) tray.animate([{ opacity: 0, scale: '0.85' }, { opacity: 1, scale: '1' }], { duration: 220, easing: 'ease-out' });

    let longest = 0;
    results.forEach((value, i) => {
        const el = dieEl(roll.sides, value);
        el.dataset.value = value;
        box.append(el);
        const body = el.querySelector('.die-body'), face = el.querySelector('.die-face'), shadow = el.querySelector('.die-shadow');

        // Rows left to right as the roller sees them, the first row furthest from them (nearest the middle).
        const col = i % perRow, row = Math.floor(i / perRow);
        const rowLen = Math.min(perRow, n - row * perRow);
        const lx = mx + (far ? -1 : 1) * (col - (rowLen - 1) / 2) * gap + rand(-0.15, 0.15) * size;
        const ly = rowY(row) + rand(-0.15, 0.15) * size;
        const sx = fromX + rand(-0.6, 0.6) * size, sy = far ? -size * 1.5 : H + size * 1.5;
        const pos = (x, y) => `${x - size / 2}px ${y - size / 2}px`;
        const at = f => pos(sx + (lx - sx) * f, sy + (ly - sy) * f);
        // Where it hits the far wall of the box before rolling back to rest.
        const bx = lx + rand(-0.35, 0.35) * size, by = yAt(size * 0.55);
        const toWall = f => pos(sx + (bx - sx) * f, sy + (by - sy) * f);
        const rest = rest0 + rand(-18, 18);

        if (reduced()) {
            el.style.translate = at(1);
            body.style.rotate = `${rest}deg`;
            el.animate([{ opacity: 0 }, { opacity: 1 }], 200);
            el.classList.add('settled');
            return;
        }

        const ms = 1300 + rand(0, 300), delay = i * Math.min(70, 900 / n);
        longest = Math.max(longest, ms + delay);
        const timing = { duration: ms, delay, fill: 'backwards' };
        // Across the table into the box, off its far wall, and back to rest.
        el.animate([
            { translate: toWall(0), offset: 0 },
            { translate: toWall(0.8), offset: 0.3 },
            { translate: toWall(1), offset: 0.45, easing: 'cubic-bezier(.2,.7,.4,1)' },
            { translate: pos(bx + (lx - bx) * 0.85, by + (ly - by) * 0.85), offset: 0.75, easing: 'ease-out' },
            { translate: at(1), offset: 1 },
        ], { ...timing, easing: 'linear' });
        el.style.translate = at(1);
        // Height, as size: it comes in high, drops, bounces twice and settles.
        const fall = 'cubic-bezier(.5,0,1,.6)', rise = 'cubic-bezier(0,.4,.5,1)';
        const heights = [[1.9, 0, fall], [1, 0.38, rise], [1.22, 0.5, fall], [1, 0.62, rise], [1.07, 0.71, fall], [1, 0.8, 'linear'], [1, 1]];
        body.animate(heights.map(([s, offset, easing]) => ({ scale: `${s}`, offset, easing })), timing);
        shadow.animate(heights.map(([s, offset, easing]) => ({
            translate: `${(s - 1) * size * 0.5}px ${(s - 1) * size * 0.9}px`, opacity: 0.7 - (s - 1) * 0.6, offset, easing,
        })), timing);
        // Tumbling: several turns, slowing to rest turned to face the thrower.
        const turns = (Math.random() < 0.5 ? -1 : 1) * 360 * Math.round(rand(2, 4));
        body.animate([{ rotate: `${rest + turns}deg` }, { rotate: `${rest}deg` }], { ...timing, easing: 'cubic-bezier(.15,.6,.3,1)' });
        body.style.rotate = `${rest}deg`;
        if (roll.sides === 2) face.animate([{ transform: 'scaleY(1)' }, { transform: 'scaleY(-1)' }, { transform: 'scaleY(1)' }],
            { duration: 180, delay, iterations: Math.round(ms * 0.75 / 180), easing: 'linear' });

        // While it tumbles the face keeps changing; it shows the real result as it settles.
        const start = performance.now();
        let last = 0;
        const flicker = now => {
            if (!el.isConnected) return;
            const p = (now - start - delay) / ms;
            if (p >= 0.78) {
                face.innerHTML = faceHtml(roll.sides, value);
                el.classList.add('settled');
                return;
            }
            if (p > 0 && now - last > 50 + p * 150) {
                last = now;
                face.innerHTML = faceHtml(roll.sides, 1 + Math.floor(Math.random() * roll.sides));
            }
            requestAnimationFrame(flicker);
        };
        requestAnimationFrame(flicker);
    });

    // The stats: in the box between the dice and the roller, facing the roller, once the dice have settled.
    if (stats) {
        box.append(stats); // over the dice
        Object.assign(stats.style, { left: `${mx - stats.offsetWidth / 2}px`, top: `${yAt(depth - nearPad / 2) - stats.offsetHeight / 2}px`, rotate: `${rest0}deg` });
        stats.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 250, delay: reduced() ? 0 : longest * 0.85, fill: 'backwards' });
    }
}

/** On the phone: the dice flick up from `fromEl` and off the top of the screen, on their way to the table. */
export function flingFromPhone(sides, count, fromEl) {
    if (reduced()) return;
    const r = fromEl.getBoundingClientRect();
    const size = count > 3 ? 44 : 56;
    const box = layer();
    box.style.setProperty('--die', `${size}px`);
    for (let i = 0; i < Math.min(count, 8); i++) {
        const el = dieEl(sides, 1 + Math.floor(Math.random() * sides));
        box.append(el);
        const x = r.left + r.width / 2 - size / 2 + rand(-20, 20), y = r.top + r.height / 2 - size / 2;
        const body = el.querySelector('.die-body');
        const spin = (Math.random() < 0.5 ? -1 : 1) * rand(400, 700);
        const timing = { duration: 550, delay: i * 50, fill: 'both' };
        el.animate([
            { translate: `${x}px ${y}px` },
            { translate: `${x + rand(-80, 80)}px ${-size * 2}px` },
        ], { ...timing, easing: 'cubic-bezier(.3,0,.8,.4)' });
        body.animate([{ rotate: '0deg', scale: '0.6' }, { rotate: `${spin}deg`, scale: '1.3' }], { ...timing, easing: 'ease-in' })
            .finished.then(() => el.remove(), () => el.remove());
    }
}
