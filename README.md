# RWAExplorer

> See what tokenized real-world assets on Solana are really worth — and how much of it you can actually trade.

**Live app: https://rwaexplorer.online** · **Demo video (2 min): https://youtu.be/X8Y59OWEYHc** · Built for the **Long Tail** hackathon (CoinGecko API × Superteam),
Analytics track.

Tokenized stocks, ETFs and gold are now issued on Solana by several issuers at once, and the headline figure is
always the tokenized value. RWAExplorer puts that figure next to the one a holder needs before buying: how much
onchain DEX liquidity stands behind each token, and which of the competing versions of the same asset can actually
be traded.

On 6 Dec 2026, Solana held **$909.5M** of verified tokenized value but only **$46.9M** of DEX liquidity (5.2%).
Only **75 of 1,436** RWA tokens were deep enough to absorb a trade. 252 RWAs exist in 2 or more versions, and in
98 of the 110 that trade in several versions, one version holds 80% or more of the liquidity.

## What it shows

| | |
|---|---|
| ![Dashboard: tokenized value vs onchain liquidity](docs/screenshots/dashboard.png) | ![RWA page: six versions of gold compared](docs/screenshots/rwa-gold.png) |
| **Dashboard**: the Solana RWA market in value and in liquidity, the most liquid and most traded tokens, and a liquidity reality check of every token. | **RWA page**: every Solana version of one asset side by side, with price vs median, value, DEX liquidity, ±2% depth and liquidity class. |
| ![RWA × issuer matrix](docs/screenshots/matrix.png) | ![Wallet RWA exposure](docs/screenshots/wallet.png) |
| **Matrix**: which issuer tokenizes which asset on Solana, colored by liquidity class, with a star on the most liquid version. | **Wallet**: the RWAs a Solana wallet holds, what they are worth and how easily each position could be sold. |

Also: lists of RWAs, issuers and tokens with filters and sorting, an issuer page, a token page with its live DEX
pools, and a [methodology page](https://rwaexplorer.online/about) that explains every number.

## Run locally

**The app ships with a pre-filled database** (`src/RwaExplorer.Web/seed/rwaexplorer.seed.db`): real CoinGecko data
collected by the live instance, with its date shown as "Data as of …". No API key is needed to explore it.

### With Docker

Requirements: [Docker](https://docs.docker.com/get-docker/) with Compose.

```bash
docker compose up --build
```

Then open http://localhost:8080 (port taken? change `127.0.0.1:8080:8080` in `docker-compose.yml`, e.g. to
`127.0.0.1:18080:8080`). The database lives in the `rwaexplorer-data` volume: on first start the shipped
file is copied there, and it survives container rebuilds. `docker compose down -v` deletes it, so the next start
begins again from the shipped data.

To use your own CoinGecko key, copy [`.env.example`](.env.example) to `.env` next to `docker-compose.yml` and fill
it in; Compose reads it on the next `docker compose up`. A one-off refresh runs in a throwaway container on the same
volume: `docker compose run --rm web sync all`.

### With the .NET SDK

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download) (or newer).

```bash
dotnet run --project src/RwaExplorer.Web --urls http://localhost:5080
```

Then open http://localhost:5080. On first start the shipped database is copied to `src/RwaExplorer.Web/data/`
(the shipped file is never modified).

## How CoinGecko API is used

CoinGecko is the only data source: the RWA catalog, prices, market caps and every onchain Solana figure come from
it. Two scheduled jobs store what they read in SQLite (catalog daily, market hourly), so pages are served from the
database. A visit costs no API call, except a token page's pools, a wallet lookup and, on a live instance, a depth
refresh in the background.

