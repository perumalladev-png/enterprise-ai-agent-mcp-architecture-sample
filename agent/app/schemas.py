"""Request/response schemas for the agent API (validated by FastAPI/pydantic)."""
from typing import Any, Literal

from pydantic import BaseModel, Field


class LoginRequest(BaseModel):
    username: str = Field(min_length=2, max_length=50, pattern=r"^[a-zA-Z0-9_.-]+$")


class LoginResponse(BaseModel):
    access_token: str
    username: str
    groups: list[str]
    permissions: list[str]


class ChatRequest(BaseModel):
    message: str = Field(min_length=1, max_length=500)


class TraceStep(BaseModel):
    stage: Literal["skill", "plan", "schema", "mcp", "auth"]
    ok: bool
    detail: str


class ChatResponse(BaseModel):
    reply: str
    tool: str | None = None
    arguments: dict[str, Any] | None = None
    result: Any = None
    trace: list[TraceStep] = []


class ToolInfo(BaseModel):
    name: str
    description: str | None
    input_schema: dict[str, Any]
