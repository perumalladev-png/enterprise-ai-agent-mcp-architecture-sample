"""AI agent: FastAPI app that serves the chat UI and orchestrates Skill -> Plan -> Schema check -> MCP tool.

Run: uvicorn app.main:app --port 8000
"""
import logging
import os
from pathlib import Path

import httpx
from fastapi import FastAPI, Header, HTTPException
from fastapi.responses import FileResponse

from .formatting import format_reply
from .mcp_client import McpGateway
from .planner import plan
from .schemas import ChatRequest, ChatResponse, LoginRequest, LoginResponse, ToolInfo, TraceStep
from .skills import load_skill

BASE = Path(__file__).resolve().parent.parent
BACKEND_URL = os.getenv("BACKEND_URL", "http://localhost:5000")
MCP_URL = os.getenv("MCP_URL", "http://localhost:8100/mcp")

log = logging.getLogger("agent")
app = FastAPI(title="Sample AI Agent (MCP client)", version="1.0")
skill = load_skill(BASE / "skills" / "pricing-assistant" / "SKILL.md")
gateway = McpGateway(MCP_URL)


def _bearer(authorization: str | None) -> str:
    if not authorization or not authorization.lower().startswith("bearer "):
        raise HTTPException(401, "Login first (missing bearer token).")
    return authorization.split(" ", 1)[1]


@app.get("/", include_in_schema=False)
def chat_ui() -> FileResponse:
    return FileResponse(BASE / "static" / "index.html")


@app.get("/api/health")
def health() -> dict:
    return {"status": "ok", "skill": skill.name}


@app.post("/api/login", response_model=LoginResponse)
async def login(req: LoginRequest) -> LoginResponse:
    """Demo login: exchanges a username for a JWT from the backend auth endpoint."""
    async with httpx.AsyncClient(base_url=BACKEND_URL, timeout=10) as client:
        resp = await client.post("/auth/token", json={"username": req.username})
    if resp.status_code != 200:
        raise HTTPException(401, "Unknown user")
    body = resp.json()
    return LoginResponse(access_token=body["accessToken"], username=body["username"],
                         groups=body["groups"], permissions=body["permissions"])


@app.get("/api/skill")
def get_skill() -> dict:
    return {"name": skill.name, "description": skill.description, "allowed_tools": skill.allowed_tools,
            "max_discount_percent": skill.max_discount_percent, "instructions": skill.instructions}


@app.get("/api/tools", response_model=list[ToolInfo])
async def list_tools() -> list[ToolInfo]:
    tools = await gateway.list_tools()
    return [ToolInfo(name=t.name, description=t.description, input_schema=t.inputSchema)
            for t in tools.values() if t.name in skill.allowed_tools]


@app.post("/api/chat", response_model=ChatResponse)
async def chat(req: ChatRequest, authorization: str | None = Header(default=None)) -> ChatResponse:
    token = _bearer(authorization)
    trace = [TraceStep(stage="auth", ok=True, detail="Bearer token present (validated by backend)"),
             TraceStep(stage="skill", ok=True, detail=f"Loaded skill '{skill.name}'")]

    # 1. Reasoning: message -> tool + arguments (governed by SKILL.md)
    p = plan(req.message, skill)
    trace.append(TraceStep(stage="plan", ok=p.tool is not None, detail=p.reason))
    if p.tool is None:
        return ChatResponse(reply=p.reply or "", trace=trace)

    # 2. Tool must exist on the MCP server and be allowed by the skill
    tools = await gateway.list_tools()
    tool = tools.get(p.tool)
    if tool is None or p.tool not in skill.allowed_tools:
        trace.append(TraceStep(stage="schema", ok=False, detail=f"Tool '{p.tool}' not available"))
        return ChatResponse(reply=f"Tool '{p.tool}' is not available.", tool=p.tool, trace=trace)

    # 3. Schema validation against the tool's published JSON schema
    errors = gateway.validate(tool, p.arguments)
    trace.append(TraceStep(stage="schema", ok=not errors, detail="; ".join(errors) or "Arguments match inputSchema"))
    if errors:
        return ChatResponse(reply="Request rejected by schema validation:\n- " + "\n- ".join(errors),
                            tool=p.tool, arguments=p.arguments, trace=trace)

    # 4. Call the MCP tool (token forwarded -> backend enforces JWT + RBAC)
    try:
        ok, data = await gateway.call(token, p.tool, p.arguments)
    except Exception:
        log.exception("MCP call failed for tool %s", p.tool)
        trace.append(TraceStep(stage="mcp", ok=False, detail="MCP server unreachable"))
        return ChatResponse(reply="The tool service is unavailable right now.", tool=p.tool,
                            arguments=p.arguments, trace=trace)

    trace.append(TraceStep(stage="mcp", ok=ok, detail=f"{p.tool} -> {'ok' if ok else data}"))
    reply = format_reply(p.tool, data) if ok else f"Sorry, that failed: {data}"
    return ChatResponse(reply=reply, tool=p.tool, arguments=p.arguments, result=data if ok else None, trace=trace)
