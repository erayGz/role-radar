using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using JobRadar.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace JobRadar.Pages;

[RequestSizeLimit(4 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 3 * 1024 * 1024, MemoryBufferThreshold = 3 * 1024 * 1024)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class IndexModel(JobFeeds feeds, IDataProtectionProvider protection) : PageModel
{
    private const int PageSize = 12;
    private readonly ITimeLimitedDataProtector resumeProtector = protection.CreateProtector("RoleRadar.ResumeSummary.v1")
        .ToTimeLimitedDataProtector();

    [BindProperty]
    public SearchInput Search { get; set; } = new();

    [BindProperty]
    public IFormFile? Resume { get; set; }

    [BindProperty]
    [StringLength(16000)]
    public string? ResumeState { get; set; }

    public IReadOnlyList<JobRecommendation> Results { get; private set; } = [];
    public IReadOnlyList<SearchAlternative> Alternatives { get; private set; } = [];
    public IReadOnlyList<FeedSnapshot> Sources { get; private set; } = [];
    public IReadOnlyList<ProfileSkill> Profile { get; private set; } = [];
    public ResumeProfile? Cv { get; private set; }
    public string? CvNotice { get; private set; }
    public int? ProfessionalMonths => Search.ProfessionalMonths ?? Cv?.ProfessionalMonths;
    public int ResultCount { get; private set; }
    public int ShownLimit { get; private set; } = PageSize;
    public bool ProfileOpen { get; private set; }
    public bool HasFilters => Profile.Count != 0 || ProfessionalMonths.HasValue || HasSearchFilters;
    public bool HasSearchFilters => !string.IsNullOrWhiteSpace(Search.Keywords) || !string.IsNullOrEmpty(Search.Country) ||
        !string.IsNullOrEmpty(Search.Role) || !string.IsNullOrEmpty(Search.WorkSetup);

    public Task OnGetAsync(CancellationToken cancellationToken) => LoadResultsAsync(cancellationToken);

    public async Task OnPostAsync(bool showMore, bool clearCv, string? broaden, CancellationToken cancellationToken)
    {
        ProfileOpen = Resume is not null || !string.IsNullOrWhiteSpace(Search.CvText) || !string.IsNullOrWhiteSpace(Search.Skills) ||
            !string.IsNullOrWhiteSpace(Search.ProjectSkills) || ResumeState is not null || Search.ProfessionalMonths.HasValue;
        if (broaden is "country" or "all") Search.Country = null;
        if (broaden is "role" or "all") Search.Role = null;
        if (broaden is "keywords" or "all") Search.Keywords = null;
        if (broaden is "setup" or "all") Search.WorkSetup = null;
        ValidateFilters();
        if (!ModelState.IsValid)
        {
            return;
        }

        var manualSkills = JobExtractor.ReadSkillNames(Search.Skills);
        var projectSkills = JobExtractor.ReadSkillNames(Search.ProjectSkills);
        if (manualSkills.Length + projectSkills.Length > 30 || manualSkills.Concat(projectSkills).Any(skill => skill.Length > 60))
        {
            ModelState.AddModelError("Search.Skills", "Enter up to 30 skills, with up to 60 characters per skill.");
            return;
        }

        var resumeText = "";
        if (Resume is not null && !clearCv)
        {
            try
            {
                resumeText = await ResumeReader.ReadAsync(Resume, cancellationToken);
            }
            catch (InvalidDataException exception)
            {
                ModelState.AddModelError(nameof(Resume), exception.Message);
                return;
            }
            catch (Exception exception) when (exception is IOException or XmlException or DecoderFallbackException or
                                             ArgumentException or InvalidOperationException or NotSupportedException ||
                                             exception.GetType().Namespace?.StartsWith("UglyToad.PdfPig", StringComparison.Ordinal) == true)
            {
                ModelState.AddModelError(nameof(Resume), "This CV could not be read. Try another file or paste the skills.");
                return;
            }
        }

        if (clearCv)
        {
            ResumeState = null;
        }
        else if (Resume is not null || !string.IsNullOrWhiteSpace(Search.CvText))
        {
            var cvText = $"{Search.CvText}\n{resumeText}";
            if (string.IsNullOrWhiteSpace(cvText))
            {
                ModelState.AddModelError(nameof(Resume), "This CV has no readable text. Try a text-based PDF or paste your experience and skills.");
                return;
            }

            var parsedCv = ResumeAnalyzer.Analyze(cvText, DateOnly.FromDateTime(DateTime.UtcNow));
            if (parsedCv.ProfessionalMonths == 0 && parsedCv.Internships == 0 && parsedCv.ListedSkills.Length == 0)
            {
                CvNotice = "No skills or dated work roles were recognized. Enter your skills and professional experience below.";
            }
            Cv = parsedCv;
            ResumeState = resumeProtector.Protect(JsonSerializer.Serialize(Cv), TimeSpan.FromHours(8));
        }
        else if (ResumeState is not null)
        {
            try
            {
                Cv = JsonSerializer.Deserialize<ResumeProfile>(resumeProtector.Unprotect(ResumeState));
            }
            catch (Exception exception) when (exception is CryptographicException or JsonException)
            {
                ResumeState = null;
                CvNotice = "The CV summary expired. Upload or paste your CV again to use it for matching.";
            }
        }

        Profile = (Cv?.ProfessionalSkills ?? []).Select(skill => new ProfileSkill(skill, SkillEvidence.Professional))
            .Concat((Cv?.InternshipSkills ?? []).Select(skill => new ProfileSkill(skill, SkillEvidence.Internship)))
            .Concat((Cv?.ProjectSkills ?? []).Concat(projectSkills).Select(skill => new ProfileSkill(skill, SkillEvidence.Project)))
            .Concat((Cv?.ListedSkills ?? []).Concat(manualSkills).Select(skill => new ProfileSkill(skill, SkillEvidence.Listed)))
            .DistinctBy(skill => skill.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        Search.CvText = null;
        Resume = null;
        ModelState.Clear();
        ShownLimit = showMore ? Math.Clamp(Search.ShownLimit, PageSize, int.MaxValue - PageSize) + PageSize : PageSize;
        await LoadResultsAsync(cancellationToken);
    }

    public static string Excerpt(string description)
    {
        var text = string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= 200) return text;
        var end = text.LastIndexOf(' ', 200);
        return $"{text[..(end < 150 ? 200 : end)]}…";
    }

    private void ValidateFilters()
    {
        if (!string.IsNullOrEmpty(Search.Country) && !JobCatalog.Countries.Any(country => country.Code == Search.Country))
            ModelState.AddModelError("Search.Country", "Choose a country from the list.");
        if (!string.IsNullOrEmpty(Search.Role) && !JobExtractor.Roles.Contains(Search.Role))
            ModelState.AddModelError("Search.Role", "Choose a role from the list.");
        if (Search.WorkSetup is not (null or "" or "remote" or "local"))
            ModelState.AddModelError("Search.WorkSetup", "Choose a work setup from the list.");
    }

    private async Task LoadResultsAsync(CancellationToken cancellationToken)
    {
        Sources = await feeds.ReadAsync(cancellationToken);
        var listings = Sources.SelectMany(source => source.Jobs).ToArray();
        var matches = JobMatcher.Find(listings, Search.Keywords, Search.Country, Search.Role, Search.WorkSetup, Profile,
            ProfessionalMonths, Search.IncludeStretch);
        ResultCount = matches.Length;
        Results = matches.Take(ShownLimit).ToArray();
        if (ResultCount == 0 && HasSearchFilters && listings.Length > 0)
        {
            Alternatives = FindAlternatives(listings);
        }
    }

    private IReadOnlyList<SearchAlternative> FindAlternatives(JobListing[] listings)
    {
        var alternatives = new List<SearchAlternative>();
        void Check(string filter, string label, string? keywords, string? country, string? role, string? setup)
        {
            var count = JobMatcher.Find(listings, keywords, country, role, setup, Profile, ProfessionalMonths, Search.IncludeStretch).Length;
            if (count > 0) alternatives.Add(new(filter, label, count));
        }

        if (Search.Country is not null)
            Check("country", "All countries", Search.Keywords, null, Search.Role, Search.WorkSetup);
        if (Search.Role is not null)
            Check("role", "All roles", Search.Keywords, Search.Country, null, Search.WorkSetup);
        if (!string.IsNullOrWhiteSpace(Search.Keywords))
            Check("keywords", "Without keywords", null, Search.Country, Search.Role, Search.WorkSetup);
        if (Search.WorkSetup is not null)
            Check("setup", "Any work setup", Search.Keywords, Search.Country, Search.Role, null);
        if (alternatives.Count == 0)
            Check("all", "Clear search filters", null, null, null, null);

        return alternatives.OrderByDescending(option => option.Count).Take(3).ToArray();
    }

    public sealed record SearchAlternative(string Filter, string Label, int Count);

    public sealed class SearchInput
    {
        [StringLength(120)]
        public string? Keywords { get; set; }
        public string? Country { get; set; }
        public string? Role { get; set; }
        public string? WorkSetup { get; set; }
        [StringLength(2000)]
        public string? Skills { get; set; }
        [StringLength(2000)]
        public string? ProjectSkills { get; set; }
        [Range(0, 600, ErrorMessage = "Enter between 0 and 600 months.")]
        public int? ProfessionalMonths { get; set; }
        public bool IncludeStretch { get; set; } = true;
        [StringLength(ResumeReader.MaximumText)]
        public string? CvText { get; set; }
        public int ShownLimit { get; set; } = PageSize;
    }
}
