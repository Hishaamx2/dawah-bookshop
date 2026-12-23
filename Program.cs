using System.Text.Json;
using System.Text.RegularExpressions;
using DawahBookshop;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.FileProviders;

Db.Dir = Environment.GetEnvironmentVariable("DATA_DIR") ?? "data";
Db.Init();

// CLI: dotnet run -- reset-admin <new-password>
if (args.Length == 2 && args[0] == "reset-admin")
{
    using var c = Db.Open();
    var h = Auth.Hash(args[1]);
    if (c.Row("SELECT id FROM staff WHERE username='admin'") is null) c.Exec("INSERT INTO staff(username,password_hash) VALUES('admin',$h)", ("$h", h));
    else c.Exec("UPDATE staff SET password_hash=$h WHERE username='admin'", ("$h", h));
    Console.WriteLine("Admin password updated.");
    return;
}

using (var c = Db.Open())
{
    if (c.Row("SELECT id FROM staff LIMIT 1") is null)
    {
        var pw = Environment.GetEnvironmentVariable("DAWAH_ADMIN_PASSWORD") ?? Auth.NewToken(5);
        c.Exec("INSERT INTO staff(username,password_hash) VALUES('admin',$h)", ("$h", Auth.Hash(pw)));
        Console.WriteLine("=====================================================");
        Console.WriteLine("  First run: staff login created");
        Console.WriteLine($"  Username: admin   Password: {pw}");
        Console.WriteLine("  Change it after signing in at /admin/");
        Console.WriteLine("=====================================================");
    }
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = null);
var app = builder.Build();

// Behind a hosting proxy (Railway), trust its forwarded headers so cookies are marked Secure
// and login rate limits see each visitor's real IP instead of the proxy's.
if (Environment.GetEnvironmentVariable("RAILWAY_ENVIRONMENT") is not null || Environment.GetEnvironmentVariable("TRUST_PROXY") == "1")
{
    var fwd = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
    fwd.KnownIPNetworks.Clear(); fwd.KnownProxies.Clear();
    app.UseForwardedHeaders(fwd);
}

app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    ctx.Response.Headers["Referrer-Policy"] = "same-origin";
    Site.Saw(ctx);
    var m = ctx.Request.Method;
    var path = ctx.Request.Path.Value ?? "";
    if ((m is "POST" or "PUT" or "DELETE") && path.StartsWith("/api/") && path != "/api/admin/upload"
        && !(ctx.Request.ContentType ?? "").StartsWith("application/json"))
    {
        ctx.Response.StatusCode = 415; return;
    }
    try { await next(); }
    catch (InvalidOperationException e) when (e.InnerException is System.Text.DecoderFallbackException && !ctx.Response.HasStarted)
    {
        // Body wasn't valid UTF-8 (browsers always send UTF-8; this guards scripts/bad clients).
        ctx.Response.StatusCode = 400;
        await ctx.Response.WriteAsJsonAsync(new { error = "The request contained invalid characters." });
    }
});

// Page addresses that don't exist get the friendly "page not found" page (with a 404 status) instead of a blank one.
// API calls, images and other files keep their plain 404.
app.UseStatusCodePages(async sc =>
{
    var ctx = sc.HttpContext;
    var path = ctx.Request.Path.Value ?? "";
    if (ctx.Response.StatusCode != 404 || !HttpMethods.IsGet(ctx.Request.Method) || path.StartsWith("/api/")
        || Path.GetExtension(path) is not ("" or ".html")) return;
    ctx.Response.ContentType = "text/html; charset=utf-8";
    ctx.Response.Headers.CacheControl = "no-cache";
    await ctx.Response.SendFileAsync(Path.Combine(app.Environment.WebRootPath, "404.html"));
});

// For search engines: which pages exist (every shop product and Oil Library section included).
app.MapGet("/robots.txt", (HttpContext ctx) =>
    Results.Text($"User-agent: *\nDisallow: /admin/\nDisallow: /checkout.html\nDisallow: /order.html\nSitemap: {ctx.Request.Scheme}://{ctx.Request.Host}/sitemap.xml\n", "text/plain"));
app.MapGet("/sitemap.xml", (HttpContext ctx) =>
{
    using var c = Db.Open();
    var b = $"{ctx.Request.Scheme}://{ctx.Request.Host}";
    var urls = new List<string> { "/", "/shop.html", "/oils.html", "/wholesale.html", "/about.html", "/contact.html", "/faq.html", "/policies.html" };
    urls.AddRange(Catalog.Shelves.Select(s => $"/oils.html?section={s.Key}"));
    // One page per product (the first size of products sold in several sizes).
    urls.AddRange(c.Rows("SELECT MIN(id) id FROM products WHERE active=1 AND library='' GROUP BY CASE WHEN grp='' THEN 'p' || id ELSE 'g' || grp END ORDER BY MIN(sort)")
        .Select(r => $"/product.html?id={r.Long("id")}"));
    var xml = new System.Text.StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
    foreach (var u in urls) xml.Append("  <url><loc>").Append(System.Security.SecurityElement.Escape(b + u)).Append("</loc></url>\n");
    return Results.Text(xml.Append("</urlset>\n").ToString(), "application/xml");
});

// Store pages go out with their link preview tags filled in (see Preview). Staff pages are sent as they are.
var webRoot = Path.GetFullPath(app.Environment.WebRootPath) + Path.DirectorySeparatorChar;
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value ?? "";
    if (path == "/") path = "/index.html";
    var file = Path.GetFullPath(Path.Combine(webRoot, path.TrimStart('/')));
    if (!HttpMethods.IsGet(ctx.Request.Method) || !path.EndsWith(".html") || path.StartsWith("/admin/")
        || !file.StartsWith(webRoot) || !File.Exists(file)) { await next(); return; }
    var html = await File.ReadAllTextAsync(file);
    using (var c = Db.Open()) html = Preview.Inject(html, ctx, c);
    ctx.Response.ContentType = "text/html; charset=utf-8";
    ctx.Response.Headers.CacheControl = "no-cache";
    await ctx.Response.WriteAsync(html);
});

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // Pages, styles and scripts revalidate on every visit so site updates show up right away.
    // Pictures cache for an hour, so a photo replaced under the same name shows up within the hour.
    OnPrepareResponse = f =>
    {
        f.Context.Response.Headers.CacheControl = Path.GetExtension(f.File.Name) is ".html" or ".css" or ".js" ? "no-cache" : "public, max-age=3600";
    },
});
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.GetFullPath(Path.Combine(Db.Dir, "uploads"))),
    RequestPath = "/uploads",
});

static IResult Bad(string msg, int code = 400) => Results.Json(new { error = msg }, statusCode: code);
static string S(JsonElement e, string k, int max = 200)
{
    if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(k, out var v) || v.ValueKind != JsonValueKind.String) return "";
    var s = v.GetString()!.Trim();
    return s.Length > max ? s[..max] : s;
}
static long N(JsonElement e, string k) =>
    e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (long)Math.Round(v.GetDouble()) : 0;
// A product or box measurement in inches, rounded to 1/8": 0 when missing or out of range (0 = estimate it).
static double Inches(JsonElement e, string k) =>
    e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.GetDouble() is > 0 and <= 60 ? Math.Round(v.GetDouble() * 8) / 8 : 0;
static string Now() => DateTime.UtcNow.ToString("o");
// A shopper account's saved items (hearts): product ids, newest last.
static List<long> SavedIds(Dictionary<string, object?> m) { try { return JsonSerializer.Deserialize<List<long>>(m.Str("saved")) ?? new(); } catch { return new(); } }
static List<long> IdList(JsonElement b, string k) => b.ValueKind == JsonValueKind.Object && b.TryGetProperty(k, out var a) && a.ValueKind == JsonValueKind.Array
    ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out _)).Select(x => x.GetInt64()).Distinct().Take(300).ToList() : new();
// Adds ids saved on this device before signing in to the account's list.
static void MergeSaved(Microsoft.Data.Sqlite.SqliteConnection c, Dictionary<string, object?> m, List<long> more)
{
    var list = SavedIds(m); list.AddRange(more.Where(x => !list.Contains(x)));
    c.Exec("UPDATE members SET saved=$s, last_seen=$n WHERE id=$i", ("$s", (object?)JsonSerializer.Serialize(list.TakeLast(300))), ("$n", Now()), ("$i", m["id"]));
}
// "Layla Hassan" -> "Layla H." so public reviews don't expose full names.
static string ShortName(string n)
{
    var p = n.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    return p.Length > 1 ? $"{p[0]} {char.ToUpperInvariant(p[^1][0])}." : n.Trim();
}
static string Num(long id) => $"DB-{1000 + id}";
var emailRx = new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$");
var zipRx = new Regex(@"^\d{5}(-\d{4})?$");
var stateRx = new Regex(@"^[A-Za-z]{2}$");
var statuses = new HashSet<string> { "new", "packing", "shipped", "delivered", "picked_up", "cancelled" };

// ---------- public ----------

app.MapGet("/api/config", (HttpContext ctx) =>
{
    using var c = Db.Open();
    var s = Settings.All(c);
    var cust = Auth.Customer(ctx, c);
    var mem = Auth.Member(ctx, c);
    return Results.Json(new
    {
        shop = new { name = s["shop_name"], phone = s["shop_phone"], email = s["shop_email"], address = s["shop_address"] },
        pickup_enabled = s["pickup_enabled"] == "1",
        ship_carriers = Pricing.Carriers(s).Select(k => new { key = k, name = Pricing.CarrierNames[k] }).ToList(),
        tax_rate_pct = double.Parse(s["tax_rate_pct"]),
        wholesale_min_cents = long.Parse(s["wholesale_min_cents"]),
        free_ship_over_cents = long.Parse(s["free_ship_over_cents"]),
        card_payments = Stripe.Enabled,
        announcement = s["announcement"],
        yelp = new { url = s["yelp_url"], rating = s["yelp_rating"], count = s["yelp_count"] },
        google_reviews_url = s["google_reviews_url"],
        google = new { url = s["google_reviews_url"], rating = s["google_rating"], count = s["google_count"] },
        home_slides = JsonSerializer.Deserialize<JsonElement>(s["home_slides"]),
        instagram_url = s["instagram_url"],
        instagram_posts = s["instagram_posts"].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        tiktok_videos = s["tiktok_videos"].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        yelp_embeds = s["yelp_embeds"].Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim().Split('|')).Where(p => p.Length == 3)
            .Select(p => new { id = p[0], uid = p[1], name = p[2] }).ToList(),
        // A signed-in shopper account: first name for the header, and the saved items (hearts).
        member = mem is null ? null : new { name = mem.Str("name"), saved = SavedIds(mem) },
        customer = cust is null ? null : new
        {
            business_name = cust.Str("business_name"), contact_name = cust.Str("contact_name"), email = cust.Str("email"),
            phone = cust.Str("phone"), addr1 = cust.Str("addr1"), addr2 = cust.Str("addr2"), city = cust.Str("city"),
            state = cust.Str("state"), zip = cust.Str("zip"), net_terms = cust.Long("net_terms") == 1, tax_exempt = cust.Long("tax_exempt") == 1,
        },
    });
});

