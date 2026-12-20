using System.Collections.Concurrent;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace DawahBookshop;

public static class Auth
{
    public const string StaffCookie = "dbs_staff", CustomerCookie = "dbs_cust", MemberCookie = "dbs_member";
    // staff = shop staff, customer = wholesale account, member = shopper account.
    static string CookieFor(string kind) => kind switch { "staff" => StaffCookie, "member" => MemberCookie, _ => CustomerCookie };

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var h = Rfc2898DeriveBytes.Pbkdf2(password, salt, 210_000, HashAlgorithmName.SHA256, 32);
        return $"{Convert.ToBase64String(salt)}.{Convert.ToBase64String(h)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('.');
        if (parts.Length != 2) return false;
        var h = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(parts[0]), 210_000, HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(h, Convert.FromBase64String(parts[1]));
    }

    public static string NewToken(int bytes = 24) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();

    public static void SignIn(HttpContext ctx, SqliteConnection c, string kind, long userId)
    {
        var token = NewToken(32);
        var days = kind switch { "staff" => 1, "member" => 90, _ => 14 };
        c.Exec("INSERT INTO sessions(token,kind,user_id,expires_at) VALUES($t,$k,$u,$e)",
            ("$t", token), ("$k", kind), ("$u", userId), ("$e", DateTime.UtcNow.AddDays(days).ToString("o")));
        ctx.Response.Cookies.Append(CookieFor(kind), token, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = ctx.Request.IsHttps,
            Expires = DateTimeOffset.UtcNow.AddDays(days), Path = "/",
        });
    }

    public static void SignOut(HttpContext ctx, SqliteConnection c, string kind)
    {
        var name = CookieFor(kind);
        if (ctx.Request.Cookies.TryGetValue(name, out var t)) c.Exec("DELETE FROM sessions WHERE token=$t", ("$t", t));
        ctx.Response.Cookies.Delete(name);
    }

    static Dictionary<string, object?>? Lookup(HttpContext ctx, SqliteConnection c, string kind)
    {
        var name = CookieFor(kind);
        if (!ctx.Request.Cookies.TryGetValue(name, out var t) || string.IsNullOrEmpty(t)) return null;
        var s = c.Row("SELECT user_id,expires_at FROM sessions WHERE token=$t AND kind=$k", ("$t", t), ("$k", kind));
        if (s is null || DateTime.Parse(s.Str("expires_at")).ToUniversalTime() < DateTime.UtcNow) return null;
        return kind switch
        {
            "staff" => c.Row("SELECT id,username FROM staff WHERE id=$i", ("$i", s["user_id"])),
            "member" => c.Row("SELECT * FROM members WHERE id=$i AND active=1", ("$i", s["user_id"])),
            _ => c.Row("SELECT * FROM customers WHERE id=$i AND status='approved'", ("$i", s["user_id"])),
        };
    }

    public static Dictionary<string, object?>? Staff(HttpContext ctx, SqliteConnection c) => Lookup(ctx, c, "staff");
    public static Dictionary<string, object?>? Customer(HttpContext ctx, SqliteConnection c) => Lookup(ctx, c, "customer");
    public static Dictionary<string, object?>? Member(HttpContext ctx, SqliteConnection c) => Lookup(ctx, c, "member");

    // Very small in-memory brute-force limiter: 8 failures per 15 minutes per IP+kind.
    static readonly ConcurrentDictionary<string, List<DateTime>> Fails = new();
    public static bool Throttled(HttpContext ctx, string kind)
    {
        var key = $"{kind}:{ctx.Connection.RemoteIpAddress}";
        var list = Fails.GetOrAdd(key, _ => new());
        lock (list) { list.RemoveAll(d => d < DateTime.UtcNow.AddMinutes(-15)); return list.Count >= 8; }
    }
    public static void Fail(HttpContext ctx, string kind)
    {
        var list = Fails.GetOrAdd($"{kind}:{ctx.Connection.RemoteIpAddress}", _ => new());
        lock (list) list.Add(DateTime.UtcNow);
    }

    // Counts this request and reports whether the IP has gone over `max` public submissions in 15 minutes.
    public static bool Limited(HttpContext ctx, string kind, int max)
    {
        var list = Fails.GetOrAdd($"{kind}:{ctx.Connection.RemoteIpAddress}", _ => new());
        lock (list)
        {
            list.RemoveAll(d => d < DateTime.UtcNow.AddMinutes(-15));
            if (list.Count >= max) return true;
            list.Add(DateTime.UtcNow);
            return false;
        }
    }
}

