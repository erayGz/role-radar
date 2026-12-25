using System.Globalization;
using System.Text.RegularExpressions;

namespace JobRadar.Services;

public sealed record JobExperience(string? Level, int? MinimumYears)
{
    public int MonthsShort(int? professionalMonths) =>
        professionalMonths is null ? 0 : Math.Max(0, Math.Max(MinimumYears.GetValueOrDefault() * 12,
            Level switch
            {
                "Mid-level" => 24,
                "Senior+" => 60,
                _ => 0
            }) - professionalMonths.Value);

    public bool Fits(int? professionalMonths) => MonthsShort(professionalMonths) == 0;

    public bool CanBeStretchMatch(int? professionalMonths) =>
        Level is not ("Mid-level" or "Senior+") && MinimumYears is 1 or 2 &&
        MonthsShort(professionalMonths) is > 0 and <= 12;

    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Number = @"[0-9]{1,2}|zero|one|two|three|four|five|six|seven|eight|nine|ten";
    private const string Years = @"years?|yrs?\.?|jahre[n]?|yıl|sene";
    private const string Experience = @"experienc\w*|erfahrung|deneyim|tecrübe|background|track record";
    private static readonly Regex Senior = new(
        @"\b(?:senior|sr\.?|staff\s+(?:(?:back[- ]?end|front[- ]?end|full[- ]?stack|platform|product|security|data|mobile|machine learning)\s+)?(?:software|engineer|developer|designer|architect)|principal|lead(?!\s+generation)|head of|director|engineering manager|(?:engineer|developer)\s+(?:iii|iv))\b", IgnoreCase);
    private static readonly Regex Mid = new(
        @"\b(?:mid[- ]?level|mid[- ]?weight|mid[- ]senior|intermediate|experienced hire|(?:engineer|developer)\s+ii)\b", IgnoreCase);
    private static readonly Regex Early = new(
        @"\b(?:junior|jr\.?|entry[- ]level|graduate|trainee|associate|berufseinstieg|berufseinsteiger\w*)\b", IgnoreCase);
    private static readonly Regex Internship = new(
        @"\b(?:intern(?:ship)?|praktikum|praktikant\w*|staj(?:yer)?|working student|werkstudent\w*)\b", IgnoreCase);
    private static readonly Regex Optional = new(
        @"\b(?:preferred|nice.to.have|desirable|a plus|bonus|advantage|optional|wünschenswert|tercihen)\b", IgnoreCase);
    private static readonly Regex OptionalHeading = new(
        @"^(?:preferred(?: (?:qualifications|skills|requirements))?|nice.to.have|bonus(?: points)?|desirable(?: skills)?|wünschenswert|tercih edilen(?: beceriler)?)\s*[:.]?$", IgnoreCase);
    private static readonly Regex NewSection = new(
        @"^(?:minimum qualifications|required(?: qualifications| skills| experience)?|qualifications|requirements|what you bring|responsibilities|benefits|anforderungen|aranan nitelikler)\s*[:.]?$", IgnoreCase);
    private static readonly Regex YearRequirement = new(
        $@"\b(?<years>{Number})\s*(?<plus>\+|plus\b|or more\b)?\s*(?:(?:[-–—]|\bto\b)\s*(?:{Number})\s*)?\s*(?:{Years})(?!\p{{L}})",
        IgnoreCase);
    private static readonly Regex ExperienceWord = new($@"\b(?:{Experience})\b", IgnoreCase);
    private static readonly Regex Mandatory = new(
        @"\b(?:at least|minimum|min\.?|atleast|must have|minimum of|mindestens|en az|minst)\b", IgnoreCase);
    private static readonly Regex CareerContext = new(
        @"\b(?:work|working|professional|commercial|industry|develop(?:ing|ment)|engineer(?:ing)?|coding|programming|using|beruf|çalışma)\b", IgnoreCase);
    private static readonly Regex SkillContext = new(@"^\s*(?:of|in|with)\b", IgnoreCase);
    private static readonly Regex ClauseBreak = new(@"(?<=[.!?;])\s+(?=[A-ZÇĞİÖŞÜÄÖÜ])|\r?\n");
    private const string NumberWords = "zero one two three four five six seven eight nine ten";
    private static readonly string[] WordNumbers = NumberWords.Split(' ');

    public static JobExperience FromListing(string title, string level, string description)
    {
        var titleLevel = $"{title} {level}";
        var classification = Internship.IsMatch(titleLevel) ? "Internship" :
            Senior.IsMatch(titleLevel) ? "Senior+" :
            Mid.IsMatch(titleLevel) || level.Trim().Equals("mid", StringComparison.OrdinalIgnoreCase) ? "Mid-level" :
            Early.IsMatch(titleLevel) ? "Entry-level" : null;

        int? minimum = null;
        var optionalSection = false;
        var mustHaveSection = false;
        foreach (var original in ClauseBreak.Split(description))
        {
            var line = original.Trim().TrimStart('•', '-', '*', ' ');
            if (OptionalHeading.IsMatch(line))
            {
                optionalSection = true;
                mustHaveSection = false;
                continue;
            }
            if (NewSection.IsMatch(line))
            {
                optionalSection = false;
                mustHaveSection = !line.StartsWith("Benefits", StringComparison.OrdinalIgnoreCase) &&
                                  !line.StartsWith("Responsibilities", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (optionalSection || Optional.IsMatch(line)) continue;

            foreach (Match match in YearRequirement.Matches(line))
            {
                var contextStart = Math.Max(0, match.Index - 45);
                var contextLength = Math.Min(line.Length - contextStart, match.Index + match.Length - contextStart + 105);
                var context = line.Substring(contextStart, contextLength);
                var looksLikeQualification = (mustHaveSection || match.Groups["plus"].Success) &&
                    (CareerContext.IsMatch(context) || SkillContext.IsMatch(line[(match.Index + match.Length)..]));
                if (!ExperienceWord.IsMatch(context) && !Mandatory.IsMatch(context) &&
                    !looksLikeQualification)
                {
                    continue;
                }

                var value = match.Groups["years"].Value;
                var years = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                    ? number : Array.IndexOf(WordNumbers, value.ToLowerInvariant());
                if (years is >= 0 and <= 35) minimum = Math.Max(minimum.GetValueOrDefault(), years);
            }
        }

        return new(classification, minimum);
    }
}
