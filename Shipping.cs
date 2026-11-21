using System.Text.Json;

namespace DawahBookshop;

// Picks the shipping box for an order. Every product has a size in inches: the one staff entered, or an estimate from
// what it is (soap bar, 1 lb tub, 16 oz bottle...). Checkout tries the shop's boxes from cheapest to priciest and uses
// the first one everything fits in, under the weight limit. If nothing fits, the order is priced by weight instead.
public static class Shipping
{
    public class Box
    {
        public string carrier { get; set; } = "";
        public string name { get; set; } = "";
        public double l { get; set; }
        public double w { get; set; }
        public double h { get; set; }
        public double max_lb { get; set; }
        public long price { get; set; } // what the customer pays at checkout
        public long cents { get; set; } // what the label usually costs the shop
        [System.Text.Json.Serialization.JsonIgnore] public bool Sized => l > 0 && w > 0 && h > 0 && price > 0;
    }

    public record Item(double L, double W, double H, int Qty);
    public record Pick(long Cents, string Box);

    public static List<Box> Boxes(Dictionary<string, string> s)
    {
        try { return JsonSerializer.Deserialize<List<Box>>(s["ship_boxes"]) ?? new(); } catch { return new(); }
    }

    // Shipping for one carrier: the cheapest box that fits. When none does, the weight table, but never less than the
    // biggest box (an order too big for it costs at least that much to send). For USPS with a ZIP, Ground Advantage
    // is used instead when it's cheaper (usually light orders and nearby addresses).
    public static Pick For(Dictionary<string, string> s, List<Item> items, int oz, string carrier, string zip = "")
    {
        var name = Pricing.CarrierNames[carrier];
        var boxes = Boxes(s).Where(b => b.carrier == name && b.Sized).ToList();
        var box = boxes.Where(b => oz <= b.max_lb * 16).OrderBy(b => b.price).ThenBy(b => b.l * b.w * b.h).FirstOrDefault(b => Fits(items, b.l, b.w, b.h));
        var floor = boxes.Count > 0 ? boxes.Max(b => b.price) : 0;
        var pick = box is not null ? new Pick(box.price, box.name) : new Pick(Math.Max(Pricing.ShipCents(s, oz, carrier), floor), $"{name} own box (by weight)");
        if (carrier == "usps" && Ground(s, items, oz, zip) is { } g && g.Cents < pick.Cents) return g;
        return pick;
    }

    // ---- USPS Ground Advantage ----

    // Box, tape and padding added to the products' weight.
    public const int PackingOz = 4;

    // USPS Ground Advantage to this ZIP: the commercial label price plus the shop's markup, rounded up to a whole dollar.
    // It's packed in the shop's own smallest box that fits (Flat Rate boxes can only be used for Priority Mail).
    public static Pick? Ground(Dictionary<string, string> s, List<Item> items, int oz, string zip)
    {
        if (s.GetValueOrDefault("usps_ground") != "1") return null;
        var zone = Zone(zip);
        if (zone == 0) return null;
        var total = oz + PackingOz;
        var lb = total < 16 ? 0 : (int)Math.Ceiling(total / 16.0);
        if (lb >= GroundCents.Length) return null;
        var box = Boxes(s).Where(b => b.carrier != "USPS" && b.Sized).OrderBy(b => b.l * b.w * b.h).FirstOrDefault(b => Fits(items, b.l, b.w, b.h));
        if (box is null) return null;
        var markup = long.TryParse(s.GetValueOrDefault("usps_ground_markup_cents"), out var m) ? m : 100;
        var price = (long)Math.Ceiling((GroundCents[lb][zone - 1] + markup) / 100.0) * 100;
        return new(price, $"USPS Ground Advantage, {box.name}");
    }

    // USPS zone from the shop (Los Angeles, ZIPs starting 900) by the first 3 digits of the destination ZIP.
    // USPS zone chart for origin 900, effective Nov 1, 2026 (postcalc.usps.com). 0 = unknown or a military address.
    public static int Zone(string zip)
    {
        if (zip.Length < 5 || !int.TryParse(zip[..3], out var p) || !zip[..5].All(char.IsDigit)) return 0;
        if (p is >= 90 and <= 99 or >= 962 and <= 966) return 0; // APO/FPO
        foreach (var r in ZoneRanges)
            if (p >= r.From && p <= r.To) return r.Zone;
        return 8;
    }