// The site's public address, for links in emails: PUBLIC_URL if set, otherwise the address the site was last visited at
// (so it follows the Railway link now and the dawahbookshop domain once that points here).
public static class Site
{
    static string? seen;
    public static string Url => Environment.GetEnvironmentVariable("PUBLIC_URL")?.TrimEnd('/') ?? seen ?? "";
    public static void Saw(HttpContext ctx)
    {
        if (ctx.Request.Host.Host is "localhost" or "127.0.0.1" && seen is not null) return;
        seen = $"{ctx.Request.Scheme}://{ctx.Request.Host}";
    }
}

// Customer emails laid out like the website: logo bar, content, then the shop's address, phone and hours.
// Inline styles and tables only, since that's what email apps support.
public static class EmailHtml
{
    static string E(string s) => System.Net.WebUtility.HtmlEncode(s);
    public const string Hours = "Mon–Thu 10–6 · Fri 10–1, 2:15–6 · Sat 10–3";

    public static string Button(string text, string url) =>
        $"""<table role="presentation" cellpadding="0" cellspacing="0" style="margin:22px 0"><tr><td style="background:#103f30;border-radius:4px"><a href="{E(url)}" style="display:inline-block;padding:12px 22px;color:#ffffff;font-weight:700;text-decoration:none;font-family:Arial,sans-serif;font-size:15px">{E(text)}</a></td></tr></table>""";

    // rows: (left, right, bold)
    public static string Table(IEnumerable<(string Left, string Right, bool Bold)> rows) =>
        "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse:collapse;font-family:Arial,sans-serif;font-size:14px;color:#1c1a15\">"
        + string.Concat(rows.Select(r => $"<tr><td style=\"padding:8px 0;border-bottom:1px solid #e2d8c2;{(r.Bold ? "font-weight:700" : "")}\">{E(r.Left)}</td><td align=\"right\" style=\"padding:8px 0;border-bottom:1px solid #e2d8c2;white-space:nowrap;{(r.Bold ? "font-weight:700" : "")}\">{E(r.Right)}</td></tr>"))
        + "</table>";

    // bodyHtml is already-built HTML; everything passed as plain text gets escaped.
    public static string Page(Dictionary<string, string> s, string heading, string bodyHtml)
    {
        var url = Site.Url;
        var logo = url == "" ? "" : $"<img src=\"{E(url)}/img/logo.png\" alt=\"\" height=\"34\" style=\"vertical-align:middle;margin-right:10px;border:0\">";
        return $"""
            <!doctype html><html><body style="margin:0;padding:0;background:#faf7f0">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#faf7f0"><tr><td align="center" style="padding:24px 12px">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:600px;background:#ffffff;border:1px solid #e2d8c2;border-radius:4px">
              <tr><td style="padding:18px 24px;border-bottom:3px solid #f2bd1d">{logo}<span style="font-family:Georgia,serif;font-size:22px;font-weight:700;color:#103f30;vertical-align:middle">{E(s["shop_name"])}</span></td></tr>
              <tr><td style="padding:26px 24px 8px;font-family:Arial,sans-serif;font-size:15px;line-height:1.55;color:#1c1a15">
                <h1 style="font-family:Georgia,serif;font-size:24px;font-weight:600;margin:0 0 12px;color:#1c1a15">{E(heading)}</h1>
                {bodyHtml}
              </td></tr>
              <tr><td style="padding:18px 24px 22px;border-top:1px solid #e2d8c2;font-family:Arial,sans-serif;font-size:13px;line-height:1.6;color:#6a6555">
                <strong style="color:#1c1a15">{E(s["shop_name"])}</strong><br>{E(s["shop_address"])}<br>{E(s["shop_phone"])}{(url == "" ? "" : $" · <a href=\"{E(url)}\" style=\"color:#103f30\">{E(url.Replace("https://", "").Replace("http://", ""))}</a>")}<br>{Hours}
              </td></tr>
            </table></td></tr></table></body></html>
            """;
    }

    public static string P(string text) => $"<p style=\"margin:0 0 12px\">{E(text)}</p>";
}

