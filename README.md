# RWAExplorer

> See what tokenized real-world assets on Solana are really worth — and how much of it you can actually trade.

Built for the **Long Tail** hackathon (CoinGecko API × Superteam), Analytics track.

🚧 Work in progress.

## Planned

- Solana RWA dashboard: tokenized value vs onchain liquidity
- RWA × issuer matrix on Solana
- Liquidity reality check (Tradable / Thin / Illiquid)
- Wallet RWA exposure (connect a Solana wallet or paste an address)
- Solana RWA Pulse: auto-generated, shareable daily report

## Run locally

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download) (or newer) and a CoinGecko API key
(a free [Demo key](https://www.coingecko.com/en/api/pricing) works; wallet and depth features need a paid plan).

```bash
export COINGECKO_HACKATHON_API_KEY=your_key      # PowerShell: $env:COINGECKO_HACKATHON_API_KEY = "your_key"
export COINGECKO_HACKATHON_PLAN=Demo             # or Pro for any paid plan
dotnet run --project src/RwaExplorer.Web --urls http://localhost:5080
```

Then open http://localhost:5080 — `GET /health?api=true` checks the database and CoinGecko connectivity.
Data is cached in a local SQLite file (`src/RwaExplorer.Web/data/`), rebuilt from the API at any time.

```bash
dotnet test        # unit tests (real CoinGecko payloads as fixtures)
```

### Data sync

Background jobs fill the local database. Each job records its last success and only runs when due,
so restarting the app costs no API call.

| Job | Fetches | Every | Cost |
|---|---|---|---|
| `catalog` | Issuers, tokenized RWAs and their Solana tokens | 24 h | ~1 call per RWA (top 50 on a Demo key) |
| `market` | Onchain supply, price, liquidity, volume + CoinGecko reference prices → valuation & liquidity class | 15 min | ~5–8 calls |

The scheduler is off in Development (`Sync:Enabled=false`). Run a job manually:

```bash
export Admin__Token=choose-a-secret
curl -X POST -H "X-Admin-Token: choose-a-secret" http://localhost:5080/admin/sync/catalog
curl -X POST -H "X-Admin-Token: choose-a-secret" http://localhost:5080/admin/sync/market
```

## Project layout

| Project | Role |
|---|---|
| `src/RwaExplorer.Core` | Domain model and pure analytics (valuation, liquidity classification) |
| `src/RwaExplorer.Infrastructure` | CoinGecko API client (throttled, resilient), EF Core + SQLite |
| `src/RwaExplorer.Web` | ASP.NET Core MVC app |
| `tests/RwaExplorer.Tests` | xUnit tests |

---

Data provided by [CoinGecko](https://www.coingecko.com/en/api).