// Main shop products (not the Oil Library), or specific ids (any kind) for the cart: ?ids=1,2,3
// or every size of some oils, given as any size's id or section:name, split by "|": ?oil=1548  ?oil=body:Egyptian Musk|incense:Nag Champa
// or the oils to show under an oil's page ("You may also like"), by its id: ?like=1548
app.MapGet("/api/products", (HttpContext ctx, string? ids, string? oil, long? like) =>
{
    using var c = Db.Open();
    if (like is { } oilPage) oil = string.Join('|', Catalog.Like(c, oilPage));
    var cust = Auth.Customer(ctx, c);
    var disc = Pricing.Discount(Settings.All(c));
    List<Dictionary<string, object?>> rows;
    if (ids is not null)
    {
        var list = ids.Split(',').Select(s => long.TryParse(s, out var v) ? v : 0).Where(v => v > 0).Distinct().Take(300).ToList();
        rows = list.Count == 0 ? new() : c.Rows($"SELECT * FROM products WHERE active=1 AND id IN ({string.Join(',', list)})");
    }
    else if (oil is not null)
    {
        rows = new();
        foreach (var key in oil.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(200))
        {
            string lib, grp;
            if (long.TryParse(key, out var oilId))
            {
                if (c.Row("SELECT library, grp FROM products WHERE id=$i", ("$i", oilId)) is not { } one) continue;
                (lib, grp) = (one.Str("library"), one.Str("grp"));
            }
            else
            {
                var colon = key.IndexOf(':');
                if (colon < 1) continue;
                (lib, grp) = (key[..colon], key[(colon + 1)..].Trim());
            }
            if (!Catalog.ShownSections.Contains(lib)) continue;
            rows.AddRange(c.Rows($"SELECT * FROM products WHERE active=1 AND library=$l AND grp=$g AND {Catalog.OilShown} ORDER BY opt_sort, id", ("$l", lib), ("$g", grp)));
        }
    }
    else rows = c.Rows("SELECT * FROM products WHERE active=1 AND library='' ORDER BY sort, opt_sort, id");
    var ratings = c.Rows("SELECT product_id, COUNT(*) n, ROUND(AVG(rating),1) avg FROM reviews WHERE status='approved' AND product_id IS NOT NULL GROUP BY product_id")
        .ToDictionary(r => r.Long("product_id"), r => r);
    // Best sellers: units sold over the last year, counted per product (all sizes together). The top 8 with at least
    // 3 sold get the badge, along with anything staff tick as "Best seller".
    static string Key(Dictionary<string, object?> p) => p.Str("grp") == "" ? "p" + p.Long("id") : "g" + p.Str("grp");
    var sold = c.Rows("""
        SELECT p.id, p.grp, SUM(i.qty) n FROM order_items i JOIN orders o ON o.id=i.order_id JOIN products p ON p.id=i.product_id
        WHERE o.status NOT IN ('pending_payment','cancelled') AND p.library='' AND o.created_at >= date('now','-365 days')
        GROUP BY p.id
        """).GroupBy(Key).ToDictionary(g => g.Key, g => g.Sum(r => r.Long("n")));
    var top = sold.Where(kv => kv.Value >= 3).OrderByDescending(kv => kv.Value).Take(8).Select(kv => kv.Key).ToHashSet();
    return Results.Json(rows.Select(p =>
    {
        var rt = ratings.GetValueOrDefault(p.Long("id"));
        var key = Key(p);
        return new
        {
        sold = sold.GetValueOrDefault(key), best_seller = p.Long("featured") == 1 || top.Contains(key),
        rating_count = rt is null ? 0 : rt.Long("n"),
        rating_avg = rt is null ? 0.0 : Convert.ToDouble(rt["avg"]),
        id = p["id"], name = p["name"], category = p["category"], description = p.Str("description").Replace(" from our Flatbush Ave. collection", ""), // an old price-list name, not for customers
        image = p.Str("image") != "" ? p.Str("image") : Catalog.OilColorImage(p.Str("library"), p.Str("grp")),
        grp = p["grp"], opt = p["opt"], opt_sort = p["opt_sort"], family = p["family"], variant = p["variant"], note = p["note"], library = p["library"],
        price_cents = Pricing.UnitCents(p, cust is not null, disc),
        retail_cents = p["price_cents"],
        bundle_qty = cust is null ? p["bundle_qty"] : 0L, bundle_cents = cust is null ? p["bundle_cents"] : 0L,
        tier_qty = cust is null ? p["tier_qty"] : 0L, tier_cents = cust is null ? p["tier_cents"] : 0L,
        // A $0 product is shown (the shop hasn't priced it yet) but can't be bought: it reads as "call for price".
        in_stock = p.Long("in_stock") == 1 && p.Long("price_cents") > 0, no_price = p.Long("price_cents") <= 0,
        featured = p.Long("featured") == 1, pickup_only = p.Long("pickup_only") == 1,
        };
    }).ToList());
});

// Oil Library: one entry per scent with its sizes. ?section=incense|body|essential (old keys sale/designer map to their shelf)
app.MapGet("/api/library", (HttpContext ctx, string? section) =>
{
    using var c = Db.Open();
    var stats = c.Rows("SELECT library, COUNT(DISTINCT grp) n, COALESCE(MIN(CASE WHEN price_cents>0 THEN price_cents END), 0) lo FROM products WHERE active=1 AND library!='' AND " + Catalog.OilShown + " GROUP BY library")
        .ToDictionary(r => r.Str("library"));
    // The sizes really sold on each shelf, smallest first.
    var sizesOf = c.Rows("SELECT library, opt FROM products WHERE active=1 AND library!='' AND opt!='' AND " + Catalog.OilShown + " GROUP BY library, opt ORDER BY MIN(opt_sort)").ToList();
    // One entry per shelf (see Catalog.Shelves). from_cents: the cheapest size, for the "from $X" on the landing cards.
    var sections = Catalog.Shelves.Where(s => s.Parts.Any(stats.ContainsKey)).Select(s =>
    {
        var parts = s.Parts.Where(stats.ContainsKey).Select(p => stats[p]).ToList();
        var prices = parts.Select(p => p.Long("lo")).Where(v => v > 0).ToList();
        return new
        {
            key = s.Key, label = s.Label, sizes = sizesOf.Where(r => s.Parts.Contains(r.Str("library"))).Select(r => r.Str("opt")).Distinct().ToList(),
            count = parts.Sum(p => p.Long("n")), from_cents = prices.Count > 0 ? prices.Min() : 0, description = s.Description,
            // How many scents come from each part, e.g. { incense: 329, sale: 106 }, for filters like "On sale".
            parts = s.Parts.Where(stats.ContainsKey).ToDictionary(p => p, p => stats[p].Long("n")),
        };
    }).ToList();
    var shelf = Catalog.ShelfOf(section);
    if (shelf is null) return Results.Json(new { sections, scents = Array.Empty<object>() });
    var cust = Auth.Customer(ctx, c);
    var disc = Pricing.Discount(Settings.All(c));
    var rows = c.Rows($"SELECT * FROM products WHERE active=1 AND {Catalog.OilShown} AND library IN ({string.Join(",", shelf.Parts.Select((_, i) => "$l" + i))}) ORDER BY grp COLLATE NOCASE, library, opt_sort",
        shelf.Parts.Select((p, i) => ("$l" + i, (object)p)).ToArray());
    // Grouped by section too, so a scent sold both at full price and on sale shows as two rows.
    var scents = rows.GroupBy(r => (r.Str("library"), r.Str("grp"))).Select(g => new
    {
        name = g.Key.Item2, part = g.Key.Item1, note = g.First().Str("note"),
        image = g.Select(p => p.Str("image")).FirstOrDefault(i => i != "") ?? Catalog.OilColorImage(g.Key.Item1, g.Key.Item2),
        options = g.Select(p => new { id = p["id"], opt = p["opt"], price_cents = Pricing.UnitCents(p, cust is not null, disc), in_stock = p.Long("in_stock") == 1 }).ToList(),
    }).ToList();
    return Results.Json(new { sections, section = shelf.Key, scents });
});

// One search for the shop and the Oil Library (the search box at the top of every page).
// Every word typed must appear in the item; names that start with the search come first. ?q=musk&limit=6
app.MapGet("/api/search", (HttpContext ctx, string? q, int? limit) =>
{
    var words = Search.Words(q ?? "");
    if (words.Length == 0) return Results.Json(new { products = Array.Empty<object>(), scents = Array.Empty<object>(), total_products = 0, total_scents = 0 });
    var max = Math.Clamp(limit ?? 6, 1, 2000);
    var phrase = Search.Norm(q!);
    using var c = Db.Open();
    var cust = Auth.Customer(ctx, c);
    var disc = Pricing.Discount(Settings.All(c));
    var labels = Catalog.Sections.ToDictionary(s => s.Key, s => s.Label);

    // Only a description's first line counts: the lines under it are how-to tips that mention other things ("stir into tea").
    var products = c.Rows("SELECT * FROM products WHERE active=1 AND library='' ORDER BY sort, opt_sort, id")
        .GroupBy(p => p.Str("grp") == "" ? "p" + p.Long("id") : "g" + p.Str("grp"))
        .Select(g => (Rows: g.ToList(), Name: g.Key[0] == 'g' ? g.First().Str("grp") : g.First().Str("name")))
        .Select(x => (x.Rows, x.Name, Score: Search.Score(x.Name, $"{x.Name} {x.Rows[0].Str("category")} {x.Rows[0].Str("description").Split('\n')[0]}", words, phrase)))
        .Where(x => x.Score > 0)
        // Searching for a whole section ("shea butter", "soap") puts that section ahead of oils that share the word.
        .Select(x => (x.Rows, x.Name, Score: x.Score + ((" " + Search.Norm(x.Rows[0].Str("category")) + " ").Contains(" " + phrase + " ") ? 10 : 0)))
        .OrderByDescending(x => x.Score).ToList();
    var scents = c.Rows("SELECT * FROM products WHERE active=1 AND library!='' AND " + Catalog.OilShown + " ORDER BY grp COLLATE NOCASE, opt_sort")
        .Where(p => Catalog.ShownSections.Contains(p.Str("library")))
        .GroupBy(p => (p.Str("library"), p.Str("grp")))
        .Select(g => (Rows: g.ToList(), Score: Search.Score(g.Key.Item2, $"{g.Key.Item2} {g.First().Str("note")} {labels.GetValueOrDefault(g.Key.Item1)}", words, phrase)))
        .Where(x => x.Score > 0).OrderByDescending(x => x.Score).ToList();

    return Results.Json(new
    {
        total_products = products.Count, total_scents = scents.Count,
        products = products.Take(max).Select(x => new
        {
            id = x.Rows[0]["id"], name = x.Name, category = x.Rows[0]["category"], image = x.Rows.Select(r => r.Str("image")).FirstOrDefault(i => i != "") ?? "",
            price_cents = x.Rows.Min(r => Pricing.UnitCents(r, cust is not null, disc)), sizes = x.Rows.Count, score = x.Score,
        }),
        scents = scents.Take(max).Select(x => new
        {
            name = x.Rows[0]["grp"], note = x.Rows[0]["note"], section = x.Rows[0]["library"], label = labels.GetValueOrDefault(x.Rows[0].Str("library")), score = x.Score,
            image = x.Rows.Select(r => r.Str("image")).FirstOrDefault(i => i != "") ?? Catalog.OilColorImage(x.Rows[0].Str("library"), x.Rows[0].Str("grp")),
            options = x.Rows.Select(p => new { id = p["id"], opt = p["opt"], price_cents = Pricing.UnitCents(p, cust is not null, disc), in_stock = p.Long("in_stock") == 1 }),
        }),
    });
});

