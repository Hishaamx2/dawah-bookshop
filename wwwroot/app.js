// Shared storefront code: API helper, cart, header/footer, cart drawer, reviews.
const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const money = c => '$' + (c / 100).toFixed(2);

// Simple line icons (24x24, drawn with the current text color).
const ICONS = {
  truck: '<path d="M2 5h12v11H2z"/><path d="M14 9h4l3 3v4h-7"/><circle cx="6.5" cy="17.5" r="2"/><circle cx="17.5" cy="17.5" r="2"/>',
  store: '<path d="M3 10l2-6h14l2 6z"/><path d="M4 10v10h16V10"/><path d="M10 20v-5h4v5"/>',
  box: '<path d="M21 8l-9-5-9 5 9 5 9-5z"/><path d="M3 8v8l9 5 9-5V8"/><path d="M12 13v8"/>',
  award: '<circle cx="12" cy="9" r="6"/><path d="M8.5 14L7 21l5-3 5 3-1.5-7"/>',
  bell: '<path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9"/><path d="M10.3 21a1.94 1.94 0 0 0 3.4 0"/>',
  menu: '<path d="M4 6h16M4 12h16M4 18h16"/>',
  pin: '<path d="M12 21s-7-6.2-7-11.5a7 7 0 0 1 14 0C19 14.8 12 21 12 21z"/><circle cx="12" cy="9.5" r="2.5"/>',
  drop: '<path d="M12 3s-6 6.6-6 11a6 6 0 0 0 12 0c0-4.4-6-11-6-11z"/><path d="M9 14.5a3 3 0 0 0 3 3"/>',
  book: '<path d="M4 5.5A2.5 2.5 0 0 1 6.5 3H20v15H6.5A2.5 2.5 0 0 0 4 20.5z"/><path d="M4 20.5A2.5 2.5 0 0 0 6.5 23H20v-5"/>',
  search: '<circle cx="11" cy="11" r="7"/><path d="M20 20l-4-4"/>',
  lock: '<rect x="4" y="11" width="16" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>',
  bag: '<path d="M5 8h14l-1 13H6z"/><path d="M9 8V6a3 3 0 0 1 6 0v2"/>',
  heart: '<path d="M12 20.5s-7.5-4.6-9.6-9.4A5.2 5.2 0 0 1 12 6.3a5.2 5.2 0 0 1 9.6 4.8c-2.1 4.8-9.6 9.4-9.6 9.4z"/>',
  cart: '<circle cx="9" cy="20" r="1.4"/><circle cx="18" cy="20" r="1.4"/><path d="M2 3h2.6l2.5 12.2a1.6 1.6 0 0 0 1.6 1.3h8.8a1.6 1.6 0 0 0 1.6-1.2L21 7H5.4"/>',
  phone: '<path d="M6.5 3.5h3l1.6 4.4-2 1.5a12 12 0 0 0 5.5 5.5l1.5-2 4.4 1.6v3a2 2 0 0 1-2.2 2A17 17 0 0 1 4.5 5.7a2 2 0 0 1 2-2.2z"/>',
  plus: '<path d="M12 4v16M4 12h16"/>',
  check: '<path d="M5 12.5l4.5 4.5L19 7.5"/>',
  down: '<path d="M6 9l6 6 6-6"/>',
  user: '<circle cx="12" cy="8" r="4"/><path d="M4 21a8 8 0 0 1 16 0"/>',
  camera: '<rect x="3" y="3" width="18" height="18" rx="5"/><circle cx="12" cy="12" r="4"/><circle cx="17.5" cy="6.5" r=".5" fill="currentColor"/>',
};
// "@name" from an Instagram profile link.
const igHandle = url => '@' + ((url || '').match(/instagram\.com\/([A-Za-z0-9_.]+)/)?.[1] || 'dawahbookshop');
const icon = name => `<svg class="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${ICONS[name]}</svg>`;

// Videos from the shop's posts (home page, and small ones on Visit). A click plays one in a pop-up with Instagram's or TikTok's own
// player, so nothing from Instagram loads before that. Both lists are set under Settings > Website. Instagram gives no picture for a
// link, so the covers are kept in img/social, named by the post's code; a post that isn't listed here shows the storefront.
// A customer's TikTok shows its own first frame, straight from TikTok (their player with every button turned off).
const COVERS = { DZGV9CwSYxG: ['Come shop with us', 80], DNJQFIVS3qe: ['New oils alert', 0], DZVtZtTSZx4: ['Restock on your favorites', 25],
  DcmCWzSDwjn: ['A visit to the shop', 0, '@ybg.lxkang'] }; // title, how far down the picture is cropped (%), and who posted it if not the shop
// Fills el and returns how many there are. mini = pictures only, four at most; first = the code of the post to put in front.
function shopVideos(cfg, el, { mini = false, first } = {}) {
  const handle = igHandle(cfg?.instagram_url);
  let vids = [
    ...(cfg?.instagram_posts || []).map(u => ({ u, id: u.match(/\/(?:p|reel|tv)\/([\w-]+)/)?.[1] })).filter(v => v.id).map(v => ({ ...v, who: COVERS[v.id]?.[2] || handle, app: 'Instagram',
      title: COVERS[v.id]?.[0] || 'New on Instagram', play: `https://www.instagram.com/p/${v.id}/embed/`,
      cover: `<img loading="lazy" src="${COVERS[v.id] ? `/img/social/${v.id}.jpg` : '/img/storefront.webp'}" alt="" style="object-position:50% ${COVERS[v.id]?.[1] ?? 50}%">` })),
    ...(cfg?.tiktok_videos || []).map(u => ({ u, id: u.match(/\/video\/(\d+)/)?.[1], who: '@' + (u.match(/@([\w.]+)/)?.[1] || 'tiktok') })).filter(v => v.id).map(v => ({ ...v, app: 'TikTok',
      title: 'A customer stops by', play: `https://www.tiktok.com/player/v1/${v.id}?autoplay=1&music_info=0&rel=0`,
      cover: `<iframe src="https://www.tiktok.com/player/v1/${v.id}?controls=0&progress_bar=0&play_button=0&volume_control=0&fullscreen_button=0&timestamp=0&music_info=0&description=0&rel=0" loading="lazy" tabindex="-1" title=""></iframe>` })),
  ];
  if (first) vids.sort((a, b) => (b.id === first) - (a.id === first));
  if (mini) vids = vids.slice(0, 4);
  if (!vids.length) return 0;
  el.innerHTML = vids.map((v, i) => `<a class="vid" href="${esc(v.u)}" target="_blank" rel="noopener" data-v="${i}"${mini ? ` title="${esc(v.title)}" aria-label="${esc(v.title)}, ${esc(v.who)} on ${v.app}"` : ''}>
      <span class="vcover ${v.app}" aria-hidden="true">${v.cover}<i><svg viewBox="0 0 24 24"><path d="M8 5.5v13l10.5-6.5z"/></svg></i></span>
      ${mini ? '' : `<b>${esc(v.title)}</b><small>${esc(v.who)} on ${v.app}</small>`}</a>`).join('');
  const box = document.createElement('dialog');
  box.className = 'vidbox';
  document.body.append(box);
  box.onclose = () => { if (!box.open) box.innerHTML = ''; }; // stops the video
  box.onclick = e => { if (e.target === box || e.target.closest('button')) box.close(); };
  el.querySelectorAll('.vid').forEach(a => a.onclick = e => {
    if (e.ctrlKey || e.metaKey || e.shiftKey) return; // still opens in a new tab when asked to
    e.preventDefault();
    const v = vids[a.dataset.v];
    box.setAttribute('aria-label', v.title);
    box.innerHTML = `<div class="vbhead"><b>${esc(v.title)}</b><button type="button" aria-label="Close video">&times;</button></div>
        <iframe src="${esc(v.play)}" title="${esc(v.title)}, ${v.app} video" allow="autoplay; encrypted-media; fullscreen; picture-in-picture" allowfullscreen></iframe>
        <a href="${esc(v.u)}" target="_blank" rel="noopener">Open in ${v.app}</a>`;
    box.showModal();
  });
  return vids.length;
}

