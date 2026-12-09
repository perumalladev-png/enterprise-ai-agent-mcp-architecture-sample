"""Thin MCP client: lists tools, validates arguments against their JSON schema, calls tools."""
import json
from contextlib import asynccontextmanager
from typing import Any

from jsonschema import Draft202012Validator
from mcp import ClientSession
from mcp.client.streamable_http import streamablehttp_client
from mcp.types import Tool


class McpGateway:
    def __init__(self, url: str):
        self.url = url
        self._tools: dict[str, Tool] | None = None

    @asynccontextmanager
    async def _session(self, token: str | None = None):
        headers = {"Authorization": f"Bearer {token}"} if token else None
        async with streamablehttp_client(self.url, headers=headers) as (read, write, _):
            async with ClientSession(read, write) as session:
                await session.initialize()
                yield session

    async def list_tools(self) -> dict[str, Tool]:
        if self._tools is None:
            async with self._session() as s:
                self._tools = {t.name: t for t in (await s.list_tools()).tools}
        return self._tools

    @staticmethod
    def validate(tool: Tool, arguments: dict[str, Any]) -> list[str]:
        """Schema validation of the planned arguments BEFORE anything is sent."""
        validator = Draft202012Validator(tool.inputSchema)
        return [f"{'/'.join(map(str, e.path)) or 'arguments'}: {e.message}"
                for e in validator.iter_errors(arguments)]

    async def call(self, token: str, name: str, arguments: dict[str, Any]) -> tuple[bool, Any]:
        async with self._session(token) as s:
            result = await s.call_tool(name, arguments)
        text = "".join(c.text for c in result.content if c.type == "text")
        if result.isError:
            return False, text.removeprefix(f"Error executing tool {name}: ")
        if result.structuredContent is not None:
            data = result.structuredContent
            return True, data.get("result", data) if set(data) == {"result"} else data
        try:
            return True, json.loads(text)
        except ValueError:
            return True, text