// Matching for the site-wide search: lowercase, accents and punctuation dropped ("Beyoncé" finds "beyonce").
public static class Search
{
    public static string Norm(string s)
    {
        var d = s.Normalize(System.Text.NormalizationForm.FormD).ToLowerInvariant();
        var b = new System.Text.StringBuilder(d.Length);
        foreach (var ch in d)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark || ch == '\'' || ch == '’') continue;
            b.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        return string.Join(' ', b.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string[] Words(string q) => Norm(q).Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8).ToArray();

    // 0 = no match. Every word must appear (a plural like "soaps" also finds "soap"). Higher for matches in the name.
    public static int Score(string name, string text, string[] words, string phrase)
    {
        var n = " " + Norm(name) + " "; var t = " " + Norm(text) + " ";
        var score = 1;
        foreach (var w in words)
        {
            var alt = w.Length > 3 && w.EndsWith('s') ? w[..^1] : w;
            if (n.Contains(" " + w) || n.Contains(" " + alt)) score += 4;
            else if (n.Contains(w) || n.Contains(alt)) score += 2;
            else if (!t.Contains(" " + w) && !t.Contains(" " + alt)) return 0; // other text: words that start with it
        }
        if (n.TrimStart().StartsWith(phrase)) score += 10;
        else if (n.Contains(" " + phrase)) score += 5;
        return score;
    }
}

public static class Pricing
{
    public record Line(long Id, int Qty);

    // Items in the same section with the same price and the same quantity deal count together toward that deal,
    // so one Camel Milk soap and one Turmeric soap get the "2 or more" price, like at the counter.
    public static string? DealKey(Dictionary<string, object?> p)
    {
        var tq = p.TryGetValue("tier_qty", out var tqv) && tqv is not null ? Convert.ToInt64(tqv) : 0;
        return tq > 1 && p.Long("tier_cents") > 0 ? $"{p.Str("category")}|{p.Long("price_cents")}|{tq}|{p.Long("tier_cents")}" : null;
    }

    // dealQty: how many items share this item's deal in the cart (defaults to this line's own quantity).
    public static long LineTotal(Dictionary<string, object?> p, int qty, bool wholesale, double discountPct, int? dealQty = null)
    {
        if (wholesale) return qty * UnitCents(p, true, discountPct);
        var unit = p.Long("price_cents");
        var tq = p.TryGetValue("tier_qty", out var tqv) && tqv is not null ? Convert.ToInt32(tqv) : 0;
        if (tq > 1 && (dealQty ?? qty) >= tq && p.Long("tier_cents") > 0) return qty * p.Long("tier_cents");
        var bq = (int)p.Long("bundle_qty"); var bc = p.Long("bundle_cents");
        if (bq > 1 && bc > 0) return qty / bq * bc + qty % bq * unit;
        return qty * unit;
    }

    public static long UnitCents(Dictionary<string, object?> p, bool wholesale, double discountPct)
    {
        if (!wholesale) return p.Long("price_cents");
        if (p["wholesale_cents"] is not null) return p.Long("wholesale_cents");
        return (long)Math.Round(p.Long("price_cents") * (1 - discountPct / 100.0));
    }

    public static double Discount(Dictionary<string, string> s) => double.Parse(s["wholesale_default_discount_pct"]);

    // Options: what each offered carrier would charge and the box it picked. Box: the box for the chosen carrier.
    public record Quote(List<Dictionary<string, object?>> Lines, long Subtotal, int WeightOz, long Shipping, long Tax, long Total, string? Error,
        Dictionary<string, Shipping.Pick>? Options = null, string Box = "");

