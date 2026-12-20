// Tablet mosaic (/mosaic): several tablets laid side by side make one big table.
//
// Every tablet runs the whole table page (/table?mosaic) in an iframe as big as the whole grid of tablets, and shifts it
// so only its own tile shows. All of them follow the same game over the server's events, so together they draw one
// table; a touch lands in whichever tablet's tile it is on. What is only on one screen (a seat's open menu, a card being
// dragged) stays on that tablet: a drag can't cross from one tablet to the next.
//
// Setup: the small corner button (for the first seconds after loading) or "Mosaic setup" in the table's menu.
// Each tablet remembers its grid and its place in it (localStorage.mosaic). Links can set them too:
// /mosaic?grid=3x2&tile=2,1&gap=20 (columns x rows, this tablet's column,row counting from 0 at the top left, and the
// gap in px). The tablets should be the same model: each takes its own screen as the size of one tile.

import { t } from '/common.js';

const $ = id => document.getElementById(id);
const frame = $('mosaic-table'), setup = $('mosaic-setup');
const MAX = 4, MAX_GAP = 200;

const clamp = (n, lo, hi) => Math.min(hi, Math.max(lo, Number.isFinite(n) ? n : lo));
const DEFAULTS = { cols: 2, rows: 1, col: 0, row: 0, gap: 0 };
let cfg = { ...DEFAULTS, ...JSON.parse(localStorage.getItem('mosaic') ?? 'null') };
const fromUrl = new URLSearchParams(location.search);
if (fromUrl.has('grid')) [cfg.cols, cfg.rows] = fromUrl.get('grid').split('x').map(Number);
if (fromUrl.has('tile')) [cfg.col, cfg.row] = fromUrl.get('tile').split(',').map(Number);
if (fromUrl.has('gap')) cfg.gap = +fromUrl.get('gap');
const configured = !!localStorage.getItem('mosaic') || fromUrl.has('tile');
fix();
save();

function fix() {
    cfg.cols = clamp(cfg.cols, 1, MAX);
    cfg.rows = clamp(cfg.rows, 1, MAX);
    cfg.col = clamp(cfg.col, 0, cfg.cols - 1);
    cfg.row = clamp(cfg.row, 0, cfg.rows - 1);
    cfg.gap = clamp(cfg.gap, 0, MAX_GAP);
}
function save() { localStorage.setItem('mosaic', JSON.stringify(cfg)); }

document.addEventListener('contextmenu', e => e.preventDefault());

// ---- Placing the table: as big as the grid (plus the gaps hidden under the bezels), shifted to this tile ----

function layout() {
    const w = innerWidth, h = innerHeight, g = cfg.gap;
    Object.assign(frame.style, {
        width: `${cfg.cols * w + (cfg.cols - 1) * g}px`,
        height: `${cfg.rows * h + (cfg.rows - 1) * g}px`,
        left: `${-cfg.col * (w + g)}px`,
        top: `${-cfg.row * (h + g)}px`,
    });
    // Text and buttons are sized for one tablet's screen, not the whole table (app.css html.mosaic).
    frame.contentDocument?.documentElement.style.setProperty('--tile-vmin', `${Math.min(w, h) / 100}px`);
    // The setup button sits in the corner of this tablet that is on the table's outside edge.
    const btn = $('mosaic-open').style;
    const right = cfg.col === cfg.cols - 1 && cfg.cols > 1, bottom = cfg.row === cfg.rows - 1 && cfg.rows > 1;
    btn.left = right ? 'auto' : '.3rem';
    btn.right = right ? '.3rem' : 'auto';
    btn.top = bottom ? 'auto' : '.3rem';
    btn.bottom = bottom ? '.3rem' : 'auto';
}
addEventListener('resize', layout);
frame.addEventListener('load', layout);
frame.src = '/table?mosaic';
layout();

// The table's own menu has a "Screens" button in mosaic mode.
addEventListener('message', e => {
    if (e.origin === location.origin && e.data?.mosaic === 'setup') openSetup();
});

// ---- Setup: the grid, this tablet's place in it, the gap ----

function renderSetup() {
    $('mosaic-help').textContent = t('mosaic.help', { url: `${location.origin}/mosaic` });
    $('mosaic-cols').textContent = cfg.cols;
    $('mosaic-rows').textContent = cfg.rows;
    $('mosaic-gap').textContent = t('mosaic.gapValue', { n: cfg.gap });
    const cells = $('mosaic-cells');
    cells.style.gridTemplateColumns = `repeat(${cfg.cols}, 1fr)`;
    cells.innerHTML = '';
    for (let row = 0; row < cfg.rows; row++)
        for (let col = 0; col < cfg.cols; col++) {
            const b = document.createElement('button');
            b.textContent = t('mosaic.cell', { col: col + 1, row: row + 1 });
            b.classList.toggle('primary', col === cfg.col && row === cfg.row);
            b.onclick = () => change({ col, row });
            cells.append(b);
        }
}

function change(patch) {
    Object.assign(cfg, patch);
    fix();
    save();
    layout();
    renderSetup();
}

function openSetup() {
    renderSetup();
    setup.hidden = false;
}

setup.addEventListener('click', e => {
    const b = e.target.closest('[data-grid]');
    if (b) change({ [b.dataset.grid]: cfg[b.dataset.grid] + +b.dataset.by });
});
$('mosaic-open').onclick = openSetup;
$('mosaic-done').onclick = () => { setup.hidden = true; };
$('mosaic-leave').onclick = () => { location.href = '/table'; };
$('mosaic-fullscreen').onclick = () => {
    if (document.fullscreenElement) document.exitFullscreen?.();
    else document.documentElement.requestFullscreen?.().catch(() => {});
};

if (!configured) openSetup();
// The corner button would sit on whatever part of the table is under it, so it only shows for a while after the page
// loads (reload to get it back); the table's menu at the head always has "Mosaic setup".
setTimeout(() => { $('mosaic-open').hidden = true; }, 10_000);