    static readonly (int From, int To, int Zone)[] ZoneRanges =
        ("005-089:8,100-212:8,214-268:8,270-342:8,344:8,346-347:8,349:8,350:7,351-352:8,354-356:7,357-364:8,365-367:7,368:8,369-370:7,371:8,372:7," +
         "373-374:8,375:7,376-379:8,380-384:7,385:8,386-397:7,398-418:8,420:7,421:8,422-424:7,425-427:8,430-462:8,463-464:7,465-473:8,474-479:7," +
         "480-498:8,499:7,500:6,501-507:7,508:6,509:7,510-516:6,520-528:7,530-532:7,534-535:7,537-551:7,553-560:7,561:6,562-567:7,570-577:6,580:6," +
         "581-582:7,583-588:6,590-591:5,592-595:6,596-598:5,599:6,600-620:7,622-631:7,633-639:7,640-641:6,644-645:6,646:7,647-649:6,650-658:7," +
         "660-662:6,664-678:6,679:5,680-681:6,683-692:6,693:5,700-701:7,703-708:7,710-714:7,716-726:7,727:6,728:7,729-731:6,733-738:6,739:5," +
         "740-741:6,743-758:6,759:7,760-770:6,772-774:6,775-777:7,778-789:6,790-794:5,795-796:6,797-816:5,820-838:5,840:5,841-842:4,843-844:5," +
         "845-847:4,850-852:4,853:3,855-857:4,859-860:4,863:4,864:3,865:4,870-871:5,873-874:4,875-877:5,878:4,879-885:5,889-891:3,893-895:4," +
         "897-898:4,900-908:1,910-918:1,919-921:2,922:3,923-925:2,926-928:1,930:1,931-933:2,934:3,935:1,936-939:3,940-949:4,950-951:3,952:4," +
         "953:3,954-961:4,967-968:8,969:9,970-975:5,976:4,977-982:5,983:6,984-986:5,988-994:5,995-998:8,999:7")
        .Split(',').Select(x => { var (r, z) = (x.Split(':')[0], int.Parse(x.Split(':')[1])); var a = r.Split('-'); return (int.Parse(a[0]), int.Parse(a[^1]), z); }).ToArray();

    // USPS Ground Advantage commercial prices in cents (Notice 123, Oct 4, 2026). Row 0: under 1 lb; row n: up to n lb.
    // Columns: zones 1 to 9.
    static readonly long[][] GroundCents =
    {
        new long[] { 733, 734, 770, 786, 824, 841, 862, 895, 895 },
        new long[] { 801, 808, 840, 855, 929, 1018, 1053, 1122, 1122 },
        new long[] { 839, 848, 866, 891, 1050, 1213, 1255, 1342, 1342 },
        new long[] { 904, 906, 954, 1007, 1212, 1414, 1491, 1630, 1630 },
        new long[] { 993, 999, 1035, 1130, 1389, 1621, 1724, 1906, 1906 },
        new long[] { 1035, 1041, 1079, 1167, 1453, 1694, 1817, 2024, 2024 },
        new long[] { 1052, 1059, 1101, 1220, 1533, 1794, 1936, 2173, 2173 },
        new long[] { 1061, 1067, 1127, 1255, 1595, 1870, 2028, 2288, 2288 },
        new long[] { 1075, 1092, 1214, 1308, 1654, 1939, 2113, 2395, 2395 },
        new long[] { 1166, 1190, 1304, 1430, 1716, 2018, 2206, 2514, 2514 },
        new long[] { 1256, 1291, 1383, 1509, 1781, 2099, 2302, 2639, 2639 },
        new long[] { 1380, 1399, 1505, 1623, 1987, 2303, 2543, 2912, 2912 },
        new long[] { 1454, 1490, 1568, 1694, 2061, 2395, 2653, 3048, 3048 },
        new long[] { 1520, 1553, 1630, 1758, 2137, 2491, 2762, 3186, 3186 },
        new long[] { 1578, 1612, 1686, 1818, 2213, 2589, 2874, 3328, 3328 },
        new long[] { 1628, 1658, 1736, 1872, 2290, 2688, 2986, 3466, 3466 },
        new long[] { 1669, 1696, 1778, 1899, 2364, 2784, 3097, 3604, 3604 },
        new long[] { 1702, 1734, 1820, 1946, 2426, 2860, 3186, 3717, 3717 },
        new long[] { 1726, 1751, 1866, 1999, 2491, 2945, 3284, 3839, 3839 },
        new long[] { 1743, 1787, 1886, 2041, 2554, 3027, 3382, 3959, 3959 },
        new long[] { 1751, 1811, 1908, 2071, 2668, 3207, 3642, 4214, 4214 },
    };

    // ---- Product sizes ----