    public static Quote Build(SqliteConnection c, IEnumerable<Line> items, bool wholesale, string shipMethod, string state, bool taxExempt, string zip = "")
    {
        var s = Settings.All(c);
        var disc = Discount(s);
        var lines = new List<Dictionary<string, object?>>();
        long sub = 0; var oz = 0; var pickupOnly = new List<string>(); var pack = new List<Shipping.Item>();
        var rows = new List<(Dictionary<string, object?> P, int Qty)>();
        foreach (var grp in items.GroupBy(i => i.Id))
        {
            var qty = grp.Sum(i => i.Qty);
            var p = c.Row("SELECT * FROM products WHERE id=$i AND active=1", ("$i", grp.Key));
            if (p is null) return Err("An item in your cart is no longer available.");
            if (p.Long("price_cents") <= 0) return Err($"{p.Str("name")} doesn't have a price yet. Please call us to order it.");
            if (p.Long("in_stock") == 0) return Err($"{p.Str("name")} is currently out of stock.");
            if (qty < 1 || qty > (wholesale ? 5000 : 99)) return Err($"Invalid quantity for {p.Str("name")}.");
            rows.Add((p, qty));
        }
        var dealQty = rows.Where(r => DealKey(r.P) is not null).GroupBy(r => DealKey(r.P)!).ToDictionary(g => g.Key, g => g.Sum(r => r.Qty));
        foreach (var (p, qty) in rows)
        {
            var key = DealKey(p);
            var total = LineTotal(p, qty, wholesale, disc, key is null ? null : dealQty[key]);
            sub += total; oz += qty * (int)p.Long("weight_oz");
            var label = p.Str("opt") == "" ? p.Str("name") : $"{p.Str("name")} ({p.Str("opt")})";
            if (p.Long("pickup_only") == 1) pickupOnly.Add(label);
            var (sl, sw, sh) = Shipping.Size(p); pack.Add(new(sl, sw, sh, qty));
            lines.Add(new() { ["id"] = p["id"], ["name"] = label, ["image"] = p.Str("image") != "" ? p.Str("image") : Catalog.OilColorImage(p.Str("library"), p.Str("grp")), ["qty"] = qty, ["line_cents"] = total, ["weight_oz"] = p["weight_oz"] });
        }
        if (lines.Count == 0) return Err("Your cart is empty.");
        if (wholesale && sub < long.Parse(s["wholesale_min_cents"]))
            return Err($"Wholesale orders have a {Money(long.Parse(s["wholesale_min_cents"]))} minimum.");

        if (pickupOnly.Count > 0 && shipMethod != "pickup")
            return Err($"{string.Join(", ", pickupOnly)} {(pickupOnly.Count == 1 ? "is" : "are")} pickup only (fresh items we don't ship). Choose pickup at the shop, or remove {(pickupOnly.Count == 1 ? "it" : "them")} from your cart.");

        var options = Carriers(s).ToDictionary(k => k, k => ShipCharge(s, pack, oz, sub, k, zip));
        long ship = 0; var box = "";
        if (options.TryGetValue(shipMethod, out var pick)) (ship, box) = (pick.Cents, pick.Box);
        else if (shipMethod != "pickup" || s["pickup_enabled"] != "1") return Err("Choose a delivery method.");

        // California deliveries are taxed: by the state entered, or a California ZIP (900-961) if the state is still blank.
        var ca = state.Equals("CA", StringComparison.OrdinalIgnoreCase) || state == "" && zip.Length >= 3 && int.TryParse(zip[..3], out var zp) && zp is >= 900 and <= 961;
        var taxable = !taxExempt && (shipMethod == "pickup" || ca);
        var tax = taxable ? (long)Math.Round(sub * double.Parse(s["tax_rate_pct"]) / 100.0) : 0;
        return new(lines, sub, oz, ship, tax, sub + ship + tax, null, options, box);

        static Quote Err(string m) => new(new(), 0, 0, 0, 0, 0, m);
    }

    // Shipping methods ("usps", "ups") the shop currently offers, in display order.
    public static string[] Carriers(Dictionary<string, string> s)
        => s["ship_carriers"].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(CarrierNames.ContainsKey).ToArray();

    public static readonly Dictionary<string, string> CarrierNames = new() { ["usps"] = "USPS", ["ups"] = "UPS" };

    // The box checkout picked for this carrier and its price (free over the free-shipping amount, if one is set).
    public static Shipping.Pick ShipCharge(Dictionary<string, string> s, List<Shipping.Item> items, int oz, long sub, string carrier, string zip = "")
    {
        var pick = Shipping.For(s, items, oz, carrier, zip);
        var free = long.Parse(s["free_ship_over_cents"]);
        return free > 0 && sub >= free ? pick with { Cents = 0 } : pick;
    }

