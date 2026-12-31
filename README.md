# Project 2: REST API Best Practices (Order Fulfillment Service)

> **Goal:** Implement HATEOAS, versioning strategy, rate limiting, and idempotency keys. Design and document API contracts for a new service with schema validation and integration tests.

---

## Features Implemented

| Practice | Implementation Details |
|----------|------------------------|
| **HATEOAS** | State-driven hypermedia links (`Resource<T>`, `PagedResource<T>`) built by `HateoasLinkBuilder`. Allowed transitions change dynamically by order state (`Pending` -> `confirm`/`cancel`; `Confirmed` -> `ship`/`cancel`; `Shipped`/`Cancelled` -> terminal, no action links). |
| **API Versioning** | `Asp.Versioning.Mvc` supporting **URL segment** (`/api/v1/orders`, `/api/v2/orders`), **Header** (`X-Api-Version: 2.0`), and **Query String** (`?api-version=2.0`), with `api-supported-versions` response headers. `v2` evolves the contract with `Currency`, `ShippingAddress`, `TrackingNumber`, `Subtotal`, `TaxAmount`, and `GrandTotal`. |
| **Rate Limiting** | ASP.NET Core Fixed Window rate limiter partitioned per client (`X-Client-Id` header or IP). Exceeding limits returns `429 Too Many Requests` with `Retry-After` header and RFC 7807 `ProblemDetails`. |
| **Idempotency Keys** | Custom `IdempotencyMiddleware` + `[Idempotent]` attribute. Hashes `Method + Path + Body` (SHA-256). Replays cached `201 Created` response on safe retry (`X-Idempotency-Replayed: true`), returns `409 Conflict` if the same key is reused with a different payload, and `400 Bad Request` if missing on order creation. |
| **API Contracts & Schema Validation** | Design-first OpenAPI 3.0 contract (`docs/openapi-contract.yaml`), runtime Swagger docs (`/swagger/v1/swagger.json`, `/swagger/v2/swagger.json`), JSON Schema 2020-12 files (`/schemas/create-order-v1.schema.json`, `/schemas/create-order-v2.schema.json`), and FluentValidation returning RFC 7807 `ValidationProblemDetails`. |
| **Integration Tests** | xUnit + `WebApplicationFactory<Program>` test suite verifying every feature end-to-end over real HTTP requests. |

---

## Project Structure (N-Layer Architecture)

```text
02-rest-api-best-practices/
├── RestBestPractices.sln
├── docs/
│   └── openapi-contract.yaml                        # Design-first OpenAPI 3.0.3 API specification
├── scripts/                                         # Exercise 3 T-SQL & DBA lab scripts (01-07, self-contained)
│   ├── 01_create_database_and_schema.sql
│   ├── 02_seed_sample_data.sql
│   ├── 03_stored_procedures.sql
│   ├── 04_triggers.sql
│   ├── 05_indexes_and_execution_plans.sql
│   ├── 06_dba_tasks.sql
│   └── 07_verify_lab.sql
├── src/
│   ├── OrderService.Domain/                         # Layer 1: Domain Entities, DTOs, Exceptions & Interfaces (0 external deps)
│   │   ├── Entities/OrderEntity.cs
│   │   ├── Exceptions/DatabaseUnavailableException.cs
│   │   ├── Interfaces/Contracts.cs                  # IOrderRepository, ISqlLabRepository, IOrderService, ISqlLabService, IIdempotencyStore
│   │   └── Models/                                  # OrderModels, SqlLabModels, IdempotencyRecord
│   ├── OrderService.DataAccess/                     # Layer 2: Data Access Layer (DAL) — depends only on Domain
│   │   ├── Options/SqlLabConnectionOptions.cs
│   │   └── Repositories/
│   │       ├── InMemoryOrderRepository.cs
│   │       ├── InMemoryIdempotencyStore.cs
│   │       └── SqlLabRepository.cs                  # ADO.NET (Microsoft.Data.SqlClient) SPs, triggers, plans, DMVs
│   ├── OrderService.Business/                       # Layer 3: Business Logic Layer (BLL) — depends only on Domain
│   │   ├── Services/
│   │   │   ├── OrderBusinessService.cs              # Order creation, pagination, state transitions, DTO mapping
│   │   │   └── SqlLabBusinessService.cs             # Validation & orchestration for SQL Server lab operations
│   │   └── Validation/OrderValidators.cs            # FluentValidation schema rules
│   └── OrderService.Api/                            # Layer 4: Presentation / Web API & Composition Root
│       ├── Controllers/
│       │   ├── V1/OrdersController.cs               # Thin API v1 controller
│       │   └── V2/
│       │       ├── OrdersController.cs              # Thin API v2 controller
│       │       └── SqlLabController.cs              # Exercise 3 SQL Server T-SQL & DBA endpoints
│       ├── Middleware/IdempotencyMiddleware.cs      # Idempotency-Key enforcement & replay
│       ├── Services/HateoasLinkBuilder.cs           # Hypermedia link generation
│       ├── Schemas/                                 # JSON Schema 2020-12 request contracts
│       ├── Swagger/ConfigureSwaggerOptions.cs       # Versioned Swagger docs + XML comments + Idempotency header filter
│       └── Program.cs                               # DI wiring, Versioning, Rate Limiter, Swagger, Pipeline
│   └── OrderService.Web/                            # Layer 4b: Interactive Blazor Web Frontend (Testing Console)
│       ├── Services/OrderLabApiClient.cs            # Typed HTTP client for REST & SQL Lab endpoints
│       └── Components/Pages/
│           ├── Home.razor                           # Connectivity check & architecture overview
│           ├── RestLab.razor                        # HATEOAS, Versioning, Idempotency, Rate Limit & Schema tester
│           └── SqlLab.razor                         # SQL Server Setup, SPs, Triggers, Index Plans & DBA tester
└── tests/OrderService.IntegrationTests/
    └── OrderApiIntegrationTests.cs                  # Full HTTP integration tests
```

