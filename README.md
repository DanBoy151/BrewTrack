# BrewTrack

A self-hosted web app for running a home brewery: a brew planning calendar, keg and tap management, competition tracking and an ingredient dashboard fed by Brewfather. Single user, no login, built to run on your home network.

> **No login.** BrewTrack has no authentication, so it must stay on your home network. Never port-forward it. See [docker-compose.yml](docker-compose.yml) for how to expose it to your own devices safely.

**Status:** stages 0 to 6 of the [implementation plan](docs/BrewTrack%20-%20Implementation%20Plan.md) are built. You can plan brews on a weekly grid with drag and drop, keep a keg grid with fills and loans, run a tap board with a queue per tap, track competitions and Brewer of the Year, see which ingredients you have used, keep a read-only copy of your Brewfather batches and recipes with your own edits over it, undo mistakes and export your data, on desktop, tablet and phone. The order planner compares the ingredients your upcoming brews need with your Brewfather inventory. See the [release notes](docs/Release%20Notes.md).

## Brewfather

BrewTrack keeps a read-only copy of your Brewfather batches, recipes and inventory. To turn it on, create an API key in Brewfather (Settings, API keys) with read scopes only, put `BREWFATHER_USER_ID` and `BREWFATHER_API_KEY` in `.env`, and restart. Without a key BrewTrack works as before and the Brewfather page says it is not set up. The key stays on the server and is never returned by the API or written to a log. Syncs run every 3 hours (Settings) and from the Refresh button.

## Run it

You need Docker.

```bash
cp .env.example .env        # then edit .env and set POSTGRES_PASSWORD
docker compose up -d --build --wait
```

Open http://localhost:8080. By default the port is only reachable from this machine. To use a phone or tablet on your home network, set `WEB_BIND` in `.env` to this machine's LAN address.

### Deploy on a server (prebuilt images)

GitHub Actions ([publish.yml](.github/workflows/publish.yml)) builds the API and web images and pushes them to `ghcr.io/danboy151/brewtrack-api` and `brewtrack-web` on every push to `main` and every `vX.Y.Z` tag. On the server, copy `docker-compose.deploy.yml` and `.env` (from `.env.example`) into a folder, then:

```bash
docker compose -f docker-compose.deploy.yml pull
docker compose -f docker-compose.deploy.yml up -d --wait
```

Set `BREWTRACK_TAG` in `.env` to pin a release (for example `1.2.0`); the default is `latest`. If the packages are private, run `docker login ghcr.io` first with a token that has `read:packages`.

Data lives in Docker volumes (`pgdata`, `backups`). Import takes an automatic backup of the current data into `backups` first.

## Develop it

You need the .NET 10 SDK, Node 26 and Docker (the integration tests start PostgreSQL in a container).

```bash
# API (needs a PostgreSQL; the default connection string is in appsettings.json)
docker run -d --name bt-db -p 5432:5432 -e POSTGRES_USER=brewtrack -e POSTGRES_PASSWORD=brewtrack -e POSTGRES_DB=brewtrack postgres:16
dotnet run --project src/api/BrewTrack.Api          # http://localhost:5295

# Web, in another terminal. Proxies /api to the API.
cd src/web
npm ci
npm run dev                                          # http://localhost:5173
```

Migrations run when the API starts. To add one: `dotnet ef migrations add <Name> --project src/api/BrewTrack.Api --output-dir Persistence/Migrations` (the tool is pinned in `dotnet-tools.json`; run `dotnet tool restore` once).

## Test it

| What | Command | Notes |
|------|---------|-------|
| Backend unit | `dotnet test tests/unit/BrewTrack.UnitTests` | No database. |
| Backend integration | `dotnet test tests/integration/BrewTrack.IntegrationTests` | Real PostgreSQL 16 via Testcontainers, so Docker must be running. Includes the OpenAPI contract test. |
| Frontend | `cd src/web && npm test` | Vitest, Vue Test Utils, Testing Library, mock API (MSW). Also `npm run lint` and `npm run typecheck`. |
| End to end | `docker compose -f docker-compose.yml -f docker-compose.e2e.yml up -d --build --wait`, then `cd tests/e2e && npm ci && npx playwright install chromium && npx playwright test` | Drives the whole stack in a browser: a desktop project with a mouse and a tablet project with touch. The extra compose file adds a stand-in for Brewfather that replays the sanitised fixtures, so the real Brewfather is never called. Each test tidies up after itself, so the suite can be run repeatedly against the same stack. |

### Changing the API

The API is described by [docs/openapi.json](docs/openapi.json), which is committed so contract changes show up in review. The TypeScript client types are generated from it. After an intended API change:

```bash
UPDATE_OPENAPI=1 dotnet test tests/integration/BrewTrack.IntegrationTests --filter OpenApiContractTests   # PowerShell: $env:UPDATE_OPENAPI=1
cd src/web && npm run api:generate
```

Commit both. CI fails if either is out of date.

## Continuous integration

GitHub Actions, in [.github/workflows](.github/workflows):

- **CI** runs on every push to every branch and on pull requests: backend unit tests, frontend lint, type check, unit tests and build, the API client drift check, and the integration tests against PostgreSQL. A final **CI passed** job summarises them (use it as the required check if you turn on branch protection).
- **End to end** runs on pushes to `main`, nightly, and on demand: it builds the compose stack and runs the browser tests.

## Layout

```
src/api/            ASP.NET Core API (one folder per module; Platform exists so far)
src/web/            Vue 3 + TypeScript single-page app (installable PWA)
tests/unit/         backend unit tests
tests/integration/  API and database tests (Testcontainers)
tests/e2e/          Playwright browser tests
tests/support/      shared test helpers (fake clock, date vectors loader)
tests/shared/       date-vectors.json, read by both the backend and frontend tests
docs/               design documents and the OpenAPI document
```

## Design documents

[Overview](docs/Brewtrack%20-%20Overview.md), [Architecture](docs/BrewTrack%20-%20High%20Level%20Architecture.md), [Data model](docs/BrewTrack%20-%20Data%20Model.md), [API outline](docs/BrewTrack%20-%20API%20Outline.md), [Brew calendar UI](docs/BrewTrack%20-%20Brew%20Calendar%20UI%20Design.md), [Implementation plan](docs/BrewTrack%20-%20Implementation%20Plan.md).
