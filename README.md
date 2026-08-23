\# 🧠 Cerebro.NET — Multi-Modal AI Study Companion



\[!\[.NET](https://img.shields.io/badge/.NET-8.0%20%7C%209.0-512BD4?logo=dotnet\&logoColor=white)](https://dotnet.microsoft.com/)

\[!\[Entity Framework Core](https://img.shields.io/badge/Entity%20Framework-Core%208.0-512BD4?logo=nuget\&logoColor=white)](https://learn.microsoft.com/ef/core/)

\[!\[OpenRouter AI](https://img.shields.io/badge/AI%20Engine-OpenRouter%20Free%20Tier-blue)](https://openrouter.ai/)

\[!\[Database](https://img.shields.io/badge/Database-SQL%20Server%20LocalDB-CC292B?logo=microsoftsqlserver\&logoColor=white)](https://www.microsoft.com/sql-server)

\[!\[License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)



\*\*Cerebro.NET\*\* is an intelligent, active-recall study companion that reads your coursework materials and helps you test your comprehension through customized AI-generated assessments and interactive conversational study sessions.



\---



\## ✨ Features



\- 📂 \*\*Multi-Modal Document Ingestion:\*\* Upload up to 5 files simultaneously (`.pdf`, `.docx`, `.txt`, `.png`, `.jpg`, `.webp`) or paste raw lecture notes.

\- 🖼️ \*\*Vision AI Extraction:\*\* Reads diagrams, whiteboard photos, textbook snapshots, and slide screenshots via multimodal Vision LLMs.

\- ⚡ \*\*Configurable Practice Quizzes:\*\* Select question counts (\*\*5, 10, 15, or 25 questions\*\*) and difficulty (\*\*Easy, Medium, Hard, Comprehensive\*\*).

\- 🚀 \*\*Instant Auto-Grading:\*\* Sub-millisecond deterministic server-side grading with green/red visual indicators and pedagogical conceptual explanations.

\- 💬 \*\*Interactive Coursework Chatbot:\*\* Ask questions, request bulleted summaries, and explore analogies directly grounded in your uploaded materials.

\- 🛡️ \*\*Anti-Cheating Study Hub:\*\* History review mode highlights mistakes only while hiding answer keys and explanations to encourage authentic retakes.

\- 🖨️ \*\*Print / PDF Worksheet Engine:\*\* Formats exams and study summaries into clean, printable test sheets with one click.

\- 🔒 \*\*Role-Based Access Control (RBAC):\*\* Dedicated single SuperAdmin account (`admin@cerebro.local`) with 403 Access Denied protection for platform token analytics.

\- 🧪 \*\*Automated Testing Suite:\*\* Companion xUnit test project validating domain grading rules and file parsing security.



\---



\## 🛠️ Tech Stack



\- \*\*Backend:\*\* ASP.NET Core Razor Pages (C#)

\- \*\*Database \& ORM:\*\* Entity Framework Core + SQL Server (LocalDB / Express)

\- \*\*Authentication:\*\* ASP.NET Core Identity with password hashing and session cookies

\- \*\*AI Orchestration:\*\* OpenRouter Free Models Router (`openrouter/free` — LLaMA 3.3 70B, Gemini 2.0 Flash, Gemma 2, Mistral)

\- \*\*Document Parsers:\*\* `PdfPig` (PDF), `System.IO.Compression` (Word `.docx` OpenXML), and Base64 Data URI (Images)

\- \*\*Frontend:\*\* Bootstrap 5.3, Plus Jakarta Sans, Bootstrap Icons, `marked.js`

\- \*\*Testing:\*\* xUnit + Moq



\---



\## 🚀 Quick Start Guide



\### Prerequisites

\- \[.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or \[.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

\- \[Visual Studio 2022 / 2026](https://visualstudio.microsoft.com/) (with \*ASP.NET and web development\* workload) or VS Code

\- A free API key from \[OpenRouter](https://openrouter.ai/keys) (Takes 30 seconds, no credit card required)



\### How to Run:



1\. \*\*Clone the Repository:\*\*

&#x20;  ```bash

&#x20;  git clone https://github.com/your-username/Cerebro.git

&#x20;  cd Cerebro


    Set Your Free OpenRouter API Key:
    code Bash

    dotnet user-secrets set "AiService:ApiKey" "your_openrouter_api_key_here"

    Run the Web Application:
    code Bash

    dotnet run --project Cerebro

    Open your browser at http://localhost:5000 or https://localhost:7286.

    Run the Automated Tests:
    code Bash

    dotnet test Cerebro.Tests/Cerebro.Tests.csproj

🔑 Default Credentials
Role	Email	Password	Access Level
Administrator	admin@cerebro.local	Admin@123	Full Access + Admin Token Metrics
Student	Any self-registered email	Custom	Study Studio, Quizzes, Chatbot, History
Guest	Anonymous	N/A	Full testing access without login
🗄️ Database Architecture (3NF Relational Model)
code Text

AspNetUsers (Identity)
  ├── 1:M ──> StudyDocuments (Uploaded / Pasted Material)
  │             └── 1:M ──> Quizzes (Generated Assessments)
  │                           ├── 1:M ──> Questions (MCQ Options, Keys, Explanations)
  │                           └── 1:M ──> QuizAttempts (Student Score Submissions)
  └── 1:M ──> TokenLogs (Admin Audit Logging)


Anyone who forks or clones it can simply run:
code Bash

dotnet user-secrets set "AiService:ApiKey" "sk-or-v1-..."
dotnet run

and the entire app and database will initialize on their compute

📄 License

This project is open-source under the MIT License.