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
  camera: '<rect x="3" y="3" width="18" height="18" rx="5"/><circle cx="12" cy="12" r="4"/><circle cx="17.5" cy="6.5" r=".5" fill="currentColor"/>',
};
// "@name" from an Instagram profile link.
const igHandle = url => '@' + ((url || '').match(/instagram\.com\/([A-Za-z0-9_.]+)/)?.[1] || 'dawahbookshop');
const icon = name => `<svg class="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${ICONS[name]}</svg>`;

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
  add(id, q = 1) { const c = this.get(); c[id] = Math.min((c[id] || 0) + q, 5000); this.set(c); },
  setQty(id, q) { const c = this.get(); if (q <= 0) delete c[id]; else c[id] = q; this.set(c); },
  clear() { this.set({}); },
  count() { return Object.values(this.get()).reduce((a, b) => a + b, 0); },
  items() { return Object.entries(this.get()).map(([id, qty]) => ({ id: +id, qty })); },
  on(f) { this._l.push(f); },
};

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

// Dropdowns under Shop and Oil Library. Fills each one the first time it's opened, from the live categories and oil sections,
// so empty categories never show. Desktop opens on hover; the arrow button (and phones) toggle it.
function navMenus() {
  const fill = {
    async shop() {
      const counts = {};
      groupProducts(await Store.products()).forEach(p => counts[p.category] = (counts[p.category] || 0) + 1);
      return `<a href="/shop.html"><strong>All products</strong></a>` + Object.keys(counts).sort().map(c =>
        `<a href="/shop.html?cat=${encodeURIComponent(c)}">${esc(c)} <span>${counts[c]}</span></a>`).join('');
    },
    async oils() {
      const { sections } = await api('/api/library');
      return sections.map(s => `<a href="/oils.html?section=${encodeURIComponent(s.key)}">${esc(s.label)} <span>${s.count}</span></a>`).join('')
        + `<a href="/price-sheet.html"><strong>Printable price sheet</strong></a>`;
    },
  };
  $$('.dd').forEach(dd => {
    const panel = dd.querySelector('.ddpanel'), btn = dd.querySelector('.ddbtn');
    let loaded = null;
    const load = () => loaded ||= fill[dd.dataset.dd]().then(h => panel.innerHTML = h).catch(() => { loaded = null; });
    dd.addEventListener('pointerenter', load);
    dd.addEventListener('focusin', load);
    btn.onclick = () => { load(); const o = dd.classList.toggle('open'); btn.setAttribute('aria-expanded', o); };
  });
  document.addEventListener('click', e => $$('.dd.open').forEach(dd => { if (!dd.contains(e.target)) { dd.classList.remove('open'); dd.querySelector('.ddbtn').setAttribute('aria-expanded', false); } }));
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
      const oils = r.scents.map(s => `<a role="option" href="/oils.html?section=${esc(s.section)}&q=${encodeURIComponent(s.name)}"><span class="ph oil"></span><span><b>${esc(s.name)}</b><small>${esc(s.label)}</small></span><em>from ${money(Math.min(...s.options.map(o => o.price_cents)))}</em></a>`).join('');
      const total = r.total_products + r.total_scents;
      box.innerHTML = total ? (prod ? `<div class="sg-h">Shop</div>${prod}` : '') + (oils ? `<div class="sg-h">Oil Library</div>${oils}` : '')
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
    if (!it) { it = byKey[key] = { key, name: p.name, category: p.category, image: p.image, description: p.description, featured: false, best_seller: false, sold: 0, options: [] }; items.push(it); }
    it.options.push(p);
    it.featured ||= p.featured;
    it.best_seller ||= !!p.best_seller;
    it.sold = Math.max(it.sold, p.sold || 0);
    if (!it.image && p.image) it.image = p.image;
  }
  items.forEach(it => it.options.sort((a, b) => a.opt_sort - b.opt_sort));
  return items;
}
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
  const cust = cfg?.customer;
  const cur = k => active === k ? 'aria-current="page"' : '';
  document.body.insertAdjacentHTML('afterbegin', `
    <a class="sr skip" href="#main">Skip to content</a>
    <div class="topbar"><div class="wrap"><span>${esc(cfg?.announcement || 'Serving Crenshaw for over 50 years · Ships nationwide')}</span>
      <span><span class="hide-sm">${esc(shop.address)} &middot; </span><a href="tel:${esc(tel(shop.phone))}">${esc(shop.phone)}</a></span></div></div>
    <header class="site"><div class="wrap">
      <a class="brand" href="/"><img src="/img/logo.png" alt="">Dawah Bookshop</a>
      <form class="hsearch" action="/search.html" role="search"><label for="hq" class="sr">Search the shop and Oil Library</label>
        <input id="hq" name="q" type="search" autocomplete="off" placeholder="Search oils, shea, soap&hellip;" value="${esc(active === 'search' ? new URLSearchParams(location.search).get('q') || '' : '')}"
          role="combobox" aria-expanded="false" aria-controls="suggest" aria-autocomplete="list">
        <button aria-label="Search">${icon('search')}</button><div class="suggest" id="suggest" role="listbox" hidden></div></form>
      <button class="cartbtn cartbtn-m" id="cartbtn-m" aria-label="Open cart">${icon('bag')}<span class="n" id="cartn-m">0</span></button>
      <button class="menu" aria-label="Menu" aria-expanded="false">${icon('menu')}</button>
      <nav class="main" id="nav">
        <div class="dd" data-dd="shop"><a href="/shop.html" ${cur('shop')}>Shop</a><button class="ddbtn" aria-expanded="false" aria-label="Shop categories"></button><div class="ddpanel"></div></div>
        <div class="dd" data-dd="oils"><a href="/oils.html" ${cur('oils')}>Oil Library</a><button class="ddbtn" aria-expanded="false" aria-label="Oil Library sections"></button><div class="ddpanel"></div></div>
        <a href="/wholesale.html" ${cur('wholesale')}>${cust ? 'My Wholesale Account' : 'Wholesale'}</a>
        <a href="/about.html" ${cur('about')}>Our Story</a>
        <a href="/contact.html" ${cur('contact')}>Visit &amp; Contact</a>
        <button class="cartbtn" id="cartbtn" aria-label="Open cart">Cart <span class="n" id="cartn">0</span></button>
      </nav></div></header>
    <div class="scrim" id="scrim"></div>
    <aside class="drawer" id="drawer" aria-label="Shopping cart" aria-hidden="true">
      <header><h2>Your cart</h2><button class="iconbtn" id="closecart" aria-label="Close cart">&times;</button></header>
      <div class="items" id="cartitems"></div>
      <footer id="cartfoot"></footer></aside>`);
  const goog = cfg?.google;
  if (goog?.url) window.GOOGLE_URL = goog.url;
  document.body.insertAdjacentHTML('beforeend', `
    <footer class="site"><div class="wrap"><div class="cols">
      <div><h3>Dawah Bookshop</h3><p>Wholesale &amp; retail books, oils, incense, shea butter, soaps and more. Family-run on Crenshaw for over 50 years.</p>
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
    const was = +n.textContent, first = !n.dataset.ready;
    n.textContent = now; n.dataset.ready = 1;
    if (now > was && !first) { n.classList.remove('pop'); void n.offsetWidth; n.classList.add('pop'); }
  }
}

// Sections below the first one ease in as they scroll into view (CSS skips this when reduced motion is on).
// Pages that load content after the header (like the home page) call this again once it's in,
// since sections that started on screen may have been pushed below it.
function revealOnScroll() {
  if (!('IntersectionObserver' in window) || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const io = new IntersectionObserver(es => es.forEach(e => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { rootMargin: '0px 0px -8% 0px' });
  $$('main > section:not(:first-child):not(.reveal), main > .trust:not(.reveal)').forEach(s => {
    if (s.getBoundingClientRect().top < innerHeight) return; // already on screen: leave it alone
    s.classList.add('reveal'); io.observe(s);
  });
}
function openCart() { renderCart(); $('#drawer').classList.add('open'); $('#scrim').classList.add('open'); $('#drawer').setAttribute('aria-hidden', 'false'); $('#closecart').focus(); }
function closeCart() { $('#drawer')?.classList.remove('open'); $('#scrim')?.classList.remove('open'); $('#drawer')?.setAttribute('aria-hidden', 'true'); }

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
    const link = p.library ? `/oils.html?section=${p.library}&q=${encodeURIComponent(p.grp)}` : `/product.html?id=${p.id}`;
    return `<div class="line">${thumb(p)}<div><a class="nm" href="${link}">${esc(fullName(p))}</a>
      <div class="stepper"><button data-d="-1" data-id="${p.id}" aria-label="Fewer">&minus;</button><span>${i.qty}</span><button data-d="1" data-id="${p.id}" aria-label="More">+</button></div></div>
      <div class="right"><strong>${money(t)}</strong><br><button class="iconbtn small" data-rm="${p.id}" aria-label="Remove ${esc(p.name)}" style="font-size:.8rem;text-decoration:underline">Remove</button></div></div>`;
  }).join('');
  const short = cfg.customer && sub < cfg.wholesale_min_cents;
  foot.innerHTML = `<div class="totals"><div class="grand"><span>Subtotal</span><span>${money(sub)}</span></div></div>
    <p class="small muted" style="margin:6px 0 12px">Shipping and tax are calculated at checkout.</p>
    ${short ? `<div class="alert info small">Wholesale orders have a ${money(cfg.wholesale_min_cents)} minimum. Add ${money(cfg.wholesale_min_cents - sub)} more.</div>` : ''}
    <a class="btn" style="width:100%" href="/checkout.html" ${short ? 'aria-disabled="true" onclick="return false"' : ''}>Checkout</a>${payMarks(cfg)}`;
  $$('[data-d]', box).forEach(b => b.onclick = () => Cart.setQty(+b.dataset.id, (Cart.get()[b.dataset.id] || 0) + +b.dataset.d));
  $$('[data-rm]', box).forEach(b => b.onclick = () => Cart.setQty(+b.dataset.rm, 0));
}

function toast(msg) {
  let t = $('#toast');
  if (!t) { document.body.insertAdjacentHTML('beforeend', '<div id="toast" role="status"></div>'); t = $('#toast'); }
  t.textContent = msg; t.classList.add('show'); clearTimeout(t._h); t._h = setTimeout(() => t.classList.remove('show'), 1800);
}

// Photo tiles for the Oil Library and each shop section (home, wholesale and Our Story pages). Each tile prefers a photo of
// what the section is named for (a bitters bottle for "Bitters & Herbal Remedies"); sections with no photo are left out.
function sectionTiles(items) {
  const cats = [...new Set(items.map(p => p.category))];
  return `<a class="tile" href="/oils.html"><img loading="lazy" src="/img/oil-sections/all-wide.jpg" alt=""><span class="tbadge">1,600+ scents</span><div><span>Oil Library</span><span aria-hidden="true">&rarr;</span></div></a>` + cats.map(c => {
    const word = c.split(/[\s&]+/)[0].toLowerCase(), all = items.filter(p => p.category === c && p.image);
    const first = all.find(p => p.name.toLowerCase().includes(word)) || all[0];
    return first ? `<a class="tile" href="/shop.html?cat=${encodeURIComponent(c)}"><img loading="lazy" src="${esc(first.image)}" alt=""><div><span>${esc(c)}</span><span aria-hidden="true">&rarr;</span></div></a>` : '';
  }).join('');
}

// ----- products -----
// Photo, or a neutral placeholder for items we don't have a picture of yet.
const CAT_ICON = { 'Bath & Body Bases': 'drop', 'Bitters & Herbal Remedies': 'drop', 'Shea Butter & Body Care': 'drop', 'Books & Prayer Items': 'book' };
function photo(p, cls = '') {
  return p.image ? `<img loading="lazy" src="${esc(p.image)}" alt="">`
    : `<div class="ph ${cls}">${icon(CAT_ICON[p.category] || 'box')}<span>${esc(p.category)}</span></div>`;
}
const thumb = p => p.image ? `<img src="${esc(p.image)}" alt="">` : `<div class="ph sm">${icon('box')}</div>`;

// `it` is a grouped item from groupProducts(); items with several sizes get a size picker.
function productCard(it) {
  const p = it.options[0], multi = it.options.length > 1;
  const wholesale = p.retail_cents !== p.price_cents;
  const deal = (it.options.some(o => o.pickup_only) ? '<div class="pickup">Pickup only</div>' : '')
    + (!multi && p.bundle_qty > 1 ? `<div class="deal">${p.bundle_qty} for ${money(p.bundle_cents)}</div>`
    : p.tier_qty > 1 && p.tier_cents ? `<div class="deal">${p.tier_qty}+ for ${money(p.tier_cents)} each</div>` : '');
  const ratings = it.options.filter(o => o.rating_count);
  const rc = ratings.reduce((a, o) => a + o.rating_count, 0), ra = rc ? ratings.reduce((a, o) => a + o.rating_avg * o.rating_count, 0) / rc : 0;
  const rating = rc ? `<div class="rating">${stars(Math.round(ra * 10) / 10)} <span>(${rc})</span></div>` : '';
  const prices = it.options.map(o => o.price_cents), same = Math.min(...prices) === Math.max(...prices);
  const price = multi ? `${same ? '' : '<span class="from">from</span> '}${money(Math.min(...prices))}` : money(p.price_cents) + (wholesale ? `<s>${money(p.retail_cents)}</s>` : '');
  const inStock = it.options.some(o => o.in_stock);
  const pick = multi ? `<label class="sr" for="opt${p.id}">Size</label><select class="optsel" id="opt${p.id}">${it.options.map(o => `<option value="${o.id}" ${o.in_stock ? '' : 'disabled'}>${esc(o.opt)}, ${money(o.price_cents)}${o.in_stock ? '' : o.no_price ? ' (call for price)' : ' (out)'}</option>`).join('')}</select>` : '';
  return `<article class="card${it.image ? '' : ' nophoto'}">${it.best_seller ? '<span class="bsbadge">Best seller</span>' : ''}<a class="img" href="/product.html?id=${p.id}" tabindex="-1" aria-hidden="true">${photo(it)}</a>
    <div class="body"><div class="cat">${esc(it.category)}</div><h3><a href="/product.html?id=${p.id}">${esc(it.name)}</a></h3>${rating}
    <div class="price">${price}</div>${deal}${pick}
    <div class="buy">${inStock ? `<button class="btn sm" data-add="${p.id}" data-multi="${multi ? 1 : ''}">Add to cart</button>` : `<span class="badge grey">${it.options.every(o => o.no_price) ? 'Call for price' : 'Out of stock'}</span>`}</div></div></article>`;
}

function wireProducts(root, prods) {
  const map = Object.fromEntries(prods.map(p => [p.id, p]));
  $$('[data-add]', root).forEach(b => b.onclick = () => {
    const id = b.dataset.multi ? +b.closest('.card').querySelector('.optsel').value : +b.dataset.add;
    Cart.add(id); toast(`Added ${fullName(map[id])}`);
  });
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