| Endpoint | Used by | What for |
|---|---|---|
| `/rwas/issuers/list` | catalog job | The issuers of tokenized RWAs |
| `/rwas/issuers/{id}` | catalog job | Each issuer's tokens; the app keeps the Solana mints (1,436) |
| `/rwas/markets` | catalog job | All RWAs with their tokenized market cap, to match a new Solana mint to its RWA by name |
| `/rwas/list` | catalog job | Remaining RWA ids, as extra candidates for that match |
| `/rwas/{id}?tokens=true` | catalog job | Confirms the RWA of a new mint and gives its asset type |
| `/onchain/networks/solana/tokens/multi/{addresses}` | market job | Solana supply, DEX price, DEX liquidity and 24 h volume, 50 mints per call |
| `/coins/markets?ids=…` | market job | Reference price of each token's coin, and its global market cap (all chains) to cap the Solana value |
| `/rwas/markets?ids=…` | market job | Aggregated tokenized price of the RWA, the fallback reference price |
| `/rwas/{id}/tickers?depth=true` | `sync depth`; with the scheduler on, an RWA or token page whose depth is over 60 min old | Cost to move each DEX pool's price by ±2% (paid plan) |
| `/onchain/networks/solana/tokens/{mint}/pools` | token page, cached 10 min | The token's DEX pools, live |
| `/onchain/wallets/{address}/balances?networks=solana` | wallet page, kept 60 s in memory | The wallet's token balances (paid plan) |
| `/ping` | `/health?api=true` | Checks that the API is reachable |

Without a paid plan, depth shows "n/a" and the wallet page says it needs one; everything else works with a free
Demo key. The client throttles itself to the plan's rate limit and retries 429 and 5xx responses with backoff.

## How Solana is used

- **Solana is the scope.** Only RWAs with a token on Solana are listed, and every value, liquidity and class is
  about the Solana version: supply minted on Solana, liquidity in Solana DEX pools, volume traded on Solana.
- **Onchain data**, through CoinGecko's onchain API (GeckoTerminal): token supply, DEX price, pools, reserves and
  volume, read by mint address. A token's identity is its mint address, and token pages link to Solscan to check it.
- **Wallet connection** with the [Wallet Standard](https://github.com/wallet-standard/wallet-standard) (Phantom,
  Solflare, Backpack and any compliant wallet), in plain JavaScript. The app only reads the public key: it never asks
  for a signature or a transaction. The app never writes a connected address to the URL, its database or its logs;
  a pasted address goes to the URL so the page can be shared.
- **Wallet balances** of any Solana address, matched by mint to the RWA catalog, give the wallet's RWA exposure and,
  for each position, its share of the pool liquidity ("Position = 4.7% of pool liquidity").

## Methodology

