using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Xml;
using JobRadar.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace JobRadar.Pages;

[RequestSizeLimit(4 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 3 * 1024 * 1024, MemoryBufferThreshold = 3 * 1024 * 1024)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class IndexModel(JobFeeds feeds) : PageModel
{
    private const int PageSize = 12;

    [BindProperty]
    public SearchInput Search { get; set; } = new();

    [BindProperty]
    public IFormFile? Resume { get; set; }

    public IReadOnlyList<JobRecommendation> Results { get; private set; } = [];
    public IReadOnlyList<FeedSnapshot> Sources { get; private set; } = [];
    public IReadOnlyList<string> Profile { get; private set; } = [];
    public int ResultCount { get; private set; }
    public int ShownLimit { get; private set; } = PageSize;
    public bool ProfileOpen { get; private set; }
    public bool HasFilters => Profile.Count != 0 || !string.IsNullOrWhiteSpace(Search.Keywords) ||
        !string.IsNullOrEmpty(Search.Country) || !string.IsNullOrEmpty(Search.Role) ||
        !string.IsNullOrEmpty(Search.WorkSetup);

    public Task OnGetAsync(CancellationToken cancellationToken) => LoadResultsAsync(cancellationToken);

    public async Task OnPostAsync(bool showMore, CancellationToken cancellationToken)
    {
        ProfileOpen = Resume is not null || !string.IsNullOrWhiteSpace(Search.CvText) || !string.IsNullOrWhiteSpace(Search.Skills);
        ValidateFilters();
        if (!ModelState.IsValid)
        {
            return;
        }

        var manualSkills = JobExtractor.ReadSkillNames(Search.Skills);
        if (manualSkills.Length > 30 || manualSkills.Any(skill => skill.Length > 60))
        {
            ModelState.AddModelError("Search.Skills", "Enter up to 30 skills, with up to 60 characters per skill.");
            return;
        }

        var resumeText = "";
        if (Resume is not null)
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

        var cvSkills = JobExtractor.ReadKnownSkills($"{Search.CvText}\n{resumeText}");
        if (ProfileOpen && manualSkills.Length == 0 && cvSkills.Length == 0)
        {
            ModelState.AddModelError("Search.Skills", "No skills were recognized. Enter your skills manually or use a CV with selectable text.");
            return;
        }

        Profile = manualSkills.Concat(cvSkills)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToArray();
        Search.Skills = string.Join(", ", Profile);
        Search.CvText = null;
        Resume = null;
        ModelState.Clear();
        ShownLimit = showMore ? Math.Clamp(Search.ShownLimit, PageSize, 600) + PageSize : PageSize;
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
        var listings = Sources.SelectMany(source => source.Jobs);
        var matches = JobMatcher.Find(listings, Search.Keywords, Search.Country, Search.Role, Search.WorkSetup, Profile);
        ResultCount = matches.Length;
        Results = matches.Take(ShownLimit).ToArray();
    }

    public sealed class SearchInput
    {
        [StringLength(120)]
        public string? Keywords { get; set; }
        public string? Country { get; set; }
        public string? Role { get; set; }
        public string? WorkSetup { get; set; }
        [StringLength(2000)]
        public string? Skills { get; set; }
        [StringLength(ResumeReader.MaximumText)]
        public string? CvText { get; set; }
        public int ShownLimit { get; set; } = PageSize;
    }
}
