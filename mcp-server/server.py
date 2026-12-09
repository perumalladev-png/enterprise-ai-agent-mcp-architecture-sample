"""Minimal MCP server exposing backend APIs (and one external API) as agent tools.

- Tool input schemas are generated from the type hints + pydantic Field constraints below,
  and published to the agent via MCP `tools/list`.
- The caller's JWT (Authorization header) is passed through to the backend, so the backend's
  auth & RBAC layer decides what each user can do (zero-trust: the MCP server holds no privileges).

Run: python server.py   ->  http://localhost:8100/mcp  (streamable HTTP)
"""
import os
from typing import Annotated, Literal

import httpx
from mcp.server.fastmcp import Context, FastMCP
from mcp.server.fastmcp.exceptions import ToolError
from pydantic import Field

BACKEND_URL = os.getenv("BACKEND_URL", "http://localhost:5000")
EXTERNAL_API_URL = os.getenv("EXTERNAL_API_URL", "http://localhost:8200")

mcp = FastMCP(
    "sample-tools",
    host=os.getenv("MCP_HOST", "0.0.0.0"),
    port=int(os.getenv("MCP_PORT", "8100")),
    stateless_http=True,
    json_response=True,
)

ProductId = Annotated[str, Field(pattern=r"^P-\d{3}$", description="Record/product id, e.g. P-100")]


def _auth_header(ctx: Context) -> dict[str, str]:
    request = ctx.request_context.request
    token = request.headers.get("authorization") if request else None
    if not token:
        raise ToolError("Missing Authorization header - user must be logged in.")
    return {"Authorization": token}


async def _backend(ctx: Context, method: str, path: str, **kwargs) -> dict | list:
    async with httpx.AsyncClient(base_url=BACKEND_URL, timeout=10) as client:
        resp = await client.request(method, path, headers=_auth_header(ctx), **kwargs)
    if resp.status_code >= 400:
        try:
            body = resp.json()
            detail = body.get("detail") or body.get("title") or body.get("errors") or resp.text
        except ValueError:
            detail = resp.text or resp.reason_phrase
        raise ToolError(f"Backend {resp.status_code}: {detail}")
    return resp.json()


@mcp.tool()
async def whoami(ctx: Context) -> dict:
    """Return the logged-in user, their groups and RBAC permissions."""
    return await _backend(ctx, "GET", "/me")


@mcp.tool()
async def list_records(
    ctx: Context,
    category: Annotated[Literal["Hardware", "Software", "Service"] | None, Field(description="Filter by category")] = None,
    search: Annotated[str | None, Field(max_length=50, description="Text to search in the name")] = None,
) -> dict:
    """List records (products) from the backend. Requires permission records.read."""
    params = {k: v for k, v in {"category": category, "search": search}.items() if v}
    return {"records": await _backend(ctx, "GET", "/records", params=params)}


@mcp.tool()
async def get_record(ctx: Context, record_id: ProductId) -> dict:
    """Get one record by id. Requires permission records.read."""
    return await _backend(ctx, "GET", f"/records/{record_id}")


@mcp.tool()
async def compute_quote(
    ctx: Context,
    product_id: ProductId,
    quantity: Annotated[int, Field(ge=1, le=1000)],
    discount_percent: Annotated[float, Field(ge=0, le=50)] = 0,
) -> dict:
    """Price a product via the computation engine. Requires permission quote.compute."""
    body = {"productId": product_id, "quantity": quantity, "discountPercent": discount_percent}
    return await _backend(ctx, "POST", "/compute/quote", json=body)


@mcp.tool()
async def start_workflow(
    ctx: Context,
    type: Literal["approval", "fulfillment"],
    record_id: ProductId,
    note: Annotated[str | None, Field(max_length=200)] = None,
) -> dict:
    """Start an async workflow (handled by backend task workers). Requires permission workflow.start."""
    return await _backend(ctx, "POST", "/workflow", json={"type": type, "recordId": record_id, "note": note})


@mcp.tool()
async def get_workflow_status(
    ctx: Context, workflow_id: Annotated[str, Field(pattern=r"^WF-[0-9a-f]{8}$")]
) -> dict:
    """Get the status of a workflow. Requires permission workflow.read."""
    return await _backend(ctx, "GET", f"/workflow/{workflow_id}")


@mcp.tool()
async def convert_currency(
    amount: Annotated[float, Field(gt=0, le=10_000_000)],
    from_currency: Annotated[str, Field(pattern="^[A-Z]{3}$")] = "USD",
    to_currency: Annotated[str, Field(pattern="^[A-Z]{3}$")] = "EUR",
) -> dict:
    """Convert an amount using the (mock) external FX API - an integration adapter example."""
    async with httpx.AsyncClient(base_url=EXTERNAL_API_URL, timeout=10) as client:
        resp = await client.get("/rates", params={"base": from_currency, "target": to_currency})
    if resp.status_code >= 400:
        raise ToolError(f"External API {resp.status_code}: {resp.json().get('detail', resp.text)}")
    rate = resp.json()
    return {"amount": amount, "from": from_currency, "to": to_currency, "rate": rate["rate"],
            "converted": round(amount * rate["rate"], 2), "as_of": rate["as_of"], "source": rate["source"]}


@mcp.resource("openapi://backend", mime_type="application/json")
async def backend_openapi() -> str:
    """The backend OpenAPI (Swagger) document - single source of truth for the API contract."""
    async with httpx.AsyncClient(base_url=BACKEND_URL, timeout=10) as client:
        resp = await client.get("/swagger/v1/swagger.json")
    resp.raise_for_status()
    return resp.text


if __name__ == "__main__":
    mcp.run(transport="streamable-http")
