<div align="center">

# 🧠 CompanyBrain

**An AI analyst for the whole company. It investigates sales, support and internal documents with tools, explains *why* numbers changed, writes the weekly executive brief and plugs into any agent through MCP.**

[![CI](https://github.com/LuuucasDev/CompanyBrain/actions/workflows/ci.yml/badge.svg)](https://github.com/LuuucasDev/CompanyBrain/actions/workflows/ci.yml)
![.NET](https://img.shields.io/badge/.NET-10_LTS-512BD4?logo=dotnet)
![Claude](https://img.shields.io/badge/AI-Claude_(Anthropic)-D97757)
![MCP](https://img.shields.io/badge/MCP-server-000000)
![Agents](https://img.shields.io/badge/agentic-tool_calling-6E40C9)
![License](https://img.shields.io/badge/license-MIT-blue)

</div>

---

## The idea

Managers ask questions that cross silos: *"Why did sales drop in March?"* The answer lives in three places at once: the **revenue data** (where it dropped), the **support tickets** (what customers complained about) and a **postmortem document** (what actually broke). Today someone spends a day stitching that together.

CompanyBrain does it in seconds, and shows its work:

```http
POST /api/v1/ask
{ "question": "Why did sales drop in March?" }
```

```text
The biggest change in March was in the South region (-17.8% vs February, adjusted for days).

- Revenue South: R$ 213,887 vs R$ 260,085 expected.
- Support in South: 75 Payments tickets, mostly "Customers cannot pay with PIX at checkout".
- Explanation: Between March 9 and March 20, 2026, PIX payments for merchants in the South region
  failed intermittently because our partner acquirer, PagSul, had a capacity problem in their PIX gateway.
  (Postmortem: PIX outage at partner acquirer › Summary)

steps: compare_revenue → compare_revenue → get_ticket_stats → search_documents
```

*(Real output of the offline demo planner on the bundled dataset. With an API key, Claude plans the investigation itself.)*

## ✨ What it does

| Capability | How |
|---|---|
| 🔎 **Ask anything** | A **tool-calling agent** (Claude + `FunctionInvokingChatClient`) chooses and chains business tools until it can answer, then cites figures and documents |
| 🧾 **Auditable answers** | Every tool call, its arguments and a preview of its result are returned with the answer |
| 📊 **Weekly executive brief** | A background job **detects anomalies statistically** (revenue drops by region, ticket spikes, churn risk), links each to the documents that explain it, and Claude writes the brief |
| 🔌 **MCP server** | The same tools are exposed through the **Model Context Protocol** at `/mcp`: use them from Claude Desktop, Claude Code, IDEs or other agents |
| 🛡️ **Safe by design** | The model never writes SQL or touches data directly; it can only call **read-only, typed, validated** functions |

## 🏗️ Architecture

```mermaid
flowchart LR
    subgraph Clients
        U([Manager / Web UI])
        D([Claude Desktop · Claude Code · other agents])
    end

    U -->|POST /api/v1/ask| AG
    U -->|GET /insights/weekly| IN
    D -->|MCP · streamable HTTP /mcp| MCP

    subgraph CompanyBrain
        AG[Agent<br/>Claude + function calling<br/>max 8 iterations]
        IN[InsightsService<br/>statistical detection]
        JOB[[Weekly job<br/>PeriodicTimer]]
        MCP[MCP server<br/>read-only tools]
        T{{BusinessTools<br/>typed, validated, read-only}}
        BW[Brief writer<br/>Claude structured output]
    end

    AG --> T
    MCP --> T
    JOB --> IN --> T
    IN --> BW
    T --> S[(Sales)]
    T --> K[(Support tickets)]
    T --> DOC[(Documents<br/>BM25 index)]
```

### The tools

| Tool | Purpose |
|---|---|
| `compare_revenue` | Where did revenue change? Two periods, grouped by region / plan / channel, normalised by number of days |
| `get_revenue` | Revenue and orders by month, week, region, plan or channel |
| `get_ticket_stats` | Support volume by category / region / week with the most common subject |
| `get_customers_at_risk` | Churn signals: order volume down >40% vs the 90-day average, or 3+ tickets in 30 days |
| `search_documents` | Postmortems, pricing notes, plans and playbooks: the *why* behind the numbers |
| `get_dataset_info` | Available date range and dimensions, so the agent never guesses |

Tools are plain C# methods with `[Description]` attributes. `AIFunctionFactory` turns them into JSON-schema'd functions for Claude, and `[McpServerTool]` exposes them via MCP. One implementation serves both channels.

### Design decisions

- **Detect with statistics, narrate with the LLM.** Anomalies are found deterministically (reproducible, testable, cheap). Claude only explains them, so it can't hallucinate an incident that didn't happen.
- **Provider-agnostic.** Everything depends on `Microsoft.Extensions.AI` (`IChatClient`). The official Anthropic SDK plugs in with `AsIChatClient()`.
- **Works offline.** Without an API key, a deterministic planner runs the same multi-step investigation and a template writes the brief. Anyone can clone and run it.

## 📦 The demo company

A deterministic, generated dataset for **Northwind Pay** (Jan–Jun 2026): 300 merchants in 5 regions, ~29k orders and ~750 support tickets, plus 4 internal documents. Two real stories are hidden in it, and the documents explain them:

1. **March 9–20:** a PIX outage at the South region's acquirer: South revenue −50% that week, and Payments tickets +580%.
2. **April 1:** Basic plan price +20%: Basic order volume falls (revenue holds thanks to the higher price), Billing tickets double, and every customer flagged as a churn risk at the end of April is on the Basic plan.

Questions to try: *"Why did sales drop in March?"*, *"Which customers are at risk of churn?"*, *"How were support tickets in April?"*.

## 🚀 Run it

```bash
git clone https://github.com/LuuucasDev/CompanyBrain.git && cd CompanyBrain
ANTHROPIC_API_KEY=sk-ant-... docker compose up --build     # or without the key for the offline demo
```

API reference (Scalar): **http://localhost:8080**

### Connect Claude Desktop (MCP)

```json
{
  "mcpServers": {
    "company-brain": { "type": "http", "url": "http://localhost:8080/mcp" }
  }
}
```

Then ask Claude Desktop: *"Using company-brain, compare revenue by region between February and March and explain the biggest drop."*

## 📡 API

| Method | Route | Description |
|---|---|---|
| `POST` | `/api/v1/ask` | Ask the agent. Returns answer + every tool step |
| `GET` | `/api/v1/insights/weekly?date=yyyy-MM-dd` | Executive report for the week containing the date |
| `GET` | `/api/v1/insights/latest` | Report produced by the weekly background job |
| `GET` | `/api/v1/tools` | Tool names, descriptions and JSON schemas |
| `POST` | `/mcp` | Model Context Protocol endpoint (streamable HTTP, stateless) |

## 🧪 Tests

`dotnet test`: 13 tests covering the dataset's determinism, each tool (including argument validation), anomaly detection on the outage week, no false alarms on a quiet week, the agent's multi-step investigation, extraction of tool steps from a function-calling transcript, the agent toolset's JSON schemas, the HTTP API and the MCP `tools/list` handshake.

## 🛠️ Tech stack

**.NET 10 (LTS)** · ASP.NET Core Minimal APIs · **Anthropic C# SDK** · **Microsoft.Extensions.AI** (function invocation, structured output, OpenTelemetry) · **Model Context Protocol C# SDK** · BM25 · BackgroundService · Rate limiting · xUnit v3 · Docker · GitHub Actions

## 🗺️ Roadmap

- [ ] Connectors for real sources (PostgreSQL/warehouse, Zendesk, Google Drive) behind the same tool interface
- [ ] Send the weekly brief to Slack / email
- [ ] Per-user permissions on tools (finance vs support data)
- [ ] Agent evals: a labeled set of questions with expected tool paths and facts

## 📄 License

MIT. See [LICENSE](LICENSE).

---

<div align="center">
Built by <a href="https://github.com/LuuucasDev">Lucas Alves</a> · Back-end engineer (C#/.NET, Python)
</div>
