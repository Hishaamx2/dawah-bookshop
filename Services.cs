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
    public const string StaffCookie = "dbs_staff", CustomerCookie = "dbs_cust";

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
        var days = kind == "staff" ? 1 : 14;
        c.Exec("INSERT INTO sessions(token,kind,user_id,expires_at) VALUES($t,$k,$u,$e)",
            ("$t", token), ("$k", kind), ("$u", userId), ("$e", DateTime.UtcNow.AddDays(days).ToString("o")));
        ctx.Response.Cookies.Append(kind == "staff" ? StaffCookie : CustomerCookie, token, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = ctx.Request.IsHttps,
            Expires = DateTimeOffset.UtcNow.AddDays(days), Path = "/",
        });
    }

    public static void SignOut(HttpContext ctx, SqliteConnection c, string kind)
    {
        var name = kind == "staff" ? StaffCookie : CustomerCookie;
        if (ctx.Request.Cookies.TryGetValue(name, out var t)) c.Exec("DELETE FROM sessions WHERE token=$t", ("$t", t));
        ctx.Response.Cookies.Delete(name);
    }

    static Dictionary<string, object?>? Lookup(HttpContext ctx, SqliteConnection c, string kind)
    {
        var name = kind == "staff" ? StaffCookie : CustomerCookie;
        if (!ctx.Request.Cookies.TryGetValue(name, out var t) || string.IsNullOrEmpty(t)) return null;
        var s = c.Row("SELECT user_id,expires_at FROM sessions WHERE token=$t AND kind=$k", ("$t", t), ("$k", kind));
        if (s is null || DateTime.Parse(s.Str("expires_at")).ToUniversalTime() < DateTime.UtcNow) return null;
        return kind == "staff"
            ? c.Row("SELECT id,username FROM staff WHERE id=$i", ("$i", s["user_id"]))
            : c.Row("SELECT * FROM customers WHERE id=$i AND status='approved'", ("$i", s["user_id"]));
    }

    public static Dictionary<string, object?>? Staff(HttpContext ctx, SqliteConnection c) => Lookup(ctx, c, "staff");
    public static Dictionary<string, object?>? Customer(HttpContext ctx, SqliteConnection c) => Lookup(ctx, c, "customer");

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
            lines.Add(new() { ["id"] = p["id"], ["name"] = label, ["image"] = p["image"], ["qty"] = qty, ["line_cents"] = total, ["weight_oz"] = p["weight_oz"] });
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

    public static void Send(string to, string subject, string body)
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
                client.Send(new MailMessage(from, to, subject, body));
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
