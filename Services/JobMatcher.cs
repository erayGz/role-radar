using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JobRadar.Services;

public static class JobMatcher
{
    private static readonly StringComparer SkillComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly Regex SoftwareTitle = new(
        @"\b(?:developer|software engineer|programmer|(?:software[- ]?)?entwickler\w*|geliştirici)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Dictionary<string, string[]> RelatedSkills = new(SkillComparer)
    {
        [".NET"] = ["ASP.NET Core", "C#", "Entity Framework Core"],
        ["ASP.NET Core"] = [".NET", "C#"],
        ["C#"] = ["ASP.NET Core", ".NET"],
        ["JavaScript"] = ["TypeScript", "React", "Next.js", "Node.js", "Angular", "Vue.js"],
        ["TypeScript"] = ["JavaScript"],
        ["React"] = ["Next.js"],
        ["Next.js"] = ["React"],
        ["SQL"] = ["PostgreSQL", "SQL Server", "SQLite", "MySQL"],
        ["PostgreSQL"] = ["SQL Server", "SQLite", "MySQL", "SQL"],
        ["SQL Server"] = ["PostgreSQL", "SQL"],
        ["MySQL"] = ["PostgreSQL", "SQL"],
        ["REST"] = ["API Development"],
        ["API Development"] = ["REST"],
        ["Node.js"] = ["NestJS", "Express.js"],
        ["NestJS"] = ["Node.js", "Express.js"],
        ["Express.js"] = ["Node.js", "NestJS"],
        ["FastAPI"] = ["Flask", "Django"],
        ["Flask"] = ["FastAPI", "Django"],
        ["Django"] = ["FastAPI", "Flask"]
    };
    private static readonly Dictionary<string, string[]> RoleSkills = new(StringComparer.Ordinal)
    {
        ["Backend"] = [".NET", "ASP.NET Core", "FastAPI", "Spring Boot", "Django", "NestJS", "Express.js", "API Development"],
        ["Frontend"] = ["React", "Next.js", "Angular", "Vue.js"],
        ["Applied AI"] = ["Machine Learning", "LLMs", "PyTorch", "TensorFlow", "Computer Vision"],
        ["Data & Analytics"] = ["Power BI", "Tableau", "Spark", "Databricks"],
        ["QA & Testing"] = ["Selenium", "Playwright", "Cypress"]
    };

    public static JobRecommendation[] Find(IEnumerable<JobListing> listings, string? keywords,
        string? country, string? role, string? workSetup, IReadOnlyList<ProfileSkill> profile, int? professionalMonths,
        bool includeStretch = true)
    {
        var terms = Fold(keywords ?? "").Split([' ', ',', '\t', '\r', '\n'],
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        var profileByName = profile.ToDictionary(skill => skill.Name, SkillComparer);
        var customSkills = profile.Where(skill => !JobExtractor.ReadKnownSkills(skill.Name).Contains(skill.Name, SkillComparer)).ToArray();
        return listings
            .Where(job => string.IsNullOrEmpty(country) || job.Markets.Contains(country) || job.Markets.Contains("*"))
            .Where(job => string.IsNullOrEmpty(role) || FitsRole(job, role))
            .Where(job => workSetup != "remote" || job.Remote)
            .Where(job => workSetup != "local" || !job.Remote)
            .Where(job => job.Experience.Fits(professionalMonths) ||
                          includeStretch && profile.Count > 0 && job.Experience.CanBeStretchMatch(professionalMonths))
            .Where(job => IncludesTerms(job, terms))
            .DistinctBy(job => job.Link.AbsoluteUri, StringComparer.OrdinalIgnoreCase)
            .Select(job => Score(job, profileByName, customSkills, professionalMonths))
            .Where(result => profile.Count == 0 || result.Tier != MatchTier.None)
            .OrderByDescending(result => result.Tier)
            .ThenBy(result => result.MonthsShort)
            .ThenByDescending(result => result.Score)
            .ThenByDescending(result => result.Job.Posted)
            .DistinctBy(result => Fold($"{result.Job.Title}|{result.Job.Company}|{result.Job.Location}"))
            .ToArray();
    }

    private static bool FitsRole(JobListing job, string role)
    {
        if (job.Role == role) return true;
        if (job.Role == "Full Stack" && role is "Backend" or "Frontend") return true;

        return job.Role.Length == 0 && SoftwareTitle.IsMatch(job.Title) &&
            RoleSkills.TryGetValue(role, out var skills) && skills.Intersect(job.Skills, SkillComparer).Any();
    }

    private static bool IncludesTerms(JobListing job, string[] terms)
    {
        if (terms.Length == 0) return true;
        var text = Fold($"{job.Title}\n{job.Company}\n{job.Location}\n{job.Tags}\n{string.Join(' ', job.Skills)}\n{job.Description}");
        return terms.All(term => JobExtractor.Mentions(text, term));
    }

    private static JobRecommendation Score(JobListing job, IReadOnlyDictionary<string, ProfileSkill> profile,
        ProfileSkill[] customSkills, int? professionalMonths)
    {
        if (profile.Count == 0)
        {
            return new(job, [], [], MatchTier.None, 0, 0, 0);
        }

        var direct = job.Skills.Where(profile.ContainsKey).Select(skill => profile[skill])
            .Concat(customSkills.Where(skill => JobExtractor.Mentions(job.Description, skill.Name) ||
                                              JobExtractor.Mentions(job.Title, skill.Name)))
            .DistinctBy(skill => skill.Name, SkillComparer)
            .OrderByDescending(skill => Importance(job, skill.Name) * (int)skill.Evidence)
            .ThenBy(skill => skill.Name).ToArray();
        var related = new List<RelatedSkillMatch>();
        foreach (var target in job.Skills)
        {
            if (profile.ContainsKey(target) || !RelatedSkills.TryGetValue(target, out var candidates)) continue;
            var evidence = candidates.Where(profile.ContainsKey).Select(skill => profile[skill])
                .OrderByDescending(skill => skill.Evidence).FirstOrDefault();
            if (evidence is not null) related.Add(new(evidence.Name, target));
        }

        var requiredMatches = job.RequiredSkills.Count(profile.ContainsKey);
        var monthsShort = job.Experience.MonthsShort(professionalMonths);
        var tier = MatchTier.None;
        if (direct.Length + related.Count > 0 && (monthsShort == 0 || direct.Length > 0))
        {
            tier = MatchTier.Medium;
            if (monthsShort == 0 && (direct.Length >= 2 || requiredMatches > 0))
            {
                tier = MatchTier.Good;
                var confirmedLevel = job.Experience.MinimumYears.HasValue || job.Experience.Level is not null;
                if (professionalMonths.HasValue && confirmedLevel && job.RequiredSkills.Length >= 2 &&
                    requiredMatches == job.RequiredSkills.Length)
                {
                    tier = MatchTier.Perfect;
                }
            }
        }

        var points = direct.Sum(skill => 4 * Importance(job, skill.Name) * (int)skill.Evidence) +
            related.Sum(match => Importance(job, match.ListingSkill));
        return new(job, direct, related.ToArray(), tier, requiredMatches, monthsShort, points);
    }

    private static int Importance(JobListing job, string skill) =>
        job.RequiredSkills.Contains(skill, SkillComparer) ? 3 : job.PreferredSkills.Contains(skill, SkillComparer) ? 2 : 1;

    private static string Fold(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var character in text.Normalize(NormalizationForm.FormD))
        {
            if (char.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                result.Append(char.ToLowerInvariant(character));
            }
        }
        return result.ToString();
    }
}

public enum SkillEvidence { Listed = 1, Project = 2, Internship = 3, Professional = 4 }
public enum MatchTier { None, Medium, Good, Perfect }

public sealed record ProfileSkill(string Name, SkillEvidence Evidence);

public sealed record RelatedSkillMatch(string ProfileSkill, string ListingSkill);

public sealed record JobRecommendation(JobListing Job, ProfileSkill[] MatchedSkills, RelatedSkillMatch[] RelatedSkills,
    MatchTier Tier, int RequiredMatches, int MonthsShort, int Score);