---

## How to Run

### 1. Run the Automated Integration Tests
```powershell
cd 02-rest-api-best-practices
dotnet test --verbosity normal
```
All 6 integration test suites verify:
- HATEOAS state machine transitions (`Pending` -> `Confirmed` -> `Shipped`)
- V1 vs. V2 URL and `X-Api-Version` header versioning + `api-supported-versions` header
- Idempotency missing key (`400`), exact replay (`201` + `X-Idempotency-Replayed: true`), and payload mismatch (`409 Conflict`)
- Schema validation errors (`400 Bad Request` RFC 7807 ProblemDetails)
- Per-client Rate Limiting (`429 Too Many Requests` + `Retry-After`)
- Versioned OpenAPI Swagger JSON and JSON Schema contract endpoints

### 2. Run the API & Interactive Web Frontend Locally
Open two terminals in `02-rest-api-best-practices`:
```powershell
# Terminal 1: Start the REST API (Swagger at http://localhost:5190/swagger)
dotnet run --project src/OrderService.Api

# Terminal 2: Start the Interactive Blazor Frontend (UI at http://localhost:5290)
dotnet run --project src/OrderService.Web
```
Open **`http://localhost:5290`** to test every feature of **Exercise 2 (REST Best Practices)** and **Exercise 3 (SQL Server T-SQL & DBA Lab)** interactively in the browser, or open `http://localhost:5190/swagger` for Swagger UI.

---

## Try Each Feature with `curl` (PowerShell / Bash)

### 1. Create a V2 Order with Idempotency Key (and observe HATEOAS links)
```bash
curl -i -X POST http://localhost:5190/api/v2/orders \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: demo-key-001" \
  -d '{
    "customerEmail": "dev@example.com",
    "currency": "USD",
    "shippingAddress": "123 REST Street, Ho Chi Minh City",
    "items": [
      { "sku": "KBD-1001", "productName": "Mechanical Keyboard", "quantity": 2, "unitPrice": 120.00 }
    ]
  }'
```
- **First call:** Returns `201 Created`, header `X-Idempotency-Replayed: false`, and `_links` containing `self`, `collection`, `confirm`, and `cancel`.
- **Re-run the exact same command:** Returns `201 Created` with the **exact same order ID** and `X-Idempotency-Replayed: true` (no duplicate order created).
- **Re-run with the same `Idempotency-Key` but `quantity: 5`:** Returns `409 Conflict` (`Idempotency Key Conflict`).

