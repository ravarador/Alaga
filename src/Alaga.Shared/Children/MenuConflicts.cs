using System.Globalization;
using System.Text;

namespace Alaga.Shared.Children;

/// <summary>A child's allergy or dietary need that a food on the menu may go against.</summary>
public sealed record MenuConflict(string AlertName, bool IsSevere, string Kind, string Word);

/// <summary>
/// Finds the foods on a menu that may go against a child's allergy or dietary need (Milestone 2.6,
/// task 1), so staff check them before serving: O. Reg. 137/15, s. 43(3) has the centre post each
/// child's allergies and food restrictions where food is made and served, and s. 39(1) asks for a
/// strategy to reduce exposure to anaphylactic agents (checked on e-Laws, Dec 6, 2026).
/// </summary>
/// <remarks>
/// <para>
/// The menu is words, not ingredients, so this is a check of words: an alert's words (and, for the
/// common allergens, the foods that usually contain them) against the food's words, singular or
/// plural, ignoring case and accents. It can miss a conflict (a sauce made with milk) and can flag
/// one that isn't (a dairy-free cheese): it helps staff look, it doesn't replace reading labels.
/// </para>
/// <para>
/// The allergens with foods of their own are Health Canada's priority food allergens: eggs, milk,
/// mustard, peanuts, crustaceans and molluscs, fish, sesame, soy, sulphites, tree nuts, and wheat and
/// triticale (canada.ca, "Common food allergens", modified May 28, 2026, read Dec 6, 2026), with
/// gluten, and meat and pork for the dietary needs centres see most. Which foods stand for each is
/// Alaga's own list, not Health Canada's. Sulphites can't be seen in a food's name, so only the word
/// itself is matched.
/// </para>
/// </remarks>
public static class MenuConflicts
{
    // Each allergen's words as an alert may name it, and the foods that usually contain it.
    private static readonly (string[] Names, string[] Foods)[] Allergens =
    [
        (["peanut", "groundnut"], ["peanut", "groundnut", "satay"]),
        (["tree nut", "nut"], ["almond", "cashew", "walnut", "pecan", "hazelnut", "pistachio", "macadamia", "brazil nut", "pine nut", "praline", "marzipan", "nutella"]),
        (["milk", "dairy", "lactose", "cow milk"], ["milk", "cheese", "yogurt", "yoghurt", "butter", "cream", "dairy", "cheddar", "mozzarella", "parmesan", "ricotta", "cottage cheese", "custard", "lactose", "whey", "casein", "ghee", "paneer", "kefir"]),
        (["egg"], ["egg", "omelette", "omelet", "mayonnaise", "mayo", "meringue", "quiche", "frittata", "custard"]),
        (["wheat", "triticale"], ["wheat", "triticale", "flour", "bread", "toast", "pasta", "spaghetti", "macaroni", "noodle", "cracker", "bagel", "muffin", "pancake", "waffle", "couscous", "pita", "roti", "bun", "cookie", "cake", "pizza", "sandwich", "wrap"]),
        (["gluten", "celiac", "coeliac"], ["gluten", "wheat", "triticale", "barley", "rye", "flour", "bread", "toast", "pasta", "spaghetti", "macaroni", "noodle", "cracker", "bagel", "muffin", "pancake", "waffle", "couscous", "pita", "roti", "bun", "cookie", "cake", "pizza", "sandwich", "wrap"]),
        (["soy", "soya"], ["soy", "soya", "tofu", "edamame", "miso", "tempeh"]),
        (["fish"], ["fish", "salmon", "tuna", "cod", "tilapia", "haddock", "sardine", "trout", "pollock", "halibut", "anchovy"]),
        (["shellfish", "crustacean", "mollusc", "mollusk", "seafood"], ["shellfish", "seafood", "shrimp", "prawn", "crab", "lobster", "clam", "mussel", "oyster", "scallop", "squid", "calamari"]),
        (["sesame"], ["sesame", "tahini", "hummus", "halva"]),
        (["mustard"], ["mustard"]),
        (["sulphite", "sulfite"], ["sulphite", "sulfite"]),
        (["pork", "pig"], ["pork", "ham", "bacon", "pepperoni", "prosciutto", "sausage", "salami"]),
        (["vegetarian", "meat"], ["meat", "beef", "pork", "ham", "bacon", "chicken", "turkey", "lamb", "sausage", "pepperoni", "salami", "meatball", "burger", "fish", "salmon", "tuna"]),
        (["halal"], ["pork", "ham", "bacon", "pepperoni", "prosciutto", "salami"]),
        (["beef"], ["beef", "burger", "hamburger", "meatball"]),
    ];