Pricing.Quote QuoteFrom(HttpContext ctx, Microsoft.Data.Sqlite.SqliteConnection c, JsonElement body, Dictionary<string, object?>? cust)
{
    var items = new List<Pricing.Line>();
    if (body.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
        foreach (var it in arr.EnumerateArray()) items.Add(new(N(it, "id"), (int)Math.Clamp(N(it, "qty"), 0, 100000)));
    var method = S(body, "ship_method", 10);
    var state = S(body, "state", 2);
    return Pricing.Build(c, items, cust is not null, method, state, cust?.Long("tax_exempt") == 1, S(body, "zip", 10));
}

app.MapPost("/api/quote", (HttpContext ctx, JsonElement body) =>
{
    using var c = Db.Open();
    var cust = Auth.Customer(ctx, c);
    var q = QuoteFrom(ctx, c, body, cust);
    var s = Settings.All(c);
    return q.Error is not null ? Bad(q.Error) : Results.Json(new
    {
        lines = q.Lines, subtotal_cents = q.Subtotal, shipping_cents = q.Shipping, tax_cents = q.Tax, total_cents = q.Total, weight_oz = q.WeightOz,
        ship_options = q.Options!.ToDictionary(o => o.Key, o => o.Value.Cents), ship_boxes = q.Options!.ToDictionary(o => o.Key, o => o.Value.Box),
    });
});

app.MapPost("/api/orders", async (HttpContext ctx, JsonElement body) =>
{
    using var c = Db.Open();
    var cust = Auth.Customer(ctx, c);
    var method = S(body, "ship_method", 10);
    var name = S(body, "name", 100); var email = S(body, "email", 150).ToLowerInvariant(); var phone = S(body, "phone", 30);
    var a1 = S(body, "addr1", 120); var a2 = S(body, "addr2", 120); var city = S(body, "city", 80);
    var state = S(body, "state", 2).ToUpperInvariant(); var zip = S(body, "zip", 10);
    var notes = S(body, "notes", 1000); var pay = S(body, "pay", 10);
    if (name.Length < 2) return Bad("Please enter your name.");
    if (!emailRx.IsMatch(email)) return Bad("Please enter a valid email address.");
    if (phone.Count(char.IsDigit) < 7) return Bad("Please enter a phone number we can reach you at.");
    var ships = method != "pickup";
    if (ships)
    {
        if (a1.Length < 3 || city.Length < 2) return Bad("Please enter your full shipping address.");
        if (!stateRx.IsMatch(state)) return Bad("Please enter a 2-letter state, like CA.");
        if (!zipRx.IsMatch(zip)) return Bad("Please enter a valid 5-digit ZIP code.");
    }
    var q = QuoteFrom(ctx, c, body, cust);
    if (q.Error is not null) return Bad(q.Error);

    var invoice = pay == "invoice";
    if (invoice && cust?.Long("net_terms") != 1) return Bad("Invoice terms are not enabled on this account.");
    var useCard = !invoice && Stripe.Enabled;
    var token = Auth.NewToken();
    var id = c.Exec("""
        INSERT INTO orders(token,created_at,kind,customer_id,member_id,status,payment_method,name,email,phone,ship_method,carrier,addr1,addr2,city,state,zip,notes,
          subtotal_cents,shipping_cents,tax_cents,total_cents,weight_oz,box)
        VALUES($tk,$ca,$kind,$cid,$mid,$st,$pm,$n,$e,$ph,$sm,$car,$a1,$a2,$ci,$s,$z,$no,$sub,$sh,$tx,$tot,$w,$bx)
        """,
        ("$tk", token), ("$ca", Now()), ("$kind", cust is null ? "retail" : "wholesale"), ("$cid", cust?["id"]), ("$mid", cust is null ? Auth.Member(ctx, c)?["id"] : null),
        ("$st", useCard ? "pending_payment" : "new"),
        ("$pm", invoice ? "invoice" : useCard ? "card" : "pay-later"),
        ("$n", name), ("$e", email), ("$ph", phone), ("$sm", method), ("$car", Pricing.CarrierNames.GetValueOrDefault(method, "")),
        ("$a1", ships ? a1 : ""), ("$a2", ships ? a2 : ""), ("$ci", ships ? city : ""),
        ("$s", ships ? state : ""), ("$z", ships ? zip : ""), ("$no", notes),
        ("$sub", q.Subtotal), ("$sh", q.Shipping), ("$tx", q.Tax), ("$tot", q.Total), ("$w", q.WeightOz), ("$bx", q.Box));
    foreach (var l in q.Lines)
        c.Exec("INSERT INTO order_items(order_id,product_id,name,qty,line_cents,weight_oz) VALUES($o,$p,$n,$q,$l,$w)",
            ("$o", id), ("$p", l["id"]), ("$n", l["name"]), ("$q", l["qty"]), ("$l", l["line_cents"]), ("$w", l["weight_oz"]));

    // A shopper's first order fills in their account's phone and address, so next time checkout is already done.
    if (cust is null && Auth.Member(ctx, c) is { } mem)
    {
        if (mem.Str("phone") == "") c.Exec("UPDATE members SET phone=$p WHERE id=$i", ("$p", phone), ("$i", mem["id"]));
        if (ships && mem.Str("addr1") == "")
            c.Exec("UPDATE members SET addr1=$a1, addr2=$a2, city=$ci, state=$s, zip=$z WHERE id=$i",
                ("$a1", a1), ("$a2", a2), ("$ci", city), ("$s", state), ("$z", zip), ("$i", mem["id"]));
    }

    if (useCard)
    {
        try
        {
            var baseUrl = Environment.GetEnvironmentVariable("PUBLIC_URL")?.TrimEnd('/') ?? $"{ctx.Request.Scheme}://{ctx.Request.Host}";
            var (sid, url) = await Stripe.CreateSession(id, Num(id), email,
                q.Lines.Select(l => (l.Str("name"), (int)l.Long("qty"), l.Long("line_cents"))), q.Shipping, Pricing.CarrierNames.GetValueOrDefault(method, ""), q.Tax, baseUrl, token);
            c.Exec("UPDATE orders SET stripe_session=$s WHERE id=$i", ("$s", sid), ("$i", id));
            return Results.Json(new { token, checkout_url = url });
        }
        catch (Exception e)
        {
            Console.WriteLine($"[stripe] {e.Message}");
            c.Exec("UPDATE orders SET status='cancelled', staff_notes='Card checkout could not be started' WHERE id=$i", ("$i", id));
            return Bad("We couldn't start card checkout. Please try again or call the shop.", 502);
        }
    }
    Orders.NotifyNew(c, id);
    return Results.Json(new { token });
});

app.MapGet("/api/orders/{token}", async (string token) =>
{
    using var c = Db.Open();
    var o = c.Row("SELECT * FROM orders WHERE token=$t", ("$t", token));
    if (o is null) return Bad("Order not found.", 404);
    if (o.Str("status") == "pending_payment" && o.Str("stripe_session") != "" && await Stripe.IsPaid(o.Str("stripe_session")))
    {
        Orders.MarkPaid(c, o.Long("id"), "card");
        o = c.Row("SELECT * FROM orders WHERE token=$t", ("$t", token))!;
    }
    return Results.Json(Orders.Public(c, o));
});

app.MapPost("/stripe/webhook", async (HttpContext ctx) =>
{
    var payload = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
    if (!Stripe.VerifyWebhook(payload, ctx.Request.Headers["Stripe-Signature"])) return Results.StatusCode(400);
    var ev = JsonDocument.Parse(payload).RootElement;
    if (ev.GetProperty("type").GetString() is "checkout.session.completed" or "checkout.session.async_payment_succeeded")
    {
        var obj = ev.GetProperty("data").GetProperty("object");
        if (obj.GetProperty("payment_status").GetString() == "paid"
            && long.TryParse(obj.GetProperty("metadata").GetProperty("order_id").GetString(), out var oid))
        {
            using var c = Db.Open();
            Orders.MarkPaid(c, oid, "card");
        }
    }
    return Results.Ok();
});

// ---------- reviews & contact ----------

// Google rating + (with an API key) live 4-5 star Google reviews for the home page.
app.MapGet("/api/google-reviews", async () =>
{
    Dictionary<string, string> s;
    using (var c = Db.Open()) s = Settings.All(c);
    var url = s["google_reviews_url"];
    var d = await GoogleReviews.Details(s["google_place_id"], $"{s["shop_name"]} {s["shop_address"]}");
    if (d is not JsonElement g)
        return Results.Json(new { live = false, rating = s["google_rating"], count = s["google_count"], url, write_url = url, reviews = Array.Empty<object>() });
    string Str(JsonElement e, params string[] path) { foreach (var p in path) { if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return ""; } return e.ValueKind == JsonValueKind.String ? e.GetString()! : e.ToString(); }
    var reviews = g.TryGetProperty("reviews", out var rv) ? rv.EnumerateArray()
        .Where(r => r.TryGetProperty("rating", out var rt) && rt.GetDouble() >= 4 && Str(r, "text", "text") != "")
        .Select(r => new
        {
            rating = r.GetProperty("rating").GetDouble(), text = Str(r, "text", "text"), when = Str(r, "relativePublishTimeDescription"),
            author = Str(r, "authorAttribution", "displayName"), author_url = Str(r, "authorAttribution", "uri"),
            photo = Str(r, "authorAttribution", "photoUri"), link = Str(r, "googleMapsUri"),
        }).ToList<object>() : new List<object>();
    var placeId = Str(g, "id");
    return Results.Json(new
    {
        live = true, rating = Str(g, "rating"), count = Str(g, "userRatingCount"),
        url = Str(g, "googleMapsUri") is { Length: > 0 } mu ? mu : url,
        write_url = placeId != "" ? $"https://search.google.com/local/writereview?placeid={placeId}" : url,
        reviews,
    });
});

app.MapGet("/api/reviews", (long? product_id, string? scope) =>
{
    using var c = Db.Open();
    var where = product_id is > 0 ? "r.product_id=$p" : scope == "shop" ? "r.product_id IS NULL" : "1=1";
    var sum = c.Row($"SELECT COUNT(*) n, ROUND(AVG(rating),1) avg FROM reviews r WHERE status='approved' AND {where}", ("$p", product_id))!;
    var rows = c.Rows($"""
        SELECT r.id, r.product_id, p.name AS product_name, r.name, r.city, r.rating, r.title, r.body, r.verified, r.source, r.reply, r.created_at
        FROM reviews r LEFT JOIN products p ON p.id=r.product_id
        WHERE r.status='approved' AND {where} ORDER BY r.id DESC LIMIT 60
        """, ("$p", product_id));
    // Shorten names of people who reviewed on this site; Google reviews keep the public Google display name.
    foreach (var r in rows) if (r.Str("source") != "google") r["name"] = ShortName(r.Str("name"));
    return Results.Json(new { count = sum.Long("n"), avg = sum["avg"] is null ? 0.0 : Convert.ToDouble(sum["avg"]), reviews = rows });
});

app.MapPost("/api/reviews", (HttpContext ctx, JsonElement b) =>
{
    if (S(b, "website") != "") return Results.Json(new { ok = true }); // spam-bot honeypot field
    if (Auth.Limited(ctx, "review", 15)) return Bad("Too many submissions. Please try again later.", 429);
    var rating = N(b, "rating"); var name = S(b, "name", 60); var body = S(b, "body", 2000);
    if (rating is < 1 or > 5) return Bad("Please choose a star rating.");
    if (name.Length < 2) return Bad("Please enter your name.");
    if (body.Length < 10) return Bad("Please write a few words about your experience.");
    long? pid = N(b, "product_id") > 0 ? N(b, "product_id") : null;
    using var c = Db.Open();
    if (pid is not null && c.Row("SELECT id FROM products WHERE id=$i", ("$i", pid)) is null) return Bad("Product not found.");
    long? oid = null;
    var tok = S(b, "order_token", 64);
    if (tok != "")
    {
        var o = c.Row("SELECT id, status FROM orders WHERE token=$t", ("$t", tok));
        if (o is null || o.Str("status") is not ("shipped" or "delivered" or "picked_up")) return Bad("Reviews open once your order has shipped or been picked up.");
        if (pid is not null && c.Row("SELECT id FROM order_items WHERE order_id=$o AND product_id=$p", ("$o", o["id"]), ("$p", pid)) is null) return Bad("That item isn't in this order.");
        if (c.Row("SELECT id FROM reviews WHERE order_id=$o AND product_id IS $p", ("$o", o["id"]), ("$p", pid)) is not null) return Bad("You've already reviewed this. Thank you!");
        oid = o.Long("id");
    }
    c.Exec("""
        INSERT INTO reviews(product_id,order_id,name,city,rating,title,body,verified,created_at)
        VALUES($p,$o,$n,$c,$r,$t,$b,$v,$ca)
        """,
        ("$p", pid), ("$o", oid), ("$n", name), ("$c", S(b, "city", 60)), ("$r", rating), ("$t", S(b, "title", 100)),
        ("$b", body), ("$v", oid is null ? 0 : 1), ("$ca", Now()));
    Mail.Send(Settings.All(c)["notify_email"], $"New {rating}-star review waiting for approval",
        $"{name} left a {rating}-star review{(oid is null ? "" : " (verified purchase)")}:\n\n{body}\n\nApprove or hide it in the staff dashboard under Reviews.");
    return Results.Json(new { ok = true });
});

app.MapPost("/api/contact", (HttpContext ctx, JsonElement b) =>
{
    if (S(b, "website") != "") return Results.Json(new { ok = true });
    if (Auth.Limited(ctx, "contact", 5)) return Bad("Too many messages. Please call the shop instead.", 429);
    var name = S(b, "name", 100); var email = S(b, "email", 150).ToLowerInvariant(); var body = S(b, "body", 4000);
    var topic = S(b, "topic", 30);
    if (name.Length < 2) return Bad("Please enter your name.");
    if (!emailRx.IsMatch(email)) return Bad("Please enter a valid email so we can reply.");
    if (body.Length < 5) return Bad("Please write your message.");
    using var c = Db.Open();
    c.Exec("INSERT INTO messages(name,email,phone,topic,body,created_at) VALUES($n,$e,$p,$t,$b,$ca)",
        ("$n", name), ("$e", email), ("$p", S(b, "phone", 30)), ("$t", topic), ("$b", body), ("$ca", Now()));
    Mail.Send(Settings.All(c)["notify_email"], $"Website message ({topic}): {name}", $"From: {name} <{email}> {S(b, "phone", 30)}\n\n{body}");
    return Results.Json(new { ok = true });
});

// ---------- wholesale accounts ----------

app.MapPost("/api/wholesale/apply", (JsonElement b) =>
{
    var email = S(b, "email", 150).ToLowerInvariant(); var pw = S(b, "password", 100);
    if (S(b, "business_name", 120).Length < 2 || S(b, "contact_name", 100).Length < 2) return Bad("Please enter your business and contact name.");
    if (!emailRx.IsMatch(email)) return Bad("Please enter a valid email address.");
    if (pw.Length < 8) return Bad("Choose a password of at least 8 characters.");
    if (S(b, "phone", 30).Count(char.IsDigit) < 7) return Bad("Please enter a phone number.");
    if (S(b, "addr1").Length < 3 || S(b, "city").Length < 2 || !stateRx.IsMatch(S(b, "state", 2)) || !zipRx.IsMatch(S(b, "zip", 10)))
        return Bad("Please enter your business address.");
    using var c = Db.Open();
    if (c.Row("SELECT id FROM customers WHERE email=$e", ("$e", email)) is not null)
        return Bad("An account with that email already exists. Try signing in.");
    c.Exec("""
        INSERT INTO customers(email,password_hash,business_name,contact_name,phone,addr1,addr2,city,state,zip,resale_cert,about,created_at)
        VALUES($e,$h,$bn,$cn,$p,$a1,$a2,$c,$s,$z,$rc,$ab,$ca)
        """,
        ("$e", email), ("$h", Auth.Hash(pw)), ("$bn", S(b, "business_name", 120)), ("$cn", S(b, "contact_name", 100)),
        ("$p", S(b, "phone", 30)), ("$a1", S(b, "addr1", 120)), ("$a2", S(b, "addr2", 120)), ("$c", S(b, "city", 80)),
        ("$s", S(b, "state", 2).ToUpperInvariant()), ("$z", S(b, "zip", 10)), ("$rc", S(b, "resale_cert", 60)),
        ("$ab", S(b, "about", 1000)), ("$ca", Now()));
    Mail.Send(Settings.All(c)["notify_email"], $"New wholesale application: {S(b, "business_name")}",
        $"{S(b, "business_name")} ({S(b, "contact_name")}, {email}, {S(b, "phone")}) applied for a wholesale account.\nReview it in the staff dashboard under Wholesale.");
    return Results.Json(new { ok = true });
});

app.MapPost("/api/wholesale/login", (HttpContext ctx, JsonElement b) =>
{
    if (Auth.Throttled(ctx, "customer")) return Bad("Too many attempts. Try again in a few minutes.", 429);
    using var c = Db.Open();
    var u = c.Row("SELECT * FROM customers WHERE email=$e", ("$e", S(b, "email", 150).ToLowerInvariant()));
    if (u is null || !Auth.Verify(S(b, "password", 100), u.Str("password_hash"))) { Auth.Fail(ctx, "customer"); return Bad("Incorrect email or password.", 401); }
    if (u.Str("status") == "pending") return Bad("Your application is still being reviewed. We'll email you once it's approved.", 403);
    if (u.Str("status") != "approved") return Bad("This account is not active. Please call the shop.", 403);
    Auth.SignIn(ctx, c, "customer", u.Long("id"));
    return Results.Json(new { ok = true });
});

app.MapPost("/api/wholesale/logout", (HttpContext ctx) => { using var c = Db.Open(); Auth.SignOut(ctx, c, "customer"); return Results.Json(new { ok = true }); });

// For the wholesale page: the default discount, and a best seller from each shop section with its retail and wholesale price.
app.MapGet("/api/wholesale/samples", () =>
{
    using var c = Db.Open();
    var s = Settings.All(c);
    var disc = Pricing.Discount(s);
    var rows = c.Rows("""
        SELECT * FROM products WHERE active=1 AND library='' AND image<>'' AND price_cents>0
        ORDER BY featured DESC, sort, opt_sort, id
        """);
    var picks = rows
        .Select(p => new { p, ws = Pricing.UnitCents(p, true, disc) })
        .Where(x => x.ws < x.p.Long("price_cents"))
        .GroupBy(x => x.p.Str("grp") is { Length: > 0 } g ? "g:" + g : "p:" + x.p.Long("id")).Select(g => g.First())
        // Per section: a best seller named for the section ("Bitters & ..." -> a bitters), else the first best seller.
        .GroupBy(x => x.p.Str("category")).Select(g =>
        {
            var word = g.Key.Split(' ', '&')[0];
            return g.FirstOrDefault(x => x.p.Long("featured") == 1 && x.p.Str("name").Contains(word, StringComparison.OrdinalIgnoreCase)) ?? g.First();
        })
        .Take(4)
        .Select(x => new { id = x.p["id"], name = x.p["name"], opt = x.p["opt"], image = x.p["image"],
            category = x.p["category"], retail_cents = x.p["price_cents"], wholesale_cents = x.ws })
        .ToList();
    return Results.Json(new { discount_pct = disc, min_cents = long.Parse(s["wholesale_min_cents"]), samples = picks });
});

app.MapGet("/api/wholesale/orders", (HttpContext ctx) =>
{
    using var c = Db.Open();
    var cust = Auth.Customer(ctx, c);
    if (cust is null) return Bad("Sign in required.", 401);
    var rows = c.Rows("SELECT * FROM orders WHERE customer_id=$c AND status!='pending_payment' ORDER BY id DESC LIMIT 100", ("$c", cust["id"]));
    return Results.Json(rows.Select(o => Orders.Public(c, o)).ToList());
});

// ---------- shopper accounts (optional: guest checkout still works). Not wholesale: these never change prices. ----------

object MemberJson(Microsoft.Data.Sqlite.SqliteConnection c, Dictionary<string, object?> m) => new
{
    name = m.Str("name"), email = m.Str("email"), phone = m.Str("phone"), addr1 = m.Str("addr1"), addr2 = m.Str("addr2"),
    city = m.Str("city"), state = m.Str("state"), zip = m.Str("zip"), saved = SavedIds(m), since = m.Str("created_at"),
};

app.MapGet("/api/account", (HttpContext ctx) =>
{
    using var c = Db.Open();
    var m = Auth.Member(ctx, c);
    return Results.Json(new { member = m is null ? null : MemberJson(c, m) });
});

// Create an account. `saved` carries hearts from this device. `order_token` (from the thank-you page) links that order to
// the new account and fills in its phone and address, so the shopper only has to choose a password.
app.MapPost("/api/account/signup", (HttpContext ctx, JsonElement b) =>
{
    if (Auth.Limited(ctx, "signup", 10)) return Bad("Too many tries. Please wait a few minutes.", 429);
    using var c = Db.Open();
    var o = S(b, "order_token", 80) is { Length: > 0 } tk ? c.Row("SELECT * FROM orders WHERE token=$t AND kind='retail' AND member_id IS NULL", ("$t", tk)) : null;
    var name = S(b, "name", 100) is { Length: > 0 } n ? n : o?.Str("name") ?? "";
    var email = (S(b, "email", 150) is { Length: > 0 } e ? e : o?.Str("email") ?? "").ToLowerInvariant();
    var pw = S(b, "password", 100);
    if (name.Length < 2) return Bad("Please enter your name.");
    if (!emailRx.IsMatch(email)) return Bad("Please enter a valid email address.");
    if (pw.Length < 8) return Bad("Choose a password of at least 8 characters.");
    if (c.Row("SELECT id FROM members WHERE email=$e", ("$e", email)) is not null)
        return Bad("There's already an account with that email. Try signing in.", 409);
    if (o is not null && o.Str("email") != email) o = null; // only the order's own email can claim it
    var id = c.Exec("""
        INSERT INTO members(email,password_hash,name,phone,addr1,addr2,city,state,zip,created_at,last_seen)
        VALUES($e,$h,$n,$p,$a1,$a2,$ci,$s,$z,$ca,$ca)
        """, ("$e", email), ("$h", Auth.Hash(pw)), ("$n", name), ("$p", S(b, "phone", 30) is { Length: > 0 } ph ? ph : o?.Str("phone") ?? ""),
        ("$a1", o?.Str("addr1") ?? ""), ("$a2", o?.Str("addr2") ?? ""), ("$ci", o?.Str("city") ?? ""), ("$s", o?.Str("state") ?? ""), ("$z", o?.Str("zip") ?? ""), ("$ca", Now()));
    if (o is not null) c.Exec("UPDATE orders SET member_id=$m WHERE id=$i", ("$m", id), ("$i", o["id"]));
    var m = c.Row("SELECT * FROM members WHERE id=$i", ("$i", id))!;
    MergeSaved(c, m, IdList(b, "saved"));
    Auth.SignIn(ctx, c, "member", id);
    return Results.Json(new { member = MemberJson(c, c.Row("SELECT * FROM members WHERE id=$i", ("$i", id))!) });
});

app.MapPost("/api/account/login", (HttpContext ctx, JsonElement b) =>
{
    if (Auth.Throttled(ctx, "member")) return Bad("Too many attempts. Try again in a few minutes.", 429);
    using var c = Db.Open();
    var m = c.Row("SELECT * FROM members WHERE email=$e", ("$e", S(b, "email", 150).ToLowerInvariant()));
    if (m is null || !Auth.Verify(S(b, "password", 100), m.Str("password_hash"))) { Auth.Fail(ctx, "member"); return Bad("Incorrect email or password.", 401); }
    if (m.Long("active") != 1) return Bad("This account is turned off. Please call the shop.", 403);
    MergeSaved(c, m, IdList(b, "saved"));
    Auth.SignIn(ctx, c, "member", m.Long("id"));
    return Results.Json(new { member = MemberJson(c, c.Row("SELECT * FROM members WHERE id=$i", ("$i", m["id"]))!) });
});

app.MapPost("/api/account/logout", (HttpContext ctx) => { using var c = Db.Open(); Auth.SignOut(ctx, c, "member"); return Results.Json(new { ok = true }); });

// Name, phone and address (filled in at checkout).
app.MapPost("/api/account/details", (HttpContext ctx, JsonElement b) =>
{
    using var c = Db.Open();
    if (Auth.Member(ctx, c) is not { } m) return Bad("Please sign in.", 401);
    var name = S(b, "name", 100); var state = S(b, "state", 2).ToUpperInvariant(); var zip = S(b, "zip", 10);
    if (name.Length < 2) return Bad("Please enter your name.");
    if (state != "" && !stateRx.IsMatch(state)) return Bad("Please enter a 2-letter state, like CA.");
    if (zip != "" && !zipRx.IsMatch(zip)) return Bad("Please enter a valid 5-digit ZIP code.");
    c.Exec("UPDATE members SET name=$n, phone=$p, addr1=$a1, addr2=$a2, city=$ci, state=$s, zip=$z WHERE id=$i",
        ("$n", name), ("$p", S(b, "phone", 30)), ("$a1", S(b, "addr1", 120)), ("$a2", S(b, "addr2", 120)), ("$ci", S(b, "city", 80)),
        ("$s", state), ("$z", zip), ("$i", m["id"]));
    return Results.Json(new { member = MemberJson(c, c.Row("SELECT * FROM members WHERE id=$i", ("$i", m["id"]))!) });
});

// The whole saved list, replaced (the site sends it after each heart tap).
app.MapPost("/api/account/saved", (HttpContext ctx, JsonElement b) =>
{
    using var c = Db.Open();
    if (Auth.Member(ctx, c) is not { } m) return Bad("Please sign in.", 401);
    c.Exec("UPDATE members SET saved=$s, last_seen=$n WHERE id=$i", ("$s", JsonSerializer.Serialize(IdList(b, "ids"))), ("$n", Now()), ("$i", m["id"]));
    return Results.Json(new { ok = true });
});

app.MapPost("/api/account/password", (HttpContext ctx, JsonElement b) =>
{
    using var c = Db.Open();
    if (Auth.Member(ctx, c) is not { } m) return Bad("Please sign in.", 401);
    if (Auth.Throttled(ctx, "member")) return Bad("Too many attempts. Try again in a few minutes.", 429);
    if (!Auth.Verify(S(b, "current", 100), m.Str("password_hash"))) { Auth.Fail(ctx, "member"); return Bad("Your current password isn't right.", 401); }
    if (S(b, "password", 100).Length < 8) return Bad("Choose a new password of at least 8 characters.");
    c.Exec("UPDATE members SET password_hash=$h WHERE id=$i", ("$h", Auth.Hash(S(b, "password", 100))), ("$i", m["id"]));
    return Results.Json(new { ok = true });
});

app.MapGet("/api/account/orders", (HttpContext ctx) =>
{
    using var c = Db.Open();
    if (Auth.Member(ctx, c) is not { } m) return Bad("Please sign in.", 401);
    var rows = c.Rows("SELECT * FROM orders WHERE member_id=$m AND status!='pending_payment' ORDER BY id DESC LIMIT 100", ("$m", m["id"]));
    return Results.Json(rows.Select(o => new { order = Orders.Public(c, o), token = o.Str("token") }).ToList());
});

// ---------- staff ----------

var admin = app.MapGroup("/api/admin").AddEndpointFilter(async (fctx, next) =>
{
    var path = fctx.HttpContext.Request.Path.Value;
    if (path == "/api/admin/login" || path == "/api/admin/me") return await next(fctx);
    using var c = Db.Open();
    var staff = Auth.Staff(fctx.HttpContext, c);
    if (staff is null) return Bad("Staff sign-in required.", 401);
    fctx.HttpContext.Items["staff"] = staff;
    return await next(fctx);
});

admin.MapPost("/login", (HttpContext ctx, JsonElement b) =>
{
    if (Auth.Throttled(ctx, "staff")) return Bad("Too many attempts. Try again in a few minutes.", 429);
    using var c = Db.Open();
    var u = c.Row("SELECT * FROM staff WHERE username=$u", ("$u", S(b, "username", 50).ToLowerInvariant()));
    if (u is null || !Auth.Verify(S(b, "password", 100), u.Str("password_hash"))) { Auth.Fail(ctx, "staff"); return Bad("Incorrect username or password.", 401); }
    Auth.SignIn(ctx, c, "staff", u.Long("id"));
    return Results.Json(new { ok = true });
});
admin.MapPost("/logout", (HttpContext ctx) => { using var c = Db.Open(); Auth.SignOut(ctx, c, "staff"); return Results.Json(new { ok = true }); });
admin.MapGet("/me", (HttpContext ctx) =>
{
    using var c = Db.Open();
    var u = Auth.Staff(ctx, c);
    return Results.Json(new { staff = u is null ? null : new { username = u.Str("username") }, email_enabled = Mail.Enabled, card_payments = Stripe.Enabled, google_live = GoogleReviews.Enabled });
});

admin.MapGet("/summary", () =>
{
    using var c = Db.Open();
    var counts = c.Rows("SELECT status, COUNT(*) n FROM orders GROUP BY status").ToDictionary(r => r.Str("status"), r => r.Long("n"));
    var unseen = (long)c.Row("SELECT COUNT(*) n FROM orders WHERE seen=0 AND status!='pending_payment'")!["n"]!;
    var pendingCust = (long)c.Row("SELECT COUNT(*) n FROM customers WHERE status='pending'")!["n"]!;
    var pendingReviews = (long)c.Row("SELECT COUNT(*) n FROM reviews WHERE status='pending'")!["n"]!;
    var newMessages = (long)c.Row("SELECT COUNT(*) n FROM messages WHERE handled=0")!["n"]!;
    // Shipping charged to customers vs. label costs staff entered, for orders shipped in the last 30 days.
    var ship = c.Row("""
        SELECT COUNT(*) n, COALESCE(SUM(shipping_cents),0) charged, COALESCE(SUM(label_cents),0) labels, COUNT(label_cents) with_label,
          COALESCE(SUM(CASE WHEN label_cents IS NOT NULL THEN shipping_cents END),0) charged_labeled
        FROM orders WHERE ship_method!='pickup' AND shipped_at >= $since
        """, ("$since", DateTime.UtcNow.AddDays(-30).ToString("o")))!;
    return Results.Json(new
    {
        counts, unseen, pending_wholesale = pendingCust, pending_reviews = pendingReviews, new_messages = newMessages,
        shipping_30d = new { orders = ship["n"], charged_cents = ship["charged"], label_cents = ship["labels"], with_label = ship["with_label"], charged_labeled_cents = ship["charged_labeled"] },
    });
});

admin.MapGet("/reviews", () =>
{
    using var c = Db.Open();
    return Results.Json(c.Rows("""
        SELECT r.*, p.name AS product_name, CASE WHEN r.order_id IS NULL THEN NULL ELSE 'DB-' || (1000 + r.order_id) END AS order_number
        FROM reviews r LEFT JOIN products p ON p.id=r.product_id
        ORDER BY CASE r.status WHEN 'pending' THEN 0 ELSE 1 END, r.id DESC LIMIT 300
        """));
});

admin.MapPost("/reviews/{id:long}", (long id, JsonElement b) =>
{
    var st = S(b, "status", 10);
    if (st is not ("pending" or "approved" or "hidden")) return Bad("Unknown status.");
    using var c = Db.Open();
    c.Exec("UPDATE reviews SET status=$s, reply=$r WHERE id=$i", ("$s", st), ("$r", S(b, "reply", 1000)), ("$i", id));
    return Results.Json(new { ok = true });
});

// Staff-entered testimonial, e.g. from an in-store customer who gave permission.
admin.MapPost("/reviews", (JsonElement b) =>
{
    var rating = N(b, "rating"); var name = S(b, "name", 60); var body = S(b, "body", 2000);
    if (rating is < 1 or > 5 || name.Length < 2 || body.Length < 5) return Bad("Name, a 1-5 star rating, and the review text are required.");
    long? pid = N(b, "product_id") > 0 ? N(b, "product_id") : null;
    using var c = Db.Open();
    c.Exec("INSERT INTO reviews(product_id,name,city,rating,title,body,status,source,created_at) VALUES($p,$n,$c,$r,$t,$b,'approved','in-store',$ca)",
        ("$p", pid), ("$n", name), ("$c", S(b, "city", 60)), ("$r", rating), ("$t", S(b, "title", 100)), ("$b", body), ("$ca", Now()));
    return Results.Json(new { ok = true });
});

admin.MapGet("/messages", () =>
{
    using var c = Db.Open();
    return Results.Json(c.Rows("SELECT * FROM messages ORDER BY handled, id DESC LIMIT 300"));
});

admin.MapPost("/messages/{id:long}", (long id, JsonElement b) =>
{
    using var c = Db.Open();
    c.Exec("UPDATE messages SET handled=$h WHERE id=$i", ("$h", N(b, "handled") == 1 ? 1 : 0), ("$i", id));
    return Results.Json(new { ok = true });
});

admin.MapGet("/orders", (string? view, string? q) =>
{
    using var c = Db.Open();
    var where = view switch
    {
        "shipped" => "status IN ('shipped','delivered','picked_up')",
        "awaiting" => "status='pending_payment'",
        "cancelled" => "status='cancelled'",
        "all" => "1=1",
        _ => "status IN ('new','packing')",
    };
    var args = new List<(string, object?)>();
    if (!string.IsNullOrWhiteSpace(q))
    {
        where += " AND (name LIKE $q OR email LIKE $q OR ('DB-' || (1000+id)) LIKE $q OR tracking LIKE $q)";
        args.Add(("$q", $"%{q.Trim()}%"));
    }
    var rows = c.Rows($"""
        SELECT *, (SELECT SUM(qty) FROM order_items WHERE order_id=orders.id) AS item_count
        FROM orders WHERE {where} ORDER BY id DESC LIMIT 300
        """, args.ToArray());
    return Results.Json(rows.Select(o => new
    {
        id = o["id"], number = Num(o.Long("id")), created_at = o["created_at"], kind = o["kind"], status = o["status"], seen = o.Long("seen") == 1,
        payment_status = o["payment_status"], payment_method = o["payment_method"], name = o["name"], ship_method = o["ship_method"],
        city = o["city"], state = o["state"], total_cents = o["total_cents"], item_count = o["item_count"], tracking = o["tracking"],
        carrier = o["carrier"],
    }));
});

admin.MapGet("/orders/{id:long}", (long id) =>
{
    using var c = Db.Open();
    var o = c.Row("SELECT * FROM orders WHERE id=$i", ("$i", id));
    if (o is null) return Bad("Order not found.", 404);
    c.Exec("UPDATE orders SET seen=1 WHERE id=$i", ("$i", id));
    var cust = o["customer_id"] is null ? null : c.Row("SELECT business_name,contact_name,phone,email,resale_cert,tax_exempt,net_terms FROM customers WHERE id=$i", ("$i", o["customer_id"]));
    var s = Settings.All(c);
    return Results.Json(new
    {
        order = Orders.Full(c, o), customer = cust, shop = new { name = s["shop_name"], phone = s["shop_phone"], address = s["shop_address"], email = s["shop_email"] },
        boxes = JsonSerializer.Deserialize<JsonElement>(s["ship_boxes"]),
        // What each carrier's weight table would have charged, so staff can compare with the box prices.
        rates = Pricing.CarrierNames.Keys.ToDictionary(k => Pricing.CarrierNames[k], k => Pricing.ShipCents(s, (int)o.Long("weight_oz"), k)),
    });
});

admin.MapPost("/orders/{id:long}/status", (long id, JsonElement b) =>
{
    var st = S(b, "status", 20);
    if (!statuses.Contains(st)) return Bad("Unknown status.");
    using var c = Db.Open();
    var o = c.Row("SELECT * FROM orders WHERE id=$i", ("$i", id));
    if (o is null) return Bad("Order not found.", 404);
    if (st == "picked_up" && o.Str("ship_method") != "pickup") return Bad("Only pickup orders can be marked picked up.");
    var tracking = S(b, "tracking", 60).Replace(" ", "");
    var carrier = S(b, "carrier", 10).ToUpperInvariant();
    if (carrier != "" && !Pricing.CarrierNames.ContainsValue(carrier)) return Bad("Unknown carrier.");
    if (carrier == "") carrier = o.Str("carrier");
    if (st == "shipped" && o.Str("ship_method") != "pickup" && tracking.Length < 8) return Bad($"Enter the {carrier} tracking number to mark this order shipped.");
    long? label = null;
    var labelRaw = S(b, "label_cents", 10);
    if (labelRaw != "") { if (!long.TryParse(labelRaw, out var lc) || lc < 0 || lc > 100000) return Bad("Label cost doesn't look right."); label = lc; }
    c.Exec("""
        UPDATE orders SET status=$s, seen=1, tracking=CASE WHEN $t!='' THEN $t ELSE tracking END,
          carrier=$car, box=CASE WHEN $bx!='' THEN $bx ELSE box END, label_cents=COALESCE($lc, label_cents),
          shipped_at=CASE WHEN $s='shipped' AND shipped_at IS NULL THEN $now ELSE shipped_at END WHERE id=$i
        """,
        ("$s", st), ("$t", tracking), ("$car", carrier), ("$bx", S(b, "box", 80)), ("$lc", label), ("$i", id), ("$now", Now()));
    if (st == "shipped" && o.Str("status") != "shipped") Orders.NotifyShipped(c, id);
    return Results.Json(new { ok = true });
});

admin.MapPost("/orders/{id:long}/paid", (long id, JsonElement b) =>
{
    using var c = Db.Open();
    if (c.Row("SELECT id FROM orders WHERE id=$i", ("$i", id)) is null) return Bad("Order not found.", 404);
    var m = S(b, "method", 20); if (m == "") m = "manual";
    Orders.MarkPaid(c, id, m);
    return Results.Json(new { ok = true });
});

admin.MapPost("/orders/{id:long}/note", (long id, JsonElement b) =>
{
    using var c = Db.Open();
    c.Exec("UPDATE orders SET staff_notes=$n WHERE id=$i", ("$n", S(b, "note", 2000)), ("$i", id));
    return Results.Json(new { ok = true });
});

admin.MapGet("/picklist", () =>
{
    using var c = Db.Open();
    var rows = c.Rows("""
        SELECT i.name, SUM(i.qty) qty, COUNT(DISTINCT i.order_id) orders FROM order_items i JOIN orders o ON o.id=i.order_id
        WHERE o.status IN ('new','packing') GROUP BY i.name ORDER BY i.name
        """);
    return Results.Json(rows);
});

// ?scope=library&section=designer&q=musk lists Oil Library rows; otherwise the main shop products.
admin.MapGet("/products", (string? scope, string? section, string? q) =>
{
    using var c = Db.Open();
    if (scope != "library")
    {
        // est: the size the box picker assumes when staff haven't entered one.
        var rows = c.Rows("SELECT * FROM products WHERE library='' ORDER BY active DESC, sort, opt_sort, id");
        foreach (var r in rows) { var (l, wd, h) = Shipping.Estimate(r.Str("name"), r.Str("category"), r.Str("opt"), "", (int)r.Long("weight_oz")); r["est"] = new[] { l, wd, h }; }
        return Results.Json(rows);
    }
    return Results.Json(c.Rows("""
        SELECT id, grp, opt, opt_sort, note, price_cents, in_stock, active FROM products
        WHERE library=$l AND ($q='' OR grp LIKE $like) ORDER BY grp COLLATE NOCASE, opt_sort LIMIT 4000
        """, ("$l", section ?? ""), ("$q", q?.Trim() ?? ""), ("$like", $"%{q?.Trim()}%")));
});

// Quick price / stock edit for one Oil Library size. Library prices are already wholesale-level,
// so the wholesale price follows the price.
admin.MapPost("/library/{id:long}", (long id, JsonElement b) =>
{
    var price = N(b, "price_cents");
    if (price <= 0 || price > 10_000_000) return Bad("Enter a valid price.");
    using var c = Db.Open();
    c.Exec("UPDATE products SET price_cents=$p, wholesale_cents=$p, in_stock=$s, active=$a WHERE id=$i AND library!=''",
        ("$p", price), ("$s", N(b, "in_stock") == 1 ? 1 : 0), ("$a", N(b, "active") == 1 ? 1 : 0), ("$i", id));
    return Results.Json(new { ok = true });
});

admin.MapPost("/products", (JsonElement b) =>
{
    var name = S(b, "name", 120); var cat = S(b, "category", 60);
    if (name == "" || cat == "") return Bad("Name and category are required.");
    var price = N(b, "price_cents");
    if (price < 0 || price > 10_000_000) return Bad("Price is out of range.");
    if (price == 0 && N(b, "active") == 1) return Bad("Set a price before showing this product in the shop.");
    long? whole = b.TryGetProperty("wholesale_cents", out var w) && w.ValueKind == JsonValueKind.Number ? (long)Math.Round(w.GetDouble()) : null;
    var img = S(b, "image", 300);
    if (img != "" && !img.StartsWith("/img/") && !img.StartsWith("/uploads/")) return Bad("Invalid image path.");
    var args = new (string, object?)[]
    {
        ("$n", name), ("$c", cat), ("$d", S(b, "description", 2000)), ("$p", price), ("$w", whole),
        ("$bq", N(b, "bundle_qty")), ("$bc", N(b, "bundle_cents")), ("$oz", Math.Max(N(b, "weight_oz"), 1)), ("$i", img),
        ("$a", N(b, "active") == 1 ? 1 : 0), ("$s", N(b, "in_stock") == 1 ? 1 : 0), ("$f", N(b, "featured") == 1 ? 1 : 0),
        ("$g", S(b, "opt", 60) == "" ? "" : name), ("$o", S(b, "opt", 60)), ("$os", N(b, "opt_sort")),
        ("$tq", N(b, "tier_qty")), ("$tc", N(b, "tier_cents")), ("$po", N(b, "pickup_only") == 1 ? 1 : 0),
        ("$sl", Inches(b, "size_l")), ("$sw", Inches(b, "size_w")), ("$sh", Inches(b, "size_h")),
    };
    using var c = Db.Open();
    var id = N(b, "id");
    if (id > 0)
        c.Exec("UPDATE products SET name=$n,category=$c,description=$d,price_cents=$p,wholesale_cents=$w,bundle_qty=$bq,bundle_cents=$bc,weight_oz=$oz,image=$i,active=$a,in_stock=$s,featured=$f,grp=$g,opt=$o,opt_sort=$os,tier_qty=$tq,tier_cents=$tc,pickup_only=$po,size_l=$sl,size_w=$sw,size_h=$sh WHERE library='' AND id=" + id, args);
    else
        id = c.Exec("""
            INSERT INTO products(name,category,description,price_cents,wholesale_cents,bundle_qty,bundle_cents,weight_oz,image,active,in_stock,featured,grp,opt,opt_sort,tier_qty,tier_cents,pickup_only,size_l,size_w,size_h,sort)
            VALUES($n,$c,$d,$p,$w,$bq,$bc,$oz,$i,$a,$s,$f,$g,$o,$os,$tq,$tc,$po,$sl,$sw,$sh,COALESCE((SELECT MAX(sort) FROM products WHERE grp=$g AND $g!=''),(SELECT COALESCE(MAX(sort),0)+1 FROM products)))
            """, args);
    return Results.Json(new { ok = true, id });
});

admin.MapPost("/upload", async (HttpContext ctx) =>
{
    if (!ctx.Request.HasFormContentType) return Bad("Upload a file.");
    var file = (await ctx.Request.ReadFormAsync()).Files.FirstOrDefault();
    if (file is null || file.Length == 0 || file.Length > 6_000_000) return Bad("Choose an image under 6 MB.");
    using var ms = new MemoryStream(); await file.CopyToAsync(ms);
    var h = ms.ToArray();
    string? ext = h.Length > 12 && h[0] == 0xFF && h[1] == 0xD8 ? "jpg"
        : h.Length > 12 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47 ? "png"
        : h.Length > 12 && h[0] == 0x52 && h[1] == 0x49 && h[8] == 0x57 && h[9] == 0x45 ? "webp" : null;
    if (ext is null) return Bad("Only JPG, PNG, or WebP images are allowed.");
    var fname = $"{Auth.NewToken(8)}.{ext}";
    await File.WriteAllBytesAsync(Path.Combine(Db.Dir, "uploads", fname), h);
    return Results.Json(new { url = $"/uploads/{fname}" });
});

admin.MapGet("/customers", () =>
{
    using var c = Db.Open();
    return Results.Json(c.Rows("""
        SELECT c.id,c.email,c.business_name,c.contact_name,c.phone,c.addr1,c.addr2,c.city,c.state,c.zip,c.resale_cert,c.about,c.status,c.tax_exempt,c.net_terms,c.created_at,
          (SELECT COUNT(*) FROM orders WHERE customer_id=c.id AND status!='pending_payment') AS order_count
        FROM customers c ORDER BY CASE c.status WHEN 'pending' THEN 0 ELSE 1 END, c.id DESC
        """));
});


// Shopper accounts: who has one, and a way for staff to set a new password when a customer calls (until reset emails are on).
admin.MapGet("/members", () =>
{
    using var c = Db.Open();
    return Results.Json(c.Rows("""
        SELECT m.id,m.email,m.name,m.phone,m.city,m.state,m.active,m.created_at,m.last_seen,m.saved,
          (SELECT COUNT(*) FROM orders WHERE member_id=m.id AND status!='pending_payment') AS order_count,
          (SELECT COALESCE(SUM(total_cents),0) FROM orders WHERE member_id=m.id AND status NOT IN ('pending_payment','cancelled')) AS spent_cents
        FROM members m ORDER BY m.id DESC
        """).Select(m => new { m, saved_count = SavedIds(m).Count }).Select(x => { x.m.Remove("saved"); x.m["saved_count"] = x.saved_count; return x.m; }));
});

admin.MapPost("/members/{id:long}", (long id, JsonElement b) =>
{
    using var c = Db.Open();
    if (c.Row("SELECT id FROM members WHERE id=$i", ("$i", id)) is null) return Bad("Account not found.", 404);
    var pw = S(b, "password", 100);
    if (pw != "")
    {
        if (pw.Length < 8) return Bad("The new password needs at least 8 characters.");
        c.Exec("UPDATE members SET password_hash=$h WHERE id=$i", ("$h", Auth.Hash(pw)), ("$i", id));
        c.Exec("DELETE FROM sessions WHERE kind='member' AND user_id=$i", ("$i", id)); // signs them out everywhere
    }
    if (b.TryGetProperty("active", out var a) && a.ValueKind == JsonValueKind.Number)
    {
        c.Exec("UPDATE members SET active=$a WHERE id=$i", ("$a", a.GetInt32() == 1 ? 1 : 0), ("$i", id));
        if (a.GetInt32() != 1) c.Exec("DELETE FROM sessions WHERE kind='member' AND user_id=$i", ("$i", id));
    }
    return Results.Json(new { ok = true });
});
admin.MapPost("/customers/{id:long}", (long id, JsonElement b) =>
{
    var st = S(b, "status", 10);
    if (st is not ("pending" or "approved" or "rejected")) return Bad("Unknown status.");
    using var c = Db.Open();
    var cust = c.Row("SELECT * FROM customers WHERE id=$i", ("$i", id));
    if (cust is null) return Bad("Not found.", 404);
    c.Exec("UPDATE customers SET status=$s,tax_exempt=$t,net_terms=$n WHERE id=$i",
        ("$s", st), ("$t", N(b, "tax_exempt") == 1 ? 1 : 0), ("$n", N(b, "net_terms") == 1 ? 1 : 0), ("$i", id));
    if (st == "approved" && cust.Str("status") != "approved")
        Mail.Send(cust.Str("email"), "Your Dawah Bookshop wholesale account is approved",
            $"Hi {cust.Str("contact_name")},\n\nYour wholesale account for {cust.Str("business_name")} is approved. Sign in with this email at the Wholesale page to see wholesale pricing and place orders.\n\nDawah Bookshop\n4801 Crenshaw Blvd, Los Angeles, CA 90043\n(323) 299-0335");
    return Results.Json(new { ok = true });
});

admin.MapGet("/settings", () => { using var c = Db.Open(); return Results.Json(Settings.All(c)); });
// What customers' order emails look like, built from the latest order: /api/admin/email-preview?which=order|shipped
admin.MapGet("/email-preview", (string? which) =>
{
    using var c = Db.Open();
    var h = Orders.PreviewHtml(c, which ?? "order");
    return h is null ? Results.Text("No orders yet, so there is nothing to preview.") : Results.Content(h, "text/html");
});
admin.MapPost("/settings", (JsonElement b) =>
{
    using var c = Db.Open();
    foreach (var p in b.EnumerateObject())
    {
        if (!Settings.Defaults.ContainsKey(p.Name) || p.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)) continue;
        var v = p.Value.ToString().Trim();
        if (p.Name is "tax_rate_pct" or "wholesale_default_discount_pct" && !(double.TryParse(v, out var d) && d is >= 0 and <= 100)) return Bad($"{p.Name} must be 0-100.");
        if (p.Name is "wholesale_min_cents" or "free_ship_over_cents" or "ship_extra_per_lb_cents" or "usps_extra_per_lb_cents" or "usps_ground_markup_cents" && !(long.TryParse(v, out var l) && l >= 0)) return Bad($"{p.Name} must be a whole number of cents.");
        if (p.Name == "usps_ground") v = v == "1" ? "1" : "0";
        if (p.Name == "ship_carriers")
        {
            v = string.Join(",", v.Split(',', StringSplitOptions.TrimEntries).Where(Pricing.CarrierNames.ContainsKey).Distinct());
            if (v == "") return Bad("Offer at least one shipping carrier.");
        }
        if (p.Name == "ship_boxes")
        {
            // Each box: carrier, name, weight limit, inside size (0 = staff pick it by hand only), checkout price and usual label cost.
            try
            {
                var bx = JsonSerializer.Deserialize<List<Shipping.Box>>(v)!;
                foreach (var x in bx) x.name = x.name.Trim();
                if (bx.Count > 40 || bx.Any(x => !Pricing.CarrierNames.ContainsValue(x.carrier) || x.name.Length is < 2 or > 80 || x.max_lb is <= 0 or > 150
                    || x.cents is < 0 or > 100000 || x.price is < 0 or > 100000 || new[] { x.l, x.w, x.h }.Any(d => d is < 0 or > 60))) throw new Exception();
                v = JsonSerializer.Serialize(bx);
            }
            catch { return Bad("Box list is not valid. Each box needs a carrier, a name, a max weight, and sizes and prices that are 0 or more."); }
        }
        if (p.Name is "yelp_url" or "google_reviews_url" or "instagram_url" && v != "" && !v.StartsWith("https://")) return Bad("Links must start with https://");
        if (p.Name == "google_rating" && v != "" && !(double.TryParse(v, out var gr) && gr is >= 0 and <= 5)) return Bad("Google rating must be between 0 and 5 (or blank).");
        if (p.Name == "google_count" && v != "" && !(long.TryParse(v, out var gc) && gc >= 0)) return Bad("Google review count must be a whole number (or blank).");
        if (p.Name == "google_place_id" && v != "" && !Regex.IsMatch(v, @"^[A-Za-z0-9_-]{10,100}$")) return Bad("That doesn't look like a Google place ID.");
        if (p.Name == "yelp_rating" && v != "" && !(double.TryParse(v, out var yr) && yr is >= 0 and <= 5)) return Bad("Yelp rating must be between 0 and 5 (or blank to hide it).");
        if (p.Name == "yelp_count" && v != "" && !(long.TryParse(v, out var yc) && yc >= 0)) return Bad("Yelp review count must be a whole number (or blank).");
        if (p.Name == "yelp_embeds")
        {
            // Accept pasted Yelp "Embed review" codes or ready-made "id|userId|Name" lines.
            var lines = new List<string>();
            foreach (Match m in Regex.Matches(v, @"data-review-id=""([A-Za-z0-9_-]{10,40})"".*?userid=([A-Za-z0-9_-]{10,40})""[^>]*>([^<]{1,60})<", RegexOptions.Singleline))
                lines.Add($"{m.Groups[1].Value}|{m.Groups[2].Value}|{m.Groups[3].Value.Trim()}");
            foreach (var row in v.Split('\n'))
                if (Regex.IsMatch(row.Trim(), @"^[A-Za-z0-9_-]{10,40}\|[A-Za-z0-9_-]{10,40}\|[^|<>]{1,60}$")) lines.Add(row.Trim());
            v = string.Join("\n", lines.Distinct());
        }
        if (p.Name == "home_slides")
        {
            // Each slide: an image we host, short text, and a link on this site or an https link.
            try
            {
                var sl = JsonSerializer.Deserialize<List<Dictionary<string, string>>>(v)!;
                string F(Dictionary<string, string> x, string k) => (x.GetValueOrDefault(k) ?? "").Trim();
                if (sl.Count > 6 || sl.Any(x => !(F(x, "image").StartsWith("/img/") || F(x, "image").StartsWith("/uploads/")) || F(x, "title").Length is < 2 or > 60
                    || F(x, "tag").Length > 40 || F(x, "text").Length > 160 || F(x, "button").Length > 30
                    || !(F(x, "link").StartsWith("/") && !F(x, "link").StartsWith("//") || F(x, "link").StartsWith("https://")))) throw new Exception();
                v = JsonSerializer.Serialize(sl.Select(x => new { image = F(x, "image"), tag = F(x, "tag"), title = F(x, "title"), text = F(x, "text"), button = F(x, "button"), link = F(x, "link") }));
            }
            catch { return Bad("Banner slides are not valid. Each slide needs a photo, a title (up to 60 characters) and a link starting with / or https://. Up to 6 slides."); }
        }
        if (p.Name == "instagram_posts")
        {
            // Accept pasted post/reel links (or embed codes) and keep a clean link for each, up to 6.
            v = string.Join("\n", Regex.Matches(v, @"instagram\.com/(?:[A-Za-z0-9_.]+/)?(p|reel|tv)/([A-Za-z0-9_-]{5,40})")
                .Select(m => $"https://www.instagram.com/{m.Groups[1].Value}/{m.Groups[2].Value}/").Distinct().Take(6));
        }
        if (p.Name == "tiktok_videos")
        {
            // Accept pasted video links (or embed codes) and keep a clean link for each, up to 6.
            v = string.Join("\n", Regex.Matches(v, @"tiktok\.com/@([A-Za-z0-9_.]{2,40})/video/([0-9]{10,25})")
                .Select(m => $"https://www.tiktok.com/@{m.Groups[1].Value}/video/{m.Groups[2].Value}").Distinct().Take(6));
        }
        if (p.Name is "ship_tiers" or "usps_tiers")
        {
            try { var t = JsonSerializer.Deserialize<List<Dictionary<string, long>>>(v); if (t is null || t.Count == 0 || t.Any(x => !x.ContainsKey("max_oz") || !x.ContainsKey("cents"))) throw new Exception(); }
            catch { return Bad("Shipping rates are not valid."); }
        }
        c.Exec("INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", p.Name), ("$v", v));
    }
    return Results.Json(new { ok = true });
});

