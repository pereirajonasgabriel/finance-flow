# FinanceFlow

FinanceFlow is a personal finance application built as a **.NET 10 modular monolith**.
This repository currently contains the application foundation: the solution structure,
an ASP.NET Core Web API with a health endpoint and an OpenAPI document, and a unit test project.

## Solution structure

```
FinanceFlow.slnx
├── src/
│   ├── FinanceFlow.Api              ASP.NET Core Web API (entry point and composition root)
│   ├── FinanceFlow.Application      Application / use-case layer
│   ├── FinanceFlow.Domain           Domain entities and business rules
│   └── FinanceFlow.Infrastructure   Infrastructure integrations (minimal for now)
└── tests/
    └── FinanceFlow.UnitTests        Unit tests
```

Dependencies point inward:

```
Api ──► Application ──► Domain
 └────► Infrastructure ──► Application
```

`FinanceFlow.Domain` has no project or framework references.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (10.0.100 or later; see `global.json`)

Check your installation with:

```bash
dotnet --version
```

## Build

```bash
dotnet restore
dotnet build
```

## Run the API

```bash
dotnet run --project src/FinanceFlow.Api
```

The API listens on `http://localhost:5080` by default (`--launch-profile https` also
listens on `https://localhost:7080`).

| Endpoint                | Description                                        |
| ----------------------- | -------------------------------------------------- |
| `GET /health`           | Health check. Returns `200 OK` with body `Healthy`. |
| `GET /openapi/v1.json`  | OpenAPI document (Development environment only).   |

Quick check:

```bash
curl http://localhost:5080/health
curl http://localhost:5080/openapi/v1.json
```

The file `src/FinanceFlow.Api/FinanceFlow.Api.http` contains the same requests for use in
Visual Studio, Rider, or the VS Code REST Client extension.

## Run the tests

```bash
dotnet test
```