The [methodology page](https://rwaexplorer.online/about) gives the details; the short version:

- **Value** = Solana supply × a reference price: the coin's CoinGecko price, else the RWA's aggregated tokenized
  price, else the onchain DEX price when the token holds at least $5k of liquidity. The value is capped at the coin's
  global market cap (5% tolerance), because the Solana supply can include pre-minted or bridge inventory. Without a
  market cap to check against, the value is **unverified** and left out of every total.
- **Liquidity** = total reserve in US dollars of the token's Solana DEX pools.
- **Liquidity class**, evaluated in this order: *No data* (no DEX pool); *Illiquid* (less than $1k traded in 24 h,
  or less than $5k of liquidity); *Tradable* (at least $50k of liquidity and at least 2% of the verified value);
  otherwise *Thin*.
- **Depth ±2%** = dollars needed to move the price 2% up or down, summed over the token's pools; stale or anomalous
  pools are shown but left out.
- **Deviation vs median**: each version's price against the median price of the asset's Solana versions. A version is
  flagged as an anomaly when its DEX price is more than 20% away from its reference price.
- **No extrapolation**: charts use stored snapshots as they are, and a missing point is a gap, never a zero.

## Limitations

- **Onchain DEX liquidity only.** Issuer mint and redemption, centralized exchanges and other chains are not counted:
  "Illiquid" means hard to sell on a Solana DEX, not impossible to redeem.
- **Values are left out rather than guessed.** Many tokens have no verified value (no global market cap to check
  the supply against, or no price the app trusts); they are listed but excluded from the totals.
- **Versions are compared as quoted.** Some versions of an asset use a different unit (gold per gram instead of per
  ounce), so their deviation vs median shows the unit, not a mispricing.
- **History starts with the app.** Snapshots are taken hourly by the live instance since 3 Dec 2026; there is no
  backfill. The shipped database holds the first days.
- **The liquidity thresholds are a judgment call**, calibrated on this data and applied the same way to every
  token.
- Informational only, not financial advice.

## Refresh the data (optional)

Live refresh needs a CoinGecko API key (a free [Demo key](https://www.coingecko.com/en/api/pricing) works;
wallet balances and market depth need a paid plan).

```bash
export COINGECKO_HACKATHON_API_KEY=your_key      # PowerShell: $env:COINGECKO_HACKATHON_API_KEY = "your_key"
export COINGECKO_HACKATHON_PLAN=Demo             # or Pro for any paid plan

# one-off refresh from the command line (the web server is not started)
dotnet run --project src/RwaExplorer.Web -- sync all          # or: sync catalog | market
dotnet run --project src/RwaExplorer.Web -- sync depth        # ±2% depth, paid plan only
```

**Market depth** (cost to move the price by ±2%) is not a scheduled job. `sync depth` fetches it for every RWA
with at least one Solana token holding $5k of DEX liquidity (`Depth__MinLiquidityUsd`), with 1 or 2 calls per RWA
(about 100 RWAs). Thinner RWAs show "n/a": the cost of a 2% move means nothing there. With the scheduler on, an RWA
or token page also refreshes its depth in the background when it is more than 60 min old.

| Job | Fetches | Interval when scheduled | Cost |
|---|---|---|---|
| `catalog` | Issuers, tokenized RWAs and their Solana tokens | 24 h | ~40 calls (1 per issuer + RWA pages), plus 1–5 per new Solana mint; the first run details every RWA once (~1,100) |
| `market` | Onchain supply, price, liquidity, volume + CoinGecko reference prices → valuation & liquidity class | 1 h | 1 per 50 mints + 1 per 250 coins (~36 for the ~1,400 Solana tokens) |

The periodic scheduler is **off by default**. Turn it on with `Sync__Enabled=true` (the live instance does).
On a development machine, a user secret keeps the setting out of the repository and away from other projects:
`dotnet user-secrets set Sync:Enabled true --project src/RwaExplorer.Web` (read in the Development environment only).
Each job records its last success and only runs when due, so restarts cost no API call.
`GET /health` shows the database, the jobs' last runs and their API usage.

**No extrapolation:** charts and indicators only use real data points. A missing day is shown as a gap, never
as zero or an interpolated value; a day where too many tokens lack data is not published.

## Self-hosting

The live instance runs on an Ubuntu 24.04 server behind Nginx, as a hardened systemd service (dedicated user,
read-only release folder, writable data folder only). Everything is in [`deploy/`](deploy/):

| File | Role |
|---|---|
| `setup-server.sh` | One-time, re-runnable setup: .NET 10 runtime, `rwaexplorer` user, secrets file, systemd unit, Let's Encrypt certificate, Nginx site, daily SQLite backup |
| `deploy.ps1` | Runs the tests, publishes, uploads a release; the server switches to it, checks `/health` and rolls back on failure |
| `rwaexplorer.service`, `nginx/rwaexplorer.conf` | systemd unit and Nginx site (TLS, gzip, per-IP rate limit) |

```powershell
$env:RWAEXPLORER_SERVER = "root@your-server"
./deploy/deploy.ps1 -Setup    # first time; then ./deploy/deploy.ps1
```

Secrets live in `/etc/rwaexplorer/rwaexplorer.env` on the server (API key, plan, `Sync__Enabled=true`, admin token).
A container setup is also provided: see [Run locally > With Docker](#with-docker).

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
