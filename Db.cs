using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace DawahBookshop;

public static class Db
{
    public static string Dir = "data";
    public static string Path => System.IO.Path.Combine(Dir, "dawah.db");

    public static SqliteConnection Open()
    {
        var c = new SqliteConnection($"Data Source={Path};Foreign Keys=True");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;";
        cmd.ExecuteNonQuery();
        return c;
    }

    static SqliteCommand Cmd(SqliteConnection c, string sql, (string, object?)[] p)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in p) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return cmd;
    }

    public static List<Dictionary<string, object?>> Rows(this SqliteConnection c, string sql, params (string, object?)[] p)
    {
        using var cmd = Cmd(c, sql, p);
        using var r = cmd.ExecuteReader();
        var list = new List<Dictionary<string, object?>>();
        while (r.Read())
        {
            var d = new Dictionary<string, object?>();
            for (var i = 0; i < r.FieldCount; i++) d[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            list.Add(d);
        }
        return list;
    }

    public static Dictionary<string, object?>? Row(this SqliteConnection c, string sql, params (string, object?)[] p)
        => c.Rows(sql, p).FirstOrDefault();

    public static long Exec(this SqliteConnection c, string sql, params (string, object?)[] p)
    {
        using var cmd = Cmd(c, sql, p);
        cmd.ExecuteNonQuery();
        return c.Row("SELECT last_insert_rowid() AS id")!["id"] is long id ? id : 0;
    }

    public static long Long(this Dictionary<string, object?> d, string k) => d[k] is null ? 0 : Convert.ToInt64(d[k]);
    public static string Str(this Dictionary<string, object?> d, string k) => d.TryGetValue(k, out var v) && v is not null ? v.ToString()! : "";

    public static void Init()
    {
        Directory.CreateDirectory(Dir);
        Directory.CreateDirectory(System.IO.Path.Combine(Dir, "uploads"));
        using var c = Open();
        c.Exec("""
        CREATE TABLE IF NOT EXISTS products(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          name TEXT NOT NULL, category TEXT NOT NULL, description TEXT NOT NULL DEFAULT '',
          price_cents INTEGER NOT NULL, wholesale_cents INTEGER,
          bundle_qty INTEGER NOT NULL DEFAULT 0, bundle_cents INTEGER NOT NULL DEFAULT 0,
          weight_oz INTEGER NOT NULL DEFAULT 4, image TEXT NOT NULL DEFAULT '',
          active INTEGER NOT NULL DEFAULT 1, in_stock INTEGER NOT NULL DEFAULT 1,
          featured INTEGER NOT NULL DEFAULT 0, sort INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS customers(
          id INTEGER PRIMARY KEY AUTOINCREMENT, email TEXT NOT NULL UNIQUE, password_hash TEXT NOT NULL,
          business_name TEXT NOT NULL, contact_name TEXT NOT NULL, phone TEXT NOT NULL,
          addr1 TEXT NOT NULL, addr2 TEXT NOT NULL DEFAULT '', city TEXT NOT NULL, state TEXT NOT NULL, zip TEXT NOT NULL,
          resale_cert TEXT NOT NULL DEFAULT '', about TEXT NOT NULL DEFAULT '',
          status TEXT NOT NULL DEFAULT 'pending', tax_exempt INTEGER NOT NULL DEFAULT 0, net_terms INTEGER NOT NULL DEFAULT 0,
          created_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS staff(
          id INTEGER PRIMARY KEY AUTOINCREMENT, username TEXT NOT NULL UNIQUE, password_hash TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS sessions(
          token TEXT PRIMARY KEY, kind TEXT NOT NULL, user_id INTEGER NOT NULL, expires_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS orders(
          id INTEGER PRIMARY KEY AUTOINCREMENT, token TEXT NOT NULL UNIQUE,
          created_at TEXT NOT NULL, kind TEXT NOT NULL DEFAULT 'retail', customer_id INTEGER,
          status TEXT NOT NULL, payment_status TEXT NOT NULL DEFAULT 'unpaid', payment_method TEXT NOT NULL DEFAULT '',
          paid_at TEXT, stripe_session TEXT,
          name TEXT NOT NULL, email TEXT NOT NULL, phone TEXT NOT NULL,
          ship_method TEXT NOT NULL, addr1 TEXT NOT NULL DEFAULT '', addr2 TEXT NOT NULL DEFAULT '',
          city TEXT NOT NULL DEFAULT '', state TEXT NOT NULL DEFAULT '', zip TEXT NOT NULL DEFAULT '',
          notes TEXT NOT NULL DEFAULT '', staff_notes TEXT NOT NULL DEFAULT '',
          subtotal_cents INTEGER NOT NULL, shipping_cents INTEGER NOT NULL, tax_cents INTEGER NOT NULL, total_cents INTEGER NOT NULL,
          weight_oz INTEGER NOT NULL DEFAULT 0,
          carrier TEXT NOT NULL DEFAULT 'UPS', tracking TEXT NOT NULL DEFAULT '', shipped_at TEXT,
          seen INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS order_items(
          id INTEGER PRIMARY KEY AUTOINCREMENT, order_id INTEGER NOT NULL REFERENCES orders(id),
          product_id INTEGER, name TEXT NOT NULL, qty INTEGER NOT NULL, line_cents INTEGER NOT NULL, weight_oz INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX IF NOT EXISTS ix_orders_status ON orders(status);
        CREATE TABLE IF NOT EXISTS reviews(
          id INTEGER PRIMARY KEY AUTOINCREMENT, product_id INTEGER, order_id INTEGER,
          name TEXT NOT NULL, city TEXT NOT NULL DEFAULT '', rating INTEGER NOT NULL, title TEXT NOT NULL DEFAULT '', body TEXT NOT NULL,
          status TEXT NOT NULL DEFAULT 'pending', verified INTEGER NOT NULL DEFAULT 0, source TEXT NOT NULL DEFAULT 'web',
          reply TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS messages(
          id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, email TEXT NOT NULL, phone TEXT NOT NULL DEFAULT '',
          topic TEXT NOT NULL DEFAULT '', body TEXT NOT NULL, handled INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL);
        """);

        foreach (var (k, v) in Settings.Defaults)
            c.Exec("INSERT OR IGNORE INTO settings(key,value) VALUES($k,$v)", ("$k", k), ("$v", v));

        // grp ties the sizes of one product together, opt is the size, library marks oils for the Oil Library.
        AddColumn(c, "products", "grp", "TEXT NOT NULL DEFAULT ''");
        AddColumn(c, "products", "opt", "TEXT NOT NULL DEFAULT ''");
        AddColumn(c, "products", "opt_sort", "INTEGER NOT NULL DEFAULT 0");
        AddColumn(c, "products", "library", "TEXT NOT NULL DEFAULT ''");
        AddColumn(c, "products", "note", "TEXT NOT NULL DEFAULT ''");
        // family = the product line, variant = the flavor
        AddColumn(c, "products", "family", "TEXT NOT NULL DEFAULT ''");
        AddColumn(c, "products", "variant", "TEXT NOT NULL DEFAULT ''");
        // Shopper accounts. Wholesale accounts are in customers.
        c.Exec("""
            CREATE TABLE IF NOT EXISTS members(
              id INTEGER PRIMARY KEY AUTOINCREMENT, email TEXT NOT NULL UNIQUE, password_hash TEXT NOT NULL, name TEXT NOT NULL,
              phone TEXT NOT NULL DEFAULT '', addr1 TEXT NOT NULL DEFAULT '', addr2 TEXT NOT NULL DEFAULT '', city TEXT NOT NULL DEFAULT '',
              state TEXT NOT NULL DEFAULT '', zip TEXT NOT NULL DEFAULT '', saved TEXT NOT NULL DEFAULT '[]',
              active INTEGER NOT NULL DEFAULT 1, created_at TEXT NOT NULL, last_seen TEXT NOT NULL DEFAULT '');
            """);
        AddColumn(c, "orders", "member_id", "INTEGER");
        // Buying tier_qty or more makes each one tier_cents (retail only).
        AddColumn(c, "products", "tier_qty", "INTEGER NOT NULL DEFAULT 0");
        AddColumn(c, "products", "tier_cents", "INTEGER NOT NULL DEFAULT 0");
        // Fresh items that can't be shipped
        AddColumn(c, "products", "pickup_only", "INTEGER NOT NULL DEFAULT 0");
        // Packed size in inches, 0 = estimate it
        AddColumn(c, "products", "size_l", "REAL NOT NULL DEFAULT 0");
        AddColumn(c, "products", "size_w", "REAL NOT NULL DEFAULT 0");
        AddColumn(c, "products", "size_h", "REAL NOT NULL DEFAULT 0");
        c.Exec("CREATE INDEX IF NOT EXISTS ix_products_library ON products(library, grp)");
        // Box and label cost entered by staff
        AddColumn(c, "orders", "box", "TEXT NOT NULL DEFAULT ''");
        AddColumn(c, "orders", "label_cents", "INTEGER");
        c.Exec("UPDATE settings SET value=$v WHERE key='announcement' AND value=$old",
            ("$v", Settings.Defaults["announcement"]), ("$old", "Free pickup on Crenshaw · UPS shipping nationwide · Wholesale accounts welcome"));

        if ((long)c.Row("SELECT COUNT(*) n FROM products")!["n"]! == 0) Seed(c);
        Catalog.Import(c);
        Catalog.ImportPhotoDrafts(c);
        Catalog.ImportGallery(c);
        Catalog.ImportGoogleReviews(c);

        // Hide items that have no photo.
        if (c.Row("SELECT value FROM settings WHERE key='nophoto_hidden'") is null)
        {
            c.Exec("""
                UPDATE products SET active=0 WHERE library='' AND image=''
                  AND NOT EXISTS (SELECT 1 FROM products p2 WHERE p2.library='' AND p2.grp<>'' AND p2.grp=products.grp AND p2.image<>'')
                """);
            c.Exec("INSERT INTO settings(key,value) VALUES('nophoto_hidden','1')");
        }
        Catalog.ImportShop2026(c);
        Catalog.RestoreWholesale2026(c);
        Catalog.RegroupCategories2026(c);
        Catalog.SplitSoaps2026(c);
        Catalog.AddRollOns2026(c);
        Catalog.AddSizes2026(c);
        Catalog.ImportShopDec2026(c);

        // Merge the incense and burner sections.
        if (c.Row("SELECT value FROM settings WHERE key='incense_diffusers_2026'") is null)
        {
            c.Exec("UPDATE products SET category='Incense & Diffusers' WHERE category IN ('Incense Sticks & Cones','Burners & Diffusers')");
            c.Exec("INSERT INTO settings(key,value) VALUES('incense_diffusers_2026','1')");
        }

        // Split the Satya incense scents into their own products.
        if (c.Row("SELECT value FROM settings WHERE key='split_groups_2026'") is null)
        {
            c.Exec("UPDATE products SET name = 'Satya ' || opt || ' Incense (15 g)', grp='', opt='' WHERE grp='Satya Incense (15 g)'");
            c.Exec("INSERT INTO settings(key,value) VALUES('split_groups_2026','1')");
        }

        // Split the aroma diffusers into their own products.
        if (c.Row("SELECT value FROM settings WHERE key='split_diffusers_2026'") is null)
        {
            c.Exec("UPDATE products SET name = 'Aroma Diffuser (' || opt || ')', grp='', opt='' WHERE grp='Aroma Diffuser' AND library=''");
            c.Exec("UPDATE products SET image='/img/shop/satya-lavender-upright.jpg' WHERE image='/img/shop/satya-lavender.jpg'");
            c.Exec("UPDATE products SET image='/img/shop/satya-dragons-blood-upright.jpg' WHERE image='/img/shop/satya-dragons-blood.jpg'");
            c.Exec("INSERT INTO settings(key,value) VALUES('split_diffusers_2026','1')");
        }

        // New banner slides
        if (c.Row("SELECT value FROM settings WHERE key='slides_2026'") is null)
        {
            c.Exec("UPDATE settings SET value=$v WHERE key='home_slides'", ("$v", Settings.Defaults["home_slides"]));
            c.Exec("INSERT INTO settings(key,value) VALUES('slides_2026','1')");
        }

        // Put the oils slide first.
        if (c.Row("SELECT value FROM settings WHERE key='oil_slide_2026b'") is null)
        {
            if (c.Row("SELECT value FROM settings WHERE key='home_slides'")?["value"] is string cur)
            {
                var oils = JsonSerializer.Deserialize<List<JsonElement>>(Settings.Defaults["home_slides"])!
                    .First(x => x.GetProperty("image").GetString() == "/img/banners/oils-studio.jpg");
                var slides = JsonSerializer.Deserialize<List<JsonElement>>(cur)!;
                slides.RemoveAll(x => x.GetProperty("image").GetString() == "/img/banners/oils-studio.jpg");
                slides.Insert(0, oils);
                c.Exec("UPDATE settings SET value=$v WHERE key='home_slides'", ("$v", JsonSerializer.Serialize(slides.Take(6))));
            }
            c.Exec("INSERT INTO settings(key,value) VALUES('oil_slide_2026b','1')");
        }

        // Put the shea butter slide first.
        if (c.Row("SELECT value FROM settings WHERE key='shea_first_2026'") is null)
        {
            if (c.Row("SELECT value FROM settings WHERE key='home_slides'")?["value"] is string cur)
            {
                var slides = JsonSerializer.Deserialize<List<JsonElement>>(cur.Replace("/img/banners/shea-closeup.webp", "/img/banners/shea-tubs.webp"))!;
                var at = slides.FindIndex(x => x.GetProperty("image").GetString() == "/img/banners/shea-tubs.webp");
                if (at >= 0)
                {
                    var shea = slides[at];
                    slides.RemoveAt(at);
                    slides.Insert(0, shea);
                    c.Exec("UPDATE settings SET value=$v WHERE key='home_slides'", ("$v", JsonSerializer.Serialize(slides)));
                }
            }
            c.Exec("INSERT INTO settings(key,value) VALUES('shea_first_2026','1')");
        }

        // Load the shipping boxes.
        if (c.Row("SELECT value FROM settings WHERE key='ship_boxes_2026b'") is null)
        {
            c.Exec("UPDATE settings SET value=$v WHERE key='ship_boxes'", ("$v", Shipping.DefaultBoxes));
            c.Exec("INSERT INTO settings(key,value) VALUES('ship_boxes_2026b','1')");
        }

        // Hide Shilajit Living Bitters.
        if (c.Row("SELECT value FROM settings WHERE key='hide_shilajit_2026'") is null)
        {
            c.Exec("UPDATE products SET active=0 WHERE name='Shilajit Living Bitters' AND library=''");
            c.Exec("INSERT INTO settings(key,value) VALUES('hide_shilajit_2026','1')");
        }

        // Make Black Seed the main sea moss gummy.
        if (c.Row("SELECT value FROM settings WHERE key='gummies_black_seed_2026'") is null)
        {
            const string g = "name='Herboganic Sea Moss Gummies (60 ct)' AND library=''";
            c.Exec($"UPDATE products SET image='/img/shop/gummies-black-seed-2.jpg' WHERE {g} AND opt='Black Seed'");
            c.Exec($"UPDATE products SET opt_sort = CASE opt WHEN 'Black Seed' THEN 0 WHEN 'Ginger' THEN 1 ELSE opt_sort END WHERE {g}");
            c.Exec($"UPDATE products SET sort = (SELECT MIN(sort) FROM products WHERE {g}) WHERE {g} AND opt='Black Seed'");
            c.Exec("INSERT INTO settings(key,value) VALUES('gummies_black_seed_2026','1')");
        }
        // Split flavors into their own products.
        Catalog.SplitFamilies2026(c);

        // Add the tasbih beads and mini Quran.
        if (c.Row("SELECT value FROM settings WHERE key='tasbih_quran_2026'") is null)
        {
            c.Exec("BEGIN");
            var sort = c.Row("SELECT COALESCE((SELECT MIN(sort) FROM products WHERE library='' AND name='Zamzam Water'), (SELECT MAX(sort)+1 FROM products), 0) s")!.Long("s");
            void Add(string name, string desc, int cents, int oz, string img, string family, string variant, int order) => c.Exec("""
                INSERT INTO products(name,category,description,price_cents,weight_oz,image,active,in_stock,featured,sort,grp,opt,opt_sort,library,note,family,variant)
                VALUES($n,'Books & Prayer Items',$d,$p,$w,$i,1,1,0,$s,'','',$os,'','',$f,$v)
                """, ("$n", name), ("$d", desc), ("$p", cents), ("$w", oz), ("$i", $"/img/shop/{img}.jpg"), ("$s", sort), ("$os", order), ("$f", family), ("$v", variant));
            const string beads = "Tasbih Prayer Beads";
            Add($"{beads} (Honey)", "Tasbih prayer beads in a clear honey color.", 1000, 2, "tasbih-honey", beads, "Honey", 1);
            Add($"{beads} (Yellow)", "Tasbih prayer beads in solid yellow.", 1000, 2, "tasbih-yellow", beads, "Yellow", 2);
            Add($"{beads} (Brown & Gold)", "Tasbih prayer beads in swirled brown and gold.", 1000, 2, "tasbih-brown-gold", beads, "Brown & Gold", 3);
            Add($"{beads} (Light Green)", "Tasbih prayer beads in light green with a silver-gray tassel.", 1000, 2, "tasbih-light-green", beads, "Light Green", 4);
            Add("Mini Quran with Carry Pouch", "Mini Quran with a black carry pouch on a gold-colored cord.", 2000, 6, "mini-quran-pouch", "", "", 5);
            c.Exec("INSERT INTO settings(key,value) VALUES('tasbih_quran_2026','1')");
            c.Exec("COMMIT");
        }
        // Sort the shop and update the descriptions.
        Catalog.ShopOrder2026(c);
        Catalog.BetterDescriptions2026(c);
        // Swap one of the home page videos.
        if (c.Row("SELECT value FROM settings WHERE key='home_videos_2026'") is null)
        {
            c.Exec("UPDATE settings SET value=value || char(10) || 'https://www.instagram.com/p/DcmCWzSDwjn/' WHERE key='instagram_posts' AND value NOT LIKE '%DcmCWzSDwjn%'");
            c.Exec("UPDATE settings SET value='' WHERE key='tiktok_videos' AND value='https://www.tiktok.com/@naturallymellemarie/video/7528876192854822157'");
            c.Exec("INSERT INTO settings(key,value) VALUES('home_videos_2026','1')");
        }
    }

    static void AddColumn(SqliteConnection c, string table, string col, string def)
    {
        if (!c.Rows($"PRAGMA table_info({table})").Any(r => r.Str("name") == col))
            c.Exec($"ALTER TABLE {table} ADD COLUMN {col} {def}");
    }

    // Products from the old site. Weights are in ounces.
    static void Seed(SqliteConnection c)
    {
        (string name, string cat, int cents, int oz, string img, string desc, int bundleQty, int bundleCents, bool feat)[] items =
        {
            ("Sage Variety", "Sage & Smudging", 0, 1, "sage-variety", "Assorted sage bundles. Ask in store for what is currently available.", 0, 0, false),
            ("Small Sage", "Sage & Smudging", 300, 1, "small-sage", "Small sage bundle for cleansing your home and space. 2 for $5.", 2, 500, true),
            ("Large Sage", "Sage & Smudging", 400, 2, "large-sage", "Large sage bundle. 2 for $7.", 2, 700, true),
            ("Palo Santo", "Sage & Smudging", 500, 1, "palo-santo", "Palo santo wood sticks with a warm, sweet aroma.", 0, 0, false),
            ("Sweet Grass", "Sage & Smudging", 500, 1, "sweet-grass", "Sweet grass braid, traditionally burned for a mellow, vanilla-like scent.", 0, 0, false),
            ("Smudge Kit 1", "Sage & Smudging", 800, 6, "smudge-kit-1", "Ready-to-use smudge kit.", 0, 0, false),
            ("Smudge Kit 2", "Sage & Smudging", 800, 6, "smudge-kit-2", "Ready-to-use smudge kit.", 0, 0, false),
            ("Smudge Kit 3", "Sage & Smudging", 800, 6, "smudge-kit-3", "Ready-to-use smudge kit.", 0, 0, false),
            ("Smudge Kit 4", "Sage & Smudging", 800, 6, "smudge-kit-4", "Ready-to-use smudge kit.", 0, 0, false),
            ("Smudge Spray", "Sage & Smudging", 800, 4, "smudge-spray", "Smudge spray for a quick, smoke-free refresh.", 0, 0, false),

            ("Shea Butter Variety", "Shea Butter", 1200, 8, "shea-variety", "Choose from our variety of scented and unscented shea butters.", 0, 0, false),
            ("Yellow Shea Butter", "Shea Butter", 800, 8, "yellow-shea", "Raw yellow shea butter for skin and hair.", 0, 0, true),
            ("White Shea Butter", "Shea Butter", 800, 8, "white-shea", "Refined white shea butter, smooth and neutral.", 0, 0, false),
            ("Lavender Shea Butter", "Shea Butter", 800, 8, "lavender-shea", "Shea butter blended with lavender.", 0, 0, false),
            ("Mango Shea Butter", "Shea Butter", 800, 8, "mango-shea", "Shea butter blended with mango.", 0, 0, false),
            ("Shea Cocoa Butter & Shea Butter", "Shea Butter", 800, 8, "cocoa-shea", "A rich blend of cocoa butter and shea butter.", 0, 0, false),
            ("Black Seed Shea Butter", "Shea Butter", 800, 8, "black-seed-shea", "Shea butter infused with black seed.", 0, 0, false),
            ("Tea Tree Shea Butter", "Shea Butter", 800, 8, "tea-tree-shea", "Shea butter with tea tree.", 0, 0, false),
            ("Mango Butter", "Shea Butter", 1200, 8, "mango-butter", "Pure mango butter, a lighter alternative to shea.", 0, 0, false),
            ("Shea Coco Butter", "Shea Butter", 1200, 8, "shea-coco-butter", "Shea butter blended with coconut.", 0, 0, false),

            ("Dead Sea Salt", "Salt", 500, 16, "dead-sea-salt", "Mineral-rich Dead Sea salt for baths and soaks.", 0, 0, false),
            ("Himalayan Salt (Fine)", "Salt", 500, 16, "himalayan-fine", "Fine-grain Himalayan pink salt.", 0, 0, false),
            ("Himalayan Salt (Rock)", "Salt", 500, 16, "himalayan-rock", "Coarse Himalayan pink salt rock.", 0, 0, false),

            ("All Natural Bee's Wax", "Wax", 1000, 4, "beeswax", "All natural beeswax.", 0, 0, false),

            ("Sea Moss Bitters", "Bitters", 3500, 16, "bitters", "Sea moss bitters. Not intended to diagnose, treat, or cure any condition.", 0, 0, true),
            ("Soursop Bitters", "Bitters", 3000, 16, "bitters", "Soursop bitters. Not intended to diagnose, treat, or cure any condition.", 0, 0, false),
        };
        var sort = 0;
        foreach (var i in items)
            c.Exec("""
            INSERT INTO products(name,category,description,price_cents,weight_oz,image,bundle_qty,bundle_cents,featured,sort,in_stock)
            VALUES($n,$c,$d,$p,$w,$i,$bq,$bc,$f,$s,$st)
            """,
                ("$n", i.name), ("$c", i.cat), ("$d", i.desc), ("$p", i.cents), ("$w", i.oz),
                ("$i", $"/img/products/{i.img}.jpg"), ("$bq", i.bundleQty), ("$bc", i.bundleCents),
                ("$f", i.feat ? 1 : 0), ("$s", sort++),
                // No price yet, so it stays hidden.
                ("$st", i.cents > 0 ? 1 : 0));
        c.Exec("UPDATE products SET active=0 WHERE price_cents=0");
    }
}