async function api(path, body, method) {
  const opts = { method: method || (body === undefined ? 'GET' : 'POST'), credentials: 'same-origin' };
  if (body !== undefined) { opts.headers = { 'Content-Type': 'application/json' }; opts.body = JSON.stringify(body); }
  const r = await fetch(path, opts);
  const data = await r.json().catch(() => ({}));
  if (!r.ok) { const e = new Error(data.error || 'Something went wrong. Please try again.'); e.status = r.status; throw e; }
  return data;
}

// ----- cart (id -> qty in localStorage) -----
const Cart = {
  _l: [],
  get() { try { return JSON.parse(localStorage.getItem('dbs_cart') || '{}'); } catch { return {}; } },
  set(c) { try { localStorage.setItem('dbs_cart', JSON.stringify(c)); } catch {} this._l.forEach(f => f()); },
  // Most of one item a cart can hold: 99 for shoppers, 5000 for a signed-in wholesale account (matches the server's check).
  max: 99,
  add(id, q = 1) { const c = this.get(); c[id] = Math.min((c[id] || 0) + q, this.max); this.set(c); },
  setQty(id, q) { const c = this.get(); if (q <= 0) delete c[id]; else c[id] = Math.min(q, this.max); this.set(c); },
  clear() { this.set({}); },
  count() { return Object.values(this.get()).reduce((a, b) => a + b, 0); },
  items() { return Object.entries(this.get()).map(([id, qty]) => ({ id: +id, qty })); },
  on(f) { this._l.push(f); },
};

// ----- saved items (hearts): product ids, kept on this device and, for a signed-in shopper, in their account too -----
const Saved = {
  _l: [], member: null,
  get() { try { return JSON.parse(localStorage.getItem('dbs_saved') || '[]'); } catch { return []; } },
  put(list) { try { localStorage.setItem('dbs_saved', JSON.stringify(list)); } catch {} this._l.forEach(f => f()); },
  // A product with sizes counts as saved when any of its sizes is.
  has(ids) { const l = this.get(); return String(ids).split(',').some(id => l.includes(+id)); },
  toggle(ids) {
    const all = String(ids).split(',').map(Number), l = this.get(), on = !all.some(id => l.includes(id));
    const next = on ? [...l, all[0]] : l.filter(x => !all.includes(x));
    this.put(next);
    if (this.member) api('/api/account/saved', { ids: next }).catch(() => {});
    return on;
  },
  count() { return this.get().length; },
  on(f) { this._l.push(f); },
};
// The heart button on a product card (ids: every size of the product).
const heartBtn = (ids, label) => `<button type="button" class="heart" data-heart="${ids}" aria-pressed="false" aria-label="Save ${esc(label)}" title="Save for later">${icon('heart')}</button>`;
function syncHearts() {
  $$('[data-heart]').forEach(b => { const on = Saved.has(b.dataset.heart); b.setAttribute('aria-pressed', on); const l = b.querySelector('.lbl'); if (l) l.textContent = on ? 'Saved' : 'Save'; });
  $$('.savedn').forEach(n => { n.textContent = Saved.count(); n.hidden = !Saved.count(); });
}
Saved.on(syncHearts);
// One tap saves. Shoppers without an account get a gentle note (at most once a week) offering one, so the list follows them.
document.addEventListener('click', e => {
  const b = e.target.closest('[data-heart]'); if (!b) return;
  e.preventDefault();
  const on = Saved.toggle(b.dataset.heart);
  b.classList.toggle('beat', false); void b.offsetWidth; if (on) b.classList.add('beat');
  if (!on) return toast('Removed from your saved items');
  const last = +localStorage.getItem('dbs_nudge') || 0;
  if (Saved.member || Date.now() - last < 7 * 864e5) return toast('Saved. Find it under the heart at the top.');
  saveNudge();
});
function saveNudge() {
  const next = encodeURIComponent(location.pathname + location.search);
  let n = $('#nudge');
  if (!n) { document.body.insertAdjacentHTML('beforeend', '<div id="nudge" class="nudge" role="dialog" aria-label="Saved"></div>'); n = $('#nudge'); }
  n.innerHTML = `<div class="nudge-h">${icon('heart')}<strong>Saved!</strong><button type="button" class="iconbtn" id="nudgex" aria-label="Close">&times;</button></div>
    <p>Create a free account to keep your saved items on any phone or computer, see your orders, and check out faster.</p>
    <div class="nudge-b"><a class="btn sm" href="/account.html?new=1&next=${next}">Create account</a><button type="button" class="btn sm ghost" id="nudgeno">Not now</button></div>
    <p class="small">Have an account? <a href="/account.html?next=${next}">Sign in</a></p>`;
  const close = () => { localStorage.setItem('dbs_nudge', Date.now()); n.classList.toggle('show', false); };
  $('#nudgeno').onclick = $('#nudgex').onclick = close;
  setTimeout(() => n.classList.add('show'), 10);
}

const Store = {
  _p: null, _c: null, _extra: {},
  products() { return this._p ||= api('/api/products'); },
  config() { return this._c ||= api('/api/config'); },
  reset() { this._p = this._c = null; this._extra = {}; },
  // id -> product for the given ids, including Oil Library items that aren't in the main list.
  async lookup(ids) {
    const map = Object.fromEntries((await this.products()).map(p => [p.id, p]));
    Object.assign(map, this._extra);
    const missing = ids.filter(id => !map[id]);
    if (missing.length) (await api('/api/products?ids=' + missing.join(','))).forEach(p => map[p.id] = this._extra[p.id] = p);
    return map;
  },
};

// The biggest shop sections, one click away in the links row on computers: [label, section, smaller group in it].
// Phones and narrow windows have them inside the Shop menu instead.
const NAV_SECTIONS = [
  ['Soap', 'Soap', ''],
  ['Shea Butter', 'Shea & Butters', ''],
  ['Body Care', 'Body Care', ''],
  ['Hair Care', 'Hair Care', ''],
  ['Bitters', 'Bitters & Herbal Remedies', ''],
  ['Sea Moss', 'Bitters & Herbal Remedies', 'Sea Moss'],
  ['Books & Prayer', 'Books & Prayer Items', ''],
];
// Underlines the open section in the links row (the shop page calls this each time the section changes).
function markSection(cat, sub) {
  const links = $$('.catlink'), on = links.find(a => sub && a.dataset.c === cat && a.dataset.s === sub) || links.find(a => a.dataset.c === cat && !a.dataset.s);
  links.forEach(a => a === on ? a.setAttribute('aria-current', 'page') : a.removeAttribute('aria-current'));
  const shop = $('nav.main .dd > a[href="/shop.html"]');
  on ? shop?.removeAttribute('aria-current') : shop?.setAttribute('aria-current', 'page');
}

// Smaller groups inside each shop section, matched by product name in order (the last one catches the rest).
// The shop page's tabs and side list use them, and so does the Shop all dropdown.
const SHOP_SUBS = {
  'Soap': [['Black Soap', /black soap/i], ['Herbal Soap', /./]],
  'Shea & Butters': [['Shea Butter', /shea butter/i], ['Other Butters & Wax', /./]],
  'Body Care': [['Deodorant', /deodorant/i], ['Toothpaste', /toothpaste/i], ['Lotions & Creams', /lotion|cream|wash/i], ['Salts & Rubs', /./]],
  'Hair Care': [['Shampoo', /shampoo/i], ['Conditioner', /conditioner/i], ['Hair Masks', /mask/i], ['Oils & Creams', /./]],
  'Incense & Diffusers': [['Incense', /incense/i], ['Diffusers', /./]],
  'Bitters & Herbal Remedies': [['Bitters & Tonics', /bitters|tonic|detox|formula/i], ['Sea Moss', /sea moss/i], ['Honey', /honey/i], ['Teas', /\btea\b/i], ['Herbs & Seeds', /./]],
  'Books & Prayer Items': [['Tasbih', /tasbih/i], ['Thobes', /thobe/i], ['Quran & More', /./]],
};
const shopSub = it => (SHOP_SUBS[it.category] || []).find(([, re]) => re.test(it.name))?.[0] || '';
const hasDeal = it => it.options.some(o => o.tier_qty > 1 && o.tier_cents > 0 || o.bundle_qty > 1 && o.bundle_cents > 0);