admin.MapPost("/password", (HttpContext ctx, JsonElement b) =>
{
    using var c = Db.Open();
    var me = (Dictionary<string, object?>)ctx.Items["staff"]!;
    var row = c.Row("SELECT password_hash FROM staff WHERE id=$i", ("$i", me["id"]))!;
    if (!Auth.Verify(S(b, "current", 100), row.Str("password_hash"))) return Bad("Current password is incorrect.");
    if (S(b, "new", 100).Length < 8) return Bad("New password must be at least 8 characters.");
    c.Exec("UPDATE staff SET password_hash=$h WHERE id=$i", ("$h", Auth.Hash(S(b, "new", 100))), ("$i", me["id"]));
    return Results.Json(new { ok = true });
});

admin.MapGet("/staff", () => { using var c = Db.Open(); return Results.Json(c.Rows("SELECT id,username FROM staff ORDER BY id")); });
admin.MapPost("/staff", (JsonElement b) =>
{
    var u = Regex.Replace(S(b, "username", 40).ToLowerInvariant(), @"[^a-z0-9._-]", "");
    if (u.Length < 3) return Bad("Username must be at least 3 characters (letters/numbers).");
    if (S(b, "password", 100).Length < 8) return Bad("Password must be at least 8 characters.");
    using var c = Db.Open();
    if (c.Row("SELECT id FROM staff WHERE username=$u", ("$u", u)) is not null) return Bad("That username is taken.");
    c.Exec("INSERT INTO staff(username,password_hash) VALUES($u,$h)", ("$u", u), ("$h", Auth.Hash(S(b, "password", 100))));
    return Results.Json(new { ok = true });
});