    public static (double L, double W, double H) Size(Dictionary<string, object?> p)
    {
        double D(string k) => p.TryGetValue(k, out var v) && v is not null ? Convert.ToDouble(v) : 0;
        if (D("size_l") > 0 && D("size_w") > 0 && D("size_h") > 0) return (D("size_l"), D("size_w"), D("size_h"));
        return Estimate(p.Str("name"), p.Str("category"), p.Str("opt"), p.Str("library"), (int)p.Long("weight_oz"));
    }

    // Typical packed size of each kind of product, in inches. Staff can override any product in the dashboard.
    public static (double L, double W, double H) Estimate(string name, string category, string opt, string library, int oz)
    {
        var n = $"{name} {opt}".ToLowerInvariant(); var cat = category.ToLowerInvariant(); var o = opt.Trim().ToLowerInvariant();
        (double, double, double) Bottle(double dia, double tall) => (dia, dia, tall);

        if (library != "")
            return o switch
            {
                "1 oz" => Bottle(1.5, 4),
                "4 oz" => Bottle(2.1, 5.1),
                "8 oz" or "½ lb" => Bottle(2.6, 6.4),
                "16 oz" or "1 lb" => Bottle(3.2, 7.6),
                "1 gallon" or "5 lb" => Bottle(6.3, 11.8),
                _ => ByWeight(oz),
            };

        if (n.Contains("box of 12")) return (8, 7, 2.6);
        if (n.Contains("6-pack")) return (7.5, 4.5, 2.8);
        if (n.Contains("gallon")) return Bottle(6.3, 11.8);
        if (cat is "bitters" or "herbal tonics") return Bottle(3.3, 9.5);
        if (cat == "shea butter" && oz <= 20) return n.Contains("whipped") ? Bottle(4.5, 3.3) : Bottle(4.7, 3.5); // 1 lb tub
        if (cat == "soap")
        {
            if (n.Contains("african black soap")) return oz <= 16 ? (4.5, 4, 2.5) : (5.5, 4.5, 3);
            if (n.Contains("body bar")) return (4, 3, 1.6);
            if (oz <= 8) return (3.6, 2.6, 1.3); // one bar
        }
        if (n.Contains("toothpaste")) return (7.5, 1.8, 1.6);
        if (n.Contains("gummies")) return Bottle(2.7, 4.8);
        if (cat == "honey") return Bottle(3.2, 5.8);
        if (n.Contains("body wash")) return (4, 3, 10);
        if (n.Contains("shampoo") || n.Contains("conditioner")) return Bottle(3.2, 8.5);
        if (n.Contains("mask")) return Bottle(4.2, 3.6);
        if (n.Contains("cream") || n.Contains("fertilizer")) return Bottle(3, 2.6);
        if (n.Contains("castor oil")) return Bottle(2.6, 7);
        if (cat == "hair care" && n.Contains("oil")) return Bottle(2.2, 6);
        if (n.Contains("zamzam")) return Bottle(2.8, 8.5);
        if (n.Contains("palm oil")) return Bottle(3.6, 4.6);
        if (cat == "salt" && oz <= 24) return (7, 5, 2.5); // bag
        if (n.Contains("sea moss") && oz <= 16) return (9, 6, 2.5); // dried, in a bag
        if (n.Contains("cinnamon")) return (6, 4, 1.5);
        if (n.Contains("seeds") && oz <= 16) return (7, 5, 2);
        if (n.Contains("wax") && oz <= 20) return (5, 3, 2.5);
        if (cat == "incense sticks & cones" && oz <= 8) return (10, 2.5, 1.5);
        if (cat == "sage & smudging" && oz <= 8) return (7, 2.5, 2.5);
        if (cat == "prayer items & books" && oz <= 16) return (9, 6, 1.2);
        return ByWeight(oz);
    }

    // Unknown items: about 2.6 cubic inches per ounce (a liquid in its container), shaped like a small carton.
    static (double, double, double) ByWeight(int oz)
    {
        var v = Math.Max(8, oz * 2.6); var c = Math.Cbrt(v / 1.92);
        return (Math.Round(c * 1.6, 1), Math.Round(c * 1.2, 1), Math.Round(c, 1));
    }

    // ---- Packing ----

