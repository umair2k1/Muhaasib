namespace Muhaasib.Application.Catalog.Barcodes;

public sealed record HsnReferenceItem(
    string HsnCode,
    string Description,
    decimal DefaultGstRate,
    string[] Keywords,
    string Source = "REFERENCE");

public sealed record HsnSuggestionResult(
    string HsnCode,
    string Description,
    decimal DefaultGstRate,
    string Confidence);

/// <summary>
/// Curated, deterministic reference list of Indian GST HSN codes tailored for kitchenware,
/// utensils, cookware, tableware, flasks, and domestic kitchen appliances.
/// Always surfaced as a human-reviewable suggestion (never auto-filed without verification).
/// </summary>
public static class HsnReferenceCatalog
{
    public static readonly IReadOnlyList<HsnReferenceItem> Entries =
    [
        new("76151011", "Pressure cookers of aluminium", 5m, ["aluminium pressure cooker", "aluminum pressure cooker", "al p.c.", "alu pc", "pressure cooker", "cooker", "mil pro aluminium"]),
        new("76151021", "Non-stick and aluminium cooking utensils (tawa, kadai, fry pan)", 5m, ["tawa", "dosa tawa", "kadai", "kadhai", "fry pan", "frypan", "non stick", "nonstick", "saucepan", "aluminium utensil", "induction base tawa", "ib"]),
        new("76151090", "Other aluminium kitchen or household articles", 5m, ["aluminium", "aluminum", "hindalium", "idli stand", "patila", "bhagona"]),
        new("73239310", "Pressure cookers of stainless steel", 5m, ["steel pressure cooker", "ss pressure cooker", "stainless steel cooker", "ss cooker", "inner lid steel", "outer lid steel"]),
        new("73239390", "Stainless steel kitchenware, utensils, tiffins, bowls, plates, dabbas", 5m, ["stainless steel", "ss ", "steel", "tiffin", "lunch box", "plate", "thali", "katori", "bowl", "glass", "tumbler", "dabba", "canister", "container", "parat", "bartan", "utensil", "balti", "bucket", "jug", "strainer", "chhalni"]),
        new("73239410", "Enamelled iron or steel kitchenware", 5m, ["enamel", "enamelled", "cast iron"]),
        new("73239990", "Other iron or steel household articles", 5m, ["iron kadai", "iron tawa", "iron pan", "wire basket", "dish rack", "stand"]),
        new("96170011", "Vacuum flasks and vessels (small / up to 0.75L / thermosteel bottle)", 18m, ["thermosteel", "vacuum flask", "flask", "thermos", "bottle 350", "bottle 500", "bottle 750", "aura 500", "aura 750", "glassy 350", "glassy 750", "hot and cold bottle"]),
        new("96170012", "Vacuum flasks, jugs and beverage dispensers (1L+)", 18m, ["beverage dispenser", "dispenser", "flask 1000", "aura 1000", "glassy 1000", "thermosteel 1000", "water jug", "insulated jug"]),
        new("70134900", "Opalware and glassware tableware/kitchenware (cups, mugs, dinner sets)", 18m, ["laopala", "opalware", "opal", "cup", "coffee mug", "mug", "saucer", "tea set", "dinner set", "borosil", "glass bowl", "glassware", "glass set", "carafe", "mixing bowl"]),
        new("70133700", "Drinking glasses (other than glass-ceramics)", 18m, ["drinking glass", "tumbler glass", "water glass", "juice glass", "shot glass"]),
        new("69111011", "Porcelain / bone china tableware and dinnerware", 12m, ["bone china", "porcelain", "ceramic dinner set", "ceramic plate"]),
        new("69120010", "Ceramic tableware and kitchenware (not porcelain)", 12m, ["ceramic", "stoneware", "clay", "kulhad", "ceramic mug"]),
        new("39241010", "Plastic tableware, casseroles, lunch boxes, storage sets", 18m, ["casserole", "hot pot", "plastic", "melamine", "storage box", "jar set", "value set", "tupperware", "water bottle", "good day", "glen elite", "orbit"]),
        new("39241090", "Other plastic tableware and kitchenware", 18m, ["kitchen organizer", "plastic tray", "chopping board", "masala box", "spice box"]),
        new("85094010", "Mixer grinders, food processors, blenders and juicers", 18m, ["mixer", "grinder", "mixer grinder", "mg ", "juicer", "blender", "food processor", "wet grinder", "hand blender", "chopper"]),
        new("85098000", "Other electro-mechanical domestic appliances", 18m, ["electric chopper", "whisk", "egg beater", "kitchen appliance"]),
        new("85166000", "Induction cooktops, electric ovens, rice cookers, toasters", 18m, ["induction", "cooktop", "rice cooker", "otg", "oven", "microwave", "air fryer", "toaster", "sandwich maker", "griller", "roti maker"]),
        new("85167920", "Electric kettles and coffee makers", 18m, ["electric kettle", "kettle", "coffee maker", "tea maker"]),
        new("85164000", "Electric smoothing irons", 18m, ["electric iron", "dry iron", "steam iron", "press"]),
        new("73211110", "LPG gas stoves and cooktops", 18m, ["gas stove", "lpg stove", "burner", "hob", "glass top stove", "cooktop gas"]),
        new("82119200", "Kitchen knives with fixed blades", 12m, ["knife", "knives", "knife set", "cleaver", "chef knife"]),
        new("82159900", "Spoons, forks, ladles, skimmers and cutlery", 12m, ["spoon", "fork", "cutlery", "ladle", "palta", "karchi", "skimmer", "tong", "chimta", "serving set"]),
        new("82100000", "Hand-operated mechanical kitchen tools (graters, peelers, manual choppers)", 12m, ["peeler", "grater", "manual chopper", "vegetable cutter", "slicer", "masher", "whisker", "juicer manual"]),
        new("74181021", "Copper and brass kitchenware / utensils / bottles", 5m, ["copper", "brass", "pital", "tamba", "copper bottle", "brass utensil"]),
        new("84145120", "Ceiling, table, pedestal and exhaust fans", 18m, ["fan", "ceiling fan", "exhaust fan", "table fan", "pedestal fan"]),
        new("73239100", "Cast iron cookware (not enamelled)", 5m, ["cast iron skillet", "cast iron dosa", "cast iron tawa", "cast iron kadai"]),
        new("73231000", "Iron/steel wool, pot scourers and scouring pads", 18m, ["scrubber", "scourer", "steel wool"]),
        new("44191100", "Wooden chopping boards, rolling pins (chakla-belan)", 12m, ["wooden", "bamboo", "chakla", "belan", "rolling pin", "chopping board wood"])
    ];

