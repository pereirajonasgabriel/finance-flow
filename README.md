# FinanceFlow

FinanceFlow is a personal finance application built as a **.NET 10 modular monolith**.
It currently contains the solution structure, an ASP.NET Core Web API with a health endpoint
and an OpenAPI document, the `Transaction` domain model, PostgreSQL persistence with EF Core,
REST endpoints to create, get and list transactions, and unit and integration tests.

## Solution structure

```
FinanceFlow.slnx
├── src/
│   ├── FinanceFlow.Api              ASP.NET Core Web API (entry point and composition root)
│   ├── FinanceFlow.Application      Application / use-case layer
│   ├── FinanceFlow.Domain           Domain entities and business rules
│   └── FinanceFlow.Infrastructure   Infrastructure integrations (EF Core + PostgreSQL)
├── tests/
│   ├── FinanceFlow.IntegrationTests HTTP + PostgreSQL integration tests
│   └── FinanceFlow.UnitTests        Unit tests
├── compose.yaml                     Local PostgreSQL for development
└── .env.example                     Template for local database credentials
```

Dependencies point inward:

```
Api ──► Application ──► Domain
 └────► Infrastructure ──► Application
```

`FinanceFlow.Domain` has no project or framework references.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (10.0.100 or later; see `global.json`)
- [Docker](https://docs.docker.com/get-started/get-docker/) with Docker Compose, for the local PostgreSQL database
- [Docker](https://docs.docker.com/get-started/get-docker/) with Docker Compose, for the local PostgreSQL database

Check your installation with:

```bash
dotnet --version
docker compose version
```

Restore the local .NET tools (includes `dotnet-ef`, used for migrations):

```bash
dotnet tool restore
```

## Build

```bash
dotnet restore
dotnet build
```

## Set up the local database

All commands below run from the repository root.

### 1. Choose the database credentials

Copy the template and set a password of your choice in `.env`:

```bash
cp .env.example .env
```

`.env` is listed in `.gitignore`. Never commit it.

### 2. Start PostgreSQL

```bash
docker compose up -d
```

This starts PostgreSQL 18 on `localhost:5432` (change it with `POSTGRES_PORT` in `.env`).
Data is kept in the `financeflow-postgres-data` Docker volume, so it survives container restarts.
Wait until the container reports `healthy`:

```bash
docker compose ps
```

To stop it, run `docker compose down`. Add `-v` to also delete the volume and all its data.

### 3. Give the API the connection string

The API reads the connection string `ConnectionStrings:FinanceFlow`. It is not stored in
`appsettings.json`, so credentials never end up in source control. For local development,
store it with [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets),
using the values from your `.env`:

```bash
dotnet user-secrets set "ConnectionStrings:FinanceFlow" "Host=localhost;Port=5432;Database=financeflow;Username=financeflow;Password=<your password>" --project src/FinanceFlow.Api
```

Alternatively, set the environment variable `ConnectionStrings__FinanceFlow` to the same value.
Environment variables take precedence over user secrets.

### 4. Apply the migrations

```bash
dotnet ef database update --project src/FinanceFlow.Infrastructure --startup-project src/FinanceFlow.Api
```

This creates the `transactions` table. Run it again whenever new migrations are added.

To create a new migration after changing the model:

```bash
dotnet ef migrations add <MigrationName> --project src/FinanceFlow.Infrastructure --startup-project src/FinanceFlow.Api --output-dir Persistence/Migrations
```

## Run the API

The API needs the connection string from the previous section; without it, it stops at
startup with a message explaining how to set it.

```bash
dotnet run --project src/FinanceFlow.Api
```

The API listens on `http://localhost:5080` by default (`--launch-profile https` also
listens on `https://localhost:7080`).

| Endpoint                   | Description                                                       |
| -------------------------- | ----------------------------------------------------------------- |
| `GET /health`              | Health check. Returns `200 OK` with body `Healthy`.               |
| `GET /openapi/v1.json`     | OpenAPI document (Development environment only).                  |
| `POST /transactions`       | Create a transaction. `201` with the transaction, or `400`.       |
| `GET /transactions/{id}`   | Get a transaction by id. `200`, or `404` when it does not exist.  |
| `GET /transactions`        | List transactions, newest first, one page at a time.              |

### Transactions

Create a transaction:

```bash
curl -i -X POST http://localhost:5080/transactions \n  -H "Content-Type: application/json" \n  -d '{"description":"Groceries","amount":150.75,"currency":"BRL","transactionDate":"2026-12-01","category":"Food"}'
```

| Field             | Rules                                                          |
| ----------------- | -------------------------------------------------------------- |
| `description`     | Required, at most 200 characters (surrounding spaces removed). |
| `amount`          | Required, greater than zero, at most 2 decimal places.         |
| `currency`        | Required, three-letter ISO 4217 code; stored in upper case.    |
| `transactionDate` | Required, `yyyy-MM-dd`.                                        |
| `category`        | Optional, at most 100 characters.                              |

The response is `201 Created` with the transaction (including `id` and `createdAt`) and a
`Location` header pointing to it.

List transactions with `GET /transactions?page=1&pageSize=20`. `page` starts at 1 (default 1) and
`pageSize` goes from 1 to 100 (default 20). The response contains `items`, `page`, `pageSize`,
`totalCount` and `totalPages`.

Errors use [Problem Details](https://www.rfc-editor.org/rfc/rfc9457) (`application/problem+json`):

- `400 Bad Request`: invalid values (the `errors` object lists every invalid field), malformed JSON,
  a missing body, or `page`/`pageSize` out of range.
- `404 Not Found`: no transaction with that id.

The OpenAPI document at `/openapi/v1.json` describes every endpoint, field and response.

Quick check:

```bash
curl http://localhost:5080/health
curl http://localhost:5080/openapi/v1.json
curl http://localhost:5080/transactions
```

The file `src/FinanceFlow.Api/FinanceFlow.Api.http` contains ready-made requests for use in
Visual Studio, Rider, or the VS Code REST Client extension.

## Run the tests

```bash
dotnet test
```

- `FinanceFlow.UnitTests`: domain rules, application use cases (with an in-memory repository) and
  the dependency direction between projects. No database needed.
- `FinanceFlow.IntegrationTests`: call the real API over HTTP down to PostgreSQL. They start a
  throwaway PostgreSQL container with [Testcontainers](https://dotnet.testcontainers.org/), so
  **Docker must be running**; your local database from `compose.yaml` is not touched.

To run only one kind:

```bash
dotnet test --project tests/FinanceFlow.UnitTests
dotnet test --project tests/FinanceFlow.IntegrationTests
```
