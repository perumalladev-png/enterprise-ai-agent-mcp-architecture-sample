# AI Agent + MCP Sample (end-to-end)

A small, self-contained sample of an **AI agent that calls backend APIs through MCP tools**, with
**schema validation**, **JWT auth + RBAC**, **OpenAPI/Swagger**, a **mock external API**, and
**docker-compose**. Data is read from JSON files; commented EF Core code shows the database version.

## Architecture

```
 End user ──▶ Chat UI ──▶ ┌──────── Unified AI Agent Framework ────────┐ ──▶ Auth & Access ──▶ Backend Services Cluster
                          │  SKILL.md          (agent skill/playbook)  │     JWT · RBAC ·        Domain APIs: /records,
                          │  mcp-tools.yaml    (MCP tool definitions)  │     rate limit ·        /compute, /workflow
                          │  openapi.json      (API contract)          │     audit log           Compute · async workers ·
                          └────────────────────────────────────────────┘                         integration adapter · data
```

### The three agent-framework artifacts (as in the diagram)

| Diagram box | File | What it is |
|---|---|---|
| **Agent Skills (SKILL.md)** | [agent/skills/pricing-assistant/SKILL.md](agent/skills/pricing-assistant/SKILL.md) | Workflow playbook, allowed tools, guardrails (`max_discount_percent`), output tone |
| **MCP Definitions** | [mcp-server/mcp-tools.yaml](mcp-server/mcp-tools.yaml) | Every tool the agent can call: description, `inputSchema` (JSON Schema), the API operation it `calls`, and the `requiredPermission` |
| **OpenAPI / Swagger JSON** | [backend-api/openapi/openapi.json](backend-api/openapi/openapi.json) | Single source of truth for the backend HTTP API: endpoints, payload schemas, Bearer auth |

How they fit together: **SKILL.md** decides *which* tool to use → **mcp-tools.yaml** defines *how* to call it
(validated arguments) → **openapi.json** defines the exact HTTP request the tool makes. Each tool in
`mcp-tools.yaml` links to its operation in `openapi.json`, e.g. `compute_quote` → `POST /compute/quote`.

Both files are **generated from code**, so they always match what runs:

| File | Generated from | Regenerate |
|---|---|---|
| `mcp-tools.yaml` | `@mcp.tool()` functions in [mcp-server/server.py](mcp-server/server.py) (docstring → description, type hints + `Field(...)` → `inputSchema`) | `cd mcp-server; python export_tools.py` (also fails if a tool points to an endpoint missing from `openapi.json`) |
| `openapi.json` | Minimal API endpoints + `.Produces<T>()` in [backend-api/Program.cs](backend-api/Program.cs) (Swashbuckle) | Backend running: `curl http://localhost:5000/swagger/v1/swagger.json -o backend-api/openapi/openapi.json` |

Live versions: MCP `tools/list` at http://localhost:8100/mcp (shown by the agent at http://localhost:8000/api/tools);
Swagger UI at http://localhost:5000/swagger. The OpenAPI doc is also exposed as MCP resource `openapi://backend`.

### Rest of the diagram

| Diagram box                         | Where in this sample |
|-------------------------------------|----------------------|
| End user / Chatbot interface        | [agent/static/index.html](agent/static/index.html) |
| Agent reasoning                     | [agent/app/planner.py](agent/app/planner.py) – keyword planner; swap for an LLM call |
| Schema validation                   | Pydantic (agent API) → JSON Schema check of tool args ([agent/app/mcp_client.py](agent/app/mcp_client.py)) → MCP pydantic → backend DataAnnotations |
| Auth & access security layer        | [backend-api/Security](backend-api/Security) – JWT, RBAC permission filter, rate limiting, audit log |
| Domain REST APIs                    | [backend-api/Program.cs](backend-api/Program.cs) – `/records`, `/compute/quote`, `/workflow` |
| Computation engine / async workers  | `/compute/quote` pricing rules; `WorkflowWorker` background queue |
| Integration adapter                 | `convert_currency` tool → [mock-external-api](mock-external-api/main.py) |
| Data store                          | [backend-api/SampleData](backend-api/SampleData) JSON; EF Core version in [Data/EfRecordRepository.cs](backend-api/Data/EfRecordRepository.cs) |

## RBAC sample data

| User  | Group     | Permissions |
|-------|-----------|-------------|
| alice | Admins    | `*` (all) |
| mark  | Managers  | records.read, quote.compute, workflow.start, workflow.read |
| sam   | SalesReps | records.read, quote.compute, workflow.read |
| vera  | Viewers   | records.read |

Files: [users.json](backend-api/SampleData/users.json), [groups.json](backend-api/SampleData/groups.json),
[permissions.json](backend-api/SampleData/permissions.json). Permissions are resolved per request, not baked into the token.

## Run

**Docker:** `docker compose up --build` → open http://localhost:8000

**Locally** (Python 3.12 + .NET 8), one terminal each:

```powershell
cd backend-api;       dotnet run --urls http://localhost:5000
cd mock-external-api; pip install -r requirements.txt; uvicorn main:app --port 8200
cd mcp-server;        pip install -r requirements.txt; python server.py
cd agent;             pip install -r requirements.txt; uvicorn app.main:app --port 8000
```

Swagger UI: http://localhost:5000/swagger

## Demo script

| Log in as | Say                            | What it shows |
|-----------|--------------------------------|---------------|
| vera      | `list hardware records`        | Happy path: Chat → Skill → MCP → API → JSON data |
| vera      | `quote P-100 qty 2`            | **RBAC**: 403 – missing `quote.compute` |
| sam       | `quote P-100 qty 12 with 10%`  | Computation engine + volume rule |
| sam       | `quote P-100 qty 5000`         | **Schema validation**: rejected before any call (quantity ≤ 1000) |
| sam       | `quote P-200 qty 2 with 40%`   | **Skill guardrail**: discount > 30% needs approval |
| sam       | `start approval for P-200`     | RBAC: SalesReps can't start workflows |
| mark      | `start approval for P-200`     | Async worker; then `status WF-…` shows Completed |
| any       | `convert 1499 USD to INR`      | Integration adapter → mock external API |

## Notes

- Login is **demo-only** (username, no password). In production, use your identity provider (OAuth2/OIDC).
- `JWT_SIGNING_KEY` comes from the environment; if unset, a random per-process key is generated.
- The planner is deterministic so the demo runs offline. To use an LLM, pass `SKILL.md` as the system
  prompt and the MCP tool schemas as tools – validation and execution stay the same.
