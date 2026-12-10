# Role Radar

Role Radar is a C# and ASP.NET Core Razor Pages app that searches current listings from multiple job boards. Use keywords, country, role, and work setup to narrow the results, or match listings against a CV or a list of skills.

## Run locally

Install the .NET 10 SDK. From this directory, run:

```powershell
dotnet run --urls http://127.0.0.1:5291
```

Open [Role Radar](http://127.0.0.1:5291). The app needs internet access to refresh its public job feeds and runs without an API key or a database.

## How it works

- Listings come from [Arbeitnow](https://www.arbeitnow.com/blog/job-board-api), [Jobicy](https://jobicy.com/jobs-rss-feed), and [Remotive](https://remotive.com/remote-jobs/api). Each result links to its source. Results reflect the listings published in those feeds.
- **CV & skills** accepts PDF, DOCX, TXT, pasted CV text, or comma-separated skills. A PDF needs selectable text. CV text and files are processed for the request and are never sent to listing providers or stored by the app.
- Matching uses a rules-based skill vocabulary and ranks overlap with explicit required and preferred skills. The results show the skills that contributed to each recommendation. Check the original posting for eligibility and application details.
