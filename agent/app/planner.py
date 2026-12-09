"""Turns a user message into a tool call.

This is a deterministic, keyword-based stand-in for the LLM so the sample runs offline.
To use a real LLM, replace `plan()` with a model call that receives:
  - system prompt  = skill.instructions (SKILL.md)
  - tools          = the MCP tool schemas (name, description, inputSchema)
and returns {tool, arguments}. Everything after planning (schema validation, MCP call,
backend auth/RBAC) stays exactly the same.
"""
import re
from dataclasses import dataclass, field

from .skills import Skill

ID = re.compile(r"\bP-\d{3}\b", re.I)
WF_ID = re.compile(r"\bWF-[0-9a-f]{8}\b", re.I)
QTY = re.compile(r"\b(?:qty|quantity|x)\s*(\d+)\b|\b(\d+)\s*(?:units?|pcs|x)\b", re.I)
PCT = re.compile(r"(\d+(?:\.\d+)?)\s*%")
AMOUNT = re.compile(r"\b(\d+(?:\.\d+)?)\b")
CCY = re.compile(r"\b(USD|EUR|GBP|INR|JPY)\b", re.I)
CATEGORY = re.compile(r"\b(hardware|software|service)\b", re.I)


@dataclass
class Plan:
    tool: str | None = None
    arguments: dict = field(default_factory=dict)
    reply: str | None = None  # set when the agent answers without calling a tool
    reason: str = ""


HELP = ("Try: 'who am I', 'list hardware records', 'show P-100', 'quote P-100 qty 12 with 10%', "
        "'start approval for P-100', 'status WF-xxxxxxxx', 'convert 1499 USD to INR'.")


def plan(message: str, skill: Skill) -> Plan:
    m = message.lower()
    pid = (ID.search(message) or [None])[0]
    pid = pid.upper() if pid else None

    if "who am i" in m or "permission" in m or "whoami" in m:
        return Plan("whoami", {}, reason="user asked about identity/permissions")

    if wf := WF_ID.search(message):
        return Plan("get_workflow_status", {"workflow_id": wf[0]}, reason="workflow id found")

    if pid and any(w in m for w in ("approv", "workflow", "fulfil")):
        wf_type = "fulfillment" if "fulfil" in m else "approval"
        return Plan("start_workflow", {"type": wf_type, "record_id": pid, "note": message[:200]},
                    reason=f"start {wf_type} workflow")

    if pid and any(w in m for w in ("quote", "price", "cost")):
        qty_match = QTY.search(message)
        qty = int(next(g for g in qty_match.groups() if g)) if qty_match else 1
        pct_match = PCT.search(message)
        discount = float(pct_match[1]) if pct_match else 0.0
        # Skill guardrail (from SKILL.md front matter) enforced before any tool call.
        if discount > skill.max_discount_percent:
            return Plan(reply=(f"Discounts above {skill.max_discount_percent:g}% need approval. "
                               f"Say 'start approval for {pid}' to request it."),
                        reason="blocked by skill guardrail max_discount_percent")
        return Plan("compute_quote", {"product_id": pid, "quantity": qty, "discount_percent": discount},
                    reason="pricing request")

    if "convert" in m or len(CCY.findall(message)) >= 2:
        codes = [c.upper() for c in CCY.findall(message)] or ["USD", "EUR"]
        amount = next((float(a) for a in AMOUNT.findall(message)), 1.0)
        return Plan("convert_currency", {"amount": amount, "from_currency": codes[0],
                                         "to_currency": codes[1] if len(codes) > 1 else "EUR"},
                    reason="currency conversion via external API")

    if pid:
        return Plan("get_record", {"record_id": pid}, reason="record id found")

    if any(w in m for w in ("list", "show", "record", "product", "catalog")):
        args = {}
        if cat := CATEGORY.search(message):
            args["category"] = cat[1].capitalize()
        return Plan("list_records", args, reason="list request")

    return Plan(reply=HELP, reason="no matching intent")
