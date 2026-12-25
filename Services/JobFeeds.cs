using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JobRadar.Services;

public sealed class JobFeeds(IHttpClientFactory clients, ILogger<JobFeeds> logger)
{
    private static readonly Regex InvisibleHtml = new(@"<(script|style)\b[^>]*>.*?</\1\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex LineBreaks = new(@"</?(?:p|div|li|h[1-6]|br|section|tr)\b[^>]*>",
        RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex Tags = new("""<!--[\s\S]*?-->|<![a-z][^>]*>|</?[a-z][a-z0-9:_-]*(?:\s+(?:[^"'<>]|"[^"]*"|'[^']*')*)?\s*/?>""",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex InlineWhitespace = new(@"[^\S\n]+", RegexOptions.NonBacktracking);
    private readonly Feed[] feeds =
    [
        new("Arbeitnow", "https://www.arbeitnow.com/api/job-board-api", "data", TimeSpan.FromHours(1), ReadArbeitnow),
        new("Arbeitnow additional listings", "https://www.arbeitnow.com/api/job-board-api?page=2", "data", TimeSpan.FromHours(1), ReadArbeitnow),
        new("Arbeitnow older listings", "https://www.arbeitnow.com/api/job-board-api?page=3", "data", TimeSpan.FromHours(1), ReadArbeitnow),
        new("Jobicy", "https://jobicy.com/api/jobs?count=100", "jobs", TimeSpan.FromMinutes(20), ReadJobicy),
        new("Jobicy early-career listings", "https://jobicy.com/api/jobs?count=100&level=entry-level,junior", "jobs", TimeSpan.FromMinutes(20), ReadJobicy),
        new("Remotive", "https://remotive.com/api/remote-jobs", "jobs", TimeSpan.FromHours(6), ReadRemotive)
    ];

    public Task<FeedSnapshot[]> ReadAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(feeds.Select(feed => ReadAsync(feed, cancellationToken)));

    private async Task<FeedSnapshot> ReadAsync(Feed feed, CancellationToken cancellationToken)
    {
        await feed.Gate.WaitAsync(cancellationToken);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (feed.Current is { } current && current.NextAttempt > now)
            {
                return current;
            }

            try
            {
                using var client = clients.CreateClient("JobFeeds");
                using var response = await client.GetAsync(feed.Endpoint, cancellationToken);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                if (!document.RootElement.TryGetProperty(feed.ItemsProperty, out var elements) ||
                    elements.ValueKind != JsonValueKind.Array)
                {
                    throw new JsonException("The response did not contain a listing array.");
                }

                var jobs = elements.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object)
                    .Select(feed.Parse).OfType<JobListing>().ToArray();
                if (jobs.Length == 0 && elements.GetArrayLength() > 0)
                {
                    throw new JsonException("The feed returned entries without usable listing details.");
                }

                feed.Current = new(feed.Name, jobs, now, false, now + feed.Refresh);
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException or IOException or RegexMatchTimeoutException ||
                                              exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "{Source} job feed could not be refreshed.", feed.Name);
                var recent = feed.Current?.UpdatedAt > now.AddDays(-1) ? feed.Current : null;
                var retry = exception is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } ||
                            feed.Refresh >= TimeSpan.FromHours(1) ? feed.Refresh : TimeSpan.FromMinutes(3);
                feed.Current = new(feed.Name, recent?.Jobs ?? [], recent?.UpdatedAt, true, now + retry);
            }