Console.WriteLine($"Card payments: {(Stripe.Enabled ? "Stripe ENABLED" : "off (orders are taken as 'pay later'; staff mark them paid)")}");
Console.WriteLine($"Email alerts:  {(Mail.Enabled ? "SMTP enabled" : "off (staff see new orders in the dashboard)")}");
app.Run();

static class Orders
{
    public static void MarkPaid(Microsoft.Data.Sqlite.SqliteConnection c, long id, string method)
    {
        var o = c.Row("SELECT status, payment_status FROM orders WHERE id=$i", ("$i", id));
        if (o is null || o.Str("payment_status") == "paid") return;
        c.Exec("UPDATE orders SET payment_status='paid', paid_at=$n, payment_method=$m, status=CASE WHEN status='pending_payment' THEN 'new' ELSE status END WHERE id=$i",
            ("$n", DateTime.UtcNow.ToString("o")), ("$m", method), ("$i", id));
        if (o.Str("status") == "pending_payment") NotifyNew(c, id);
    }

    public static void NotifyNew(Microsoft.Data.Sqlite.SqliteConnection c, long id)
    {
        var o = c.Row("SELECT * FROM orders WHERE id=$i", ("$i", id))!;
        var items = c.Rows("SELECT name, qty FROM order_items WHERE order_id=$i", ("$i", id));
        var s = Settings.All(c);
        var num = $"DB-{1000 + id}";
        var dest = o.Str("ship_method") == "pickup" ? "STORE PICKUP" : $"{o.Str("addr1")} {o.Str("addr2")}, {o.Str("city")}, {o.Str("state")} {o.Str("zip")}";
        var list = string.Join("\n", items.Select(i => $"  {i.Long("qty")} x {i.Str("name")}"));
        var pay = o.Str("payment_status") == "paid" ? "PAID" : o.Str("payment_method") == "invoice" ? "INVOICE (net terms)" : "NOT YET PAID";
        Mail.Send(s["notify_email"], $"New {o.Str("kind")} order {num} - {Pricing.Money(o.Long("total_cents"))}",
            $"{num} ({o.Str("kind")})\n{o.Str("name")} | {o.Str("phone")} | {o.Str("email")}\nShip to: {dest}\nPayment: {pay}\n\n{list}\n\nNotes: {o.Str("notes")}\n\nOpen the staff dashboard to pack and ship.");
        var link = Site.Url == "" ? "" : $"{Site.Url}/order.html?t={Uri.EscapeDataString(o.Str("token"))}";
        var pickup = o.Str("ship_method") == "pickup";
        Mail.Send(o.Str("email"), $"We got your order {num}",
            $"Thanks for your order, {o.Str("name")}!\n\nOrder {num}\n{list}\n\nTotal: {Pricing.Money(o.Long("total_cents"))}\n{(pickup ? "Pickup at " + s["shop_address"] : "Shipping to " + dest)}\n\n"
            + (link == "" ? "" : $"See your order any time: {link}\n\n")
            + (pickup ? "We'll let you know when it's ready." : "We'll email you when it ships.") + $"\n\n{s["shop_name"]}  {s["shop_phone"]}",
            CustomerOrderHtml(c, o, s, num, link));
    }

