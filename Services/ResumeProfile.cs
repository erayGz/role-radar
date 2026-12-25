using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JobRadar.Services;

public sealed record ResumeProfile(int ProfessionalMonths, int Internships, string[] ProfessionalSkills,
    string[] InternshipSkills, string[] ProjectSkills, string[] ListedSkills);

public static class ResumeAnalyzer
{
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex InternshipTitle = new(
        @"\b(?:intern(?:ship)?|praktikant\w*|praktikum|staj(?:yer|ı|i)?)\b", IgnoreCase);
    private static readonly Regex ProfessionalTitle = new(
        @"\b(?:engineer|developer|programmer|analyst|designer|manager|consultant|specialist|architect|scientist|technician|freelanc\w*|coordinator|entwickler\w*|mühendis\w*|geliştirici|uzman\w*)\b", IgnoreCase);
    private static readonly Regex Prose = new(
        @"^(?:built|designed|developed|implemented|created|led|worked|maintained|used|contributed|assisted|supported|responsible|I\s)", IgnoreCase);
    private static readonly Dictionary<string, Section> Headings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["experience"] = Section.Work, ["work experience"] = Section.Work, ["professional experience"] = Section.Work,
        ["employment history"] = Section.Work, ["employment"] = Section.Work, ["work history"] = Section.Work,
        ["career history"] = Section.Work, ["iş deneyimi"] = Section.Work, ["deneyim"] = Section.Work,
        ["iş tecrübesi"] = Section.Work, ["berufserfahrung"] = Section.Work,
        ["internship"] = Section.Internships, ["internships"] = Section.Internships,
        ["internship experience"] = Section.Internships, ["staj"] = Section.Internships, ["stajlar"] = Section.Internships,
        ["staj deneyimi"] = Section.Internships, ["staj deneyimleri"] = Section.Internships,
        ["staj tecrübesi"] = Section.Internships, ["praktika"] = Section.Internships,
        ["projects"] = Section.Projects, ["personal projects"] = Section.Projects, ["selected projects"] = Section.Projects,
        ["academic projects"] = Section.Projects, ["project experience"] = Section.Projects,
        ["portfolio"] = Section.Projects, ["projeler"] = Section.Projects, ["kişisel projeler"] = Section.Projects,
        ["projekte"] = Section.Projects,
        ["skills"] = Section.Other, ["technical skills"] = Section.Other, ["technologies"] = Section.Other,
        ["education"] = Section.Other, ["certifications"] = Section.Other, ["languages"] = Section.Other,
        ["summary"] = Section.Other, ["profile"] = Section.Other, ["awards"] = Section.Other,
        ["volunteering"] = Section.Other, ["volunteer experience"] = Section.Other, ["interests"] = Section.Other,
        ["education and training"] = Section.Other, ["academic background"] = Section.Other,
        ["beceriler"] = Section.Other, ["teknik beceriler"] = Section.Other, ["eğitim"] = Section.Other
    };
    private static readonly string[][] MonthNames =
    [
        ["jan", "january", "ocak", "januar"], ["feb", "february", "şubat", "februar"],
        ["mar", "march", "mart", "märz"], ["apr", "april", "nisan"], ["may", "mayıs", "mai"],
        ["jun", "june", "haziran", "juni"], ["jul", "july", "temmuz", "juli"],
        ["aug", "august", "ağustos"], ["sep", "sept", "september", "eylül"],
        ["oct", "october", "ekim", "oktober"], ["nov", "november", "kasım"],
        ["dec", "december", "aralık", "dezember"]
    ];
    private static readonly string Month = string.Join('|', MonthNames.SelectMany(names => names));
    private static readonly string Stamp = $@"(?:(?:{Month})\.?\s+(?:19|20)[0-9]{{2}}|(?:0?[1-9]|1[0-2])/(?:19|20)[0-9]{{2}}|(?:19|20)[0-9]{{2}}-(?:0[1-9]|1[0-2]))";
    private static readonly Regex Period = new(
        $@"(?<!\p{{L}})(?<start>{Stamp})\s*(?:[-–—]|to|bis|ile)\s*(?<end>{Stamp}|present|current|now|ongoing|heute|devam ediyor|günümüz|halen)(?!\p{{L}})",
        IgnoreCase);
    private static readonly Regex Years = new(@"(?:19|20)[0-9]{2}");

    public static ResumeProfile Analyze(string text, DateOnly today)
    {
        var professional = new List<string>();
        var internships = new List<string>();
        var projects = new StringBuilder();
        var workedMonths = new HashSet<int>();
        var section = Section.Uncategorized;
        Role? role = null;
        var currentMonth = today.Year * 12 + today.Month;

        void SaveRole()
        {
            if (role is null) return;
            if (role.Internship)
            {
                internships.Add(role.Text.ToString());
            }
            else if (role.Range is { } range)
            {
                professional.Add(role.Text.ToString());
                for (var month = range.Start; month <= range.End; month++) workedMonths.Add(month);
            }
            role = null;
        }

        foreach (var original in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var line = original.TrimStart('#', ' ');
            if (line.Length == 0) continue;
            var headingEnd = line.IndexOf(':');
            var heading = headingEnd < 0 ? line : line[..headingEnd].Trim();
            if (Headings.TryGetValue(heading, out var next))
            {
                SaveRole();
                section = next;
                if (section == Section.Projects && headingEnd >= 0) projects.AppendLine(line[(headingEnd + 1)..]);
                continue;
            }

            if (section == Section.Projects)
            {
                projects.AppendLine(line);
                continue;
            }
            if (section == Section.Other) continue;

            var header = line.Length <= 145 && line[0] is not ('•' or '-' or '*' or '▪') && !Prose.IsMatch(line);
            var isInternship = header && InternshipTitle.IsMatch(line);
            var isTitle = isInternship || header && ProfessionalTitle.IsMatch(line);
            if (section == Section.Uncategorized && role is null && !isTitle) continue;

            var dateRange = FindRange(line, currentMonth);
            if ((isTitle && role is { HasTitle: true }) || (dateRange.HasValue && role?.Range is not null))
            {
                SaveRole();
            }

            if (role is null && (isTitle || dateRange.HasValue))
            {
                role = new Role(section == Section.Internships || isInternship);
            }
            if (role is null) continue;
            role.Internship |= isInternship;
            role.HasTitle |= isTitle;
            role.Range ??= dateRange;
            role.Text.AppendLine(line);
        }

        SaveRole();
        return new(workedMonths.Count, internships.Count,
            JobExtractor.ReadKnownSkills(string.Join('\n', professional)),
            JobExtractor.ReadKnownSkills(string.Join('\n', internships)),
            JobExtractor.ReadKnownSkills(projects.ToString()), JobExtractor.ReadKnownSkills(text));
    }

    private static (int Start, int End)? FindRange(string line, int currentMonth)
    {
        var match = Period.Match(line);
        if (!match.Success) return null;

        var start = ToMonth(match.Groups["start"].Value);
        var end = Math.Min(ToMonth(match.Groups["end"].Value) ?? currentMonth, currentMonth);
        return start.HasValue && start <= end ? (start.Value, end) : null;
    }

    private static int? ToMonth(string stamp)
    {
        var year = Years.Match(stamp);
        if (!year.Success) return null;

        var monthText = stamp.Remove(year.Index, year.Length).Trim(' ', '/', '-', '.');
        var month = int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number : Array.FindIndex(MonthNames, names => names.Contains(monthText, StringComparer.OrdinalIgnoreCase)) + 1;
        return month is >= 1 and <= 12 ? int.Parse(year.Value, CultureInfo.InvariantCulture) * 12 + month : null;
    }

    private enum Section { Uncategorized, Work, Internships, Projects, Other }

    private sealed class Role(bool internship)
    {
        public bool Internship { get; set; } = internship;
        public bool HasTitle { get; set; }
        public (int Start, int End)? Range { get; set; }
        public StringBuilder Text { get; } = new();
    }
}