### 2. Follow HATEOAS State Transitions
Replace `{id}` with the created order's GUID:
```bash
# Pending -> Confirmed (response links now expose "ship" and "cancel")
curl -X POST http://localhost:5190/api/v2/orders/{id}/confirm

# Confirmed -> Shipped (assigns trackingNumber; terminal state removes action links)
curl -X POST http://localhost:5190/api/v2/orders/{id}/ship
```

### 3. Test API Versioning (URL vs. Header)
```bash
# V1 via URL segment
curl -i http://localhost:5190/api/v1/orders

# V2 via Header negotiation on unversioned route
curl -i -H "X-Api-Version: 2.0" http://localhost:5190/api/orders
```
Notice the `api-supported-versions: 1.0, 2.0` response header.

### 4. Test Schema Validation (`400 Bad Request`)
```bash
curl -i -X POST http://localhost:5190/api/v2/orders \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: bad-payload-1" \
  -d '{
    "customerEmail": "invalid-email",
    "currency": "XYZ",
    "shippingAddress": "short",
    "items": [{ "sku": "123", "productName": "A", "quantity": 0, "unitPrice": -10 }]
  }'
```

### 5. Test Rate Limiting (`429 Too Many Requests`)
Default config allows 20 requests per 60 seconds per `X-Client-Id`. Send 21 quick requests:
```powershell
1..21 | ForEach-Object {
  $res = Invoke-WebRequest -Uri "http://localhost:5190/api/v1/orders" -Headers @{ "X-Client-Id" = "burst-test" } -SkipHttpErrorCheck
  Write-Host "Request $_ -> HTTP $($res.StatusCode) Retry-After=$($res.Headers['Retry-After'])"
}
```

---

## How Request Pipeline Ordering Works (`Program.cs`)

```text
Incoming HTTP Request
  1. ExceptionHandler     -> Converts unhandled errors to RFC 7807 ProblemDetails
  2. Routing              -> Resolves API version & target controller endpoint + [Idempotent] metadata
  3. RateLimiter          -> Rejects abusive clients early (429) before allocating idempotency storage
  4. IdempotencyMiddleware-> Validates Idempotency-Key, fingerprints body, replays or caches 2xx responses
  5. Controller + Validator -> Runs FluentValidation schema rules, executes domain logic, builds HATEOAS links
```

---

## Integrated Exercise 3: SQL Server Developer Edition, T-SQL & DBA Lab (`/api/v2/sql-lab`)

Project 3 (`03-sql-server-tsql-dba`) is also nested inside **Order API V2** via `SqlLabController` and `SqlLabService` so you can interactively exercise Stored Procedures, Triggers, Indexes/Execution Plans, and DBA tasks directly from Swagger UI (`http://localhost:5190/swagger` -> select **Order API V2**).

### Prerequisites
1. Local SQL Server Developer Edition is configured by default in `src/OrderService.Api/appsettings.json`:
   ```json
   "ConnectionStrings": {
     "ShopLabSql": "Server=localhost;Database=master;Trusted_Connection=True;"
   }
   ```
   `SqlLabRepository` automatically connects to `master` when running `POST /api/v2/sql-lab/setup` and targets `ShopLabDb` for all other endpoints (with `TrustServerCertificate=True` enabled automatically for local dev).
2. Start the API (`dotnet run --project src/OrderService.Api`) and initialize the database with one call:
   ```bash
   curl -X POST http://localhost:5190/api/v2/sql-lab/setup
   ```
   This runs all 7 SQL scripts in `scripts/` (`ShopLabDb` schema, ~45k sample rows, stored procedures, triggers, indexes, and DBA tasks).

### Interactive Endpoints to Try

