using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace DawahBookshop;

// Imports the shop's price list (Seed/oils.tsv and Seed/supplies.tsv) the first time the site runs.
public static class Catalog
{
    public record Section(string Key, string Code, string Label, string Category, string Suffix, string[] Sizes, int[] Oz, string Description);

    // Oil Library sections. Designer oils show with the body oils, sale oils with the incense oils.
    public record Shelf(string Key, string Label, string[] Parts, string Description);
    public static readonly Shelf[] Shelves =
    {
        new("incense", "Incense & Burning Oils", new[] { "incense", "sale" },
            "Alcohol-free incense and burning oils for oil burners, diffusers, and dipping sticks and cones."),
        new("body", "Body Oils", new[] { "body", "designer" },
            "Alcohol-free body oils, including our own impressions of popular fragrances."),
        new("essential", "Essential & Carrier Oils", new[] { "essential" },
            "Essential and carrier oil. Not sold to diagnose, prescribe, or treat any disease or condition."),
        // Arabian oils are in the database but not listed.
    };
    /// <summary>Sections that are listed. Anything else is left out of the library and search.</summary>
    public static readonly HashSet<string> ShownSections = Shelves.SelectMany(s => s.Parts).ToHashSet();
    // Essential oils only show once they have a photo.
    public const string OilShown = "(library!='essential' OR grp IN (SELECT grp FROM products WHERE library='essential' AND image!=''))";
    /// <summary>Which shelf a section key belongs to.</summary>
    public static Shelf? ShelfOf(string? key) => Shelves.FirstOrDefault(s => s.Key == key || s.Parts.Contains(key));