    // The customer's order confirmation: items with prices, totals, where it's going, and a button to the order page.
    static string CustomerOrderHtml(Microsoft.Data.Sqlite.SqliteConnection c, Dictionary<string, object?> o, Dictionary<string, string> s, string num, string link)
    {
        static string E(string x) => System.Net.WebUtility.HtmlEncode(x);
        var lines = c.Rows("SELECT name, qty, line_cents FROM order_items WHERE order_id=$i", ("$i", o["id"]))
            .Select(i => ($"{i.Long("qty")} × {i.Str("name")}", Pricing.Money(i.Long("line_cents")), false)).ToList();
        lines.Add(("Subtotal", Pricing.Money(o.Long("subtotal_cents")), false));
        if (o.Str("ship_method") != "pickup") lines.Add(("Shipping", Pricing.Money(o.Long("shipping_cents")), false));
        if (o.Long("tax_cents") > 0) lines.Add(("Sales tax", Pricing.Money(o.Long("tax_cents")), false));
        lines.Add(("Total", Pricing.Money(o.Long("total_cents")), true));
        var pickup = o.Str("ship_method") == "pickup";
        var where = pickup
            ? $"<strong>Pickup at the shop</strong><br>{E(s["shop_address"])}<br>{EmailHtml.Hours}<br>We'll let you know when it's ready."
            : $"<strong>Shipping to</strong><br>{E(o.Str("name"))}<br>{E(o.Str("addr1"))}{(o.Str("addr2") == "" ? "" : "<br>" + E(o.Str("addr2")))}<br>{E($"{o.Str("city")}, {o.Str("state")} {o.Str("zip")}")}<br>We'll email you a tracking number when it ships.";
        var paid = o.Str("payment_status") == "paid" ? "Paid by card." : o.Str("payment_method") == "invoice" ? "Billed to your wholesale account." : "Not paid yet. We'll contact you to take payment, or pay when you pick up.";
        var body = EmailHtml.P($"Thanks, {o.Str("name").Split(' ')[0]}. We have your order and our team is getting it ready.")
            + (link == "" ? "" : EmailHtml.Button("View your order", link))
            + $"<p style=\"margin:0 0 6px;font-weight:700\">Order {E(num)}</p>" + EmailHtml.Table(lines)
            + $"<p style=\"margin:16px 0 4px;color:#6a6555;font-size:14px\">{E(paid)}</p>"
            + $"<p style=\"margin:16px 0 12px\">{where}</p>"
            + EmailHtml.P($"Questions? Call us at {s["shop_phone"]} or reply to this email.");
        return EmailHtml.Page(s, "We got your order", body);
    }