    // A plain "nuts" allergy is read widely: peanuts too, as many centres keep nut-free rooms.
    private static readonly string[] AnyNut = ["peanut", "groundnut", "satay"];

    // Words that hold an allergen's food but aren't it: "peanut butter" isn't dairy.
    private static readonly (string Phrase, string Food)[] NotThisFood =
    [
        ("peanut butter", "butter"), ("almond butter", "butter"), ("apple butter", "butter"), ("seed butter", "butter"),
        ("sunflower butter", "butter"), ("nut butter", "butter"), ("soy butter", "butter"), ("butternut", "butter"),
        ("coconut milk", "milk"), ("oat milk", "milk"), ("soy milk", "milk"), ("almond milk", "milk"), ("rice milk", "milk"),
        ("cream of tartar", "cream"),
    ];

    // Words before the allergen that say what the alert is about, not what it is.
    private static readonly string[] Lead = ["severe ", "mild ", "no ", "avoid ", "allergic to ", "allergy to ", "free of ", "intolerant to ", "intolerance to "];

    private static readonly string[] Tail = [" allergy", " allergies", " intolerance", " free", "-free", " only", " diet"];

    /// <summary>
    /// The conflicts between a food and a child's badges: each allergy or dietary need whose words,
    /// or foods, are in the food's words. Medical conditions are left out.
    /// </summary>
    public static IReadOnlyList<MenuConflict> Find(string? food, IEnumerable<HealthBadge> badges)
    {
        ArgumentNullException.ThrowIfNull(badges);
        if (string.IsNullOrWhiteSpace(food))
        {
            return [];
        }
        var conflicts = new List<MenuConflict>();
        foreach (var badge in badges)
        {
            if (badge.Kind is not ("Allergy" or "Dietary need"))
            {
                continue;
            }
            if (Word(food, badge.Name) is { } word)
            {
                conflicts.Add(new MenuConflict(badge.Name, badge.IsSevere, badge.Kind, word));
            }
        }
        return conflicts;
    }

