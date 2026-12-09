"""Formats tool results into short chat replies (the 'output tone' from SKILL.md)."""
from typing import Any


def _money(v: float, ccy: str = "USD") -> str:
    return f"{v:,.2f} {ccy}"


def format_reply(tool: str, data: Any) -> str:
    if tool == "whoami":
        return (f"You are {data.get('displayName')} ({data.get('username')}). "
                f"Groups: {', '.join(data.get('groups') or [])}. "
                f"Permissions: {', '.join(data.get('permissions') or [])}.")
    if tool == "list_records":
        rows = data.get("records", [])
        lines = [f"- {r['id']} {r['name']} ({r['category']}) - {_money(r['unitPrice'], r['currency'])}, "
                 f"{r['inStock']} in stock" for r in rows]
        return f"Found {len(rows)} record(s):\n" + "\n".join(lines)
    if tool == "get_record":
        return (f"{data['id']} {data['name']} ({data['category']}) - "
                f"{_money(data['unitPrice'], data['currency'])}, {data['inStock']} in stock")
    if tool == "compute_quote":
        c = data["currency"]
        return (f"Quote: {data['quantity']} x {data['productName']} @ {_money(data['unitPrice'], c)}\n"
                f"Subtotal {_money(data['subtotal'], c)} | Discount {data['discountPercent']:g}% "
                f"(-{_money(data['discountAmount'], c)}) | Tax {_money(data['tax'], c)}\n"
                f"Total {_money(data['total'], c)}\n" + "\n".join(f"- {r}" for r in data["rulesApplied"]))
    if tool in ("start_workflow", "get_workflow_status"):
        return (f"Workflow {data['id']} ({data['type']} for {data['recordId']}) is {data['status']}. "
                f"Ask 'status {data['id']}' to track it.")
    if tool == "convert_currency":
        return (f"{_money(data['amount'], data['from'])} = {_money(data['converted'], data['to'])} "
                f"(rate {data['rate']}, source {data['source']})")
    return str(data)