// Dropdowns under Shop all and Oil Library. Filled the first time they're opened, from the live products and oil sections,
// so empty groups never show. Computers: one wide panel under the links row (columns of links and a photo), opened by hovering
// or the arrow button. Phones: a plain list inside the menu (the headings only), opened by the arrow button.
function navMenus() {
  const wide = matchMedia('(min-width: 961px)');
  const group = (title, href, links, cls = '') => `<div class="mg ${cls}"><h3>${href ? `<a href="${href}">${esc(title)}</a>` : esc(title)}</h3><ul>${links.map(([label, h]) => `<li><a href="${h}">${esc(label)}</a></li>`).join('')}</ul></div>`;
  const panelOf = (cols, foot, photo) => `<div class="mega"><div class="mcols">${cols.map(c => `<div class="mcol">${c}</div>`).join('')}</div>
    ${wide.matches ? `<a class="mphoto" href="${photo.href}"><img src="${photo.src}" alt=""><span><b>${photo.title}</b><i>${photo.text} &rarr;</i></span></a>` : ''}
    <div class="mfoot">${foot.map(([label, h]) => `<a href="${h}">${label}</a>`).join('')}</div></div>`;
  const fill = {
    async shop() {
      const items = groupProducts(await Store.products());
      const url = (c, s) => '/shop.html?cat=' + encodeURIComponent(c) + (s ? '&sub=' + encodeURIComponent(s) : '');
      // One column per section, all starting on the same line, the longest list first. Short names so none takes two lines.
      const SHORT = { 'Bitters & Herbal Remedies': 'Bitters & Herbs', 'Incense & Diffusers': 'Incense', 'Books & Prayer Items': 'Books & Prayer' };
      const secs = [...new Set([...Object.keys(SHOP_SUBS), ...items.map(i => i.category)])].filter(c => items.some(i => i.category === c))
        .map(c => [c, (SHOP_SUBS[c] || []).map(([s]) => s).filter(s => items.some(i => i.category === c && shopSub(i) === s))]).sort((a, b) => b[1].length - a[1].length);
      return panelOf(secs.map(([c, subs]) => group(SHORT[c] || c, url(c), subs.map(s => [s, url(c, s)]))),
        [[`All ${items.length} products`, '/shop.html'], ...(items.some(hasDeal) ? [['Mix &amp; match deals', '/shop.html?deals=1']] : [])],
        { href: url('Soap'), src: '/img/banners/soaps-closeup.webp', title: 'Herbal Soap', text: 'Shop soaps' });
    },
    async oils() {
      const { sections } = await api('/api/library');
      const url = (s, f) => `/oils.html?section=${s}${f ? '&f=' + f : ''}`;
      const sec = (key, links) => { const s = sections.find(x => x.key === key); return s ? group(s.label, url(key), links.map(([label, f]) => [label, url(key, f)])) : ''; };
      const total = sections.reduce((n, s) => n + s.count, 0);
      return panelOf([
        sec('body', [['All body oils', ''], ['Men', 'who:men'], ['Women', 'who:women'], ['Unisex & other', 'who:unisex'], ['Designer-inspired', 'type:designer']]),
        group('Body Oils by Scent', '', [['Musk', 'musk'], ['Rose', 'rose'], ['Woody', 'woody'], ['Floral', 'floral'], ['Fruity', 'fruity']].map(([l, k]) => [l, url('body', 'scent:' + k)]), 'extra'),
        sec('incense', [['All burning oils', ''], ['On sale', 'price:sale'], ['Fruity', 'scent:fruity'], ['Fresh & Citrus', 'scent:fresh'], ['Floral', 'scent:floral']]),
        sec('essential', [['All essential & carrier', ''], ['Essential oils', 'type:essential'], ['Carrier oils', 'type:carrier'], ['Herbal & Mint', 'family:herbal'], ['Spice', 'family:spice']]),
      ].filter(Boolean), [[`All ${total.toLocaleString()} oils`, '/oils.html'], ['Printable price sheet', '/price-sheet.html']],
        { href: '/oils.html', src: '/img/oil-sections/oils-wide-dark.jpg?v=1', title: 'Oil Library', text: 'See all the oils' });
    },
  };
  const all = $$('.dd').map(dd => {
    const panel = dd.querySelector('.ddpanel'), btn = dd.querySelector('.ddbtn');
    let loaded = null, timer = 0, openedAt = 0;
    const load = () => loaded ||= fill[dd.dataset.dd]().then(h => { panel.innerHTML = h; }).catch(() => { loaded = null; });
    const set = open => { clearTimeout(timer);
      if (open && !dd.classList.contains('open')) openedAt = performance.now();
      if (open && wide.matches) all.forEach(m => m.dd !== dd && m.set(false)); // one at a time
      dd.classList.toggle('open', open); btn.setAttribute('aria-expanded', open); };
    // Hovering opens it right away; leaving waits a moment, so a small slip of the mouse doesn't close it.
    dd.addEventListener('pointerenter', e => { if (e.pointerType !== 'mouse' || !wide.matches) return; clearTimeout(timer);
      panel.firstChild ? set(true) : load().then(() => dd.matches(':hover') && set(true)); });
    dd.addEventListener('pointerleave', e => { if (e.pointerType !== 'mouse' || !wide.matches) return; clearTimeout(timer); timer = setTimeout(() => set(false), 160); });
    dd.addEventListener('focusin', load);
    dd.addEventListener('focusout', e => { if (wide.matches && e.relatedTarget && !dd.contains(e.relatedTarget)) set(false); });
    dd.addEventListener('keydown', e => { if (e.key === 'Escape' && dd.classList.contains('open')) { set(false); btn.focus(); } });
    // A click right after the hover opened it means "open", not "close".
    btn.onclick = () => { load(); const open = dd.classList.contains('open'); if (!(open && performance.now() - openedAt < 500)) set(!open); };
    return { dd, set, load };
  });
  // Computers: both panels (and their photos) are made ready as soon as the page has loaded, so the first hover is instant too.
  if (wide.matches) { const ready = () => setTimeout(() => all.forEach(m => m.load()), 0); document.readyState === 'complete' ? ready() : addEventListener('load', ready); }
  document.addEventListener('click', e => all.forEach(m => { if (!m.dd.contains(e.target)) m.set(false); }));
}

// "Secure checkout" line with the cards we take (cart, checkout and footer). Card marks only show when card
// payments are on (Stripe); otherwise it says how paying works instead.
function payMarks(cfg) {
  if (!cfg?.card_payments) return `<div class="paymarks">${icon('lock')}<span>Secure ordering. We confirm by phone, or you pay at pickup.</span></div>`;
  const marks = `<span class="pm visa">VISA</span><span class="pm mc" aria-label="Mastercard"><i></i><i></i></span><span class="pm amex">AMEX</span><span class="pm disc">DISC<b></b>VER</span>`;
  return `<div class="paymarks">${icon('lock')}<span>Secure checkout by Stripe</span><span class="pms" aria-label="We accept Visa, Mastercard, American Express and Discover">${marks}</span></div>`;
}

