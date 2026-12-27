# 🧠 Cerebro.NET — AI Study Companion

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Entity Framework Core](https://img.shields.io/badge/Entity%20Framework-Core%20Migrations-512BD4?logo=nuget&logoColor=white)](https://learn.microsoft.com/ef/core/)
[![OpenRouter AI](https://img.shields.io/badge/AI%20Engine-OpenRouter%20Free%20Tier-blue)](https://openrouter.ai/)
[![Database](https://img.shields.io/badge/Database-SQL%20Server%20LocalDB-CC292B?logo=microsoftsqlserver&logoColor=white)](https://www.microsoft.com/sql-server)
[![Tests](https://img.shields.io/badge/Tests-xUnit%20Passing%20(32%2F32)-brightgreen?logo=xunit&logoColor=white)](https://xunit.net/)
[![CI](https://img.shields.io/badge/CI-GitHub%20Actions-blue?logo=githubactions&logoColor=white)](.github/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

**Cerebro.NET** is an intelligent, active-recall study companion that reads your coursework materials and helps you test your comprehension through customized AI-generated assessments and interactive conversational study sessions.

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

- 📂 **Multi-Modal Document Ingestion:** Upload up to 5 files simultaneously (`.pdf`, `.docx`, `.txt`, `.png`, `.jpg`, `.jpeg`, `.webp`, `.gif`) with a 10 MB aggregate size limit across all files, or paste raw lecture notes (10 MB UTF-8 cap on pasted notes).
- 🖼️ **Vision AI Extraction & Model Routing:** Directly processes diagrams, textbook snapshots, and whiteboard photos with automatic vision fallback (`meta-llama/llama-3.2-11b-vision-instruct:free` by default, configurable via `AiService:VisionModelId`).
- ⚡ **Configurable Practice Quizzes:** Select question counts (**5, 10, 15, or 25 questions**) and difficulty (**Easy, Medium, Hard, Comprehensive**).
- ⏱️ **Rate Limiting & Abuse Prevention:** Per-user 30-second in-memory cooldown on quiz generation only (not chat; per-process) preventing API spamming and excessive token consumption.
- 🛡️ **IDOR-Safe Document Access:** Centralized `IDocumentAccessService` ensuring multi-tenant isolation and complete cross-account security for all documents, quizzes, and attempts.
- 🚀 **Deterministic Server-Side Grading:** Sub-millisecond grading in pure C# (zero token overhead on submission) with case-insensitive matching and pedagogical explanations.
- 💬 **Interactive Coursework Chatbot:** Real-time markdown Q&A, structured summaries, and analogy explanations. Chat is text-context based: stored multimodal images are omitted on follow-up chat.
- 🛡️ **Anti-Cheating Study Hub:** History review mode highlights mistakes only while hiding answer keys and explanations to encourage authentic retakes.
- 🖨️ **Print / PDF Worksheet Engine:** Dedicated `@media print` engine that formats assessments into clean, printable test sheets with one click.
- 🔒 **Role-Based Access Control (RBAC):** Admin panel protected by `[Authorize(Roles = "Admin")]` with token consumption metrics and custom 403 Access Denied handling.
- 👤 **Session-Isolated Guest Sandboxes & Auto-Cleanup:** Clean temporary trial workspaces for anonymous users with automatic deletion of guest data older than 7 days.
- ⚠️ **Production-Ready Error Handling:** Global exception handling middleware (`/Error`) capturing unique `RequestId`s and logging unhandled exceptions.
- 🧪 **32 Automated Unit & Integration Tests:** xUnit test coverage verifying AI generation and image-fallback handling, rate limiting, document parsing, IDOR authorization, and grading logic (26 original capstone tests + 6 added regression tests).

---

## 🛠️ Technical Stack

| Layer | Technology | Purpose |
| :--- | :--- | :--- |
| **Backend Framework** | ASP.NET Core Razor Pages (.NET 10.0) | Monolithic N-Tier Web API & Server-Rendered UI |
| **Database & ORM** | Entity Framework Core 10.0.16 + SQL Server LocalDB | 3NF relational persistence with automated EF Migrations |
| **Authentication & Auth** | ASP.NET Core Identity 10.0.16 | Cookie auth, role management, password hashing, and IDOR isolation |
| **AI Inference** | OpenRouter Free Router (`openrouter/free`) | Zero-cost LLM orchestration (LLaMA 3.3, Mistral, Vision fallback) |
| **Document Parsers** | `PdfPig`, `System.IO.Compression` (OpenXML) | Server-side text parsing for PDFs, Word `.docx`, and text notes |
| **Frontend Styling** | Bootstrap 5.3 + Plus Jakarta Sans + `marked.js` | Responsive UI with client-side Markdown rendering and print layouts |
| **Quality Assurance** | xUnit 2.9.3 (runner 2.8.2) + Microsoft.NET.Test.Sdk 17.14.1 + coverlet.collector 6.0.4 + Moq + SQLite In-Memory (EF Core 10.0.16) | Automated domain logic, parser guardrail, and security tests; run in GitHub Actions CI (`.github/workflows/ci.yml`) on push/PR to `main` |

---

## 🚀 Quick Start Guide

### Prerequisites
- [.NET 10.0 SDK](https://dotnet.microsoft.com/download) (10.0.x)
- SQL Server LocalDB (Windows) — or override `ConnectionStrings:DefaultConnection` with your own SQL Server connection string
- [Visual Studio 2022 / 2026](https://visualstudio.microsoft.com/) or VS Code / JetBrains Rider
- A free API key from [OpenRouter](https://openrouter.ai/keys) (Instant free signup, no credit card required)

### Installation & Setup

1. **Clone the Repository:**
   ```bash
   git clone https://github.com/karthik5366/Cerebro.git
   cd Cerebro
   ```

2. **Configure User Secrets:**
   ```bash
   # Set your OpenRouter API Key
   dotnet user-secrets set "AiService:ApiKey" "your_openrouter_api_key_here"

   # Optional: Configure Admin Password (defaults to dev fallback Admin@123 in Development)
   dotnet user-secrets set "AdminSeed:Password" "YourStrongPasswordHere"
   ```

3. **Install EF Core Tool (if not already installed):**
   ```bash
   dotnet tool install --global dotnet-ef
   ```

4. **Run Database Migrations & Launch App:**
   ```bash
   dotnet run
   ```
   *`MigrateAsync()` will automatically apply EF Core migrations, create the database schema, seed the SuperAdmin account, and clean up stale guests.*

5. **Access Application:**
   Open your browser at `http://localhost:5210` or `https://localhost:7286`.

6. **Run Automated Test Suite:**
   ```bash
   dotnet test Cerebro.Tests/Cerebro.Tests.csproj
   ```

---

## 🔑 Default Credentials

| Role | Email | Password | Access Privileges |
| :--- | :--- | :--- | :--- |
| **Administrator** | `admin@cerebro.local` | `Admin@123` *(or secret)* | Full Platform Access + Admin Token Metrics |
| **Student** | Any self-registered email | Custom | Study Studio, Quizzes, Chatbot, Score History |
| **Guest** | Anonymous | N/A | Session-isolated temporary sandbox (7-day retention) |

---

## 🗄️ Database Architecture (3NF Relational Model)

```text
AspNetUsers (Identity)
  ├── 1:M ──> StudyDocuments (Uploaded / Pasted Course Materials)
  │             └── 1:M ──> Quizzes (Generated Assessments)
  │                           ├── 1:M ──> Questions (MCQ Options, Keys, Explanations)
  │                           └── 1:M ──> QuizAttempts (Student Scores & Timestamped Answers)
  └── 1:M ──> TokenLogs (Audit & Token Consumption Logging)
```

---

## 🧪 Test Coverage Matrix (32 Automated Tests)

32 tests total: the original 26 capstone tests plus 6 added regression tests. The suite in `Cerebro.Tests` validates all core domain logic, security boundaries, and edge cases, and runs in GitHub Actions CI on push/PR to `main`:

### 1. `AiQuizServiceTests` (8 Tests)
- `GenerateQuiz_Success_ReturnsQuizTokensAndModel` — Validates successful JSON response parsing, token tracking, and model attribution.
- `GenerateQuiz_MarkdownFences_StrippedAndParsed` — Validates robust extraction even when LLM wraps JSON in markdown fences.
- `GenerateQuiz_RateLimit429_RetriesOnceAndSucceeds` — Validates exponential backoff and retry behavior on HTTP 429.
- `GenerateQuiz_Unauthorized401_FailsFastWithoutRetry` — Validates instant failure on invalid API keys without wasteful retries.
- `GenerateQuiz_InsufficientQuestions_FailsAfterRetry` — Validates retry and error reporting when LLM produces too few questions.
- `GenerateQuiz_MalformedJson_FailsGracefullyNoCrash` — Validates safe error handling when response is corrupt or non-JSON.
- `GenerateQuiz_WithImages_UsesVisionFallbackModel` — Validates automatic switching to vision-capable model when images are uploaded.
- `GenerateQuiz_WithImagesHttp400_FallsBackToTextOnlyAndSucceeds` *(added regression test)* — Validates that an HTTP 400 on the image/vision request clears images and retries text-only successfully.

### 2. `TruncateSafelyTests` (7 Tests)
- `ShortText_ReturnedUnchanged` — Ensures text within context limits is untouched.
- `LongText_TruncatedAtSentenceBoundary_WithMarker` — Ensures 25k char limit truncation snaps cleanly to sentence boundaries with warning markers.
- `NoPunctuation_FallsBackToHardCut` — Verifies graceful hard truncation fallback for continuous unpunctuated streams.
- `StripMarkdownFences_HandlesAllVariants` *(4 parameterized test cases)* — Verifies stripping of ````json`, ````, plain strings, and empty strings.

### 3. `MultimodalParserTests` (3 Tests)
- `ParseFiles_TextPlusImage_PreservesBoth` — Confirms text and image extraction integrity in hybrid document uploads.
- `ParseFiles_ThreeImages_AllPreserved` — Confirms multi-image base64 conversion and preservation.
- `ParseFiles_TextOnly_HasNoImages` — Verifies correct fallback to text/plain content type.

### 4. `GradingServiceTests` (4 Tests)
- `Grade_AllCorrectAnswers_Returns100Percent` — Verifies perfect score calculation.
- `Grade_AllIncorrectAnswers_ReturnsZeroPercent` — Verifies zero score calculation.
- `Grade_PartialSubmissions_CalculatesCorrectly` — Verifies partial scoring calculation.
- `Grade_LowercaseSubmission_MatchesUppercaseKey` — Verifies case-insensitive answer evaluation (`a` vs `A`).

### 5. `OwnershipAccessTests` (3 Tests)
- `OtherUsersDocument_IsNotVisible` — Verifies in-memory SQLite IDOR protection for user study documents.
- `OtherUsersQuiz_IsNotVisible` — Verifies in-memory SQLite IDOR protection for user quizzes.
- `OtherUsersAttempt_IsNotVisible` *(added regression test)* — Verifies in-memory SQLite IDOR protection for user quiz attempts.

### 6. `QuizRateLimitServiceTests` (4 Tests) *(added regression tests)*
- `TryAcquire_FirstAcquire_Allowed` — First quiz generation for a user is allowed.
- `TryAcquire_SecondWithinCooldown_BlockedWithMessage` — A second attempt within the cooldown is blocked with a wait message.
- `TryAcquire_DifferentUser_Allowed` — The cooldown is per-user; a different user is allowed immediately.
- `TryAcquire_AllowedAgainAfterCooldown` — Generation is allowed again after the (test-shortened) cooldown elapses.

### 7. `DocumentParserTests` (3 Tests)
- `ParseFiles_NullOrEmptyList_ReturnsError` — Guardrail for empty upload submissions.
- `ParseFiles_InvalidExtension_RejectsFile` — Security check against unapproved file extensions.
- `ParsePastedText_TooShort_ReturnsError` — Guardrail against insufficient notes input.

---

## 📄 License

This project is open-source under the [MIT License](LICENSE).
