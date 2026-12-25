using System.Text;
using System.Text.RegularExpressions;

namespace JobRadar.Services;

public static class JobExtractor
{
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Section = new(
        @"^(?:(?<preferred>preferred(?: qualifications| skills| requirements)?|nice.to.have|bonus(?: points)?|desirable(?: skills)?|a plus|wünschenswert|tercih edilen(?: beceriler)?|artı puan)|(?<required>minimum qualifications|required(?: qualifications| skills| experience)?|must.haves?|what you(?:’|')?ll need|what you bring|qualifications|requirements|anforderungen|dein profil|gerekli(?: beceriler)?|zorunlu(?: beceriler)?|aranan nitelikler)|responsibilities|what you(?:’|')?ll do|about (?:us|the role)|benefits|what we offer|how to apply|deine aufgaben|sorumluluklar|yan haklar)(?=\s*[:–—]|\s*$)", IgnoreCase);
    private static readonly Regex PreferredLine = new(@"\b(?:nice.to.have|a plus|bonus|preferred|a preference|tercihen)\b", IgnoreCase);
    private static readonly Regex RequiredLine = new(@"\b(?:must have|required|minimum|at least|zorunlu)\b", IgnoreCase);
    private static readonly (string Name, Regex Pattern)[] RolePatterns =
    [
        ("Applied AI", new(@"\b(?:applied ai|ai[ /-](?:engineer|developer)|machine learning|ml engineer|llm engineer|generative ai|computer vision|applied scientist|data scientist)\b", IgnoreCase)),
        ("Backend", new(@"\b(?:back[- ]?end|server[- ]side|api engineer)\b|(?:^|\s)(?:\.net|java|golang|php|ruby)\s+(?:developer|engineer|entwickler)\b", IgnoreCase)),
        ("Frontend", new(@"\b(?:front[- ]?end|react developer|ui engineer|angular developer)\b", IgnoreCase)),
        ("Full Stack", new(@"\bfull[- ]?stack\b", IgnoreCase)),
        ("Data & Analytics", new(@"\b(?:data (?:analyst|engineer|architect)|analytics|business intelligence)\b", IgnoreCase)),
        ("DevOps & Cloud", new(@"\b(?:devops|cloud (?:engineer|architect)|platform engineer|site reliability|sre)\b", IgnoreCase)),
        ("QA & Testing", new(@"\b(?:qa|quality assurance|test (?:engineer|automation)|software tester|sdet)\b", IgnoreCase))
    ];

    public static IEnumerable<string> Roles => RolePatterns.Select(role => role.Name);

