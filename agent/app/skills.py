"""Loads an Agent Skill (SKILL.md): YAML-like front matter + markdown playbook."""
from dataclasses import dataclass, field
from pathlib import Path


@dataclass
class Skill:
    name: str
    description: str
    allowed_tools: list[str]
    max_discount_percent: float
    instructions: str = field(repr=False)


def _parse_value(raw: str):
    raw = raw.strip()
    if raw.startswith("[") and raw.endswith("]"):
        return [v.strip() for v in raw[1:-1].split(",") if v.strip()]
    try:
        return float(raw)
    except ValueError:
        return raw


def load_skill(path: Path) -> Skill:
    text = path.read_text(encoding="utf-8")
    _, front, body = text.split("---", 2)
    meta = {}
    for line in front.strip().splitlines():
        key, _, value = line.partition(":")
        meta[key.strip()] = _parse_value(value)
    return Skill(
        name=meta["name"],
        description=meta["description"],
        allowed_tools=meta["allowed_tools"],
        max_discount_percent=meta["max_discount_percent"],
        instructions=body.strip(),
    )