// Suggestions under the header search box as you type: shop products and Oil Library scents (from /api/search).
// Arrow keys move through them, Enter opens one, Escape closes. Pressing Enter in the box opens the full results page.
function searchSuggest() {
  const input = $('#hq'), box = $('#suggest');
  let timer, seq = 0;
  const close = () => { box.hidden = true; input.setAttribute('aria-expanded', 'false'); };
  const links = () => $$('a', box);
  input.addEventListener('input', () => {
    clearTimeout(timer);
    const q = input.value.trim();
    if (q.length < 2) { close(); return; }
    timer = setTimeout(async () => {
      const mine = ++seq;
      const r = await api('/api/search?limit=5&q=' + encodeURIComponent(q)).catch(() => null);
      if (!r || mine !== seq || input.value.trim() !== q) return;
      const prod = r.products.map(p => `<a role="option" href="/product.html?id=${p.id}">${p.image ? `<img src="${esc(p.image)}" alt="">` : '<span class="ph"></span>'}<span><b>${esc(p.name)}</b><small>${esc(p.category)}</small></span><em>${p.sizes > 1 ? 'from ' : ''}${money(p.price_cents)}</em></a>`).join('');
      const oils = r.scents.map(s => `<a role="option" href="/product.html?id=${s.options[0].id}">${s.image ? `<img src="${esc(s.image)}" alt="">` : '<span class="ph oil"></span>'}<span><b>${esc(s.name)}</b><small>${esc(s.label)}</small></span><em>from ${money(Math.min(...s.options.map(o => o.price_cents)))}</em></a>`).join('');
      const total = r.total_products + r.total_scents;
      // The better match goes first: "aloe vera" opens with the oil, not a soap that has aloe in it.
      const groups = [prod && `<div class="sg-h">Shop</div>${prod}`, oils && `<div class="sg-h">Oil Library</div>${oils}`];
      if (oils && prod && r.scents[0].score > r.products[0].score) groups.reverse();
      box.innerHTML = total ? groups.filter(Boolean).join('')
          + `<a class="sg-all" role="option" href="/search.html?q=${encodeURIComponent(q)}">See all ${total} result${total === 1 ? '' : 's'} for &ldquo;${esc(q)}&rdquo; &rarr;</a>`
        : `<p class="sg-none">Nothing found for &ldquo;${esc(q)}&rdquo;. Call us, we may still have it.</p>`;
      box.hidden = false; input.setAttribute('aria-expanded', 'true');
    }, 160);
  });
  input.addEventListener('keydown', e => {
    if (e.key === 'Escape') { close(); return; }
    if (e.key === 'ArrowDown' && !box.hidden && links().length) { e.preventDefault(); links()[0].focus(); }
  });
  box.addEventListener('keydown', e => {
    const l = links(), i = l.indexOf(document.activeElement);
    if (e.key === 'ArrowDown') { e.preventDefault(); l[Math.min(i + 1, l.length - 1)]?.focus(); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); i <= 0 ? input.focus() : l[i - 1].focus(); }
    else if (e.key === 'Escape') { close(); input.focus(); }
  });
  document.addEventListener('click', e => { if (!e.target.closest('.hsearch')) close(); });
  input.form.addEventListener('submit', e => { if (!input.value.trim()) e.preventDefault(); });
}

// Collapse size options (rows sharing `grp`) into one shop item: { key, name, category, image, description, options[] }.
function groupProducts(prods) {
  const items = [], byKey = {};
  for (const p of prods) {
    const key = p.grp ? 'g:' + p.grp : 'p:' + p.id;
    let it = byKey[key];
    if (!it) { it = byKey[key] = { key, name: p.name, family: p.family || '', category: p.category, image: p.image, description: p.description, featured: false, best_seller: false, sold: 0, options: [] }; items.push(it); }
    it.options.push(p);
    it.featured ||= p.featured;
    it.best_seller ||= !!p.best_seller;
    it.sold = Math.max(it.sold, p.sold || 0);
    if (!it.image && p.image) it.image = p.image;
  }
  items.forEach(it => it.options.sort((a, b) => a.opt_sort - b.opt_sort));
  return items;
}
// Oils from /api/library and /api/search as shop items, so they use the same product card as everything else.
// Carrier oils are told apart by name (they also drive the Type filter in the Oil Library).
const CARRIER = ['abyssinian', 'aloe vera', 'amla', 'apricot', 'arnica', 'avocado', 'black seed', 'borage', 'calendula', 'camellia', 'castor', 'cbd', 'carrot', 'coconut', 'cranberry', 'emu', 'evening primrose', 'flax', 'grape seed', 'hemp', 'jojoba', 'argan', 'neem', 'olive', 'pomegranate', 'pumpkin', 'raspberry', 'rosehip', 'safflower', 'sesame', 'sunflower', 'sweet almond', 'vitamin e'];
const isCarrier = s => CARRIER.some(w => s.name.toLowerCase().includes(w));
const OIL_KIND = { incense: 'Burning oil', sale: 'Burning oil', body: 'Body oil', designer: 'Designer-inspired' };
function oilItem(s) {
  const part = s.part || s.section, kind = OIL_KIND[part] || (isCarrier(s) ? 'Carrier oil' : 'Essential oil');
  return { name: s.name, category: kind, note: s.note === kind ? '' : s.note, sale: part === 'sale', image: s.image,
    options: s.options.map(o => ({ ...o, name: s.name, retail_cents: o.price_cents, no_price: o.price_cents <= 0, in_stock: o.in_stock && o.price_cents > 0 })) };
}
// In search the oil types are mixed together, so the name says which one it is ("Lavender Body Oil").
const oilTitle = s => {
  const part = s.part || s.section, kind = part === 'incense' || part === 'sale' ? 'Incense Oil' : part === 'essential' ? 'Oil' : 'Body Oil';
  return / oil$/i.test(s.name) ? s.name : `${s.name} ${kind}`;
};
const fullName = p => p.opt ? `${p.name} (${p.opt})` : p.name;

// Items in the same section with the same price and deal count together toward the deal (mix and match),
// matching Pricing.DealKey on the server.
const dealKey = p => p.tier_qty > 1 && p.tier_cents > 0 ? `${p.category}|${p.price_cents}|${p.tier_qty}|${p.tier_cents}` : null;
function lineTotal(p, qty, dealQty = qty) {
  if (p.tier_qty > 1 && p.tier_cents > 0 && dealQty >= p.tier_qty) return qty * p.tier_cents;
  if (p.bundle_qty > 1 && p.bundle_cents > 0) return Math.floor(qty / p.bundle_qty) * p.bundle_cents + (qty % p.bundle_qty) * p.price_cents;
  return qty * p.price_cents;
}

const tel = phone => phone.replace(/\D/g, '');