    public static long ShipCents(Dictionary<string, string> s, int oz, string carrier)
    {
        var (tierKey, extraKey) = carrier == "usps" ? ("usps_tiers", "usps_extra_per_lb_cents") : ("ship_tiers", "ship_extra_per_lb_cents");
        var tiers = JsonSerializer.Deserialize<List<Tier>>(s[tierKey]) ?? new();
        tiers = tiers.OrderBy(t => t.max_oz).ToList();
        foreach (var t in tiers) if (oz <= t.max_oz) return t.cents;
        var last = tiers.LastOrDefault() ?? new Tier(16, 800);
        var extraLbs = (int)Math.Ceiling((oz - last.max_oz) / 16.0);
        return last.cents + extraLbs * long.Parse(s[extraKey]);
    }

    record Tier(int max_oz, long cents);
    public static string Money(long cents) => $"${cents / 100m:0.00}";
}

public static class Mail
{
    static readonly string? Host = Environment.GetEnvironmentVariable("SMTP_HOST");
    public static bool Enabled => !string.IsNullOrEmpty(Host);

    // html: an optional formatted version; email apps that can't show it fall back to the plain text body.
    public static void Send(string to, string subject, string body, string? html = null)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(to)) return;
        _ = Task.Run(() =>
        {
            try
            {
                var user = Environment.GetEnvironmentVariable("SMTP_USER") ?? "";
                var from = Environment.GetEnvironmentVariable("SMTP_FROM") ?? user;
                using var client = new SmtpClient(Host, int.Parse(Environment.GetEnvironmentVariable("SMTP_PORT") ?? "587"))
                {
                    EnableSsl = true,
                    Credentials = new NetworkCredential(user, Environment.GetEnvironmentVariable("SMTP_PASS") ?? ""),
                };
                using var msg = new MailMessage(from, to, subject, body);
                if (html is not null) msg.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, System.Text.Encoding.UTF8, "text/html"));
                client.Send(msg);
            }
            catch (Exception e) { Console.WriteLine($"[mail] failed to send to {to}: {e.Message}"); }
        });
    }
}

public static class Stripe
{
    public static readonly string? Key = Environment.GetEnvironmentVariable("STRIPE_SECRET_KEY");
    public static readonly string? WebhookSecret = Environment.GetEnvironmentVariable("STRIPE_WEBHOOK_SECRET");
    public static bool Enabled => !string.IsNullOrEmpty(Key);
    static readonly HttpClient Http = new() { BaseAddress = new Uri("https://api.stripe.com/") };

    static HttpRequestMessage Req(HttpMethod m, string url, HttpContent? body = null)
    {
        var r = new HttpRequestMessage(m, url) { Content = body };
        r.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Key + ":")));
        return r;
    }

    public static async Task<(string id, string url)> CreateSession(long orderId, string orderNumber, string email,
        IEnumerable<(string name, int qty, long cents)> lines, long shipping, string shipLabel, long tax, string baseUrl, string token)
    {
        var f = new List<KeyValuePair<string, string>>
        {
            new("mode", "payment"), new("customer_email", email),
            new("client_reference_id", orderNumber), new("metadata[order_id]", orderId.ToString()),
            new("success_url", $"{baseUrl}/order.html?t={token}&paid=1"),
            new("cancel_url", $"{baseUrl}/order.html?t={token}&cancelled=1"),
        };
        var i = 0;
        void Add(string name, long cents)
        {
            f.Add(new($"line_items[{i}][quantity]", "1"));
            f.Add(new($"line_items[{i}][price_data][currency]", "usd"));
            f.Add(new($"line_items[{i}][price_data][unit_amount]", cents.ToString()));
            f.Add(new($"line_items[{i}][price_data][product_data][name]", name));
            i++;
        }
        foreach (var l in lines) Add(l.qty > 1 ? $"{l.name} x {l.qty}" : l.name, l.cents);
        if (shipping > 0) Add($"Shipping ({shipLabel})", shipping);
        if (tax > 0) Add("Sales tax", tax);

        using var res = await Http.SendAsync(Req(HttpMethod.Post, "v1/checkout/sessions", new FormUrlEncodedContent(f)));
        var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        if (!res.IsSuccessStatusCode) throw new Exception("Stripe: " + (json.TryGetProperty("error", out var e) ? e.GetProperty("message").GetString() : res.StatusCode.ToString()));
        return (json.GetProperty("id").GetString()!, json.GetProperty("url").GetString()!);
    }

    public static async Task<bool> IsPaid(string sessionId)
    {
        using var res = await Http.SendAsync(Req(HttpMethod.Get, $"v1/checkout/sessions/{Uri.EscapeDataString(sessionId)}"));
        if (!res.IsSuccessStatusCode) return false;
        var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        return json.GetProperty("payment_status").GetString() == "paid";
    }

    public static bool VerifyWebhook(string payload, string? header)
    {
        if (string.IsNullOrEmpty(WebhookSecret) || string.IsNullOrEmpty(header)) return false;
        string? t = null; var sigs = new List<string>();
        foreach (var part in header.Split(','))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2) continue;
            if (kv[0] == "t") t = kv[1]; else if (kv[0] == "v1") sigs.Add(kv[1]);
        }
        if (t is null || !long.TryParse(t, out var ts) || Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts) > 300) return false;
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(WebhookSecret));
        var expected = Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes($"{t}.{payload}"))).ToLowerInvariant();
        return sigs.Any(s => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(s), Encoding.UTF8.GetBytes(expected)));
    }
}