| Category | Endpoint | What It Demonstrates |
|---|---|---|
| **Setup & Health** | `GET /api/v2/sql-lab/status` | Verifies SQL Server Developer Edition, recovery model, and row counts across all 6 tables. |
| **Stored Procedure + Trigger** | `POST /api/v2/sql-lab/sp/orders` | Calls `dbo.usp_CreateOrder` (`UPDLOCK`/`HOLDLOCK`, `OUTPUT` param) and returns before/after stock + `StockAdjustmentLog` created by `trg_OrderItems_AdjustInventory`. |
| **Stored Procedure (Pagination)** | `GET /api/v2/sql-lab/sp/orders?customerId=42&status=Shipped` | Calls `dbo.usp_GetCustomerOrdersPaged` (`OFFSET/FETCH`, `COUNT(*) OVER()`, `OPTION (RECOMPILE)`). |
| **Stored Procedure (Analytics)** | `GET /api/v2/sql-lab/sp/monthly-sales` | Calls `dbo.usp_GetMonthlySalesSummary` (CTE, running `SUM() OVER`, `LAG()` MoM growth). |
| **Stored Procedure (Upsert)** | `PUT /api/v2/sql-lab/sp/products` | Calls `dbo.usp_UpsertProduct` (atomic `UPDATE` with `UPDLOCK`/`HOLDLOCK` or `INSERT`). |
| **Trigger (`AFTER UPDATE`)** | `POST /api/v2/sql-lab/triggers/orders/{orderId}/status` | Updates `dbo.Orders.Status`, fires `trg_Orders_AuditStatusChange`, and returns the audit entry. |
| **Trigger (`INSTEAD OF DELETE`)** | `DELETE /api/v2/sql-lab/triggers/customers/{customerId}` | Runs `DELETE FROM dbo.Customers`, intercepted by `trg_Customers_SoftDelete` to flip `IsActive = 0`. |
| **Trigger Audit Trail** | `GET /api/v2/sql-lab/triggers/audits` | Lists latest rows from `dbo.OrderStatusAudit` and `dbo.StockAdjustmentLog`. |
| **Indexes & Execution Plans** | `GET /api/v2/sql-lab/indexes/benchmark` | Runs live `SET STATISTICS IO ON` + `SET STATISTICS XML ON` comparing **Clustered Index Scan** vs. **Covering Index Seek** and **Non-SARGable** (`YEAR(OrderDate)`) vs. **SARGable** range predicates, returning exact logical reads and XML plan operators. |
| **DBA Diagnostics (DMVs)** | `GET /api/v2/sql-lab/dba/diagnostics` | Queries `sys.dm_db_index_physical_stats`, `sys.dm_exec_query_stats`, `msdb.dbo.backupset`, and least-privilege roles (`db_shoplab_app`, `db_shoplab_analyst`). |
| **DBA Maintenance** | `POST /api/v2/sql-lab/dba/maintenance?includeBackup=true` | Runs `DBCC CHECKDB`, `ALTER INDEX ALL REORGANIZE`, `UPDATE STATISTICS WITH FULLSCAN`, and verified `BACKUP DATABASE` + `RESTORE VERIFYONLY`. |

---

## Verification Results & Report Evidence

### 1. HATEOAS & Idempotency Key Replay (`POST /api/v2/orders` -> `201 Created` + `x-idempotency-replayed: true`)

Executing `POST /api/v2/orders` twice in Swagger UI with the same `Idempotency-Key` (`swagger-demo-2026`) and payload replays the exact original `201 Created` order (`17a4a8b8-15c2-4411-89a0-ce11bdf8e7c2`) with header **`x-idempotency-replayed: true`** (preventing duplicate orders), returning `status: "Pending"`, tax breakdown (`subtotal: 240`, `taxAmount: 24`, `grandTotal: 264`), and HATEOAS `links` (`self`, `collection`, `confirm`, `cancel`):

![Swagger UI - POST /api/v2/orders HATEOAS and Idempotency Replay](./images/swagger-hateoas-idempotency-replay.png)

### 2. HATEOAS State Transition (`POST /api/v2/orders/{id}/confirm` -> `200 OK`)

Following the `confirm` hypermedia link transitions the order from `Pending` -> `Confirmed`. The response `links` dynamically update to expose **`ship`** and **`cancel`** while removing **`confirm`**, alongside `api-supported-versions: 1.0,2.0`:

![Swagger UI - HATEOAS Confirm State Transition](./images/swagger-hateoas-confirm.png)

### 3. Idempotency Key Conflict (`409 Conflict`)

Reusing `Idempotency-Key: swagger-demo-2026` with a modified payload (`"quantity": 5` instead of `2`) fails the SHA-256 request fingerprint check and returns **`409 Conflict`** with RFC 7807 `application/problem+json` (`"title": "Idempotency Key Conflict"`):