            return feed.Current;
        }
        finally
        {
            feed.Gate.Release();
        }
    }

    private static JobListing? ReadArbeitnow(JsonElement item)
    {
        var link = Link(item, "arbeitnow.com", "arbeitnow.ch", "arbeitnow.co.uk", "arbeitnow.fr", "arbeitnow.nl");
        var market = link?.Host switch
        {
            "www.arbeitnow.ch" or "arbeitnow.ch" => "CH",
            "www.arbeitnow.co.uk" or "arbeitnow.co.uk" => "GB",
            "www.arbeitnow.fr" or "arbeitnow.fr" => "FR",
            "www.arbeitnow.nl" or "arbeitnow.nl" => "NL",
            _ => null
        };
        var remote = item.TryGetProperty("remote", out var value) && value.ValueKind == JsonValueKind.True;
        DateTimeOffset? posted = null;
        if (item.TryGetProperty("created_at", out var created) && created.ValueKind == JsonValueKind.Number &&
            created.TryGetInt64(out var seconds) && seconds is >= 0 and <= 253402300799)
        {
            posted = DateTimeOffset.FromUnixTimeSeconds(seconds);
        }

        return Build("Arbeitnow", link, Text(item, "title"), Text(item, "company_name"), Text(item, "location"),
            Text(item, "description"), Labels(item, "tags"), remote, posted, market, Labels(item, "job_types"));
    }

    private static JobListing? ReadJobicy(JsonElement item)
    {
        if (Date(item, "expiryDate") is { } cutoff && cutoff <= DateTimeOffset.UtcNow)
        {
            return null;
        }
        return Build("Jobicy", Link(item, "jobicy.com"), Text(item, "jobTitle"), Text(item, "companyName"),
            Text(item, "jobGeo"), Text(item, "jobDescription"), Labels(item, "jobIndustry"), true, Date(item, "pubDate"),
            level: Text(item, "jobLevel"));
    }

    private static JobListing? ReadRemotive(JsonElement item) =>
        Build("Remotive", Link(item, "remotive.com"), Text(item, "title"), Text(item, "company_name"),
            Text(item, "candidate_required_location"), Text(item, "description"), Labels(item, "tags"),
            true, Date(item, "publication_date"));

    private static JobListing? Build(string source, Uri? link, string title, string company, string location,
        string html, string tags, bool remote, DateTimeOffset? posted, string? fallbackMarket = null, string level = "")
    {
        title = WebUtility.HtmlDecode(title).Trim();
        if (link is null || title.Length == 0)
        {
            return null;
        }
        location = WebUtility.HtmlDecode(location).Trim();
        var countryCodes = JobCatalog.Locate(location, remote, fallbackMarket);
        var description = PlainText(html);
        var (required, preferred) = JobExtractor.ExtractSkills(description);
        var listedSkills = JobExtractor.ReadKnownSkills($"{title}\n{tags}\n{description}");
        return new(source, link, title, WebUtility.HtmlDecode(company).Trim(), location, remote, posted,
            countryCodes, JobExtractor.RoleFor(title), description, tags, listedSkills, required, preferred,
            JobExperience.FromListing(title, level, description));
    }

    private static string PlainText(string html)
    {
        html = html[..Math.Min(html.Length, 100_000)];
        for (var pass = 0; pass < 3; pass++)
        {
            var decoded = WebUtility.HtmlDecode(html);
            if (decoded == html) break;
            html = decoded;
        }
        var text = InvisibleHtml.Replace(html, "");
        text = Tags.Replace(LineBreaks.Replace(text, "\n"), " ");
        return InlineWhitespace.Replace(text.Replace("\r\n", "\n"), " ").Trim();
    }

    private static Uri? Link(JsonElement item, params string[] domains)
    {
        if (!Uri.TryCreate(Text(item, "url"), UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0)
        {
            return null;
        }
        return domains.Any(domain => uri.Host == domain || uri.Host == $"www.{domain}") ? uri : null;
    }

    private static string Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static string Labels(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array
            ? string.Join(" ", value.EnumerateArray().Where(label => label.ValueKind == JsonValueKind.String).Select(label => label.GetString()))
            : "";

    private static DateTimeOffset? Date(JsonElement item, string key) =>
        DateTimeOffset.TryParse(Text(item, key), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date : null;

    private sealed record Feed(string Name, string Endpoint, string ItemsProperty, TimeSpan Refresh, Func<JsonElement, JobListing?> Parse)
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public FeedSnapshot? Current { get; set; }
    }
}

public sealed record FeedSnapshot(string Name, IReadOnlyList<JobListing> Jobs, DateTimeOffset? UpdatedAt, bool Unavailable,
    DateTimeOffset NextAttempt);

public sealed record JobListing(string Source, Uri Link, string Title, string Company, string Location, bool Remote,
    DateTimeOffset? Posted, IReadOnlySet<string> Markets, string Role, string Description, string Tags, string[] Skills,
    string[] RequiredSkills, string[] PreferredSkills, JobExperience Experience);