    private static readonly (string Name, string Pattern)[] Vocabulary =
    [
        ("C#", @"c\#|c sharp"), (".NET", @"\.net(?: core)?|dotnet"), ("ASP.NET Core", @"asp\.?net(?: core)?"),
        ("Python", "python"), ("Java", "java"), ("Kotlin", "kotlin"), ("Go", "golang|(?-i:Go)"),
        ("Rust", "rust"), ("C++", @"c\+\+"), ("TypeScript", "typescript"), ("JavaScript", "javascript"),
        ("SQL", "sql"), ("PostgreSQL", "postgresql|postgres|psql"), ("SQLite", "sqlite"),
        ("SQL Server", "sql server|mssql"), ("MySQL", "mysql"), ("MongoDB", "mongodb"), ("Redis", "redis"),
        ("Docker", "docker"), ("Kubernetes", "kubernetes|k8s"), ("Terraform", "terraform"),
        ("Linux", "linux"), ("Git", "git"), ("GitHub Actions", "github actions"),
        ("CI/CD", @"ci\s*[/&-]\s*cd"), ("Azure", "azure"), ("AWS", "aws|amazon web services"),
        ("GCP", "gcp|google cloud(?: platform)?"), ("REST", "rest(?:ful)?(?: api[s]?)?"), ("GraphQL", "graphql"),
        ("gRPC", "grpc"), ("Kafka", "kafka"), ("RabbitMQ", "rabbitmq"), ("Microservices", "microservices?"),
        ("Entity Framework Core", "entity framework(?: core)?|ef core"), ("Spring Boot", "spring boot"),
        ("Node.js", @"node\.?js"), ("FastAPI", "fastapi"), ("Django", "django"), ("React", @"react(?:\.js|js)?"),
        ("Next.js", @"next\.?js"), ("NestJS", @"nest\.?js"), ("Express.js", @"express\.js|expressjs"),
        ("Flask", "flask"), ("API Development", "api development|web apis|http apis"),
        ("Testing", "unit tests?|unit testing|integration tests?|integration testing|automated testing"),
        ("Machine Learning", "machine learning"), ("Deep Learning", "deep learning"),
        ("PyTorch", "pytorch"), ("TensorFlow", "tensorflow"), ("scikit-learn", "scikit-learn|sklearn"),
        ("Pandas", "pandas"), ("NumPy", "numpy"), ("OpenCV", "opencv"), ("Computer Vision", "computer vision"),
        ("LLMs", "llms?|large language models?"), ("RAG", "rag|retrieval.augmented generation"),
        ("MLOps", "mlops"), ("MLflow", "mlflow"), ("Hugging Face", "hugging face"), ("LangChain", "langchain"),
        ("Model Evaluation", "model evaluation|evaluating models"), ("Prompt Engineering", "prompt engineering"),
        ("Angular", "angular"), ("Vue.js", @"vue(?:\.js)?"), ("Swift", "swift"), ("PHP", "php"), ("Laravel", "laravel"),
        ("Ruby on Rails", "ruby on rails|ror"), ("HTML", "html5?"), ("CSS", "css3?"), ("Figma", "figma"),
        ("UX Research", "ux research|user research"), ("UI Design", "ui design|interface design"),
        ("Power BI", "power bi"), ("Tableau", "tableau"), ("Excel", @"(?:microsoft |ms )?excel"), ("Salesforce", "salesforce"),
        ("Google Analytics", "google analytics|ga4"), ("SEO", "seo|search engine optimization"),
        ("Project Management", "project management"), ("Agile", "agile"), ("Scrum", "scrum"),
        ("Digital Marketing", "digital marketing"), ("Customer Support", "customer support"),
        ("Financial Modeling", "financial model(?:l)?ing"), ("Accounting", "accounting"),
        ("Selenium", "selenium"), ("Playwright", "playwright"), ("Cypress", "cypress"), ("Bash", "bash"),
        ("PowerShell", "powershell"), ("Ansible", "ansible"), ("OpenAI", "openai"), ("Snowflake", "snowflake"),
        ("Spark", "apache spark|pyspark"), ("Databricks", "databricks")
    ];

    private static readonly (string Name, Regex Pattern)[] SkillPatterns = Vocabulary
        .Select(skill => (skill.Name, new Regex($@"(?<![\p{{L}}\p{{N}}.])(?:{skill.Pattern})(?![\p{{L}}\p{{N}}+#])", IgnoreCase)))
        .ToArray();

    public static string RoleFor(string title) =>
        RolePatterns.FirstOrDefault(role => role.Pattern.IsMatch(title)).Name ?? "";

    public static string[] ReadKnownSkills(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormKC);
        return SkillPatterns.Where(skill => skill.Pattern.IsMatch(normalized)).Select(skill => skill.Name).ToArray();
    }

    public static string[] ReadSkillNames(string? text) =>
        (text ?? "").Split([',', '\r', '\n', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(name => Regex.Replace(name.Normalize(NormalizationForm.FormKC), @"\s+", " "))
            .Select(name => SkillPatterns.FirstOrDefault(skill =>
            {
                var match = skill.Pattern.Match(name);
                return match.Success && match.Value.Length == name.Length;
            }).Name ?? name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static bool Mentions(string text, string term) =>
        Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(term)}(?![\p{{L}}\p{{N}}+#])", IgnoreCase);

    public static (string[] Required, string[] Preferred) ExtractSkills(string description)
    {
        var required = new HashSet<string>();
        var preferred = new HashSet<string>();
        var section = "";
        foreach (var original in description.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var line = original.TrimStart(' ', '•', '-', '*', '#');
            var heading = Section.Match(line);
            if (heading.Success)
            {
                section = heading.Groups["preferred"].Success ? "preferred" : heading.Groups["required"].Success ? "required" : "";
                line = line[heading.Length..].TrimStart(' ', ':', '–', '—');
            }

            var destination = section == "preferred" || PreferredLine.IsMatch(line) ? preferred :
                section == "required" || RequiredLine.IsMatch(line) ? required : null;
            if (destination is null)
            {
                continue;
            }

            foreach (var (name, pattern) in SkillPatterns)
            {
                if (pattern.IsMatch(line))
                {
                    destination.Add(name);
                }
            }
        }

        return ([.. required.Order()], [.. preferred.Except(required).Order()]);
    }

}