    public static void NotifyShipped(Microsoft.Data.Sqlite.SqliteConnection c, long id)
    {
        var o = c.Row("SELECT * FROM orders WHERE id=$i", ("$i", id))!;
        if (o.Str("tracking") == "") return;
        var s = Settings.All(c);
        var link = Site.Url == "" ? "" : $"{Site.Url}/order.html?t={Uri.EscapeDataString(o.Str("token"))}";
        var html = EmailHtml.Page(s, "Your order is on its way",
            EmailHtml.P($"Good news, {o.Str("name").Split(' ')[0]}. Order DB-{1000 + id} shipped with {o.Str("carrier")}.")
            + EmailHtml.Table(new[] { ("Carrier", o.Str("carrier"), false), ("Tracking number", o.Str("tracking"), true) })
            + EmailHtml.Button("Track your package", TrackUrl(o))
            + (link == "" ? "" : $"<p style=\"margin:0 0 12px\"><a href=\"{System.Net.WebUtility.HtmlEncode(link)}\" style=\"color:#103f30\">View your order</a></p>")
            + EmailHtml.P($"Thank you for shopping with us. Questions? Call {s["shop_phone"]}."));
        Mail.Send(o.Str("email"), $"Your order DB-{1000 + id} has shipped",
            $"Good news, {o.Str("name")}. Your order shipped with {o.Str("carrier")}.\n\nTracking number: {o.Str("tracking")}\nTrack it: {TrackUrl(o)}\n" + (link == "" ? "" : $"Your order: {link}\n") + "\nDawah Bookshop", html);
    }

