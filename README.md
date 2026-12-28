# 🧠 Cerebro.NET — AI Study Companion

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Entity Framework Core](https://img.shields.io/badge/Entity%20Framework-Core%2010.0.16-512BD4?logo=nuget&logoColor=white)](https://learn.microsoft.com/ef/core/)
[![OpenRouter AI](https://img.shields.io/badge/AI%20Engine-OpenRouter%20Free%20Tier-blue)](https://openrouter.ai/)
[![Database](https://img.shields.io/badge/Database-SQL%20Server%20%7C%20SQLite-CC292B?logo=microsoftsqlserver&logoColor=white)](https://www.microsoft.com/sql-server)
[![Tests](https://img.shields.io/badge/Tests-xUnit%20Passing%20(87%2F87)-brightgreen?logo=xunit&logoColor=white)](https://xunit.net/)
[![CI](https://img.shields.io/badge/CI-GitHub%20Actions-blue?logo=githubactions&logoColor=white)](.github/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

**Cerebro.NET** is an intelligent, active-recall study companion built with ASP.NET Core Razor Pages (.NET 10.0) that reads your coursework materials and helps you test comprehension through customized AI-generated assessments and interactive conversational study sessions.

---

## 📸 Screenshots & Architecture

![Cerebro.NET Dashboard](docs/images/cerebro-dashboard.png)

<details>
<summary><strong>Architecture & Routing Diagrams</strong></summary>

![System Context](docs/images/system-context.png)

![Multi-Tier Architecture](docs/images/architecture-overview.png)

![Dual-Model Vision Routing](docs/images/vision-routing.png)

</details>

---

## ✨ Key Features

- 📂 **Multi-Modal Document Ingestion:** Upload up to 5 files simultaneously (`.pdf`, `.docx`, `.txt`, `.png`, `.jpg`, `.jpeg`, `.webp`, `.gif`) with a 10 MB aggregate limit and magic-byte verification, DOCX zip-bomb defenses (500-entry / 25 MB uncompressed caps + DTD-prohibited XML parsing), PDF page/character caps, and filename sanitization.
- 🖼️ **Vision AI Extraction & Model Routing:** Processes diagrams, textbook snapshots, and whiteboard photos with automatic fallback to text-only generation on HTTP 400 vision errors (`meta-llama/llama-3.2-11b-vision-instruct:free` default, configurable via `AiService:VisionModelId`).
- ⚡ **Configurable Practice Quizzes:** Choose question counts (**5, 10, 15, or 25 questions**) and allowlisted difficulty (**Easy, Medium, Hard, Comprehensive**).
- ⚡ **Atomic Persist-on-Success Pipeline:** Calls the AI provider *before* writing to the database so failed AI calls never leave orphan multi-MB `StudyDocuments` rows behind.
- 🔄 **Resilient AI Client:** Exponential backoff with jitter (configurable `MaxRetries` and `TimeoutSeconds`), strict question/option validation, `CorrectOption` normalization (`A`–`D`), prose-wrapped JSON extraction fallback, response disposal, cancellation propagation, and sanitized user-facing error messages.
- ⏱️ **Thread-Safe Rate Limiting:** Singleton per-user rate limiter with separate cooldown buckets for quiz generation (30 s default) and chat (3 s default, returning HTTP `429` + `Retry-After`).
- 🛡️ **Security-Hardened Web Layer:**
  - DOM XSS protections (`textContent` + `createElement` for user messages and filenames; `DOMPurify 3.1.6` + pinned `marked 15.0.12` with verified SHA-384 SRI hashes for AI Markdown).
  - Prompt-injection boundaries placing untrusted study material inside `<study_material>...</study_material>` tags in the `user` role with explicit anti-injection instructions and escaped closing tags.
  - Security headers middleware (`X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy`, and strict `Content-Security-Policy` with zero `'unsafe-inline'` or `'unsafe-eval'`: `script-src 'self' https://cdn.jsdelivr.net; script-src-attr 'none'; style-src 'self' https://cdn.jsdelivr.net https://fonts.googleapis.com; style-src-attr 'none'`). All app scripts and styles live in static files under `wwwroot/js/` and `wwwroot/css/` using unobtrusive `addEventListener` handlers.
  - Anti-forgery CSRF enforcement, hardened Identity policy (min 8 chars + upper/lower/digit, 5-attempt lockout), and `HttpOnly`/`SameSite=Lax`/`Secure` cookies.
  - Centralized `IDocumentAccessService` enforcing strict multi-tenant ownership checks and empty-`userId` guards across documents, quizzes, and attempts.
- 🚀 **Deterministic Server-Side Grading:** Sub-millisecond C# grading with null-safe, case-insensitive matching and valid-question-ID filtering.
- 💬 **Interactive Coursework Chatbot:** Real-time Markdown Q&A over text context with 4,000-character message cap and full `TokenLogs` tracking (prompt + completion tokens).
- 📊 **Performance-Tuned Queries:** `.AsNoTracking()` projections on History and Admin pages (avoiding loading multi-MB `ExtractedText` blobs) backed by composite EF Core indexes (`AddQueryPerformanceIndexes`).
- 🗄️ **Dual Database Support & Health Check:** SQL Server LocalDB by default, or config-selectable `Database:Provider = "Sqlite"` for Linux/macOS/CI demos, plus a `/health` database connectivity endpoint.
- 👤 **Background Guest Cleanup:** Periodic `BackgroundService` deleting stale anonymous guest accounts older than 7 days via FK-safe `ExecuteDeleteAsync()` bulk deletes without loading blobs into RAM.
- 🖨️ **Print / PDF Worksheet Engine:** Dedicated `@media print` styling for clean, printable practice worksheets.
- 🧪 **87 Automated Unit, Integration & E2E Tests:** Covers AI generation, chat, prompt boundaries, upload security, rate limiting, concurrency, ownership/IDOR, CSP/HTML audits, and full `WebApplicationFactory<Program>` + loopback mock OpenRouter HTTP server flows on SQLite (zero live or paid API calls).

---

## 🛠️ Modular Service Architecture

```text
Cerebro/
├── Middleware/
│   └── SecurityHeadersMiddleware.cs   # CSP, X-Frame-Options, nosniff, Referrer- & Permissions-Policy
├── Options/
│   └── AiServiceOptions.cs            # Validated IOptions<AiServiceOptions> (ValidateOnStart)
├── Services/
│   ├── ParsedDocumentBundle.cs        # Parsed upload/paste DTO
│   ├── DocumentParserService.cs       # Magic-byte checks, DOCX zip-bomb guard, PDF/XML limits
│   ├── AiPromptBuilder.cs             # Difficulty allowlist & <study_material> prompt isolation
│   ├── AiQuizService.cs               # Quiz + chat client, exponential backoff + jitter, strict validation
│   ├── GradingService.cs              # Null-safe deterministic MCQ grader
│   ├── QuizRateLimitService.cs        # Thread-safe singleton limiter (quizgen + chat buckets)
│   ├── ICurrentUserService.cs         # Session guest isolation & DbUpdateException race guard
│   ├── DocumentAccessService.cs       # Multi-tenant ownership & IDOR guard
│   ├── GuestCleanupService.cs         # BackgroundService for 7-day guest retention
│   └── DatabaseHealthCheck.cs         # /health database connectivity check
└── Pages/                             # Razor Pages UI & handlers
```

---

## 🛠️ Technical Stack

| Layer | Technology | Purpose |
| :--- | :--- | :--- |
| **Backend** | ASP.NET Core Razor Pages (.NET 10.0) | N-Tier web app with `TreatWarningsAsErrors` & `AnalysisLevel=latest` |
| **Database & ORM** | EF Core 10.0.16 (`SqlServer` \| `Sqlite`) | 3NF relational model, migrations, and composite query indexes |
| **Identity & Auth** | ASP.NET Core Identity 10.0.16 | Role-based auth, lockout, cookie hardening, CSRF protection |
| **AI Inference** | OpenRouter API (`openrouter/free`) | Text & Vision LLM orchestration with fallback |
| **Document Parsers** | `PdfPig` 0.1.9, `System.IO.Compression` | Safe PDF, DOCX, TXT, and image ingestion |
| **Frontend** | Bootstrap 5.3, `marked@15.0.12`, `DOMPurify@3.1.6` | Responsive UI with SRI-pinned, XSS-sanitized Markdown |
| **Testing & CI** | xUnit 2.9.3, Moq, `Mvc.Testing`, Coverlet, GitHub Actions | 87 unit, integration & E2E tests (mock OpenRouter server), format check, vulnerability audit, coverage |

---

## 🚀 Quick Start Guide

### Prerequisites
- [.NET 10.0 SDK](https://dotnet.microsoft.com/download) (10.0.x)
- SQL Server LocalDB (Windows) **or** use SQLite demo mode (`Database:Provider = "Sqlite"`) on Linux/macOS
- A free API key from [OpenRouter](https://openrouter.ai/keys)

### Option A — SQL Server LocalDB (Default)

```bash
git clone https://github.com/karthik5366/Cerebro.git
cd Cerebro

# Configure secrets (never commit real keys to appsettings.json)
dotnet user-secrets set "AiService:ApiKey" "your_openrouter_api_key_here"
dotnet user-secrets set "AdminSeed:Password" "YourStrongPassword1"

dotnet run
```

### Option B — SQLite Demo Mode (Cross-Platform)

```bash
# PowerShell
$env:Database__Provider="Sqlite"
$env:ConnectionStrings__SqliteConnection="Data Source=cerebro.db"
$env:AiService__ApiKey="your_openrouter_api_key_here"
dotnet run

# Bash / macOS / Linux
Database__Provider=Sqlite \
ConnectionStrings__SqliteConnection="Data Source=cerebro.db" \
AiService__ApiKey="your_openrouter_api_key_here" \
dotnet run
```

### Environment Variables & Configuration

See [`appsettings.example.json`](appsettings.example.json) for all supported keys:

| Key / Env Var | Default | Description |
| :--- | :--- | :--- |
| `Database__Provider` | `SqlServer` | `SqlServer` or `Sqlite` |
| `ConnectionStrings__DefaultConnection` | LocalDB `CerebroDb_v2` | SQL Server connection string |
| `ConnectionStrings__SqliteConnection` | `Data Source=cerebro.db` | SQLite connection string |
| `AdminSeed__Email` | `admin@cerebro.local` | Seeded admin email |
| `AdminSeed__Password` | Dev-only `Admin@123` | Required in non-Development environments |
| `AiService__ApiKey` | Placeholder | OpenRouter API key |
| `AiService__Endpoint` | `https://openrouter.ai/api/v1/chat/completions` | Chat completions endpoint URL |
| `AiService__Referer` | `https://localhost:7286` | `HTTP-Referer` header sent to OpenRouter |
| `AiService__ModelId` | `openrouter/free` | Primary text model |
| `AiService__VisionModelId` | `meta-llama/llama-3.2-11b-vision-instruct:free` | Vision fallback model |
| `AiService__TimeoutSeconds` | `60` | Per-attempt AI timeout (5–300 s) |
| `AiService__MaxRetries` | `1` | Retry attempts on transient failures (0–5) |
| `AiService__QuizCooldownSeconds` | `30` | Per-user quiz generation cooldown |
| `AiService__ChatCooldownSeconds` | `3` | Per-user chat message cooldown |

---

## 🔑 Default Credentials (Development Only)

| Role | Email | Password | Access Privileges |
| :--- | :--- | :--- | :--- |
| **Administrator** | `admin@cerebro.local` | `Admin@123` *(or configured secret)* | Full access + Admin token metrics |
| **Student** | Self-registered email | Min 8 chars, upper, lower, digit | Studio, quizzes, chat, history |
| **Guest** | Anonymous | N/A | Session-isolated sandbox (7-day retention) |

---

## 🧪 Verification & Test Suite

```bash
# Release build (warnings as errors)
dotnet build Cerebro.slnx --configuration Release

# Full test suite with XPlat code coverage (87/87 passing in ~7s; uses local mock OpenRouter server)
dotnet test Cerebro.Tests/Cerebro.Tests.csproj --configuration Release --collect:"XPlat Code Coverage"

# Verify formatting & zero vulnerable packages
dotnet format Cerebro.slnx --verify-no-changes
dotnet list Cerebro.slnx package --vulnerable --include-transitive
```

| Test Class | Tests | Focus |
| :--- | :---: | :--- |
| `AiQuizServiceTests` | 16 | JSON extraction, strict count/option validation, exponential backoff, 401/429, vision fallback, prompt sanitization |
| `DocumentParserSecurityTests` | 12 | Magic-byte spoofing, DOCX zip-bomb entry/size caps, corrupt archives, path traversal, UTF-8 paste cap |
| `IntegrationTests` | 11 | `WebApplicationFactory<Program>` on SQLite: `/health`, strict CSP header & rendered HTML audit, Admin RBAC, CSRF, IDOR, History projection |
| `TruncateSafelyTests` | 8 | Sentence-boundary truncation, hard-cut fallback, markdown fence & prose-wrapped JSON extraction |
| `EndToEndFlowTests` | 7 | Full HTTP wire E2E via loopback Kestrel mock OpenRouter server (no paid/live API calls): auth/lockout/RBAC, uploads, quiz retry/atomicity/vision fallback, grading/anti-cheat review/history SQL projection, chat prompt boundary/429/400/502, IDOR, static JS/CSS MIME checks |
| `QuizRateLimitServiceTests` | 7 | Thread-safe concurrency, `>= 60s` remaining math, independent `quizgen`/`chat` buckets |
| `ChatWithNotesTests` | 6 | Missing key, multimodal prefix strip, `<study_material>` delimiter escaping, 401/429, usage tokens |
| `GradingServiceTests` | 5 | Full/zero/partial scoring, case-insensitivity, null safety |
| `OwnershipAccessTests` | 5 | Cross-user isolation & empty-`userId` guards |
| `MultimodalParserTests` | 4 | Valid PNG magic bytes, hybrid text+image parsing, text-cap trailing image handling |
| `DocumentParserTests` | 3 | Empty list, disallowed extension, short paste |
| `CurrentUserServiceTests` | 2 | Read-only anonymous GET (no guest DB row) & concurrent guest creation race |
| `GuestCleanupServiceTests` | 1 | 7-day stale guest cleanup retention via bulk delete |

**Coverage:** `90.92%` line coverage (`1312/1443`) and `74.78%` branch coverage (`593/793`) across application code (excluding generated EF Core migrations). Total line coverage including generated migration files is `37.65%` (`1312/3485`).

> **Note:** Automated tests never call the live OpenRouter API; `EndToEndFlowTests` spins up an in-process loopback Kestrel mock server on `127.0.0.1:0`. Live AI quiz generation and chat still require a configured `AiService:ApiKey`.

---

## 🛠️ Troubleshooting

- **Missing API key error:** Set `AiService:ApiKey` via `dotnet user-secrets` or `AiService__ApiKey` environment variable (real keys are never committed).
- **Running without SQL Server LocalDB:** Set `Database__Provider=Sqlite` (Option B above).
- **Production startup fails on `AdminSeed:Password`:** In non-Development environments, `AdminSeed:Password` must be explicitly provided via environment variables or user secrets.
- **0-warning build / format failures:** Run `dotnet format Cerebro.slnx` before pushing.

---

## 📄 License

This project is open-source under the [MIT License](LICENSE).
