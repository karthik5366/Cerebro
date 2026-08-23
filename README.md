\# 🧠 Cerebro.NET — Multi-Modal AI Study Companion



\[!\[.NET](https://img.shields.io/badge/.NET-8.0%20%2F%2010.0-512BD4?logo=dotnet\&logoColor=white)](https://dotnet.microsoft.com/)

\[!\[Entity Framework Core](https://img.shields.io/badge/Entity%20Framework-Core%20SQL%20Server-512BD4?logo=nuget\&logoColor=white)](https://learn.microsoft.com/ef/core/)

\[!\[OpenRouter AI](https://img.shields.io/badge/AI%20Engine-OpenRouter%20Free%20Tier-blue)](https://openrouter.ai/)

\[!\[Database](https://img.shields.io/badge/Database-SQL%20Server%20LocalDB-CC292B?logo=microsoftsqlserver\&logoColor=white)](https://www.microsoft.com/sql-server)

\[!\[Tests](https://img.shields.io/badge/Tests-xUnit%20Passing%20(6%2F6)-brightgreen?logo=xunit\&logoColor=white)](https://xunit.net/)

\[!\[License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)



\*\*Cerebro.NET\*\* is an intelligent, active-recall study companion that reads your coursework materials and helps you test your comprehension through customized AI-generated assessments and interactive conversational study sessions.



\---



\## ✨ Key Features



\- 📂 \*\*Multi-Modal Document Ingestion:\*\* Upload up to 5 files simultaneously (`.pdf`, `.docx`, `.txt`, `.png`, `.jpg`, `.webp`) or paste raw lecture notes ($\\le$ 10 MB total).

\- 🖼️ \*\*Vision AI Extraction:\*\* Directly processes diagrams, textbook snapshots, lecture slides, and whiteboard photos using multimodal Vision LLMs.

\- ⚡ \*\*Configurable Practice Quizzes:\*\* Select question counts (\*\*5, 10, 15, or 25 questions\*\*) and difficulty (\*\*Easy, Medium, Hard, Comprehensive\*\*).

\- 🚀 \*\*Deterministic Server-Side Grading:\*\* Sub-millisecond grading in pure C# (zero token overhead on submission) with green/red visual indicators and conceptual explanations.

\- 💬 \*\*Interactive Coursework Chatbot:\*\* Real-time markdown Q\&A, bulleted summaries, and analogy explanations with instant thinking/typing animations.

\- 🛡️ \*\*Anti-Cheating Study Hub:\*\* History review mode highlights mistakes only while hiding answer keys and explanations to encourage authentic retakes.

\- 🖨️ \*\*Print / PDF Worksheet Engine:\*\* Dedicated `@media print` engine that formats assessments into clean, printable test sheets with one click.

\- 🔒 \*\*Role-Based Access Control (RBAC):\*\* Admin panel protected by `\[Authorize(Roles = "Admin")]` with token analytics and a custom 403 Access Denied security screen.

\- 👤 \*\*Session-Isolated Guest Sandboxes:\*\* Clean temporary trial workspaces for anonymous users with zero cross-account data leakage.

\- 🧪 \*\*Automated Test Suite:\*\* Companion xUnit test suite validating domain grading logic and parser security guardrails.



\---



\## 🛠️ Technical Stack



| Layer | Technology | Purpose |

| :--- | :--- | :--- |

| \*\*Backend Framework\*\* | ASP.NET Core Razor Pages (.NET 8 / 10) | Monolithic N-Tier Web API \& Server-Rendered UI |

| \*\*Database \& ORM\*\* | Entity Framework Core + SQL Server LocalDB | 3NF relational data persistence and LINQ queries |

| \*\*Authentication\*\* | ASP.NET Core Identity | Cookie auth, role management, and password hashing |

| \*\*AI Inference\*\* | OpenRouter Free Router (`openrouter/free`) | Zero-cost LLM orchestration (LLaMA 3.3, Gemini, Mistral) |

| \*\*Document Parsers\*\* | `PdfPig`, `System.IO.Compression` (OpenXML) | Server-side text parsing for PDFs, Word `.docx`, and text |

| \*\*Frontend Styling\*\* | Bootstrap 5.3 + Plus Jakarta Sans + `marked.js` | Responsive SaaS design with client-side Markdown rendering |

| \*\*Quality Assurance\*\* | xUnit + Moq | Automated unit testing and assertions in Test Explorer |



\---



\## 🚀 Quick Start Guide



\### Prerequisites

\- \[.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or \[.NET 10.0 SDK](https://dotnet.microsoft.com/download)

\- \[Visual Studio 2022 / 2026](https://visualstudio.microsoft.com/) or VS Code

\- A free API key from \[OpenRouter](https://openrouter.ai/keys) (Instant free signup, no credit card required)



\### Installation \& Execution:



1\. \*\*Clone the Repository:\*\*

&#x20;  ```bash

&#x20;  git clone https://github.com/karthik5366/Cerebro.git

&#x20;  cd Cerebro



&#x20;   Set Your Free OpenRouter API Key:

&#x20;   code Bash



&#x20;   dotnet user-secrets set "AiService:ApiKey" "your\_openrouter\_api\_key\_here"



&#x20;   Run the Web Application:

&#x20;   code Bash



&#x20;   dotnet run



&#x20;   Open your browser at http://localhost:5000 or https://localhost:7286.



&#x20;   Run the Automated Tests:

&#x20;   code Bash



&#x20;   dotnet test ..\\Cerebro.Tests\\Cerebro.Tests.csproj



🔑 Default Credentials

Role	Email	Password	Access Privileges

Administrator	admin@cerebro.local	Admin@123	Full Platform Access + Admin Token Metrics

Student	Any self-registered email	Custom	Study Studio, Quizzes, Chatbot, Score History

Guest	Anonymous	N/A	Session-isolated temporary sandbox

🗄️ Database Architecture (3NF Relational Model)

code Text



AspNetUsers (Identity)

&#x20; ├── 1:M ──> StudyDocuments (Uploaded / Pasted Course Materials)

&#x20; │             └── 1:M ──> Quizzes (Generated Assessments)

&#x20; │                           ├── 1:M ──> Questions (MCQ Options, Keys, Explanations)

&#x20; │                           └── 1:M ──> QuizAttempts (Student Scores \& Timestamped Answers)

&#x20; └── 1:M ──> TokenLogs (Admin Audit \& Token Consumption Logging)



🧪 Test Coverage Matrix



The companion Cerebro.Tests project includes 6 automated test cases:



&#x20;   Grade\_AllCorrectAnswers\_Returns100Percent



&#x20;   Grade\_AllIncorrectAnswers\_ReturnsZeroPercent



&#x20;   Grade\_PartialSubmissions\_CalculatesCorrectly



&#x20;   ParseFiles\_NullOrEmptyList\_ReturnsError



&#x20;   ParseFiles\_InvalidExtension\_RejectsFile



&#x20;   ParsePastedText\_TooShort\_ReturnsError



📄 License



This project is open-source under the MIT License.