    // Preview of the customer emails for staff (Settings > email preview), built from the latest real order.
    public static string? PreviewHtml(Microsoft.Data.Sqlite.SqliteConnection c, string which)
    {
        var o = c.Row("SELECT * FROM orders WHERE status!='pending_payment' ORDER BY id DESC LIMIT 1");
        if (o is null) return null;
        var s = Settings.All(c);
        var link = $"{Site.Url}/order.html?t={Uri.EscapeDataString(o.Str("token"))}";
        if (which != "shipped") return CustomerOrderHtml(c, o, s, $"DB-{1000 + o.Long("id")}", link);
        return EmailHtml.Page(s, "Your order is on its way", EmailHtml.P($"Good news, {o.Str("name").Split(' ')[0]}. Order DB-{1000 + o.Long("id")} shipped with UPS.")
            + EmailHtml.Table(new[] { ("Carrier", "UPS", false), ("Tracking number", "1Z999AA10123456784", true) }) + EmailHtml.Button("Track your package", "https://www.ups.com/track?tracknum=1Z999AA10123456784")
            + $"<p style=\"margin:0 0 12px\"><a href=\"{System.Net.WebUtility.HtmlEncode(link)}\" style=\"color:#103f30\">View your order</a></p>");
    }

    public static string TrackUrl(Dictionary<string, object?> o)
    {
        var t = Uri.EscapeDataString(o.Str("tracking"));
        if (t == "") return "";
        return o.Str("carrier") == "USPS" ? $"https://tools.usps.com/go/TrackConfirmAction?tLabels={t}" : $"https://www.ups.com/track?tracknum={t}";
    }

    public static object Public(Microsoft.Data.Sqlite.SqliteConnection c, Dictionary<string, object?> o) => new
    {
        token = o["token"], number = $"DB-{1000 + o.Long("id")}", created_at = o["created_at"], status = o["status"], kind = o["kind"],
        payment_status = o["payment_status"], payment_method = o["payment_method"], ship_method = o["ship_method"],
        name = o["name"], addr1 = o["addr1"], addr2 = o["addr2"], city = o["city"], state = o["state"], zip = o["zip"],
        subtotal_cents = o["subtotal_cents"], shipping_cents = o["shipping_cents"], tax_cents = o["tax_cents"], total_cents = o["total_cents"],
        carrier = o["carrier"], tracking = o["tracking"], track_url = TrackUrl(o),
        items = c.Rows("""
            SELECT i.product_id, i.name, i.qty, i.line_cents,
              EXISTS(SELECT 1 FROM reviews r WHERE r.order_id=i.order_id AND r.product_id=i.product_id) AS reviewed
            FROM order_items i WHERE i.order_id=$i
            """, ("$i", o["id"])),
    };

    public static object Full(Microsoft.Data.Sqlite.SqliteConnection c, Dictionary<string, object?> o)
    {
        var d = new Dictionary<string, object?>(o) { ["number"] = $"DB-{1000 + o.Long("id")}" };
        d.Remove("token");
        d["items"] = c.Rows("SELECT name, qty, line_cents, weight_oz FROM order_items WHERE order_id=$i", ("$i", o["id"]));
        return d;
    }
}