async function mountChrome(active) {
  const cfg = await Store.config().catch(() => null);
  const shop = cfg?.shop || { name: 'Dawah Bookshop', phone: '(323) 299-0335', address: '4801 Crenshaw Blvd, Los Angeles, CA 90043', email: 'dawahbooks@sbcglobal.net' };
  const cust = cfg?.customer, mem = cfg?.member;
  // A signed-in shopper's saved list lives in their account; this device keeps a copy for the hearts.
  Saved.member = mem || null;
  Cart.max = cust ? 5000 : 99;
  // A wholesale-sized cart left over after signing out is cut down to what a shopper can order.
  { const c = Cart.get(); if (Object.values(c).some(q => q > Cart.max)) { for (const k in c) c[k] = Math.min(c[k], Cart.max); Cart.set(c); } }
  if (mem) try { localStorage.setItem('dbs_saved', JSON.stringify(mem.saved)); } catch {}
  const cur = k => active === k ? 'aria-current="page"' : '';
  document.body.insertAdjacentHTML('afterbegin', `
    <a class="sr skip" href="#main">Skip to content</a>
    <div class="topbar"><div class="wrap"><span>${(([first, ...more]) => esc(first) + (more.length ? `<span class="ann-more">${more.map(t => ' · ' + esc(t)).join('')}</span>` : ''))((cfg?.announcement || 'Free pickup on Crenshaw · Ships nationwide').split(' · '))}</span>
      <span><span class="hide-sm"><a href="/contact.html">${icon('pin')}${esc(shop.address)}</a> &middot; </span><a href="tel:${esc(tel(shop.phone))}">${esc(shop.phone)}</a></span></div></div>
    <header class="site"><div class="wrap">
      <a class="brand" href="/" aria-label="Dawah Bookshop"><img src="/img/logo.png" alt=""><span>Dawah Bookshop<small>Los Angeles &nbsp;&middot;&nbsp; Est. 1978</small></span></a>
      <form class="hsearch" action="/search.html" role="search"><label for="hq" class="sr">Search the shop and Oil Library</label>
        <input id="hq" name="q" type="search" autocomplete="off" placeholder="Search oils, soaps, shea butter&hellip;" value="${esc(active === 'search' ? new URLSearchParams(location.search).get('q') || '' : '')}"
          role="combobox" aria-expanded="false" aria-controls="suggest" aria-autocomplete="list">
        <button aria-label="Search">${icon('search')}</button><div class="suggest" id="suggest" role="listbox" hidden></div></form>
      <a class="hicon hicon-m" href="/saved.html" aria-label="Saved items">${icon('heart')}<span class="n savedn" hidden></span></a>
      <button class="cartbtn cartbtn-m" id="cartbtn-m" aria-label="Open cart">${icon('cart')}<span class="n" id="cartn-m" hidden>0</span></button>
      <button class="menu" aria-label="Menu" aria-expanded="false">${icon('menu')}</button>
      <nav class="main" id="nav">
        <div class="dd" data-dd="shop"><a href="/shop.html" ${cur('shop')}>${icon('menu')}Shop all</a><button class="ddbtn" aria-expanded="false" aria-label="Shop categories"></button><div class="ddpanel"></div></div>
        <div class="dd" data-dd="oils"><a href="/oils.html" ${cur('oils')}>Oil Library</a><button class="ddbtn" aria-expanded="false" aria-label="Oil Library sections"></button><div class="ddpanel"></div></div>
        ${NAV_SECTIONS.map(([label, c, s]) => `<a class="catlink" href="/shop.html?cat=${encodeURIComponent(c)}${s ? '&sub=' + encodeURIComponent(s) : ''}" data-c="${esc(c)}" data-s="${esc(s)}">${esc(label)}</a>`).join('')}
        <a class="info" href="/wholesale.html" ${cur('wholesale')}>${cust ? 'My Wholesale Account' : 'Wholesale'}</a>
        <a class="info" href="/about.html" ${cur('about')}>Our Story</a>
        <a class="info" href="/contact.html" ${cur('contact')}>Visit us</a>
        <a class="acct" href="/account.html" aria-label="${mem ? 'Your account' : 'Sign in'}" title="${mem ? 'Your account' : 'Sign in or create an account'}" ${cur('account')}>${icon('user')}<span>${mem ? 'Hi, ' + esc(mem.name.split(' ')[0]) : 'Sign in'}</span></a>
        <a class="hicon" href="/saved.html" aria-label="Saved items" ${cur('saved')}>${icon('heart')}<span class="n savedn" hidden></span></a>
        <button class="cartbtn" id="cartbtn" aria-label="Open cart">${icon('cart')}<span class="cart-label">Cart</span><span class="tot" id="carttot">$0.00</span><span class="cnt"><span class="n" id="cartn">0</span></span></button>
      </nav></div></header>
    <nav class="main linkbar" aria-label="Pages"><div class="wrap"></div></nav>
    <div class="scrim" id="scrim"></div>
    <aside class="drawer" id="drawer" aria-label="Shopping cart" aria-hidden="true">
      <header><h2>Your cart</h2><button class="iconbtn" id="closecart" aria-label="Close cart">&times;</button></header>
      <div class="items" id="cartitems"></div>
      <footer id="cartfoot"></footer></aside>`);
  // Computers: the page links sit in their own row under the header (the header stays on screen, the links scroll away).
  // Phones: the same links live in the header's menu. One set of links, moved between the two.
  {
    const bar = $('nav.linkbar'), nav = $('#nav'), links = [...nav.children].filter(e => e.matches('.dd, .catlink, .info')), wide = matchMedia('(min-width: 961px)');
    const place = () => wide.matches ? bar.firstElementChild.append(...links) : nav.prepend(...links);
    place(); wide.addEventListener('change', place);
    new IntersectionObserver(([e]) => $('header.site').classList.toggle('stuck', !e.isIntersecting), { rootMargin: '-70px 0px 0px' }).observe(bar);
  }
  const goog = cfg?.google;
  if (goog?.url) window.GOOGLE_URL = goog.url;
  document.body.insertAdjacentHTML('beforeend', `
    <footer class="site"><div class="wrap"><div class="cols">
      <div><h3>Dawah Bookshop</h3><p>Wholesale &amp; retail books, oils, incense, shea butter, soaps and more. Family-run in South LA for over 50 years.</p>
        <div class="chiprow">${goog?.url && goog.rating ? `<a class="yelpchip" href="${esc(goog.url)}" target="_blank" rel="noopener">${stars(+goog.rating)} <strong>${esc(goog.rating)}</strong> ${goog.count ? esc(goog.count) + ' reviews ' : ''}on Google</a>` : ''}
        ${cfg?.instagram_url ? `<a class="yelpchip" href="${esc(cfg.instagram_url)}" target="_blank" rel="noopener">${icon('camera')} ${esc(igHandle(cfg.instagram_url))} on Instagram</a>` : ''}</div></div>
      <div><h3>Visit</h3><p>${esc(shop.address)}<br><a href="tel:${esc(tel(shop.phone))}">${esc(shop.phone)}</a><br><a href="mailto:${esc(shop.email)}">${esc(shop.email)}</a></p>
        <p class="small">Mon&ndash;Thu 10&ndash;6 &middot; Fri 10&ndash;1, 2:15&ndash;6 &middot; Sat 10&ndash;3</p></div>
      <div><h3>Shop</h3><p><a href="/shop.html">All products</a><br><a href="/oils.html">Oil Library</a><br><a href="/wholesale.html">Wholesale</a><br><a href="/about.html">Our Story</a><br><a href="/faq.html">FAQ</a><br><a href="/contact.html">Contact us</a></p></div>
      <div><h3>Policies</h3><p><a href="/policies.html#shipping">Shipping</a><br><a href="/policies.html#returns">Returns &amp; exchanges</a><br><a href="/policies.html#privacy">Privacy</a><br><a href="/policies.html#terms">Terms</a></p>
        <p>${[cfg?.instagram_url && `<a href="${esc(cfg.instagram_url)}" target="_blank" rel="noopener">Instagram</a>`, cfg?.google_reviews_url && `<a href="${esc(cfg.google_reviews_url)}" target="_blank" rel="noopener">Google</a>`].filter(Boolean).join(' &middot; ')}</p></div>
    </div><div class="legal"><span>Essential oils and body oils are not sold to diagnose, prescribe, or treat any disease or injury. If you have a health concern, consult a physician. &copy; ${new Date().getFullYear()} Dawah Bookshop. <a href="/admin/">Staff</a></span>
      ${payMarks(cfg)}<span class="credit">Website by <a href="https://hishaamabdul.dev/" target="_blank" rel="noopener">Hishaam Abdul Muhaimin</a></span></div></div></footer>`);

  $('.menu').onclick = e => { const o = $('#nav').classList.toggle('open'); e.currentTarget.setAttribute('aria-expanded', o); };
  navMenus();
  searchSuggest();
  $('#cartbtn').onclick = $('#cartbtn-m').onclick = openCart; $('#closecart').onclick = closeCart; $('#scrim').onclick = closeCart;
  document.addEventListener('keydown', e => { if (e.key === 'Escape') closeCart(); });
  Cart.on(() => { updateBadge(); if ($('#drawer').classList.contains('open')) renderCart(); });
  updateBadge();
  syncHearts();
  fillHours();
  revealOnScroll();
  return cfg;
}


