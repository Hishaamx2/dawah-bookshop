# Dawah Bookshop

This is the online store I built for Dawah Bookshop, a shop at 4801 Crenshaw Blvd in Los Angeles. It sells oils, bitters and herbal remedies, shea butter, soap, hair care, books and prayer items.

It replaces the shop's old Wix site. I built it so customers can order online, other stores can buy wholesale, and the staff can run everything from one dashboard.

**Live demo:** https://dawah-bookshop-production.up.railway.app

It will move to dawahbookshop.net at launch.

## What it does

**Shoppers**
- Browse and search the products, plus an Oil Library with about 1,500 scents in different sizes
- Order with USPS or UPS shipping, or pick up at the shop for free
- Make an account to save items and see past orders
- Leave reviews, which the staff approve before they show up

**Wholesale buyers**
- Apply for an account and see wholesale prices once they're approved
- Order with a minimum, or print the wholesale price list

**Staff**
- See new orders, print packing slips and pick lists, and add tracking numbers
- Change products, prices, stock, photos and the home page banner without touching code
- Approve wholesale accounts and reviews, and read messages from the contact form

## How shipping works

Checkout doesn't guess at shipping. Every product has a packed size and weight, and the site tries the shop's boxes from cheapest to most expensive until it finds one the whole order fits in. It also prices USPS Ground Advantage for the customer's ZIP code and uses that if it's cheaper. The staff can see which box to pack the order in.

## Built with

- C# and ASP.NET Core (.NET 10)
- SQLite
- HTML, CSS and JavaScript, no framework
- Docker, hosted on Railway
- Stripe for card payments. It's built in but not turned on yet, so for now orders are saved as pay later.

Prices are always worked out on the server, passwords are hashed with PBKDF2, and logins use HttpOnly cookies.

## Run it

You need the .NET 10 SDK. The project is set up for Windows, and the Dockerfile builds it for Linux.

```
dotnet run
```

Then open http://localhost:5000. The first run creates the database, fills it with the products in `Seed/`, and prints a login for the staff dashboard at `/admin/`.

To reset that password:

```
dotnet run -- reset-admin NewPassword123
```

## Settings

All of these are optional and set as environment variables.

| Variable | What it's for |
|---|---|
| `DATA_DIR` | Where the database and uploaded photos are kept (default is `data/`) |
| `PUBLIC_URL` | The site's address, used in emails and payment links |
| `DAWAH_ADMIN_PASSWORD` | First staff password, only used when the database is created |
| `STRIPE_SECRET_KEY`, `STRIPE_WEBHOOK_SECRET` | Turns on card payments |
| `SMTP_HOST`, `SMTP_PORT`, `SMTP_USER`, `SMTP_PASS`, `SMTP_FROM` | Turns on order emails |
| `GOOGLE_PLACES_API_KEY` | Shows live Google reviews |

Tax, shipping boxes, wholesale discounts and the rest are changed in the dashboard.

## Files

- `Program.cs`: the pages, API and staff dashboard routes
- `Services.cs`: logins, search, prices, email, Stripe and Google reviews
- `Shipping.cs`: boxes, USPS zones and shipping prices
- `Catalog.cs`: loads the products and the Oil Library
- `Db.cs`: the database
- `Seed/`: the starting products, oils and prices
- `wwwroot/`: the store, with the staff dashboard in `wwwroot/admin/`
