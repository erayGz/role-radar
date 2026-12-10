using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace JobRadar.Services;

public static class JobCatalog
{
    public static IReadOnlyList<Country> CentralEurope { get; } =
    [
        new("AT", "Austria"), new("CZ", "Czechia"), new("DE", "Germany"),
        new("HU", "Hungary"), new("PL", "Poland"), new("SK", "Slovakia"),
        new("SI", "Slovenia"), new("CH", "Switzerland"), new("LI", "Liechtenstein")
    ];

    public static IReadOnlyList<Country> OtherCountries { get; } =
        CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => new RegionInfo(culture.Name))
            .Where(region => region.TwoLetterISORegionName.Length == 2 &&
                             CentralEurope.All(country => country.Code != region.TwoLetterISORegionName))
            .DistinctBy(region => region.TwoLetterISORegionName)
            .Select(region => new Country(region.TwoLetterISORegionName,
                region.TwoLetterISORegionName == "TR" ? "Türkiye" : region.EnglishName))
            .OrderBy(country => country.Code == "TR" ? 0 : 1)
            .ThenBy(country => country.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static IEnumerable<Country> Countries => CentralEurope.Concat(OtherCountries);

    private static readonly string[] Europe = Codes("AL AD AT BE BA BG BY CH CY CZ DE DK EE ES FI FR GB GR HR HU IE IS IT LI LT LU LV MC MD ME MK MT NL NO PL PT RO RS SE SI SK SM UA VA XK");
    private static readonly string[] EuropeanUnion = Codes("AT BE BG CY CZ DE DK EE ES FI FR GR HR HU IE IT LT LU LV MT NL PL PT RO SE SI SK");
    private static readonly string[] Americas = Codes("AG AR BB BO BR BS BZ CA CL CO CR CU DM DO EC GD GT GY HN HT JM KN LC MX NI PA PE PR PY SR SV TT US UY VC VE");
    private static readonly string[] LatinAmerica = Codes("AR BO BR CL CO CR CU DO EC GT HN HT MX NI PA PE PR PY SV UY VE");
    private static readonly string[] AsiaPacific = Codes("AU BD BN BT CN FJ HK ID IN JP KH KR LA LK MM MN MO MY NP NZ PG PH PK SG TH TL TW VN");
    private static readonly string[] MiddleEastAfrica = Codes("AE AO BH BI BJ BW CF CG CI CM CD CV DJ DZ EG ER ET GA GH GM GN GQ GW IL IQ IR JO KE KM KW LB LR LS LY MA MG ML MR MU MW MZ NA NE NG OM PS QA RW SA SC SD SL SN SO SS ST SY SZ TD TG TN TR TZ UG YE ZA ZM ZW");
    private static readonly (Regex Labels, string[] Countries)[] Regions =
    [
        (Place("europe|european countries"), Europe),
        (Place("EU|european union"), EuropeanUnion),
        (Place("EEA|european economic area"), [.. EuropeanUnion, "IS", "LI", "NO"]),
        (Place("EMEA"), [.. Europe, .. MiddleEastAfrica]),
        (Place("LATAM|latin america"), LatinAmerica),
        (Place("APAC|asia[- ]pacific"), AsiaPacific),
        (Place("north america"), ["CA", "MX", "US"]),
        (Place("americas"), Americas)
    ];

    private static readonly Regex Worldwide = Place("worldwide|anywhere|global");
    private static readonly (string Code, Regex Pattern)[] LocationNames = Countries
        .Select(country => (country.Code, Place(Regex.Escape(country.Name))))
        .Concat(new (string, Regex)[]
        {
            ("DE", Place("berlin|munich|münchen|hamburg|frankfurt|germany|deutschland|almanya|aachen|stuttgart|düsseldorf|köln|cologne|leipzig|dresden|bremen|hannover|karlsruhe|nuremberg|nürnberg|dortmund|essen|bonn|potsdam|mannheim|wiesbaden")),
            ("PL", Place("warsaw|warszawa|kraków|krakow|wrocław|wroclaw|poland|polska|polonya|gdańsk|gdansk|poznan|poznań")),
            ("CZ", Place("prague|praha|brno|czechia|czech republic|çekya")),
            ("AT", Place("vienna|wien|graz|austria|österreich|avusturya|linz|salzburg")),
            ("CH", Place("zurich|zürich|basel|geneva|switzerland|schweiz|suisse|bern|zug|lausanne|isviçre|İsviçre")),
            ("HU", Place("budapest|hungary|magyarország|macaristan")),
            ("SK", Place("bratislava|slovakia|slovensko|slovakya")),
            ("SI", Place("ljubljana|slovenia|slovenija|slovenya")),
            ("TR", Place("İstanbul|istanbul|ankara|izmir|İzmir|turkiye|türkiye|turkey")),
            ("LV", Place("riga|latvia|latvija")), ("EE", Place("tallinn|estonia")), ("LT", Place("vilnius|lithuania")),
            ("GB", Place("london|united kingdom|uk|england|scotland|wales|northern ireland")),
            ("US", Place("united states|usa|new york|san francisco|san jose|seattle|boston|chicago")),
            ("NL", Place("amsterdam|netherlands|nederland|rotterdam|utrecht|eindhoven")),
            ("FR", Place("paris|france|lyon|toulouse|marseille")),
            ("IE", Place("dublin|ireland")), ("SE", Place("stockholm|sweden")),
            ("CA", Place("toronto|vancouver|montréal|montreal")), ("AU", Place("sydney|melbourne")),
            ("AE", Place("uae|dubai|abu dhabi")), ("KR", Place("south korea|seoul"))
        })
        .ToArray();

    public static HashSet<string> Locate(string location, bool remote, string? fallbackMarket)
    {
        var markets = LocationNames.Where(entry => entry.Pattern.IsMatch(location)).Select(entry => entry.Code)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var segment in location.Split([',', ';', '/', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Countries.Any(country => string.Equals(country.Code, segment, StringComparison.OrdinalIgnoreCase)))
            {
                markets.Add(segment);
            }
        }
        if (remote)
        {
            if (Worldwide.IsMatch(location)) markets.Add("*");
            foreach (var (labels, countries) in Regions)
            {
                if (labels.IsMatch(location)) markets.UnionWith(countries);
            }
        }
        if (markets.Count == 0 && !remote && fallbackMarket is not null) markets.Add(fallbackMarket);
        return markets;
    }

    public static IEnumerable<SelectListItem> CountryOptions()
    {
        var central = new SelectListGroup { Name = "Central Europe" };
        var rest = new SelectListGroup { Name = "Other countries" };
        return CentralEurope.Select(country => new SelectListItem(country.Name, country.Code) { Group = central })
            .Concat(OtherCountries.Select(country => new SelectListItem(country.Name, country.Code) { Group = rest }));
    }

    private static string[] Codes(string values) => values.Split(' ');
    private static Regex Place(string names) => new($@"(?<!\p{{L}})(?:{names})(?!\p{{L}})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public sealed record Country(string Code, string Name);
}