    // ----- "You may also like" for oils -----
    static readonly HashSet<string> PlainWords = new("type men mens women womens oil oils the and for with blend special new original pure natural sweet".Split(' '));
    // Scents that go together
    static readonly Regex[] ScentKinds = new[]
    {
        @"musk", @"vanil|candy|sugar|cake|chocolate|caramel|honey|cookie|cream|praline", @"amber|\boudh?\b|agar|frankincense|myrrh|olibanum|champa\b|incense",
        @"\broses?\b|jasmin|\blil(y|ies|ac)|gardenia|lotus|orchid|violet|magnolia|honeysuckle|ylang|lavender|freesia|plumeria|neroli|geranium|chamomile|flower|floral|blossom",
        @"apple|cherry|peach|strawberr|mango|melon|banana|berr(y|ies)|\bpear\b|\bplum\b|papaya|kiwi|fruit|guava|passion", @"lemon|\blime\b|orange|citrus|citronella|bergamot|grapefruit|tangerine|mandarin",
        @"sandal|cedar|wood|vetiver|patchouli|\bpine\b|cypress|juniper", @"mint|eucalyptus|tea tree|rosemary|sage|thyme|oregano|basil|camphor", @"cinnamon|clove|spice|ginger|nutmeg|cardamom",
        @"ocean|\bsea\b|\brain\b|breeze|fresh|aqua|\bcool\b",
    }.Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.Compiled)).ToArray();
    static readonly Regex Carrier = new(@"castor|\bcbd\b|jojoba|almond|olive|coconut|grape ?seed|avocado|argan|sesame|black ?seed|neem|amla|vitamin e|rosehip|aloe|abyssin|hemp|apricot|sunflower|flax|pumpkin|carrot|emu|arnica|borage|primrose|pomegranate|calendula|safflower|camellia|cranberry|raspberry", RegexOptions.IgnoreCase);
    static HashSet<string> ScentWords(string name) => Regex.Split(name.ToLowerInvariant().Replace("'", ""), @"[^\p{L}\p{N}]+").Where(w => w.Length > 2 && !PlainWords.Contains(w)).ToHashSet();
    static char For(string name) => Regex.IsMatch(name, @"\((women's|w)\)", RegexOptions.IgnoreCase) ? 'w' : Regex.IsMatch(name, @"\((men's|m)\)", RegexOptions.IgnoreCase) ? 'm' : 'u';

    /// <summary>Related oils for this oil, as "section:name" keys.</summary>
    public static List<string> Like(SqliteConnection c, long id, int count = 5)
    {
        var picks = new List<string>();
        if (c.Row("SELECT library, grp, note FROM products WHERE id=$i", ("$i", id)) is not { } me || ShelfOf(me.Str("library")) is not { } shelf) return picks;
        string mine = me.Str("grp"), note = me.Str("note");
        var words = ScentWords(mine);
        var kinds = ScentKinds.Where(k => k.IsMatch(mine)).ToList();
        var others = shelf.Parts.SelectMany(part => c.Rows($"SELECT library, grp, MAX(note) note, MAX(image) image, MIN(id) id FROM products WHERE active=1 AND in_stock=1 AND price_cents>0 AND library=$l AND grp!=$g AND {OilShown} GROUP BY grp", ("$l", part), ("$g", mine)))
            .GroupBy(r => r.Str("grp").ToLowerInvariant()).Select(g => g.First())
            .Select(r =>
            {
                var name = r.Str("grp");
                double score = 10 * ScentWords(name).Count(words.Contains) + 4 * kinds.Count(k => k.IsMatch(name));
                if (note.StartsWith("Inspired by ") && r.Str("note") == note) score += 6; // same brand
                if (r.Str("library") == me.Str("library")) score += 1;
                if (For(name) == For(mine)) score += 1;
                if (shelf.Key == "essential" && Carrier.IsMatch(name) == Carrier.IsMatch(mine)) score += 3; // carrier oils with carrier oils
                // Ties are mixed up, but stay the same for each oil.
                return (Key: r.Str("library") + ":" + name, Pic: r.Str("image") != "" ? r.Str("image") : OilColorImage(r.Str("library"), name), Score: score + (r.Long("id") * 7919 + id * 104729) % 1000 / 1000.0);
            }).ToList();
        var shown = new HashSet<string>();
        while (picks.Count < count && others.Count > 0)
        {
            var best = others.MaxBy(o => o.Score - (shown.Contains(o.Pic) ? 2 : 0)); // mix the bottle colors when it's close
            others.Remove(best); shown.Add(best.Pic); picks.Add(best.Key);
        }
        return picks;
    }

    public static readonly Section[] Sections =
    {
        new("incense", "INC", "Incense & Burning Oils", "Incense & Burning Oils", "Incense Oil", new[] { "½ lb", "1 lb", "5 lb" }, new[] { 10, 18, 88 },
            "Alcohol-free incense and burning oil for dipping sticks and cones, oil burners and diffusers. To make incense, mix equal parts oil and cutting solvent."),
        new("sale", "SALE", "Burning Oils on Sale", "Incense & Burning Oils", "Incense Oil", new[] { "½ lb", "1 lb", "5 lb" }, new[] { 10, 18, 88 },
            "Alcohol-free incense and burning oil, on sale. To make incense, mix equal parts oil and cutting solvent."),
        new("body", "BODY", "Body Oils", "Body Oils", "Body Oil", new[] { "1 oz", "4 oz", "8 oz", "16 oz" }, new[] { 3, 6, 11, 20 },
            "Alcohol-free body oil from our Flatbush Ave. collection."),
        new("designer", "DES", "Designer-Inspired Body Oils", "Body Oils", "Body Oil", new[] { "1 oz", "4 oz", "8 oz", "16 oz" }, new[] { 3, 6, 11, 20 },
            "Alcohol-free body oil: our own impression of a popular fragrance. Not an original brand-name fragrance, and not affiliated with or endorsed by the brand owner."),
        new("essential", "ESS", "Essential & Carrier Oils", "Essential Oils", "Oil", new[] { "4 oz", "16 oz", "1 gallon" }, new[] { 6, 20, 140 },
            "Essential and carrier oil. Not sold to diagnose, prescribe, or treat any disease or condition."),
        new("arabian", "ARAB", "Imported Arabian Oils", "Arabian Oils", "Arabian Oil", new[] { "1 oz", "4 oz", "8 oz", "16 oz" }, new[] { 3, 6, 11, 20 },
            "Imported Arabian and Indian perfume oil."),
    };

    // Scents named after a brand, shown as "<name> Type".
    static readonly HashSet<string> BrandNamed = new(StringComparer.OrdinalIgnoreCase)
    {
        "Aqua Gio", "Bijan", "Bubblicious", "Burberry", "Candies", "CKBE", "CK-1", "Cool Water", "Dolce & Gabbana", "Dove", "Downy",
        "Drakkar", "Escape", "Eternity", "Fabuloso", "FUBU", "50 Cent", "Gain", "Giorgio", "Gucci Guilty", "Hawaiian Punch",
        "Issey Miyake", "Ivory Soap", "J'Lo", "Jamba Juice", "Jay Z", "Jean Paul Gaultier", "Joop", "Joy", "Lagerfeld",
        "Michael Jordan", "Nautica", "Obsession", "Opium", "Poison", "Polo", "Red Door", "Shalimar", "Starbucks", "Tide",
        "Tommy Hilfiger", "White Diamond", "White Linen", "007",
        // on-sale list
        "Beyoncé", "Chanel Blue", "Creed", "Flower Bomb", "Jimmy Choo", "Jolly Rancher", "Juicy Couture", "Juicy Fruit", "Kool Aid",
        "Marc Jacobs", "Michael Kors", "Nikki Minaj", "One Million", "Paris Hilton", "Peach Cîroc", "Perry Ellis", "Phat Farm",
        "Pink Sugar", "Playboy", "Rihanna", "Sean John", "Skittles", "Starburst", "Tom Ford", "True Religion", "Usher",
    };

    static readonly (string abbr, string full)[] Brands =
    {
        ("C.Herrera", "Carolina Herrera"), ("C. Herrera", "Carolina Herrera"), ("TF.", "Tom Ford"), ("T.F", "Tom Ford"), ("T.Ford", "Tom Ford"),
        ("Bond #9", "Bond No. 9"), ("B #9", "Bond No. 9"), ("B#9", "Bond No. 9"), ("V.S.", "Victoria's Secret"), ("V.S", "Victoria's Secret"),
        ("E.L.", "Estée Lauder"), ("E.L", "Estée Lauder"), ("Estee Lauder", "Estée Lauder"), ("Calvin Klein", "Calvin Klein"), ("CK", "Calvin Klein"),
        ("K Cole", "Kenneth Cole"), ("KCole", "Kenneth Cole"), ("Issey M.", "Issey Miyake"), ("Issey", "Issey Miyake"), ("M Kors", "Michael Kors"),
        ("Marc J.", "Marc Jacobs"), ("Marc J", "Marc Jacobs"), ("M. Jacobs", "Marc Jacobs"), ("Marc Jacobs", "Marc Jacobs"), ("J-Lo", "Jennifer Lopez"),
        ("Paris H.", "Paris Hilton"), ("Paris H", "Paris Hilton"), ("H. Berry", "Halle Berry"), ("H Berry", "Halle Berry"), ("Halle Berry", "Halle Berry"),
        ("J Bieber", "Justin Bieber"), ("J. Bieber", "Justin Bieber"), ("Kim K", "Kim Kardashian"), ("C.D.", "Christian Dior"), ("Dior", "Dior"),
        ("YSL", "Yves Saint Laurent"), ("H. Klum", "Heidi Klum"), ("BBW", "Bath & Body Works"), ("Bvl", "Bvlgari"), ("R.L", "Ralph Lauren"), ("RL", "Ralph Lauren"),
        ("D & G", "Dolce & Gabbana"), ("D&G", "Dolce & Gabbana"), ("Mariah C.", "Mariah Carey"), ("S.J.P.", "Sarah Jessica Parker"), ("N.R.", "Narciso Rodriguez"),
        ("J. Simp.", "Jessica Simpson"), ("J Choo", "Jimmy Choo"), ("T. H.", "Tommy Hilfiger"), ("Gwen S", "Gwen Stefani"), ("Katy P", "Katy Perry"),
        ("Mad.", "Madonna"), ("V&R", "Viktor & Rolf"), ("K.V.D", "Kat Von D"), ("M.J.B", "Mary J. Blige"), ("Phil", "Philosophy"), ("C. D.G.", "Comme des Garçons"),
        ("J.Varatos", "John Varvatos"), ("V.W.", "Vera Wang"), ("Vera Wang", "Vera Wang"), ("Adolfo D", "Adolfo Dominguez"), ("Max Azria", "BCBG Max Azria"),
        ("T.Mugler", "Thierry Mugler"), ("Jo Malone", "Jo Malone"), ("Chanel", "Chanel"), ("Givenchy", "Givenchy"), ("Creed", "Creed"), ("Fendi", "Fendi"),
        ("Gucci", "Gucci"), ("Burberry", "Burberry"), ("Prada", "Prada"), ("Hugo", "Hugo Boss"), ("Diesel", "Diesel"), ("Versace", "Versace"), ("Cartier", "Cartier"),
        ("Kilian", "Kilian"), ("Nina Ricci", "Nina Ricci"), ("Coach", "Coach"), ("Nautica", "Nautica"), ("DKNY", "DKNY"), ("Perry Ellis", "Perry Ellis"),
        ("Hollister", "Hollister"), ("Guess", "Guess"), ("Rihanna", "Rihanna"), ("Beyonce", "Beyoncé"), ("50 Cent", "50 Cent"), ("Lady GaGa", "Lady Gaga"),
        ("Jay-Z", "Jay-Z"), ("Baby Phat", "Baby Phat"), ("L.Vuitton", "Louis Vuitton"), ("Maison M", "Maison Margiela"), ("Maison F", "Maison Francis Kurkdjian"),
        ("Maison Francis", "Maison Francis Kurkdjian"), ("Byredo", "Byredo"), ("Le Labo", "Le Labo"), ("Parfums de Marly", "Parfums de Marly"),
        ("Frederic M", "Frederic Malle"), ("T.Daxon", "Tiziana Terenzi"), ("J.Paul", "Jean Paul Gaultier"), ("Juicy", "Juicy Couture"),
        ("Nicki Minaj", "Nicki Minaj"), ("Armani", "Armani"), ("Eternity", "Calvin Klein"), ("Cartier", "Cartier"), ("Adolfo D", "Adolfo Dominguez"),
    };

    static readonly Regex Gender = new(@"\s*(?:\((M|W|U)\)|\b(M|W)\b)\s*$", RegexOptions.Compiled);

    static (string label, string note) Designer(string raw)
    {
        string scent = raw, brand = "";
        var star = raw.IndexOf('*');
        if (star >= 0) { scent = raw[..star].Trim(); brand = raw[(star + 1)..].Trim(); }
        string g = "";
        foreach (var part in new[] { brand, scent })
        {
            var m = Gender.Match(part);
            if (m.Success && g == "") g = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        }
        scent = Gender.Replace(scent, "").Trim();
        brand = Gender.Replace(brand, "").Trim().TrimEnd('(', ' ');
        string? Lookup(string b) => Brands.FirstOrDefault(x => x.abbr.Equals(b, StringComparison.OrdinalIgnoreCase)).full;
        var full = brand == "" ? "" : Lookup(brand) ?? Lookup(brand.TrimEnd('.', ' ')) ?? brand.TrimEnd('.', ' ');
        var gl = g switch { "M" => " (Men's)", "W" => " (Women's)", "U" => " (Unisex)", _ => "" };
        return ($"{scent} Type{gl}", full == "" ? "Designer-inspired" : $"Inspired by {full}");
    }

    static string SeedPath(string file)
    {
        var p = Path.Combine(AppContext.BaseDirectory, "Seed", file);
        return File.Exists(p) ? p : Path.Combine("Seed", file);
    }

    // Bottle photo for each oil, by color (Seed/burning_oil_colors.txt and Seed/body_oil_colors.txt).
    static readonly Lazy<Dictionary<string, string>> OilColorMap = new(() => ReadColors("burning_oil_colors.txt"));
    static readonly Lazy<Dictionary<string, string>> BodyColorMap = new(() => ReadColors("body_oil_colors.txt"));
    static Dictionary<string, string> ReadColors(string name)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var file = SeedPath(name);
        if (!File.Exists(file)) return map;
        foreach (var line in File.ReadLines(file))
        {
            if (line.Length == 0 || line[0] == '=' || line.StartsWith("# ")) continue;
            var bar = line.LastIndexOf('|');
            var color = bar > 0 ? line[(bar + 1)..].Trim().TrimEnd('?') : "";
            if (Regex.IsMatch(color, "^[a-z-]+$")) map[line[..bar].Trim()] = color;
        }
        return map;
    }
    /// <summary>Bottle photo for an oil, or "" when it has none.</summary>
    public static string OilColorImage(string section, string name) => section switch
    {
        "incense" or "sale" => OilColorMap.Value.TryGetValue(name, out var color) ? $"/img/burning-oils/{color}.jpg" : "",
        "body" or "designer" => BodyColorMap.Value.TryGetValue(name, out var color) ? $"/img/body-oils/{color}.jpg" : "",
        _ => "",
    };

    public static void Import(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='catalog_2020_imported'") is not null) return;
        var oils = SeedPath("oils.tsv"); var supplies = SeedPath("supplies.tsv");
        if (!File.Exists(oils) || !File.Exists(supplies)) { Console.WriteLine("[catalog] Seed files not found; skipping price list import."); return; }

        c.Exec("BEGIN");
        var sort = (long)c.Row("SELECT COALESCE(MAX(sort),0) m FROM products")!["m"]! + 1;
        var n = 0;
        var seen = new HashSet<string>();
        foreach (var line in File.ReadLines(oils).Skip(1))
        {
            var f = line.Split('\t');
            if (f.Length < 5) continue;
            var sec = Sections.FirstOrDefault(s => s.Code == f[0]);
            if (sec is null) continue;
            var raw = f[1].Trim();
            var (label, note) = sec.Key == "designer" ? Designer(raw)
                : BrandNamed.Contains(raw) ? ($"{raw} Type", "Designer-inspired") : (raw, "");
            var key = sec.Key + "|" + label;
            for (var i = 2; !seen.Add(key); i++) key = $"{sec.Key}|{label} #{i}";
            label = key[(sec.Key.Length + 1)..];
            for (var i = 0; i < sec.Sizes.Length && i + 2 < f.Length; i++)
            {
                if (!decimal.TryParse(f[i + 2], System.Globalization.CultureInfo.InvariantCulture, out var dollars)) continue;
                var cents = (long)(dollars * 100);
                c.Exec("""
                    INSERT INTO products(name,category,description,price_cents,wholesale_cents,weight_oz,image,active,in_stock,featured,sort,grp,opt,opt_sort,library,note)
                    VALUES($n,$c,$d,$p,$p,$w,'',1,1,0,$s,$g,$o,$os,$l,$note)
                    """,
                    ("$n", $"{label} {sec.Suffix}"), ("$c", sec.Category), ("$d", sec.Description), ("$p", cents), ("$w", sec.Oz[i]),
                    ("$s", sort), ("$g", label), ("$o", sec.Sizes[i]), ("$os", i), ("$l", sec.Key), ("$note", note));
                n++;
            }
            sort++;
        }

        var opt = 0; string prevGroup = "";
        foreach (var line in File.ReadLines(supplies).Skip(1))
        {
            var f = line.Split('\t');
            if (f.Length < 6) continue;
            var (cat, group, option, desc) = (f[0], f[1], f[2], f[5]);
            var cents = (long)(decimal.Parse(f[3], System.Globalization.CultureInfo.InvariantCulture) * 100);
            opt = group == prevGroup ? opt + 1 : 0;
            if (group != prevGroup) sort++;
            prevGroup = group;
            c.Exec("""
                INSERT INTO products(name,category,description,price_cents,wholesale_cents,weight_oz,image,active,in_stock,featured,sort,grp,opt,opt_sort,library,note)
                VALUES($n,$c,$d,$p,$p,$w,'',1,1,0,$s,$g,$o,$os,'','')
                """,
                ("$n", group), ("$c", cat), ("$d", desc), ("$p", cents), ("$w", int.Parse(f[4])), ("$s", sort),
                ("$g", option == "" ? "" : group), ("$o", option), ("$os", opt));
            n++;
        }
        c.Exec("INSERT INTO settings(key,value) VALUES('catalog_2020_imported','1')");
        c.Exec("COMMIT");
        Console.WriteLine($"[catalog] Imported {n} price-list items.");
    }

    // Products from the shop's older photos. No price yet, so they come in hidden.
    public static void ImportPhotoDrafts(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='photo_drafts_imported'") is not null) return;
        var file = SeedPath("photo_products.tsv");
        if (!File.Exists(file)) return;
        c.Exec("BEGIN");
        foreach (var (name, img) in new[] { ("Prayer (Kufi) Cap", "kufi-knit"), ("Deluxe Kufi", "kufi-deluxe"), ("Blackseed Bitters", "black-seed-bitters"), ("Moringa Bitters", "moringa-bitters") })
            c.Exec("UPDATE products SET image=$i WHERE name=$n AND image='' AND library=''", ("$i", $"/img/products/{img}.jpg"), ("$n", name));
        var sort = (long)c.Row("SELECT COALESCE(MAX(sort),0) m FROM products")!["m"]! + 1;
        string prev = ""; var opt = 0; var n = 0;
        foreach (var line in File.ReadLines(file).Skip(1))
        {
            var f = line.Split('\t');
            if (f.Length < 6) continue;
            var (cat, group, option, img, desc) = (f[0], f[1], f[2], f[3], f[5]);
            opt = group == prev ? opt + 1 : 0;
            if (group != prev) sort++;
            prev = group;
            c.Exec("""
                INSERT INTO products(name,category,description,price_cents,weight_oz,image,active,in_stock,featured,sort,grp,opt,opt_sort,library,note)
                VALUES($n,$c,$d,0,$w,$i,0,1,0,$s,$g,$o,$os,'','')
                """,
                ("$n", group), ("$c", cat), ("$d", desc), ("$w", int.Parse(f[4])), ("$i", $"/img/products/{img}.jpg"), ("$s", sort),
                ("$g", option == "" ? "" : group), ("$o", option), ("$os", opt));
            n++;
        }
        c.Exec("INSERT INTO settings(key,value) VALUES('photo_drafts_imported','1')");
        c.Exec("COMMIT");
        Console.WriteLine($"[catalog] Added {n} photo drafts (hidden until priced).");
    }

    // 5-star Google reviews. Staff can hide them under Reviews.
    public static void ImportGoogleReviews(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='google_reviews_imported'") is not null) return;
        var file = SeedPath("google_reviews.tsv");
        if (!File.Exists(file)) return;
        var asOf = new DateTime(2026, 10, 24, 12, 0, 0, DateTimeKind.Utc);
        var rows = File.ReadLines(file).Skip(1).Select(l => l.Split('\t')).Where(f => f.Length >= 3).ToList();
        c.Exec("BEGIN");
        // Oldest first, so the newest get the highest ids.
        foreach (var f in rows.AsEnumerable().Reverse())
            c.Exec("INSERT INTO reviews(name,rating,body,status,source,created_at) VALUES($n,5,$b,'approved','google',$d)",
                ("$n", f[0]), ("$b", f[2]), ("$d", asOf.AddMonths(-int.Parse(f[1])).ToString("o")));
        c.Exec("INSERT INTO settings(key,value) VALUES('google_reviews_imported','1')");
        c.Exec("COMMIT");
        Console.WriteLine($"[catalog] Added {rows.Count} Google reviews.");
    }

    // Products and prices from the old site's gallery.
    public static void ImportGallery(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='gallery_products_imported'") is not null) return;
        var file = SeedPath("gallery_products.tsv");
        if (!File.Exists(file)) return;
        c.Exec("BEGIN");
        // Replaces the generic deodorant.
        c.Exec("DELETE FROM products WHERE name='Natural Deodorant (assorted scents)' AND price_cents=0 AND library=''");
        c.Exec("UPDATE products SET price_cents=2500, active=1 WHERE grp='Al-Falah Herbal Honey (16 oz)' AND price_cents=0");
        c.Exec("""
            UPDATE products SET price_cents=2000, tier_qty=3, tier_cents=1500, active=1, image='/img/products/castile-soap-3.jpg',
              description='Liquid castile soap in several varieties, including raspberry, honey and sea moss. $15 each when you buy 3 or more.'
            WHERE name='Liquid Castile Soap' AND library=''
            """);
        c.Exec("UPDATE products SET price_cents=3000, wholesale_cents=NULL WHERE name='Moringa Bitters' AND library=''");

        var sort = (long)c.Row("SELECT COALESCE(MAX(sort),0) m FROM products")!["m"]! + 1;
        string prev = ""; var n = 0;
        foreach (var line in File.ReadLines(file).Skip(1))
        {
            var f = line.Split('\t');
            if (f.Length < 9) continue;
            var (cat, group, option, img, desc) = (f[0], f[1], f[2], f[3], f[8]);
            var grp = option == "" ? "" : group;
            // Join an existing group if there is one.
            var existing = grp == "" ? null : c.Row("SELECT sort, COALESCE(MAX(opt_sort),-1)+1 nxt FROM products WHERE grp=$g AND library='' GROUP BY sort", ("$g", grp));
            if (existing is null && group != prev) sort++;
            prev = group;
            c.Exec("""
                INSERT INTO products(name,category,description,price_cents,tier_qty,tier_cents,weight_oz,image,active,in_stock,featured,sort,grp,opt,opt_sort,library,note)
                VALUES($n,$c,$d,$p,$tq,$tc,$w,$i,1,1,0,$s,$g,$o,$os,'','')
                """,
                ("$n", group), ("$c", cat), ("$d", desc), ("$p", (long)(decimal.Parse(f[4], System.Globalization.CultureInfo.InvariantCulture) * 100)),
                ("$tq", f[5] == "" ? 0 : int.Parse(f[5])), ("$tc", f[6] == "" ? 0 : (long)(decimal.Parse(f[6], System.Globalization.CultureInfo.InvariantCulture) * 100)),
                ("$w", int.Parse(f[7])), ("$i", $"/img/products/{img}"), ("$s", existing is null ? sort : existing.Long("sort")),
                ("$g", grp), ("$o", option), ("$os", existing is null ? (grp == "" ? 0 : c.Row("SELECT COUNT(*) k FROM products WHERE grp=$g AND library=''", ("$g", grp))!.Long("k")) : existing.Long("nxt")));
            n++;
        }
        c.Exec("INSERT INTO settings(key,value) VALUES('gallery_products_imported','1')");
        c.Exec("COMMIT");
        Console.WriteLine($"[catalog] Added {n} gallery products.");
    }

    // First photo shoot (Seed/shop_2026.txt): new photos and prices. Items without a price come in hidden.
    public static void ImportShop2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='shop_2026_imported'") is not null) return;
        var file = SeedPath("shop_2026.txt");
        if (!File.Exists(file)) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        static long Cents(string s, System.Globalization.CultureInfo inv) => s == "" ? 0 : (long)Math.Round(decimal.Parse(s, inv) * 100);

        c.Exec("BEGIN");
        c.Exec("UPDATE products SET active=0, featured=0 WHERE library=''");
        var sort = (long)c.Row("SELECT COALESCE(MAX(sort),0) m FROM products")!["m"]!;
        var groupSort = new Dictionary<string, (long Sort, int Next)>();
        int updated = 0, added = 0;
        foreach (var line in File.ReadLines(file))
        {
            if (line.StartsWith('#') || line.Trim() == "") continue;
            var f = line.Split('|');
            if (f.Length < 14) continue;
            var (match, cat, name, opt, img, desc) = (f[1], f[2], f[3], f[4], f[12], f[13]);
            var price = Cents(f[5], inv);
            var key = opt == "" ? "\u0001" + name + (sort + 1) : name; // one-off key for single products
            if (!groupSort.TryGetValue(key, out var gs)) groupSort[key] = gs = (++sort, 0);
            groupSort[key] = (gs.Sort, gs.Next + 1);
            var args = new (string, object?)[]
            {
                ("$n", name), ("$c", cat), ("$d", desc), ("$p", price),
                ("$tq", f[6] == "" ? 0 : int.Parse(f[6])), ("$tc", Cents(f[7], inv)), ("$w", int.Parse(f[8])),
                ("$i", $"/img/shop/{img}.jpg"), ("$a", f[9] == "1" && price > 0 ? 1 : 0), ("$po", f[10] == "1" ? 1 : 0), ("$f", f[11] == "1" ? 1 : 0),
                ("$s", gs.Sort), ("$g", opt == "" ? "" : name), ("$o", opt), ("$os", gs.Next),
            };
            var parts = match.Split('~');
            var existing = match == "" ? null : parts.Length == 2
                ? c.Row("SELECT id FROM products WHERE library='' AND name=$m AND opt=$o ORDER BY id LIMIT 1", ("$m", parts[0]), ("$o", parts[1]))
                : c.Row("SELECT id FROM products WHERE library='' AND name=$m ORDER BY id LIMIT 1", ("$m", match));
            if (existing is not null)
            {
                c.Exec($"""
                    UPDATE products SET name=$n, category=$c, description=$d, price_cents=$p, tier_qty=$tq, tier_cents=$tc, weight_oz=$w,
                      image=$i, active=$a, in_stock=1, pickup_only=$po, featured=$f, sort=$s, grp=$g, opt=$o, opt_sort=$os,
                      bundle_qty=0, bundle_cents=0, wholesale_cents=CASE WHEN wholesale_cents > $p THEN NULL ELSE wholesale_cents END
                    WHERE id={existing.Long("id")}
                    """, args);
                updated++;
            }
            else
            {
                c.Exec("""
                    INSERT INTO products(name,category,description,price_cents,tier_qty,tier_cents,weight_oz,image,active,in_stock,pickup_only,featured,sort,grp,opt,opt_sort,library,note)
                    VALUES($n,$c,$d,$p,$tq,$tc,$w,$i,$a,1,$po,$f,$s,$g,$o,$os,'','')
                    """, args);
                added++;
            }
        }

        // 4 oz prices for the essential oils
        var ess = Sections.First(s => s.Key == "essential");
        foreach (var scent in new[] { "Aloe Vera", "Camphor", "Emu", "CBD", "Avocado", "Oregano", "Myrrh" })
            c.Exec("UPDATE products SET price_cents=2000 WHERE library='essential' AND grp=$g AND opt='4 oz'", ("$g", scent)); // wholesale price stays the same
        var libSort = (long)c.Row("SELECT COALESCE(MAX(sort),0) m FROM products")!["m"]!;
        foreach (var (scent, cents) in new[] { ("Arnica", 2000L), ("Calendula", 2000L), ("Abyssinian", 1500L), ("Cassia", 1500L), ("Carrot", 1500L) })
        {
            if (c.Row("SELECT id FROM products WHERE library='essential' AND grp=$g", ("$g", scent)) is not null) continue;
            c.Exec("""
                INSERT INTO products(name,category,description,price_cents,wholesale_cents,weight_oz,image,active,in_stock,featured,sort,grp,opt,opt_sort,library,note)
                VALUES($n,$c,$d,$p,$p,$w,'',1,1,0,$s,$g,'4 oz',0,'essential','')
                """,
                ("$n", $"{scent} {ess.Suffix}"), ("$c", ess.Category), ("$d", ess.Description), ("$p", cents), ("$w", ess.Oz[0]), ("$s", ++libSort), ("$g", scent));
        }

        c.Exec("INSERT INTO settings(key,value) VALUES('shop_2026_imported','1')");
        c.Exec("COMMIT");
        Console.WriteLine($"[catalog] Nov 2026 photo shoot: updated {updated} products, added {added}; other shop items hidden.");
    }

    // Second photo shoot (Seed/shop_2026_dec.txt). The format is at the top of the file.
    public static void ImportShopDec2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='shop_2026_dec_imported'") is not null) return;
        var file = SeedPath("shop_2026_dec.txt");
        if (!File.Exists(file)) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        static long Cents(string s, System.Globalization.CultureInfo inv) => s == "" ? 0 : (long)Math.Round(decimal.Parse(s, inv) * 100);

        c.Exec("BEGIN");
        var sort = (long)c.Row("SELECT COALESCE(MAX(sort),0) m FROM products")!["m"]!;
        int swapped = 0, updated = 0, added = 0, oils = 0;
        foreach (var line in File.ReadLines(file))
        {
            if (line.StartsWith('#') || line.Trim() == "") continue;
            var f = line.Split('|');
            if (f.Length < 14) continue;
            var (match, cat, name, opt, img, desc) = (f[1], f[2], f[3], f[4], f[12], f[13]);
            var image = img == "" ? "" : $"/img/shop/{img}.jpg";
            var price = Cents(f[5], inv);

            if (cat.StartsWith("oil:"))
            {
                var sec = Sections.First(s => s.Key == cat[4..]);
                if (c.Row("SELECT id FROM products WHERE library=$l AND grp=$g", ("$l", sec.Key), ("$g", name)) is null)
                {
                    if (price == 0) continue;
                    c.Exec("""
                        INSERT INTO products(name,category,description,price_cents,wholesale_cents,weight_oz,image,active,in_stock,featured,sort,grp,opt,opt_sort,library,note)
                        VALUES($n,$c,$d,$p,$p,$w,$i,1,1,0,$s,$g,$o,0,$l,'')
                        """,
                        ("$n", $"{name} {sec.Suffix}"), ("$c", sec.Category), ("$d", sec.Description), ("$p", price), ("$w", sec.Oz[0]),
                        ("$i", image), ("$s", ++sort), ("$g", name), ("$o", sec.Sizes[0]), ("$l", sec.Key));
                }
                else
                {
                    if (image != "") c.Exec("UPDATE products SET image=$i WHERE library=$l AND grp=$g", ("$i", image), ("$l", sec.Key), ("$g", name));
                    if (price > 0) c.Exec("UPDATE products SET price_cents=$p WHERE library=$l AND grp=$g AND opt=$o", ("$p", price), ("$l", sec.Key), ("$g", name), ("$o", sec.Sizes[0]));
                }
                oils++;
                continue;
            }

            // Find the product by photo, then name and option, then name.
            var parts = match.Split('~');
            var ids = match == "" ? new List<long>()
                : match.StartsWith("img:") ? c.Rows("SELECT id FROM products WHERE library='' AND image=$i", ("$i", match[4..])).Select(r => r.Long("id")).ToList()
                : c.Rows(parts.Length == 2 ? "SELECT id FROM products WHERE library='' AND name=$m AND opt=$o ORDER BY id LIMIT 1"
                                           : "SELECT id FROM products WHERE library='' AND name=$m ORDER BY id LIMIT 1",
                         ("$m", parts[0]), ("$o", parts.Length == 2 ? parts[1] : "")).Select(r => r.Long("id")).ToList();

            if (cat == "=")
            {
                foreach (var id in ids) c.Exec($"UPDATE products SET image=$i WHERE id={id}", ("$i", image));
                swapped += ids.Count;
                continue;
            }

            var args = new List<(string, object?)>
            {
                ("$n", name), ("$c", cat), ("$d", desc), ("$p", price),
                ("$tq", f[6] == "" ? 0 : int.Parse(f[6])), ("$tc", Cents(f[7], inv)), ("$w", int.Parse(f[8])),
                ("$i", image), ("$a", f[9] == "1" ? 1 : 0), ("$po", f[10] == "1" ? 1 : 0), ("$f", f[11] == "1" ? 1 : 0),
                ("$g", opt == "" ? "" : name), ("$o", opt),
            };
            if (ids.Count > 0)
            {
                // Keep the product's place in the shop.
                c.Exec($"""
                    UPDATE products SET name=$n, category=$c, description=$d, price_cents=$p, tier_qty=$tq, tier_cents=$tc, weight_oz=$w,
                      image=$i, active=$a, in_stock=1, pickup_only=$po, featured=$f, grp=$g, opt=$o,
                      wholesale_cents=CASE WHEN wholesale_cents > $p THEN NULL ELSE wholesale_cents END
                    WHERE id={ids[0]}
                    """, args.ToArray());
                // Move an option after the ones already shown.
                var peers = opt == "" ? null : c.Row($"SELECT MIN(sort) s, MAX(opt_sort) m FROM products WHERE library='' AND grp=$g AND active=1 AND id<>{ids[0]} HAVING COUNT(*) > 0", ("$g", name));
                if (peers is not null && c.Row($"SELECT 1 FROM products WHERE id={ids[0]} AND sort<>$s", ("$s", peers.Long("s"))) is not null)
                    c.Exec($"UPDATE products SET sort=$s, opt_sort=$m WHERE id={ids[0]}", ("$s", peers.Long("s")), ("$m", peers.Long("m") + 1));
                updated++;
            }
            else
            {
                // New options go at the end of their group, new products at the end of the shop.
                var grp = opt == "" ? null : c.Row("SELECT MIN(sort) s, COUNT(*) k FROM products WHERE library='' AND grp=$g HAVING COUNT(*) > 0", ("$g", name));
                args.Add(("$s", grp is null ? ++sort : grp.Long("s")));
                args.Add(("$os", grp is null ? 0 : grp.Long("k")));
                c.Exec("""
                    INSERT INTO products(name,category,description,price_cents,tier_qty,tier_cents,weight_oz,image,active,in_stock,pickup_only,featured,sort,grp,opt,opt_sort,library,note)
                    VALUES($n,$c,$d,$p,$tq,$tc,$w,$i,$a,1,$po,$f,$s,$g,$o,$os,'','')
                    """, args.ToArray());
                added++;
            }
        }
        c.Exec("INSERT INTO settings(key,value) VALUES('shop_2026_dec_imported','1')");
        c.Exec("COMMIT");
        Console.WriteLine($"[catalog] Dec 2026 photo shoot: {swapped} photos swapped, {updated} products updated, {added} added, {oils} Oil Library scents.");
    }

    // Restores wholesale prices from the 2020 price list. Retail prices stay the same.
    public static void RestoreWholesale2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='wholesale_2026_restored_b'") is not null) return;
        // Retail and wholesale are the same, so use the default discount.
        foreach (var (name, opt) in new[] { ("Coconut Oil Shea Butter", ""), ("Cocoa Butter", ""), ("Irish Sea Moss", ""), ("Moringa Seeds", ""),
                     ("African Black Soap", "Small"), ("African Black Soap", "Large"), ("Dudu-Osun Black Soap", "6-pack") })
            c.Exec("UPDATE products SET wholesale_cents=NULL WHERE library='' AND name=$n AND opt=$o AND wholesale_cents>=price_cents", ("$n", name), ("$o", opt));
        c.Exec("UPDATE products SET wholesale_cents=2500 WHERE library='' AND name='Moringa Bitters (Extra Strong)' AND price_cents>=2500");
        // 4 oz wholesale prices for the essential oils
        foreach (var (scent, cents) in new[] { ("Aloe Vera", 1500L), ("Camphor", 1500L), ("Emu", 1500L), ("Avocado", 1500L), ("Oregano", 1500L), ("Myrrh", 1500L), ("CBD", 2000L) })
            c.Exec("UPDATE products SET wholesale_cents=$w WHERE library='essential' AND grp=$g AND opt='4 oz'", ("$w", cents), ("$g", scent));
        c.Exec("INSERT INTO settings(key,value) VALUES('wholesale_2026_restored_b','1')");
    }

    // Folds the small sections into bigger ones.
    public static readonly (string From, string To)[] Regroup2026 =
    [
        ("Bitters", "Bitters & Herbal Remedies"), ("Herbal Teas", "Bitters & Herbal Remedies"), ("Herbal Tonics", "Bitters & Herbal Remedies"),
        ("Herbs & Supplements", "Bitters & Herbal Remedies"), ("Honey", "Bitters & Herbal Remedies"),
        ("Sea Moss & Herbs", "Bitters & Herbal Remedies"), ("Fresh Sea Moss & Drinks", "Bitters & Herbal Remedies"),
        ("Shea Butter", "Shea Butter & Body Care"), ("Body Care", "Shea Butter & Body Care"), ("Wax", "Shea Butter & Body Care"),
        ("Salt", "Shea Butter & Body Care"), ("Carrier Oils", "Shea Butter & Body Care"), ("Herbal Oils", "Shea Butter & Body Care"),
        ("Prayer Items & Books", "Books & Prayer Items"),
    ];

    public static void RegroupCategories2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='categories_2026'") is not null) return;
        foreach (var (from, to) in Regroup2026)
        {
            c.Exec("UPDATE products SET category=$t WHERE library='' AND category=$f", ("$t", to), ("$f", from));
            // Old banner links
            c.Exec("UPDATE settings SET value=replace(value, $o, $n) WHERE key='home_slides'",
                ("$o", "cat=" + Uri.EscapeDataString(from) + "\""), ("$n", "cat=" + Uri.EscapeDataString(to) + "\""));
        }
        c.Exec("UPDATE products SET category='Shea Butter & Body Care' WHERE library='' AND name='Palm Oil'");
        c.Exec("INSERT INTO settings(key,value) VALUES('categories_2026','1')");
    }

    // Soaps sold in several kinds become separate products.
    public static void SplitSoaps2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='soaps_split_2026'") is not null) return;
        c.Exec("BEGIN");
        foreach (var (grp, opt, name) in new[]
        {
            ("Herboganic Herbal Soap", "Camel Milk", "Herboganic Camel Milk Soap"),
            ("Herboganic Herbal Soap", "Oatmeal, Honey & Vitamin E", "Herboganic Oatmeal, Honey & Vitamin E Soap"),
            ("Herboganic Herbal Soap", "Turmeric", "Herboganic Turmeric Soap"),
            ("Herboganic Herbal Soap", "Neem, Rosemary & Turmeric", "Herboganic Neem, Rosemary & Turmeric Soap"),
            ("Herboganic Herbal Soap", "Olive Oil", "Herboganic Olive Oil Soap"),
            ("Harlem Handmade Soap", "Black Seed", "Harlem Black Seed Soap"),
            ("Harlem Handmade Soap", "Bamboo Charcoal", "Harlem Bamboo Charcoal Soap"),
            ("Bajen Body Bar", "Turmeric", "Bajen Turmeric Body Bar"),
            ("Bajen Body Bar", "Eucalyptus", "Bajen Eucalyptus Body Bar"),
            ("Bajen Body Bar", "Patchouli", "Bajen Patchouli Body Bar"),
        })
            c.Exec("UPDATE products SET name=$n, grp='', opt='' WHERE library='' AND grp=$g AND opt=$o", ("$n", name), ("$g", grp), ("$o", opt));
        c.Exec("INSERT INTO settings(key,value) VALUES('soaps_split_2026','1')");
        c.Exec("COMMIT");
    }


    // Puts the main products first in each section, and splits body care from shea butter.
    public static void ShopOrder2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='shop_sections_2026'") is not null) return;
        c.Exec("BEGIN");
        foreach (var p in c.Rows("SELECT id,name FROM products WHERE library='' AND category='Shea Butter & Body Care'"))
        {
            bool Is(string x) => System.Text.RegularExpressions.Regex.IsMatch(p.Str("name"), x);
            var butter = Is("Butter|Palm Oil|Wax") && !Is("Lotion|Wash|Cream|Soap|Deodorant|Toothpaste|Rub"); // a "Shea Butter Body Lotion" is a lotion
            c.Exec("UPDATE products SET category=$c WHERE id=$i", ("$c", butter ? "Shea & Butters" : "Body Care"), ("$i", p.Long("id")));
        }
        // Point the banner button at the renamed section.
        c.Exec("UPDATE settings SET value=REPLACE(value,'cat=Shea%20Butter%20%26%20Body%20Care','cat=Shea%20%26%20Butters') WHERE key='home_slides'");
        string[] sections = { "Shea & Butters", "Soap", "Bitters & Herbal Remedies", "Hair Care", "Body Care", "Incense & Diffusers", "Books & Prayer Items" };
        // First match wins, no match goes last.
        var inside = new Dictionary<string, string[]>
        {
            ["Shea & Butters"] = new[] { @"^(?!.*Whipped).*Shea Butter( \(White\))?$", @"Whipped", @"^\w+ Butter$" },
            ["Body Care"] = new[] { @"Deodorant", @"Toothpaste", @"Body Wash|Lotion|Cream", @"Salt", @"Rub$" },
            ["Bitters & Herbal Remedies"] = new[] { @"Bitters|Tonic|Detox|Weight Loss Tea", @"Sea Moss Gel", @"^(Irish|Purple) Sea Moss$", @"Honey", @"Gummies", @"Lemonade|Soursop Tea", @"Herbal Tea" },
            ["Hair Care"] = new[] { @"^(?!Moringa Herbal Shampoo)" },
            ["Incense & Diffusers"] = new[] { @"Incense" },
            ["Books & Prayer Items"] = new[] { @"Quran", @"Tasbih", @"Zamzam" },
        };
        var rows = c.Rows("SELECT id,name,category,grp FROM products WHERE library='' ORDER BY sort, opt_sort, id").Select((p, i) =>
        {
            var cat = p.Str("category"); var name = p.Str("name");
            var section = Array.IndexOf(sections, cat); var pats = inside.GetValueOrDefault(cat) ?? Array.Empty<string>();
            var place = Array.FindIndex(pats, x => System.Text.RegularExpressions.Regex.IsMatch(name, x));
            return (Id: p.Long("id"), Key: p.Str("grp") is { Length: > 0 } g ? "g" + g : "p" + p.Long("id"), Section: section < 0 ? 99 : section, Place: place < 0 ? 99 : place, I: i);
        }).OrderBy(x => x.Section).ThenBy(x => x.Place).ThenBy(x => x.I).ToList();
        var at = 0;
        foreach (var item in rows.GroupBy(x => x.Key)) // sizes of one product share a number
        {
            at++;
            foreach (var x in item) c.Exec("UPDATE products SET sort=$s WHERE id=$i", ("$s", at), ("$i", x.Id));
        }
        c.Exec("INSERT INTO settings(key,value) VALUES('shop_sections_2026','1')");
        c.Exec("COMMIT");
    }

    // Longer descriptions from Seed/descriptions_2026.txt. Skips any the staff already changed.
    public static void BetterDescriptions2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='descriptions_2026'") is not null) return;
        c.Exec("BEGIN");
        foreach (var line in File.ReadLines(SeedPath("descriptions_2026.txt")))
        {
            var f = line.Split('|');
            if (line.StartsWith('#') || f.Length != 3) continue;
            c.Exec("UPDATE products SET description=$new WHERE library='' AND name=$n AND description=$old", ("$n", f[0]), ("$old", f[1]), ("$new", f[2].Replace("\\n", "\n")));
        }
        c.Exec("INSERT INTO settings(key,value) VALUES('descriptions_2026','1')");
        c.Exec("COMMIT");
    }

    public static void SplitFamilies2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='families_split_2026'") is not null) return;
        var names = new (string Grp, Func<string, string> Name)[]
        {
            ("Herboganic Sea Moss Gummies (60 ct)", o => $"Herboganic {o} Sea Moss Gummies (60 ct)"),
            ("Natural Toothpaste", o => $"{o} Natural Toothpaste"),
            ("Essential Palace Organic Deodorant", o => $"Essential Palace {o} Deodorant"),
            ("Sea Moss Gel", o => $"{o} Sea Moss Gel"),
            ("Harlem Body Lotion (16 oz)", o => $"Harlem {o} Body Lotion (16 oz)"),
            ("Harlem Shampoo (16 oz)", o => $"Harlem {o} Shampoo (16 oz)"),
            ("Chebe Conditioner (Amalico)", o => $"Chebe {o} Conditioner (Amalico)"),
            ("Chebe Shampoo (Amalico)", o => $"Chebe {o} Shampoo (Amalico)"),
            ("Chebe Hair Mask (Amalico)", o => $"Chebe {o} Hair Mask (Amalico)"),
            ("Sea Moss Lemonade", o => $"{o} Sea Moss Lemonade"),
            ("Al-Falah Herbal Honey (16 oz)", o => $"Al-Falah {o} Herbal Honey (16 oz)"),
            ("Whipped Shea Butter", o => $"{o} Whipped Shea Butter"),
            ("Al-Qimma Thobe", o => $"Al-Qimma Thobe ({o})"),
            ("Herboganic Herbal Rub", o => $"Herboganic {o} Herbal Rub"),
        };
        c.Exec("BEGIN");
        foreach (var (grp, name) in names)
        {
            var rows = c.Rows("SELECT id, opt FROM products WHERE library='' AND grp=$g ORDER BY opt_sort, id", ("$g", grp));
            for (var i = 0; i < rows.Count; i++)
            {
                var opt = rows[i].Str("opt");
                // Only the first flavor keeps the "Best seller" tag.
                c.Exec($"UPDATE products SET name=$n, family=$f, variant=$v, grp='', opt=''{(i > 0 ? ", featured=0" : "")} WHERE id={rows[i].Long("id")}",
                    ("$n", name(opt)), ("$f", grp), ("$v", opt));
            }
        }
        c.Exec("INSERT INTO settings(key,value) VALUES('families_split_2026','1')");
        c.Exec("COMMIT");
    }
    // Adds the ⅓ oz roll-on size to the body oils. Prices can be changed in the dashboard.
    public const string RollOn = "⅓ oz roll-on";
    public static readonly HashSet<string> RollOnSections = new() { "body", "designer", "arabian" };

    public static void AddRollOns2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='rollons_2026'") is not null) return;
        c.Exec("BEGIN");
        foreach (var lib in RollOnSections)
        {
            var cents = lib == "arabian" ? 400 : 300;
            // Copy each scent's 1 oz row as the roll-on.
            c.Exec("""
                INSERT INTO products(name,category,description,price_cents,wholesale_cents,weight_oz,image,active,in_stock,featured,sort,grp,opt,opt_sort,library,note)
                SELECT name,category,description,$p,$p,1,image,active,in_stock,0,sort,grp,$o,-1,library,note
                FROM products p WHERE library=$l AND opt='1 oz'
                  AND NOT EXISTS (SELECT 1 FROM products r WHERE r.library=p.library AND r.grp=p.grp AND r.opt=$o)
                """, ("$p", cents), ("$o", RollOn), ("$l", lib));
        }
        c.Exec("INSERT INTO settings(key,value) VALUES('rollons_2026','1')");
        c.Exec("COMMIT");
    }

    // Adds the 2 oz and 32 oz sizes. Prices can be changed in the dashboard.
    public static void AddSizes2026(SqliteConnection c)
    {
        if (c.Row("SELECT value FROM settings WHERE key='sizes_2oz_32oz_2026'") is not null) return;
        c.Exec("BEGIN");
        foreach (var lib in RollOnSections)
        {
            var (two, big) = lib == "arabian" ? (1100, 11500) : (900, 8000);
            c.Exec("UPDATE products SET opt_sort=opt_sort+1 WHERE library=$l AND opt IN ('4 oz','8 oz','16 oz')", ("$l", lib));
            foreach (var (opt, cents, oz, sortAt) in new[] { ("2 oz", two, 3, 1), ("32 oz", big, 38, 5) })
                c.Exec("""
                    INSERT INTO products(name,category,description,price_cents,wholesale_cents,weight_oz,image,active,in_stock,featured,sort,grp,opt,opt_sort,library,note)
                    SELECT name,category,description,$p,$p,$w,image,active,in_stock,0,sort,grp,$o,$os,library,note
                    FROM products p WHERE library=$l AND opt='1 oz'
                      AND NOT EXISTS (SELECT 1 FROM products r WHERE r.library=p.library AND r.grp=p.grp AND r.opt=$o)
                    """, ("$p", cents), ("$w", oz), ("$o", opt), ("$os", sortAt), ("$l", lib));
        }
        c.Exec("INSERT INTO settings(key,value) VALUES('sizes_2oz_32oz_2026','1')");
        c.Exec("COMMIT");
    }
}