// ----- shop hours (the one place they're kept; also update the JSON-LD block in index.html) -----
// Minutes after midnight, Los Angeles time. Index 0 = Sunday. Friday has a break from 1:00 to 2:15.
const SHOP_HOURS = [[], [[600, 1080]], [[600, 1080]], [[600, 1080]], [[600, 1080]], [[600, 780], [855, 1080]], [[600, 900]]];
const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const clock = m => { const h = Math.floor(m / 60), mm = m % 60, h12 = h % 12 || 12; return `${h12}${mm ? ':' + String(mm).padStart(2, '0') : ''} ${h < 12 ? 'am' : 'pm'}`; };
const spans = d => SHOP_HOURS[d].map(([a, b]) => `${clock(a)} &ndash; ${clock(b)}`).join(', ') || 'Closed';
// Table rows, Monday first, with days that share hours grouped ("Monday – Thursday").
function hoursRows() {
  const order = [1, 2, 3, 4, 5, 6, 0], rows = [];
  for (const d of order) {
    const last = rows[rows.length - 1];
    if (last && spans(last.to) === spans(d) && d !== 0) last.to = d; else rows.push({ from: d, to: d });
  }
  return rows.map(r => `<tr><td>${DAYS[r.from]}${r.to !== r.from ? ' &ndash; ' + DAYS[r.to] : ''}</td><td>${spans(r.from)}</td></tr>`).join('');
}
// "Open now · closes 6 pm", "Closed · opens Monday 10 am", ... from the current time in Los Angeles.
function openStatus(now = new Date()) {
  const parts = Object.fromEntries(new Intl.DateTimeFormat('en-US', { timeZone: 'America/Los_Angeles', weekday: 'short', hour: 'numeric', minute: 'numeric', hourCycle: 'h23' })
    .formatToParts(now).map(p => [p.type, p.value]));
  const day = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'].indexOf(parts.weekday), min = +parts.hour * 60 + +parts.minute;
  const today = SHOP_HOURS[day];
  const cur = today.find(([a, b]) => min >= a && min < b);
  if (cur) return { open: true, text: `Open now &middot; closes ${clock(cur[1])}` };
  const later = today.find(([a]) => a > min);
  if (later) return { open: false, text: today.some(([, b]) => b <= min) ? `On a break &middot; back at ${clock(later[0])}` : `Closed &middot; opens ${clock(later[0])} today` };
  for (let i = 1; i <= 7; i++) {
    const d = (day + i) % 7;
    if (SHOP_HOURS[d].length) return { open: false, text: `Closed &middot; opens ${i === 1 ? 'tomorrow' : DAYS[d]} ${clock(SHOP_HOURS[d][0][0])}` };
  }
  return { open: false, text: 'Closed' };
}
// Fills every <table class="hours" data-hours> and [data-open] on the page.
function fillHours() {
  $$('[data-hours]').forEach(t => t.innerHTML = hoursRows());
  const s = openStatus();
  $$('[data-open]').forEach(e => { e.innerHTML = s.text; e.classList.toggle('isopen', s.open); e.hidden = false; });
}
// Two badges: #cartn in the desktop nav, #cartn-m on the phone header button.
function updateBadge() {
  const now = Cart.count();
  for (const n of $$('#cartn, #cartn-m')) {
    n.textContent = now;
  }
  // The phone cart shows only a count bubble, and only once something is in the cart.
  const m = $('#cartn-m'); if (m) m.hidden = !now;
  const b = $('#cartbtn');
  if (b) {
    b.setAttribute('aria-label', now ? `Open cart, ${now} item${now === 1 ? '' : 's'}` : 'Open cart, empty');
    // A small gold count sits on the cart icon while there's something in it.
    b.classList.toggle('has', now > 0);
  }
  updateTotal();
}
// The running total beside the cart icon (desktop), worked out the same way as the cart drawer: deals and bundles
// included, before shipping and tax. A newer call wins if the cart changes while prices are loading.
let totalRun = 0;
async function updateTotal() {
  const el = $('#carttot'); if (!el) return;
  const run = ++totalRun, items = Cart.items();
  if (!items.length) { el.textContent = money(0); return; }
  const map = await Store.lookup(items.map(i => i.id)).catch(() => null);
  if (run !== totalRun || !map) return;
  const deals = {};
  items.forEach(i => { const p = map[i.id], k = p && dealKey(p); if (k) deals[k] = (deals[k] || 0) + i.qty; });
  el.textContent = money(items.reduce((a, i) => {
    const p = map[i.id]; if (!p) return a;
    const k = dealKey(p); return a + lineTotal(p, i.qty, k ? deals[k] : i.qty);
  }, 0));
}