    public static HsnSuggestionResult? Suggest(string? productName, string? brand = null, string? categoryHint = null)
    {
        var haystack = $" {productName} {brand} {categoryHint} ".ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(haystack))
            return null;

        HsnReferenceItem? best = null;
        var bestScore = 0;

        foreach (var entry in Entries)
        {
            var score = 0;
            foreach (var kw in entry.Keywords)
            {
                var token = kw.ToLowerInvariant();
                if (haystack.Contains(token, StringComparison.Ordinal))
                {
                    score += token.Contains(' ') ? 3 : 2;
                    if (token.Length >= 8) score += 1;
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = entry;
            }
        }

        if (best is null || bestScore == 0)
            return null;

        var confidence = bestScore >= 5 ? "HIGH" : bestScore >= 3 ? "MEDIUM" : "LOW";
        return new HsnSuggestionResult(best.HsnCode, best.Description, best.DefaultGstRate, confidence);
    }

    public static IReadOnlyList<HsnReferenceItem> Search(string? query, int limit = 25)
    {
        var trimmed = (query ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(trimmed))
            return Entries.Take(limit).ToList();

        return Entries
            .Select(entry => new
            {
                Entry = entry,
                Score =
                    (entry.HsnCode.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) ? 10 : 0) +
                    (entry.HsnCode.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ? 6 : 0) +
                    (entry.Description.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ? 4 : 0) +
                    entry.Keywords.Count(k => k.Contains(trimmed, StringComparison.OrdinalIgnoreCase)) * 3
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Entry.HsnCode)
            .Take(limit)
            .Select(x => x.Entry)
            .ToList();
    }
}
