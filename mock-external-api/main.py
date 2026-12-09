"""Mock external API (stands in for a third-party service, e.g. an FX-rate provider).

Run: uvicorn main:app --port 8200
"""
from datetime import datetime, timezone
from typing import Annotated

from fastapi import FastAPI, HTTPException, Query
from pydantic import BaseModel

app = FastAPI(title="Mock External FX API", version="1.0")

# Fixed sample rates relative to USD.
RATES_PER_USD = {"USD": 1.0, "EUR": 0.92, "GBP": 0.79, "INR": 83.2, "JPY": 151.4}

Currency = Annotated[str, Query(pattern="^[A-Z]{3}$")]


class RateResponse(BaseModel):
    base: str
    target: str
    rate: float
    as_of: str
    source: str = "mock-external-api"


@app.get("/health")
def health() -> dict:
    return {"status": "ok"}


@app.get("/rates", response_model=RateResponse)
def get_rate(base: Currency = "USD", target: Currency = "EUR") -> RateResponse:
    if base not in RATES_PER_USD or target not in RATES_PER_USD:
        raise HTTPException(404, f"Supported currencies: {', '.join(RATES_PER_USD)}")
    rate = RATES_PER_USD[target] / RATES_PER_USD[base]
    return RateResponse(base=base, target=target, rate=round(rate, 6),
                        as_of=datetime.now(timezone.utc).isoformat(timespec="seconds"))