// Sections below the first one ease in as they scroll into view (CSS skips this when reduced motion is on).
// Pages that load content after the header (like the home page) call this again once it's in,
// since sections that started on screen may have been pushed below it.
function revealOnScroll() {
  if (!('IntersectionObserver' in window) || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const io = new IntersectionObserver(es => es.forEach(e => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { rootMargin: '0px 0px -8% 0px' });
  $$('main > section:not(:first-child):not(.reveal)').forEach(s => {
    if (s.getBoundingClientRect().top < innerHeight) return; // already on screen: leave it alone
    s.classList.add('reveal'); io.observe(s);
  });
}
function openCart() { renderCart(); $('#drawer').classList.add('open'); $('#scrim').classList.add('open'); $('#drawer').setAttribute('aria-hidden', 'false'); $('#closecart').focus(); }
function closeCart() { $('#drawer')?.classList.remove('open'); $('#scrim')?.classList.remove('open'); $('#drawer')?.setAttribute('aria-hidden', 'true'); }

// ----- Quantity box for a cart line: − [number you can type in] +. Used in the cart drawer and on the checkout page. -----
const qtyBox = (id, qty, name) => `<div class="stepper"><button type="button" data-d="-1" data-id="${id}" aria-label="One fewer">&minus;</button>`
  + `<input class="qin" type="text" inputmode="numeric" pattern="[0-9]*" maxlength="4" value="${qty}" data-id="${id}" aria-label="Quantity of ${esc(name)}">`
  + `<button type="button" data-d="1" data-id="${id}" aria-label="One more">+</button></div>`;
// A typed number: blank or not a number puts the old one back, 0 takes the item out, and over the limit is cut down to it.
function readQty(input, old, min = 0) {
  const n = parseInt(input.value.replace(/\D/g, ''), 10);
  if (!Number.isFinite(n) || n < min) { input.value = old; return null; }
  if (n > Cart.max) { input.value = Cart.max; maxNote(); return Cart.max; }
  return n;
}
const maxNote = () => toast(Cart.max >= 5000 ? `Up to ${Cart.max} of one item per order. For more, please call us.`
  : 'Up to 99 of one item online. For more, call us or ask about a wholesale account.');
function wireQty(root) {
  $$('[data-d]', root).forEach(b => b.onclick = () => {
    const id = +b.dataset.id, now = Cart.get()[id] || 0;
    if (+b.dataset.d > 0 && now >= Cart.max) return maxNote();
    Cart.setQty(id, now + +b.dataset.d);
  });
  $$('.qin', root).forEach(inp => {
    inp.onfocus = () => inp.select();
    inp.onkeydown = e => { if (e.key === 'Enter') { e.preventDefault(); inp.blur(); } };
    inp.onchange = () => { const id = +inp.dataset.id, n = readQty(inp, Cart.get()[id] || 0); if (n !== null) Cart.setQty(id, n); };
  });
}

async function renderCart() {
  const cfg = await Store.config();
  const map = await Store.lookup(Cart.items().map(i => i.id));
  const items = Cart.items().filter(i => map[i.id]);
  if (items.length !== Cart.items().length) { const c = {}; items.forEach(i => c[i.id] = i.qty); try { localStorage.setItem('dbs_cart', JSON.stringify(c)); } catch {} }
  const box = $('#cartitems'), foot = $('#cartfoot');
  if (!items.length) {
    box.innerHTML = '<div class="empty"><p>Your cart is empty.</p><a class="btn" href="/shop.html">Browse the shop</a></div>'; foot.style.display = 'none'; return;
  }
  foot.style.display = '';
  let sub = 0;
  const deals = {};
  items.forEach(i => { const k = dealKey(map[i.id]); if (k) deals[k] = (deals[k] || 0) + i.qty; });
  box.innerHTML = items.map(i => {
    const p = map[i.id], k = dealKey(p), t = lineTotal(p, i.qty, k ? deals[k] : i.qty); sub += t;
    const link = `/product.html?id=${p.id}`;
    return `<div class="line">${thumb(p)}<div><a class="nm" href="${link}">${esc(fullName(p))}</a>${p.pickup_only ? PONLY : ''}
      ${qtyBox(p.id, i.qty, fullName(p))}</div>
      <div class="right"><strong>${money(t)}</strong><br><button class="iconbtn small" data-rm="${p.id}" aria-label="Remove ${esc(p.name)}" style="font-size:.8rem;text-decoration:underline">Remove</button></div></div>`;
  }).join('');
  const short = cfg.customer && sub < cfg.wholesale_min_cents;
  foot.innerHTML = `<div class="totals"><div class="grand"><span>Subtotal</span><span>${money(sub)}</span></div></div>
    ${items.some(i => map[i.id].pickup_only) ? `<p class="small" style="margin:6px 0 12px"><strong>This order is pickup only,</strong> because it has a fresh item we can't ship. You'll pick it all up at 4801 Crenshaw Blvd.</p>`
      : '<p class="small muted" style="margin:6px 0 12px">Shipping and tax are calculated at checkout.</p>'}
    ${short ? `<div class="alert info small">Wholesale orders have a ${money(cfg.wholesale_min_cents)} minimum. Add ${money(cfg.wholesale_min_cents - sub)} more.</div>` : ''}
    <a class="btn" style="width:100%" href="/checkout.html" ${short ? 'aria-disabled="true" onclick="return false"' : ''}>Checkout</a>${payMarks(cfg)}`;
  wireQty(box);
  $$('[data-rm]', box).forEach(b => b.onclick = () => Cart.setQty(+b.dataset.rm, 0));
}

function toast(msg) {
  let t = $('#toast');
  if (!t) { document.body.insertAdjacentHTML('beforeend', '<div id="toast" role="status"></div>'); t = $('#toast'); }
  t.textContent = msg; t.classList.add('show'); clearTimeout(t._h); t._h = setTimeout(() => t.classList.remove('show'), 1800);
}

// No printed books are in the online shop yet, so the book section and book searches say how to get one.
const BOOK_NOTE = `Looking for a book? Our books aren't online yet, so call <a href="tel:3232990335">(323) 299-0335</a> or <a href="/contact.html?topic=product">send us a message</a> and we'll check the shelf for you.`;

// Photo tiles for the Oil Library and each shop section (home, wholesale and Our Story pages). Each tile prefers a photo of
// what the section is named for (a bitters bottle for "Bitters & Herbal Remedies"); sections with no photo are left out.
function sectionTiles(items) {
  const cats = [...new Set(items.map(p => p.category))];
  return `<a class="tile wide" href="/oils.html"><span class="img"><img loading="lazy" src="/img/banners/oils-studio.jpg" alt=""></span><b>Oil Library</b><small>1,500+ scents</small></a>` + cats.map(c => {
    const word = c.split(/[\s&]+/)[0].toLowerCase(), all = items.filter(p => p.category === c && p.image);
    const first = all.find(p => p.name.toLowerCase().includes(word)) || all[0];
    return first ? `<a class="tile" href="/shop.html?cat=${encodeURIComponent(c)}"><span class="img"><img loading="lazy" src="${esc(first.image)}" alt=""></span><b>${esc(c)}</b></a>` : '';
  }).join('');
}

// ----- the back button lands where you left -----
// Lists are drawn a moment after the page opens, so the browser's own "go back to my spot" comes too early and people ended
// up at the top. Each list page calls Place.keep() once its products are drawn: it goes to the old spot (only on back,
// forward or refresh) and remembers the new one when leaving. `more` adds what else to remember, like how many are showing.
const Place = {
  key: () => 'place:' + location.pathname + location.search,
  was: (() => { try { return ['back_forward', 'reload'].includes(performance.getEntriesByType('navigation')[0]?.type)
    && JSON.parse(sessionStorage.getItem('place:' + location.pathname + location.search)) || null; } catch { return null; } })(),
  keep(more = () => ({})) {
    addEventListener('pagehide', () => { try { sessionStorage.setItem(this.key(), JSON.stringify({ y: Math.round(scrollY), ...more() })); } catch {} });
    const y = this.was?.y; if (!y) return;
    const go = () => { if (!moved) scrollTo({ top: y, behavior: 'instant' }); };
    let moved = false; // once they scroll themselves, leave them alone
    ['wheel', 'touchstart', 'keydown', 'pointerdown'].forEach(t => addEventListener(t, () => moved = true, { once: true, passive: true }));
    go(); document.fonts?.ready.then(go); setTimeout(go, 400);
  },
};

// ----- products -----
// Photo, or a neutral placeholder for items we don't have a picture of yet.
const CAT_ICON = { 'Bath & Body Bases': 'drop', 'Bitters & Herbal Remedies': 'drop', 'Shea & Butters': 'drop', 'Body Care': 'drop', 'Books & Prayer Items': 'book' };
function photo(p, cls = '') {
  return p.image ? `<img loading="lazy" src="${esc(p.image)}" alt="">`
    : `<div class="ph ${cls}">${icon(CAT_ICON[p.category] || 'box')}<span>${esc(p.category)}</span></div>`;
}
const thumb = p => p.image ? `<img src="${esc(p.image)}" alt="">` : `<div class="ph sm">${icon('box')}</div>`;

// The small line over a card's name: who makes it and how big it is ("Herboganic ... 5 oz"), so the name itself stays short.
// The maker comes from the product's name, or from the start of its description; with neither, the section is shown.
const MAKERS = [['Al-Falah'], ['Al-Daffah'], ['Al-Qimma'], ['Amalico'], ['Bajen'], ['Dabur'], ['Essential Palace'], ["Fleur's"], ['Gye Nyame'],
  ['Harlem', 'Harlem Fragrance'], ['Herbist'], ['Herboganic'], ['Mandingo'], ['Natural Wonderz'], ['Nature Life'], ['Ninon'], ['Pyary'], ['Satya'], ['Serene Herbs'], ['Skmei']];
const CAT_SHORT = { 'Books & Prayer Items': 'Prayer items', 'Bitters & Herbal Remedies': 'Herbal remedies' };
function cardName(it) {
  let title = it.title || it.name, maker = '', size = '';
  const p = it.options[0], desc = p.description || '';
  for (const [word, label] of MAKERS) {
    if (title === 'Ninon African Black Soap') break; // the card shows no maker, and there are two African Black Soaps
    if (title.startsWith(word + ' ')) title = title.slice(word.length + 1);
    else if (title.endsWith(` (${word})`)) title = title.slice(0, -word.length - 3);
    else if (!desc.startsWith(word + ' ')) continue;
    maker = label || word; break;
  }
  title = title.replace(/ \((\d[\d.]* ?(?:oz|g|ml|lb|ct|gallon)|\d+-pack)\)$/i, (m, s) => { size = s; return ''; });
  if (!size && it.options.length === 1) size = desc.match(/\b\d+(?:\.\d+)? (?:oz|g|ml|lb)\b/)?.[0] || '';
  return { title, maker: maker || CAT_SHORT[it.category] || it.category, size };
}

// `it` is a grouped item from groupProducts(); items with several sizes get a size picker, starting on the cheapest size
// that can be bought. The price shown is always the price of the size that the cart button adds.
// Fresh items (sea moss gel, lemonade, soursop tea) can't be shipped. Said in red on the card, product page and in the cart.
const PONLY = '<span class="ponly">Pickup only</span>';
function productCard(it) {
  const multi = it.options.length > 1, can = it.options.filter(o => o.in_stock && !o.no_price);
  const p = multi && can.length ? can.reduce((a, b) => b.price_cents < a.price_cents ? b : a) : it.options[0];
  const dealText = o => o.bundle_qty > 1 ? `${o.bundle_qty} for ${money(o.bundle_cents)}` : o.tier_qty > 1 && o.tier_cents ? `${money(o.tier_cents)} each for ${o.tier_qty}+` : '';
  const priceText = o => money(o.price_cents) + (o.retail_cents !== o.price_cents ? `<s>${money(o.retail_cents)}</s>` : ''), deal = dealText(p);
  const ratings = it.options.filter(o => o.rating_count);
  const rc = ratings.reduce((a, o) => a + o.rating_count, 0), ra = rc ? ratings.reduce((a, o) => a + o.rating_avg * o.rating_count, 0) / rc : 0;
  const rating = rc ? `<div class="rating">${stars(Math.round(ra * 10) / 10)} <span>(${rc})</span></div>` : '';
  const inStock = it.options.some(o => o.in_stock);
  // No price yet: no "$0.00" on the card, and the button calls the shop instead of adding to the cart.
  const noPrice = it.options.every(o => o.no_price), n = cardName(it), href = `/product.html?id=${p.id}`;
  const pick = multi ? `<label class="size"><span class="szname">${esc(p.opt)}</span>${icon('down')}<select class="optsel" aria-label="Size of ${esc(it.name)}">${it.options.map(o => `<option value="${o.id}" data-opt="${esc(o.opt)}" data-deal="${esc(dealText(o))}" data-price="${o.no_price ? '' : esc(priceText(o))}" ${o === p ? 'selected' : ''} ${o.in_stock ? '' : 'disabled'}>${esc(o.opt)}, ${money(o.price_cents)}${o.in_stock ? '' : o.no_price ? ' (call for price)' : ' (out)'}</option>`).join('')}</select></label>` : '';
  const notes = pick + (deal || it.options.some(dealText) ? `<span class="deal">${deal}</span>` : '') + (it.options.some(o => o.pickup_only) ? PONLY : '');
  return `<article class="card${it.image ? '' : ' nophoto'}">${it.best_seller || it.sale ? `<span class="bsbadge">${it.sale ? 'Sale' : 'Best seller'}</span>` : ''}<a class="img" href="${href}" tabindex="-1" aria-hidden="true">${photo(it)}</a>${heartBtn(it.options.map(o => o.id).join(','), it.name)}
    <div class="body"><div class="cat"><span>${esc(n.maker)}</span>${it.best_seller || it.sale ? `<span class="bsword">${it.sale ? 'Sale' : 'Best seller'}</span>` : ''}${n.size ? `<span class="wt">${esc(n.size)}</span>` : ''}</div><h3><a href="${href}">${esc(n.title)}</a></h3>${it.note ? `<div class="onote">${esc(it.note)}</div>` : ''}${rating}
    <div class="buy"><div class="pr">${noPrice ? '' : `<span class="bprice">${priceText(p)}</span>${notes ? `<div class="notes">${notes}</div>` : ''}`}</div>${inStock ? `<button class="btn sm" aria-label="Add ${esc(it.name)} to cart" title="Add to cart" data-add="${p.id}" data-multi="${multi ? 1 : ''}">${icon('plus')}${icon('check')}</button>`
      : noPrice ? `<a class="callus" href="tel:3232990335">Call for price</a>` : `<span class="soldout">Out of stock</span>`}</div></div></article>`;
}

// Picking a size shows that size's name and price on the card.
document.addEventListener('change', e => {
  const o = e.target.matches?.('.card .optsel') && e.target.selectedOptions[0]; if (!o) return;
  const card = e.target.closest('.card');
  card.querySelector('.szname').textContent = o.dataset.opt;
  if (o.dataset.price) card.querySelector('.bprice').innerHTML = o.dataset.price;
  const deal = card.querySelector('.deal'); if (deal) deal.textContent = o.dataset.deal;
});

// The product (size) a card's buttons act on: the chosen size when it has a dropdown.
const buyId = buy => { const b = buy.querySelector('[data-add]'); return b.dataset.multi ? +buy.querySelector('.optsel').value : +b.dataset.add; };
// Card buttons are a plain Add: each tap puts one in the cart, the button shows "Added" with a check for a moment,
// and the note says how many are now in the cart. Quantities are changed in the cart, at checkout or on the product page.
function wireProducts(root, prods) {
  const map = Object.fromEntries(prods.map(p => [p.id, p]));
  $$('[data-add]', root).forEach(b => {
    const buy = b.closest('.buy');
    b.onclick = () => {
      const id = buyId(buy), had = Cart.get()[id] || 0;
      if (had >= Cart.max) return maxNote();
      Cart.add(id);
      toast(`Added ${fullName(map[id])}${had ? ` (${had + 1} in your cart)` : ''}${map[id].pickup_only ? '. Pickup only.' : ''}`);
      b.classList.add('added'); clearTimeout(b._t); b._t = setTimeout(() => b.classList.remove('added'), 1600);
    };
  });
  syncHearts();
}

// ----- reviews -----
function stars(avg) {
  const v = Math.max(0, Math.min(5, +avg || 0));
  return `<span class="stars" style="--r:${v}" role="img" aria-label="${v} out of 5 stars"></span>`;
}

function reviewCard(r) {
  const who = `${esc(r.name)}${r.city ? ', ' + esc(r.city) : ''}`;
  const tag = r.verified ? '<span class="badge">Verified purchase</span>' : r.source === 'in-store' ? '<span class="badge gold">In-store customer</span>'
    : r.source === 'google' ? `<a class="rs-g sm" href="${esc(window.GOOGLE_URL || 'https://www.google.com/maps?cid=16188118729822345106')}" target="_blank" rel="noopener" title="Read this review on Google">Google</a>` : '';
  return `<article class="review"><div class="rhead">${stars(r.rating)}${tag}</div>
    ${r.title ? `<h3>${esc(r.title)}</h3>` : ''}<p>${esc(r.body)}</p>
    <div class="small muted">${who} &middot; ${new Date(r.created_at).toLocaleDateString([], { month: 'short', year: 'numeric' })}${r.product_name ? ` &middot; <a href="/product.html?id=${r.product_id}">${esc(r.product_name)}</a>` : ''}</div>
    ${r.reply ? `<div class="reply"><strong>Dawah Bookshop replied:</strong> ${esc(r.reply)}</div>` : ''}</article>`;
}

// Renders a review form into `box`. opts: { product_id, order_token, title, onDone }
function reviewForm(box, opts = {}) {
  const id = 'rf' + Math.random().toString(36).slice(2, 8);
  box.innerHTML = `<form class="rform" id="${id}" novalidate>
    ${opts.title ? `<h3>${esc(opts.title)}</h3>` : ''}
    <div class="err alert err" hidden></div>
    <fieldset class="starpick"><legend>Your rating</legend>${[5, 4, 3, 2, 1].map(n => `<input type="radio" name="r" id="${id}s${n}" value="${n}"><label for="${id}s${n}" title="${n} star${n > 1 ? 's' : ''}">&#9733;</label>`).join('')}</fieldset>
    <div class="row"><div class="field"><label for="${id}n">Your name</label><input id="${id}n" autocomplete="given-name" required></div>
      <div class="field"><label for="${id}c">City (optional)</label><input id="${id}c"></div></div>
    <div class="field"><label for="${id}t">Headline (optional)</label><input id="${id}t" maxlength="100"></div>
    <div class="field"><label for="${id}b">Your review</label><textarea id="${id}b" rows="3" required></textarea></div>
    <div class="hp" aria-hidden="true"><label>Website<input name="website" tabindex="-1" autocomplete="off"></label></div>
    <button class="btn sm">Submit review</button>
    <p class="small muted" style="margin:8px 0 0">Only your first name and last initial are shown. Reviews appear after a quick check by our staff.</p></form>`;
  const f = $('#' + id);
  f.onsubmit = async e => {
    e.preventDefault();
    const err = $('.err', f); err.hidden = true;
    try {
      await api('/api/reviews', { product_id: opts.product_id || 0, order_token: opts.order_token || '', rating: +(f.querySelector('[name=r]:checked')?.value || 0),
        name: $(`#${id}n`).value, city: $(`#${id}c`).value, title: $(`#${id}t`).value, body: $(`#${id}b`).value, website: f.website.value });
      box.innerHTML = '<div class="alert ok">Thank you! Your review was received and will appear once our staff approves it.</div>';
      opts.onDone?.();
    } catch (er) { err.textContent = er.message; err.hidden = false; }
  };
}

// The product card's look is the "Bookshop card" block in site.css. (The boxed card it replaced, Dec 18, 2026, is kept in
// Documents\Dawah-saves\cards-before-bookshop.)
document.documentElement.dataset.cs = 'book';
// Cards and home photos have the pointed mosque arch (chosen Dec 20, 2026): every html[data-arch] rule in site.css.
document.documentElement.dataset.arch = '';
// Shop pages only: notes and choices are plain text there, while the staff pages keep their colored boxes.
if (!location.pathname.startsWith('/admin')) document.documentElement.dataset.store = '';
// Leftovers from the style trials on localhost.
['cardStyle', 'btnStyle', 'heartPlace', 'trialCorners', 'trialFont', 'trialPair', 'cardTrial'].forEach(k => { try { localStorage.removeItem(k); } catch {} });