    // Whether all the items fit together in a box of this inside size. Places items biggest first, each in the lowest
    // free corner and any orientation (bottles may lie down). Big orders skip the placement and use volume only.
    public static bool Fits(List<Item> items, double bl, double bw, double bh)
    {
        const double e = 0.01;
        var units = items.SelectMany(i => Enumerable.Repeat((i.L, i.W, i.H), Math.Max(i.Qty, 0))).ToList();
        if (units.Count == 0) return true;
        var box = new[] { bl, bw, bh }.OrderByDescending(x => x).ToArray();
        // Every item has to fit on its own.
        if (units.Any(u => { var d = new[] { u.L, u.W, u.H }.OrderByDescending(x => x).ToArray(); return d[0] > box[0] + e || d[1] > box[1] + e || d[2] > box[2] + e; }))
            return false;
        var vol = units.Sum(u => u.L * u.W * u.H);
        if (vol > bl * bw * bh * 0.9) return false; // leave room for padding
        if (units.Count > 80) return vol <= bl * bw * bh * 0.7;
        // Try lowest-side-down first, then every item stood the same way (e.g. tubs on their sides, bottles lying down).
        return Enumerable.Range(-1, 7).Any(pref => Place(units, bl, bw, bh, pref));
    }

    static bool Place(List<(double L, double W, double H)> units, double bl, double bw, double bh, int pref)
    {
        const double e = 0.01;
        var placed = new List<(double x, double y, double z, double l, double w, double h)>();
        var corners = new List<(double x, double y, double z)> { (0, 0, 0) };
        foreach (var u in units.OrderByDescending(u => u.L * u.W * u.H).ThenByDescending(u => Math.Max(u.L, Math.Max(u.W, u.H))))
        {
            var d = new[] { u.L, u.W, u.H }.OrderByDescending(x => x).ToArray();
            var all = new[] { (d[0], d[1], d[2]), (d[1], d[0], d[2]), (d[0], d[2], d[1]), (d[2], d[0], d[1]), (d[1], d[2], d[0]), (d[2], d[1], d[0]) };
            var turns = all.Distinct().OrderBy(t => t.Item3).ThenByDescending(t => t.Item1).ToList();
            if (pref >= 0) { turns.Remove(all[pref]); turns.Insert(0, all[pref]); }
            var done = false;
            foreach (var p in corners.OrderBy(p => p.z).ThenBy(p => p.y).ThenBy(p => p.x).ToList())
            {
                foreach (var (l, w, h) in turns)
                {
                    if (p.x + l > bl + e || p.y + w > bw + e || p.z + h > bh + e) continue;
                    if (placed.Any(q => p.x < q.x + q.l - e && q.x < p.x + l - e && p.y < q.y + q.w - e && q.y < p.y + w - e && p.z < q.z + q.h - e && q.z < p.z + h - e)) continue;
                    placed.Add((p.x, p.y, p.z, l, w, h));
                    corners.Remove(p);
                    corners.Add((p.x + l, p.y, p.z)); corners.Add((p.x, p.y + w, p.z)); corners.Add((p.x, p.y, p.z + h));
                    done = true; break;
                }
                if (done) break;
            }
            if (!done) return false;
        }
        return true;
    }

    // The shop's boxes, inside sizes: USPS Priority Mail Flat Rate (sizes from the USPS DMM flat-rate reference, prices from
    // Oct 4, 2026) and the UPS Simple Rate boxes on the shelf.
    public static readonly string DefaultBoxes = JsonSerializer.Serialize(new[]
    {
        B("USPS", "Small Flat Rate Box", 8.625, 5.375, 1.625, 70, 1400, 1295),
        B("USPS", "Medium Flat Rate Box (top-loading)", 11, 8.5, 5.5, 70, 2400, 2202),
        B("USPS", "Medium Flat Rate Box (side-loading)", 13.625, 11.875, 3.375, 70, 2400, 2202),
        B("USPS", "Large Flat Rate Box", 12, 11.75, 5.5, 70, 3400, 3275),
        B("UPS", "4x4x12 box", 12, 4, 4, 50, 2400, 1580),
        B("UPS", "5x5x12 box", 12, 5, 5, 50, 2400, 1895),
        B("UPS", "7x7x10 box", 10, 7, 7, 50, 2400, 1895),
        B("UPS", "7x7x12 box", 12, 7, 7, 50, 2400, 1895),
        B("UPS", "10x8x8 box", 10, 8, 8, 50, 2400, 1895),
        B("UPS", "9x9x9 box", 9, 9, 9, 50, 3000, 2485),
        B("UPS", "10x10x10 box", 10, 10, 10, 50, 3000, 2485),
        B("UPS", "11x11x11 box", 11, 11, 11, 50, 3600, 3095),
        B("UPS", "12x12x12 box", 12, 12, 12, 50, 3600, 3095),
    });

    static Box B(string carrier, string name, double l, double w, double h, double maxLb, long price, long cents)
        => new() { carrier = carrier, name = name, l = l, w = w, h = h, max_lb = maxLb, price = price, cents = cents };
}