// Google reviews via the Places API (New). Only used when GOOGLE_PLACES_API_KEY is set; results are cached
// for 6 hours so the site makes a handful of calls a day. Without a key the site shows the rating and
// count saved in Settings plus links to the Google listing.
public static class GoogleReviews
{
    static readonly string? Key = Environment.GetEnvironmentVariable("GOOGLE_PLACES_API_KEY");
    public static bool Enabled => !string.IsNullOrEmpty(Key);
    static readonly HttpClient Http = new() { BaseAddress = new Uri("https://places.googleapis.com/") };
    static (DateTime at, JsonElement data)? _cache;
    static string? _placeId;

    static HttpRequestMessage Req(HttpMethod m, string url, string fields, HttpContent? body = null)
    {
        var r = new HttpRequestMessage(m, url) { Content = body };
        r.Headers.Add("X-Goog-Api-Key", Key);
        r.Headers.Add("X-Goog-FieldMask", fields);
        return r;
    }

    public static async Task<string?> PlaceId(string configured, string query)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
        if (_placeId is not null) return _placeId;
        using var res = await Http.SendAsync(Req(HttpMethod.Post, "v1/places:searchText", "places.id,places.displayName",
            new StringContent(JsonSerializer.Serialize(new { textQuery = query }), Encoding.UTF8, "application/json")));
        if (!res.IsSuccessStatusCode) { Console.WriteLine($"[google] search failed: {res.StatusCode}"); return null; }
        var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        if (json.TryGetProperty("places", out var p) && p.GetArrayLength() > 0) _placeId = p[0].GetProperty("id").GetString();
        return _placeId;
    }

    // Returns the Place Details JSON (rating, userRatingCount, reviews, googleMapsUri, id) or null on failure.
    public static async Task<JsonElement?> Details(string configuredId, string query)
    {
        if (!Enabled) return null;
        if (_cache is { } c && c.at > DateTime.UtcNow.AddHours(-6)) return c.data;
        try
        {
            var id = await PlaceId(configuredId, query);
            if (id is null) return null;
            using var res = await Http.SendAsync(Req(HttpMethod.Get, $"v1/places/{Uri.EscapeDataString(id)}?languageCode=en", "id,rating,userRatingCount,googleMapsUri,reviews"));
            var text = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) { Console.WriteLine($"[google] details failed: {res.StatusCode} {text[..Math.Min(200, text.Length)]}"); return null; }
            var data = JsonDocument.Parse(text).RootElement.Clone();
            _cache = (DateTime.UtcNow, data);
            return data;
        }
        catch (Exception e) { Console.WriteLine($"[google] {e.Message}"); return null; }
    }
}

// Link previews. Texts, social apps and search engines read a page's tags without running its scripts, so the
// preview tags (title, description, photo) and the page's canonical address are written into the page as it's sent.
// Product pages get the product's own photo, name and price; Oil Library sections get the section's name.
public static class Preview
{
    static string A(string s) => WebUtility.HtmlEncode(s);
    static readonly System.Text.RegularExpressions.Regex TitleRe = new("<title>(.*?)</title>", System.Text.RegularExpressions.RegexOptions.Singleline);
    static readonly System.Text.RegularExpressions.Regex DescRe = new("<meta name=\"description\" content=\"([^\"]*)\">");