![Swagger UI - Idempotency Key Conflict 409](./images/swagger-idempotency-conflict-409.png)

### 4. Schema Validation (`400 Bad Request` — RFC 7807 `ValidationProblemDetails`)

Sending an invalid payload to `POST /api/v2/orders` triggers FluentValidation rules aligned with the JSON Schema 2020-12 contract, returning **`400 Bad Request`** (`"title": "Schema Validation Failed"`) with all 7 field-level errors (`CustomerEmail`, `Currency`, `ShippingAddress`, `Items[0].Sku`, `ProductName`, `Quantity`, `UnitPrice`):

![Swagger UI - Schema Validation 400 Bad Request](./images/swagger-schema-validation-400.png)

### 5. API Versioning Strategy (`V1` vs `V2` + `api-supported-versions`)

Both versions report **`api-supported-versions: 1.0,2.0`** while evolving the response contract cleanly:

- **Order API V1 (`GET /api/v1/orders`):** Returns the compact V1 contract (`totalAmount`, `/api/v1/orders/...` HATEOAS links, no `currency`/`taxAmount`/`grandTotal`).

![Swagger UI - API Versioning V1](./images/swagger-versioning-v1.png)

- **Order API V2 (`GET /api/v2/orders`):** Returns the enriched V2 contract (`currency`, `shippingAddress`, `trackingNumber`, `subtotal`, `taxAmount`, `grandTotal`, `/api/v2/orders/...` HATEOAS links).

![Swagger UI - API Versioning V2](./images/swagger-versioning-v2.png)

### 6. Rate Limiting (`429 Too Many Requests` + `Retry-After`)

Tested using the interactive **REST Best Practices Lab** (`/rest-lab`) against the Fixed-Window rate limiter (`20 requests / 60s` per `X-Client-Id` partition key `burst-9d4c87`):

1. **First Burst (25 rapid requests):** Requests **#1–#20** succeeded with **`200 OK`**, while requests **#21–#25** were immediately throttled with **`429 Too Many Requests`** and **`Retry-After: 60 s`**.

![Rate Limiting First Burst - 20 OK and 5 Throttled](./images/rate-limit-first-burst.png)

2. **Immediate Retry Within the Same 60-Second Window (25 rapid requests):** Because the quota for `burst-9d4c87` was already exhausted, all **25 / 25** requests returned **`429 Too Many Requests`** (`Retry-After: 60 s`) until the window resets.

![Rate Limiting Window Exhausted - 25 of 25 Throttled](./images/rate-limit-window-exhausted.png)

### 7. OpenAPI / Swagger Contract Documentation (V1 & V2)

Versioned Swagger UI (`http://localhost:5190/swagger`) exposes both **Order API V1** and **Order API V2** OpenAPI 3.0 specifications (`/swagger/v1/swagger.json`, `/swagger/v2/swagger.json`) including documented `Idempotency-Key` headers and XML summaries, alongside the design-first `docs/openapi-contract.yaml` and `/schemas/create-order-v*.schema.json`:

![Swagger UI Order API V2 Contract](./images/swagger-v2-contract.png)

### 8. Automated xUnit Integration Tests (`7 / 7 Passed`)

Running `dotnet test --verbosity normal` executes 7 end-to-end HTTP integration tests via `WebApplicationFactory<Program>`:
- `Hateoas_LifecycleTransitions_ExposeOnlyValidStateLinks` — **Passed**
- `Versioning_SupportsUrlPathAndHeaderNegotiation_AndReportsSupportedVersions` — **Passed**
- `Idempotency_MissingKey_Returns400_ReplayReturnsOriginal_DifferentPayloadReturns409` — **Passed**
- `SchemaValidation_RejectsInvalidEmailCurrencySkuAndEmptyItems` — **Passed**
- `RateLimiting_Returns429WithRetryAfterHeader_WhenLimitExceeded` — **Passed**
- `OpenApiAndJsonSchemas_AreServedForBothVersions` — **Passed**
- `SqlLabEndpoints_AreDocumentedInV2Swagger_AndValidateInputsGracefully` — **Passed**

---

### 9. SQL Server Developer Edition — Stored Procedures (SSMS Verification)