    /// <summary>The word in the food that goes against the alert, or null when none does.</summary>
    public static string? Word(string? food, string? alertName)
    {
        if (string.IsNullOrWhiteSpace(food) || string.IsNullOrWhiteSpace(alertName))
        {
            return null;
        }
        var foodText = " " + Normal(food) + " ";
        foreach (var term in Terms(alertName))
        {
            foreach (var candidate in FoodsFor(term))
            {
                if (Contains(foodText, candidate))
                {
                    return candidate;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// The allergens or foods an alert names, singular and plain: "Peanuts and tree nuts" is
    /// "peanut" and "tree nut"; "No pork" is "pork"; "Egg allergy" is "egg".
    /// </summary>
    public static IReadOnlyList<string> Terms(string alertName)
    {
        ArgumentNullException.ThrowIfNull(alertName);
        var text = Normal(System.Text.RegularExpressions.Regex.Replace(alertName, @"\([^)]*\)|\[[^\]]*\]", " "))
            .Replace(" and ", ",", StringComparison.Ordinal)
            .Replace(" or ", ",", StringComparison.Ordinal)
            .Replace("&", ",", StringComparison.Ordinal)
            .Replace("/", ",", StringComparison.Ordinal)
            .Replace(";", ",", StringComparison.Ordinal);
        var terms = new List<string>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var term = part;
            foreach (var lead in Lead.Where(l => term.StartsWith(l, StringComparison.Ordinal)))
            {
                term = term[lead.Length..];
            }
            foreach (var tail in Tail.Where(t => term.EndsWith(t, StringComparison.Ordinal)))
            {
                term = term[..^tail.Length];
            }
            term = string.Join(' ', term.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Singular(w, matching: false)));
            if (term.Length > 1 && !terms.Contains(term))
            {
                terms.Add(term);
            }
        }
        return terms;
    }

    private static IEnumerable<string> FoodsFor(string term)
    {
        yield return term;
        foreach (var (names, foods) in Allergens)
        {
            if (names.Contains(term))
            {
                foreach (var food in foods)
                {
                    yield return food;
                }
            }
        }
        if (term == "nut")
        {
            foreach (var food in AnyNut)
            {
                yield return food;
            }
        }
    }

    /// <summary>The food's words hold the candidate as whole words, singular or plural, not as part of a phrase that isn't it.</summary>
    private static bool Contains(string foodText, string candidate)
    {
        var words = foodText.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Singular).ToList();
        var singular = " " + string.Join(' ', words) + " ";
        var target = " " + string.Join(' ', candidate.Split(' ').Select(Singular)) + " ";
        var index = singular.IndexOf(target, StringComparison.Ordinal);
        while (index >= 0)
        {
            if (!InsideOtherFood(singular, index, target.Trim(), candidate))
            {
                return true;
            }
            index = singular.IndexOf(target, index + 1, StringComparison.Ordinal);
        }
        return false;
    }

    private static bool InsideOtherFood(string singular, int index, string target, string candidate)
    {
        foreach (var (phrase, food) in NotThisFood)
        {
            if (food != candidate && food != target)
            {
                continue;
            }
            var phraseText = string.Join(' ', phrase.Split(' ').Select(Singular));
            var at = singular.IndexOf(" " + phraseText + " ", StringComparison.Ordinal);
            while (at >= 0)
            {
                if (index >= at && index <= at + phraseText.Length)
                {
                    return true;
                }
                at = singular.IndexOf(" " + phraseText + " ", at + 1, StringComparison.Ordinal);
            }
        }
        return false;
    }

    /// <summary>Lower case, no accents, letters, digits, apostrophes and single spaces only.</summary>
    private static string Normal(string text)
    {
        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var plain = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            plain.Append(char.IsLetterOrDigit(c) || c is '\'' or ',' or '&' or '/' or ';' or '-' ? c : ' ');
        }
        return string.Join(' ', plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>A word in the singular, simply: "peanuts" → "peanut", "berries" → "berry", "tomatoes" → "tomato".</summary>
    /// <param name="matching">Also "cookie" as "cooky", as "cookies" is, so either finds the other; not for showing.</param>
    private static string Singular(string word) => Singular(word, matching: true);

    private static string Singular(string word, bool matching)
    {
        word = word.Trim(',', '\'');
        if (word.EndsWith("'s", StringComparison.Ordinal))
        {
            word = word[..^2];
        }
        if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal))
        {
            return word[..^3] + "y";
        }
        // "cookie" and "cookies" both become "cooky", so either finds the other.
        if (matching && word.Length > 4 && word.EndsWith("ie", StringComparison.Ordinal))
        {
            return word[..^2] + "y";
        }
        if (word.Length > 4 && (word.EndsWith("oes", StringComparison.Ordinal) || word.EndsWith("shes", StringComparison.Ordinal)
            || word.EndsWith("ches", StringComparison.Ordinal) || word.EndsWith("xes", StringComparison.Ordinal)))
        {
            return word[..^2];
        }
        if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) && !word.EndsWith("us", StringComparison.Ordinal))
        {
            return word[..^1];
        }
        return word;
    }
}
