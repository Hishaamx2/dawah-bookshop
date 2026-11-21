# Dawah Bookshop: store + order system

A storefront, checkout, wholesale accounts, and a staff dashboard for packing and shipping orders.
ASP.NET Core (.NET 10) + SQLite. No separate database server. Everything lives in the `data/` folder.

## Run it

```
dotnet run
```

Open http://localhost:5000 (the port is printed). **First run prints a staff login** (user `admin`
and a random password). Sign in at `/admin/`, then change the password under Settings.
To set or reset the admin password: `dotnet run -- reset-admin NewPassword123`.

## How an order flows

1. Customer shops, checks out (USPS or UPS shipping, priced by the box the order fits in, or free pickup at 4801 Crenshaw).
2. The order lands in **/admin/** under *To pack* with a red marker, a badge on the tab, and
   (if you click "Sound off") a beep. If email is configured, the shop inbox gets an email too.
3. Staff open the order: ship-to address (Copy button), items to tick off, customer note, phone/email.
   **Print packing slip** or **Print pick list** (all items across open orders).
4. Pick the carrier and box, buy the label (USPS Click-N-Ship or ups.com), enter the **label cost** and
   **tracking number**, click **Mark shipped**. The customer is emailed a tracking link for that carrier.
   The panel shows whether the label cost more or less than the customer paid for shipping, and the
   Orders tab totals that for the last 30 days.
5. Pickup orders: **Mark picked up**.

## Wholesale

Buyers apply at `/wholesale.html`, staff approve under **Wholesale** (and can mark an account
tax-exempt and/or on invoice terms). Approved buyers sign in to see wholesale prices
(per-product price, or the default % discount from Settings), with a minimum order.
The page shows the discount and minimum from Settings, a "See what you'd pay" row (a best seller from each section with its
retail and wholesale price, `/api/wholesale/samples`), the sections, three steps, the apply form, sign-in and a short FAQ.

## Price list & Oil Library

The shop's Nov 2020 price list (the 27-page PDF) was transcribed into `Seed/oils.tsv` and
`Seed/supplies.tsv` and is imported automatically the first time the site starts (once only).

- **Oil Library** (`/oils.html`): ~1,650 scents in six sections (incense/burning oils, burning oils on
  sale, body oils, designer-inspired body oils, essential & carrier oils, imported Arabian oils), each
  with its sizes (½ lb / 1 lb / 5 lb or 1 / 4 / 8 / 16 oz, etc.). Staff edit prices, stock and
  visibility under **Oil Library** in the dashboard.
- **Supplies** (sticks, cones, charcoal, resins, prayer items, soaps, bases, bottles, jars...) are
  normal shop products; ones with sizes show a size picker. Add photos in **Products**.
- Designer-type and brand-named oils are listed as "*Name* Type" with an "Inspired by ..." line and a
  not-affiliated disclaimer on the Designer page.
- Price-list items have their wholesale price set equal to the listed price (the list is already
  wholesale-level), so the default wholesale discount does not apply to them.

## Shop photos

83 photos the shop posted on its Yelp page (customer-posted photos were left out) were reviewed;
56 are in `wwwroot/img/products/`. Most shop items now use the Nov 2026 photos instead; the old ones are still
used on the essential-oils tab of the Oil Library. The "On our shelves" row on Our Story links to best sellers by name.
Products shown in those photos that weren't on the price list (Bajen body bars, Al-Falah honeys,
Hemani oils, deodorants, toothpastes, capsules, diffuser, burner...) were added as **hidden drafts with
no price** (`Seed/photo_products.tsv`). In the dashboard: Products > **Show drafts**, set a price, tick
*Visible in shop*. The site won't show a product priced at $0.

## Nov 2026 photo shoot

`Seed/shop_2026.txt` lists the products photographed in the shop (photos edited in Photoroom, resized into
`wwwroot/img/shop/`), with the current retail prices. It is imported once on startup: every shop item is hidden, then the
photographed ones are shown again (existing products updated in place) or added. Items with no readable price come in
hidden; price them under Products. It also sets the 4 oz prices in the Oil Library from the same notes.

**Shop sections:** in Nov 2026 the small sections were folded into broad ones (once, on startup, `Catalog.RegroupCategories2026`):
Bitters & Herbal Remedies (bitters, teas, tonics, supplements, honey, sea moss), Shea Butter & Body Care, Soap, Hair Care and
Books & Prayer Items, plus the Oil Library. The Shop menu and home-page tiles are built from product categories, so typing a new
category on a product adds a section. Old `?cat=` links redirect to the new section.
The home page shows a row per section (3+ items): title, a one-line blurb (`BLURB` in `index.html`), "Shop all", and 4 products,
led by ones ticked **Best seller** in the product form. On phones each row swipes sideways.

**Pickup only:** fresh items (sea moss gel, lemonades, soursop tea) have *Pickup only* ticked in the product form.
They show a "Pickup only" badge, and an order containing one can only be placed for pickup.

## Product gallery export

`Products.pdf` (the shop's full Wix product gallery, 73 items) added 57 rows from
`Seed/gallery_products.tsv`: bitters and herbal tonics, Attote, Chekora, black seed soaps,
Essential Palace deodorants (18 scents), a sixth Al-Falah honey, and 19 herbal teas. It also priced and
published the honey and castile soap drafts. Castile soap uses a **quantity price** ($20, or $15 each for
3+), which staff can set on any product in the edit form.

## Google reviews (home page)

The home page leads with the Google rating (4.6 from 452 reviews, set under Settings > Website) and links
to the Google listing. To also show live Google review cards (Google only allows this through its API):

1. In Google Cloud Console, create a project, enable **Places API (New)**, and create an **API key**
   (restrict it to the Places API).
2. Set the environment variable `GOOGLE_PLACES_API_KEY` to that key and restart the site.

The site then finds the listing automatically, shows the 4-5 star reviews Google returns (Google
returns up to 5), updates the rating/count, and links "Write a review" straight to Google's review
form. Results are cached for 6 hours, so it makes only a few calls a day.

## Reviews

- The home page puts reviews first: right under the banner and trust strip, the reviews section (Google rating,
  "Write a review on Google", scrolling review cards) comes before the shop sections.
- Customers can review any product (product page). Every review waits under
  **Reviews** in the dashboard until staff approve it; staff can also post a public reply or hide it.
- After an order ships or is picked up, the customer's order page lets them review each item. Those
  reviews show a **Verified purchase** badge.
- **Add an in-store review** lets staff post feedback a walk-in customer gave and agreed to share.
- Public reviews show only first name + last initial.
- The Yelp badge (rating, count, link) is set under Settings > Website. Update the numbers from your
  Yelp page now and then, or blank the rating to hide it. Yelp reviews themselves are not copied onto
  the site (Yelp's terms don't allow it); the badge links to them instead.
- Home page banner: the slides at the top of the home page are edited under Settings > Home page
  banner (photo, label, title, text, button and link; up to 6, shown in order). Use them for new
  arrivals, seasonal specials and sales. Every page also has a search bar in the header.
- Instagram: the home page has a Follow button and shows the posts listed under Settings > Website
  (paste a post or reel link per line; 3 looks best). They load through Instagram's own embed, so
  swap in newer posts now and then. The footer links to the account too.
- TikTok: next to the Instagram posts, the home page plays videos customers made about the shop (with a short note), in TikTok's
  official player. Paste video links (one per line, up to 6) under Settings > Website. Empty hides the section.

## Other pages

`about.html` (our story), `faq.html`, `policies.html` (shipping, returns, privacy, terms),
`contact.html` (form messages land in the dashboard **Inbox**), `product.html?id=N` (one page per
product), and `price-sheet.html` (printable wholesale price list for signed-in wholesale buyers).

**Shop hours** live in one place: `SHOP_HOURS` in `wwwroot/app.js`. They fill the hours tables on the home page, Our Story
and Visit & Contact, plus an "Open now / Closed · opens ..." line worked out from Los Angeles time. If the hours change,
also update the `openingHoursSpecification` block at the top of `index.html` (that's what Google reads). Visit & Contact
also has a Google map, an Instagram follow box, and a short tip under the message topic (`?topic=wholesale` preselects one).

**Before launch, read `policies.html` and `faq.html` and adjust them.** The return window, damage
reporting window and shipping times are sensible drafts, not your confirmed policy.

## Turning on card payments (Stripe)

Without Stripe, orders are saved as "pay later" and staff mark them paid (cash, phone, Zelle...).
To take cards online, create a Stripe account, then set:

| Variable | Value |
|---|---|
| `STRIPE_SECRET_KEY` | `sk_live_...` (use `sk_test_...` first) |
| `STRIPE_WEBHOOK_SECRET` | `whsec_...` from a webhook pointing at `https://YOURSITE/stripe/webhook`, event `checkout.session.completed` |
| `PUBLIC_URL` | `https://YOURSITE` |

Card orders appear for staff only after payment succeeds.

## Email alerts (optional)

Set `SMTP_HOST`, `SMTP_PORT` (587), `SMTP_USER`, `SMTP_PASS`, `SMTP_FROM`. Staff alerts go to the
"Notification email" in Settings; customers get confirmation and shipped emails.

## Shipping (USPS and UPS)

Checkout prices shipping **by box** (`Shipping.cs`). Settings > **Shipping boxes** lists the boxes the shop
uses, each with its inside size, weight limit, what the customer pays and what the label usually costs:

| Box | Customer pays |
|---|---|
| USPS Small Flat Rate (8⅝ × 5⅜ × 1⅝) | $14 |
| USPS Medium Flat Rate (11 × 8½ × 5½ or 13⅝ × 11⅞ × 3⅜) | $24 |
| USPS Large Flat Rate (12 × 11¾ × 5½) | $34 |
| UPS 4×4×12, 5×5×12, 7×7×10, 7×7×12, 10×8×8 | $24 |
| UPS 9×9×9, 10×10×10 | $30 |
| UPS 11×11×11, 12×12×12 | $36 |

USPS label costs are the Oct 4, 2026 commercial flat rates ($12.95 / $22.02 / $32.75). The UPS boxes are
Simple Rate sizes; their "usual cost" numbers are UPS's lowest-zone starting prices, so check a few real labels.

Every product has a **packed size** (L × W × H inches). Staff can enter it in the product form; blank uses an
estimate from what the product is (soap bar, 1 lb tub, 16 oz bottle...), shown in gray. For each carrier,
checkout tries the boxes from cheapest up and uses the first one everything fits in (it places the items like a
packer would, bottles may lie down) under the weight limit. If nothing fits, the order is priced by the weight
table, but never less than that carrier's biggest box, and the order says to weigh it. The order panel shows
**Pack in: ...** with the box checkout picked, already selected for the label. A box with no inside size is
only picked by hand.

**USPS Ground Advantage:** once the customer types their ZIP, checkout also prices Ground Advantage: the order's
weight plus 4 oz of packing, the USPS zone from Crenshaw (USPS zone chart for ZIPs starting 900, Nov 1, 2026) and the
commercial price table (Notice 123, Oct 4, 2026), plus a markup (Settings, default $1) rounded up to the dollar. If
that beats the Flat Rate box, the USPS option uses it, packed in the smallest of the shop's own boxes that fits (Flat
Rate boxes are Priority only). For example, one soap or a 6 oz oil is $9 to LA and $10 to New York instead of $14 or $24.
Both tables live in `Shipping.cs`; update them when USPS changes prices (usually January and July).

The weight tables are still used for orders too big for any box. The panel shows whether each label cost more
or less than the customer paid, and the Orders tab totals that for the last 30 days.

## Settings you should review

Tax rate (9.5% is a placeholder for LA), USPS and UPS rate tiers, box costs, wholesale discount and
minimum, product weights. All are editable in the dashboard. They are estimates until you set them.

## Deploying

Needs any host that runs .NET 10 (a small VPS, Azure App Service, Fly.io, Railway...) with HTTPS and a
persistent disk for `data/` (set `DATA_DIR` to its path). **Back up `data/dawah.db` regularly**.
It holds all orders and accounts.

**Railway:** the `Dockerfile` builds and runs the site. New project > Deploy from GitHub repo, then:
1. Add a **Volume** to the service mounted at `/data` (database and uploaded photos live there).
2. Under Variables, set `DAWAH_ADMIN_PASSWORD` (the staff login for user `admin`, used only when the
   database is first created) and `PUBLIC_URL` once you know the site's address.
3. Settings > Networking > **Generate Domain** for a `*.up.railway.app` link, or add a custom domain.

## Google reviews in the home-page strip

14 five-star Google reviews (`Seed/google_reviews.tsv`, imported once) are shown word for word with
the reviewer's Google name and a "Google" label linking to the listing. Dates are approximate months
(Google shows "5 months ago"). Staff can hide any of them, or approve new ones, under **Reviews**.