After running the setup scripts (`01–07`), SSMS Object Explorer (`ShopLabDb -> Programmability -> Stored Procedures`) confirms all 4 T-SQL stored procedures were created on local SQL Server:
- `dbo.usp_CreateOrder`
- `dbo.usp_GetCustomerOrdersPaged`
- `dbo.usp_GetMonthlySalesSummary`
- `dbo.usp_UpsertProduct`

![SSMS Stored Procedures in ShopLabDb](./images/ssms-stored-procedures.png)

### 10. SQL Server Developer Edition — Triggers (SSMS Verification)

SSMS Object Explorer confirms all 3 set-based triggers are attached to their respective tables in `ShopLabDb`:
- `dbo.Customers` -> `trg_Customers_SoftDelete` (`INSTEAD OF DELETE`)
- `dbo.OrderItems` -> `trg_OrderItems_AdjustInventory` (`AFTER INSERT, DELETE`)
- `dbo.Orders` -> `trg_Orders_AuditStatusChange` (`AFTER UPDATE`)

![SSMS Triggers in ShopLabDb](./images/ssms-triggers.png)

### 11. SQL Server — Live Indexes & Execution Plan Benchmark

Live execution with `SET STATISTICS IO ON` and `SET STATISTICS XML ON` against 15,000+ rows in `dbo.Orders` confirms:
- **Covering Index (`IX_Orders_CustomerId_Status_Covering`) vs. Clustered Index Scan (`PK_Orders`):** reduced logical page reads from **`155` -> `2`** (**98.7% reduction**, eliminating Key Lookups).
- **SARGable Range Predicate vs. `YEAR(OrderDate)`:** rewriting `WHERE YEAR(OrderDate) = 2026` (`Index Scan`, `78` logical reads) as `WHERE OrderDate >= '2026-01-01' AND OrderDate < '2027-01-01'` switched to an **`Index Seek`** (`47` logical reads).

![SQL Server Index and Execution Plan Benchmark](./images/sql-index-execution-plan-benchmark.png)

### 12. SQL Server — Live DBA Diagnostics (DMVs, Backups & Least-Privilege Roles)

Live queries against SQL Server system DMVs confirm:
- **Index Fragmentation (`sys.dm_db_index_physical_stats`)** inspected across all 12 indexes with automated `OK` / `REORGANIZE` / `REBUILD` recommendations.
- **Verified Backups (`msdb.dbo.backupset`)** showing compressed `FULL`, `DIFF`, and `LOG` backups under `FULL` recovery model.
- **Least-Privilege Security Roles:** `db_shoplab_app` (stored-procedure `EXECUTE` only) and `db_shoplab_analyst` (read-only `SELECT`).

![SQL Server DBA Diagnostics DMVs](./images/sql-dba-diagnostics.png)

---

## Key Design Decisions & Trade-offs

- **Middleware Pipeline Order (`RateLimiter` -> `IdempotencyMiddleware` -> `Controller`):** Abusive request bursts are rejected early with `429` before buffering request bodies, computing SHA-256 hashes, or allocating idempotency storage.
- **Idempotency Safety:** Only `2xx` responses are persisted so transient `4xx`/`5xx` failures can safely be retried with the same key, while SHA-256 request fingerprinting catches accidental key reuse with a mutated payload (`409 Conflict`).
- **Multi-Channel Versioning:** Supporting URL path (`/api/v2/orders`), header (`X-Api-Version: 2.0`), and query string (`?api-version=2.0`) alongside `api-supported-versions` allows existing V1 consumers to continue uninterrupted while new clients adopt V2's enriched schema.
- **HATEOAS Trade-off:** Dynamically computing valid state transitions (`confirm`, `ship`, `cancel`) on the server eliminates duplicated workflow logic in clients and decouples them from URL patterns, at the cost of slightly larger JSON payloads.
- **N-Layer Separation (`Domain` <- `DataAccess` / `Business` <- `Api` / `Web`):** `OrderService.Domain` has zero external dependencies, `OrderService.Business` owns validation and domain transitions, `OrderService.DataAccess` isolates `Microsoft.Data.SqlClient` and SQL queries, and `OrderService.Api` / `OrderService.Web` stay thin.
