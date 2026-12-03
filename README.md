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

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download) (or newer).

```bash
dotnet run --project src/RwaExplorer.Web --urls http://localhost:5080
```

Then open http://localhost:5080.

**The app ships with a pre-filled database** (`src/RwaExplorer.Web/seed/rwaexplorer.seed.db`): real CoinGecko data
collected by the live instance, with its date shown as "Data as of …". On first start it is copied to
`src/RwaExplorer.Web/data/` (the shipped file is never modified). No API key is needed to explore it.

## Refresh the data (optional)

Live refresh needs a CoinGecko API key (a free [Demo key](https://www.coingecko.com/en/api/pricing) works;
wallet balances and market depth need a paid plan).

```bash
export COINGECKO_HACKATHON_API_KEY=your_key      # PowerShell: $env:COINGECKO_HACKATHON_API_KEY = "your_key"
export COINGECKO_HACKATHON_PLAN=Demo             # or Pro for any paid plan

# one-off refresh from the command line (the web server is not started)
dotnet run --project src/RwaExplorer.Web -- sync all          # or: sync catalog | market | history
```

| Job | Fetches | Interval when scheduled | Cost |
|---|---|---|---|
| `catalog` | Issuers, tokenized RWAs and their Solana tokens | 24 h | ~40 calls (1 per issuer + RWA pages), plus 1–5 per new Solana mint; the first run details every RWA once (~1,100) |
| `market` | Onchain supply, price, liquidity, volume + CoinGecko reference prices → valuation & liquidity class | 15 min | 1 per 50 mints + 1 per 250 coins (~36 for the ~1,400 Solana tokens) |
| `history` | 90 days of daily value and counts (coin price history), daily liquidity from our snapshots | 24 h | 1 call per coin per run (90 days the first time, then only the missing days) |

The periodic scheduler is **off by default**. Turn it on with `Sync__Enabled=true` (the live instance does).
Each job records its last success and only runs when due, so restarts cost no API call.
`GET /health` shows the database, the jobs' last runs and their API usage.

**No extrapolation:** charts and indicators only use real data points. A missing day is shown as a gap, never
as zero or an interpolated value; a day where too many tokens lack data is not published.

## Tests

```bash
dotnet test        # unit tests (real CoinGecko payloads as fixtures)
```

## Project layout

| Project | Role |
|---|---|
| `src/RwaExplorer.Core` | Domain model and pure analytics (valuation, liquidity classification, daily series) |
| `src/RwaExplorer.Infrastructure` | CoinGecko API client (throttled, resilient), EF Core + SQLite (migrations), sync jobs |
| `src/RwaExplorer.Web` | ASP.NET Core MVC app + command line (`sync`, `seed export`) |
| `tests/RwaExplorer.Tests` | xUnit tests |

C# is written in an explicit, plain style (no pattern matching, switch expressions or expression-bodied members): see [CODING-STYLE.md](CODING-STYLE.md).

---

Data provided by [CoinGecko](https://www.coingecko.com/en/api).