public static class Settings
{
    public static readonly Dictionary<string, string> Defaults = new()
    {
        ["shop_name"] = "Dawah Bookshop",
        ["shop_phone"] = "(323) 299-0335",
        ["shop_email"] = "dawahbooks@sbcglobal.net",
        ["shop_address"] = "4801 Crenshaw Blvd, Los Angeles, CA 90043",
        ["notify_email"] = "dawahbooks@sbcglobal.net",
        ["tax_rate_pct"] = "9.5",
        ["pickup_enabled"] = "1",
        ["wholesale_default_discount_pct"] = "40",
        ["wholesale_min_cents"] = "15000",
        ["free_ship_over_cents"] = "0",
        ["ship_extra_per_lb_cents"] = "150",
        // Carriers, and what customers pay by weight
        ["ship_carriers"] = "usps,ups",
        ["ship_tiers"] = "[{\"max_oz\":16,\"cents\":800},{\"max_oz\":48,\"cents\":1100},{\"max_oz\":80,\"cents\":1500},{\"max_oz\":160,\"cents\":2200}]",
        ["usps_tiers"] = "[{\"max_oz\":16,\"cents\":700},{\"max_oz\":48,\"cents\":1050},{\"max_oz\":80,\"cents\":1450},{\"max_oz\":160,\"cents\":2300}]",
        ["usps_extra_per_lb_cents"] = "200",
        // Used when it's cheaper than a flat rate box.
        ["usps_ground"] = "1",
        ["usps_ground_markup_cents"] = "100",
        // Boxes: size in inches, weight limit, price at checkout and label cost
        ["ship_boxes"] = Shipping.DefaultBoxes,
        ["announcement"] = "Free pickup on Crenshaw · USPS & UPS shipping nationwide · Wholesale accounts welcome",
        ["yelp_url"] = "https://www.yelp.com/biz/dawah-bookshop-los-angeles",
        ["yelp_rating"] = "", // blank hides it
        ["yelp_count"] = "81",
        ["google_reviews_url"] = "https://www.google.com/maps?cid=16188118729822345106",
        ["google_rating"] = "4.6",
        ["google_count"] = "452",
        ["google_place_id"] = "",
        // Banner slides: image, tag, title, text, button, link
        ["home_slides"] = JsonSerializer.Serialize(new[]
        {
            new { image = "/img/banners/shea-tubs.webp", tag = "1 lb tubs", title = "Shea Butter", text = "Black seed, lavender, lemongrass, African yellow and more. $12 a pound.", button = "Shop shea butter", link = "/shop.html?cat=Shea%20%26%20Butters" },
            new { image = "/img/banners/oils-studio.jpg", tag = "1,500+ to choose from", title = "Oils & Scents", text = "Alcohol-free body oils, incense oils, amla, myrrh and more. From $3.", button = "Shop oils", link = "/oils.html" },
            new { image = "/img/banners/soaps-closeup.webp", tag = "Customer favorite", title = "Herbal Soaps", text = "Camel milk, oatmeal & honey, turmeric and more. $3.50 a bar, or 2 for $6.", button = "Shop soaps", link = "/shop.html?cat=Soap" },
            new { image = "/img/banners/bitters-closeup.webp", tag = "Straight from Crenshaw", title = "Herbal Bitters", text = "Soursop+, Attote+, ginger, sea moss and 18 more. $35 a bottle.", button = "Shop bitters", link = "/shop.html?cat=Bitters%20%26%20Herbal%20Remedies" },
        }),
        ["instagram_url"] = "https://www.instagram.com/dawahbookshop/",
        // Instagram posts, one link per line
        ["instagram_posts"] = string.Join("\n",
            "https://www.instagram.com/p/DZGV9CwSYxG/", "https://www.instagram.com/p/DNJQFIVS3qe/", "https://www.instagram.com/reel/DZVtZtTSZx4/", "https://www.instagram.com/p/DcmCWzSDwjn/"),
        // TikTok videos, one link per line
        ["tiktok_videos"] = "",
        // Yelp reviews, one "reviewId|userId|Name" per line
        ["yelp_embeds"] = string.Join("\n",
            "K1xQXmP-NLjsdV1BgHpkIA|7RKX75h8jUm1jAn2Z3B-8g|Isiah G.", "ZeqeTZTrsAMPuNTn9odvZg|8Jhmo1BJAK4A6Ww0R3KxbA|Terrell L.",
            "IKEs0wXtS-cw34pL2_Iy9A|lWl9BUmEjEYeMyleRPGplQ|Nelda H.", "2gVjdHVyFmEdE2ywpD_cEA|0y3pwjNyemqvLKNh_ho_ZA|LeBrese B.",
            "SDbimFFdG-cW-Ck7KoPAZg|kOpt0-Af5GB2HUA8VXNT1w|Samantha V.", "3Y3ISZFK2W43Zfh20Y5_zA|gQAP0qXxOZEO5mvmzcKQEQ|Latecia T.",
            "tQbxkrUUK_o3qat5HsS-7w|hMrJbbAyTAje_ZLlsrGSpQ|Cuzimzay T.", "waz2ESpFg_FdJJdBLEt-lg|bbnLNpwGK4CiBNLuTjzqLg|Shauna D.",
            "xM3xfbmZh7yTOXgjcO-CyQ|3HqOD6RpClRoPg7d8nrlGg|Bridgette R.", "mqWAxHBMjj7FJx7NS0t2gw|DPmLB_7iDYyVQw6GBvRACA|Qwanea C."),
    };

    public static Dictionary<string, string> All(SqliteConnection c)
        => c.Rows("SELECT key,value FROM settings").ToDictionary(r => r.Str("key"), r => r.Str("value"));
}