    public static string Inject(string html, HttpContext ctx, SqliteConnection c)
    {
        var req = ctx.Request;
        var b = Environment.GetEnvironmentVariable("PUBLIC_URL")?.TrimEnd('/') ?? $"{req.Scheme}://{req.Host}";
        var path = req.Path.Value is null or "/" or "/index.html" ? "/" : req.Path.Value;
        var tm = TitleRe.Match(html); var dm = DescRe.Match(html);
        string title = WebUtility.HtmlDecode(tm.Groups[1].Value), desc = WebUtility.HtmlDecode(dm.Groups[1].Value);
        string image = "/img/share.jpg", type = "website", url = path, extra = "";

        if (path == "/product.html" && long.TryParse(req.Query["id"], out var id)
            && c.Rows("SELECT * FROM products WHERE id=@id AND active=1", ("@id", id)).FirstOrDefault() is { } p
            && (p.Str("library") == "" || Catalog.ShownSections.Contains(p.Str("library"))))
        {
            var grp = p.Str("grp");
            var from = grp == "" ? p.Long("price_cents")
                : c.Rows("SELECT MIN(price_cents) m FROM products WHERE grp=@g AND active=1 AND library=@l", ("@g", grp), ("@l", p.Str("library")))[0].Long("m");
            var name = p.Str("name");
            title = $"{name} | Dawah Bookshop";
            // The description's first line (staff may write more lines below it for the product page).
            var first = p.Str("description").Replace(" from our Flatbush Ave. collection", "").Split('\n').Select(s => s.Trim()).FirstOrDefault(s => s != "") ?? "";
            desc = $"{(first != "" ? first + " " : "")}{(grp == "" ? "" : "From ")}${from / 100.0:0.00} at Dawah Bookshop, 4801 Crenshaw Blvd, Los Angeles. Ships nationwide.";
            if (desc.Length > 300) desc = desc[..297] + "...";
            var pic = p.Str("image") != "" ? p.Str("image") : Catalog.OilColorImage(p.Str("library"), grp);
            if (pic != "") image = pic;
            type = "product"; url = $"/product.html?id={id}";
            extra = $"<meta property=\"product:price:amount\" content=\"{from / 100.0:0.00}\"><meta property=\"product:price:currency\" content=\"USD\">";
        }
        else if (path == "/oils.html" && Catalog.ShelfOf(req.Query["section"]) is { } shelf)
        {
            // Old links (?section=designer, ?section=sale) get the shelf they now sit on, and point search engines there.
            var sec = Catalog.Sections.First(s => s.Key == shelf.Parts[0]);
            title = $"{shelf.Label} | Oil Library | Dawah Bookshop";
            desc = $"{shelf.Description} Sizes from {(Catalog.RollOnSections.Contains(sec.Key) ? Catalog.RollOn : sec.Sizes[0])} to {(Catalog.RollOnSections.Contains(sec.Key) ? "32 oz" : sec.Sizes[^1])}, from Dawah Bookshop on Crenshaw Blvd, Los Angeles.";
            url = $"/oils.html?section={shelf.Key}";
        }

        if (tm.Success) html = html[..tm.Index] + $"<title>{A(title)}</title>" + html[(tm.Index + tm.Length)..];
        var descTag = $"<meta name=\"description\" content=\"{A(desc)}\">";
        dm = DescRe.Match(html);
        html = dm.Success ? html[..dm.Index] + descTag + html[(dm.Index + dm.Length)..] : html.Replace("</title>", "</title>\n" + descTag);

        var img = image.StartsWith("http") ? image : b + image;
        var tags = $"""
            <link rel="canonical" href="{A(b + url)}">
            <meta property="og:site_name" content="Dawah Bookshop"><meta property="og:type" content="{type}"><meta property="og:url" content="{A(b + url)}">
            <meta property="og:title" content="{A(title)}"><meta property="og:description" content="{A(desc)}">
            <meta property="og:image" content="{A(img)}"><meta property="og:image:alt" content="{A(title)}">{(image == "/img/share.jpg" ? "<meta property=\"og:image:width\" content=\"1200\"><meta property=\"og:image:height\" content=\"630\">" : "")}{extra}
            <meta name="twitter:card" content="summary_large_image"><meta name="twitter:title" content="{A(title)}"><meta name="twitter:description" content="{A(desc)}"><meta name="twitter:image" content="{A(img)}">

            """;
        var at = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return at < 0 ? html : html[..at] + tags + html[at..];
    }
}
