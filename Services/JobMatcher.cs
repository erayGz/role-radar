using System.Globalization;
using System.Text;

namespace JobRadar.Services;

public static class JobMatcher
{
    public static JobRecommendation[] Find(IEnumerable<JobListing> listings, string? keywords,
        string? country, string? role, string? workSetup, IReadOnlyList<string> profile)
    {
        var terms = Fold(keywords ?? "").Split([' ', ',', '\t', '\r', '\n'],
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        var customSkills = profile.Where(skill => !JobExtractor.ReadKnownSkills(skill).Contains(skill, StringComparer.OrdinalIgnoreCase)).ToArray();
        return listings
            .Where(job => string.IsNullOrEmpty(country) || job.Markets.Contains(country) || job.Markets.Contains("*"))
            .Where(job => string.IsNullOrEmpty(role) || job.Role == role)
            .Where(job => workSetup != "remote" || job.Remote)
            .Where(job => workSetup != "local" || !job.Remote)
            .Where(job => IncludesTerms(job, terms))
            .DistinctBy(job => job.Link.AbsoluteUri, StringComparer.OrdinalIgnoreCase)
            .Select(job => Score(job, profile, customSkills))
            .Where(result => profile.Count == 0 || result.MatchedSkills.Length > 0)
            .OrderByDescending(result => result.Score)
            .ThenByDescending(result => result.Job.Posted)
            .DistinctBy(result => Fold($"{result.Job.Title}|{result.Job.Company}|{result.Job.Location}"))
            .ToArray();
    }

    private static bool IncludesTerms(JobListing job, string[] terms)
    {
        if (terms.Length == 0) return true;
        var text = Fold($"{job.Title}\n{job.Company}\n{job.Location}\n{job.Tags}\n{string.Join(' ', job.Skills)}\n{job.Description}");
        return terms.All(term => JobExtractor.Mentions(text, term));
    }

    private static JobRecommendation Score(JobListing job, IReadOnlyList<string> profile, string[] customSkills)
    {
        if (profile.Count == 0)
        {
            return new(job, [], 0);
        }

        var related = job.Skills.Intersect(profile, StringComparer.OrdinalIgnoreCase)
            .Concat(customSkills.Where(skill => JobExtractor.Mentions(job.Description, skill) ||
                                               JobExtractor.Mentions(job.Title, skill)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var score = related.Sum(skill => job.RequiredSkills.Contains(skill) ? 3 : job.PreferredSkills.Contains(skill) ? 2 : 1);
        return new(job, related.OrderByDescending(job.RequiredSkills.Contains).ThenBy(skill => skill).ToArray(), score);
    }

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

public sealed record JobRecommendation(JobListing Job, string[] MatchedSkills, int Score);
