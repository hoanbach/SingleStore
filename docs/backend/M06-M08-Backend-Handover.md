# Backend Handover — M06–M08

**Repository snapshot:** `integration/m06-m07-backend` at `eee2cf8edd74a761d2c7543e9132aa98d7af7f77` (+ uncommitted M08.10A–F hardening in working tree)
**Revision date:** 2026-12-13
**Scope:** Backend M06 Admin Catalog, M07 Shopping Cart Backend, M08 Checkout Backend.

## Audience

This handover is for Backend maintainers and incoming developers who will take over, operate, or continue development of the SingleStore Supermarket backend. It summarizes the implemented Core and Infrastructure contracts, test configuration, verification evidence, accepted milestone boundaries, and remaining work.

> This handover reflects the integrated source at `eee2cf8edd74a761d2c7543e9132aa98d7af7f77` together with the M08.10A–F hardening updates present in the working tree. Older milestone tables in `docs/03-Implementation/Implementation-Plan.md` and the opening summary of `Implementation-Log.md` predate M08 integration and are not a current status source for M08. This document records OWNER acceptance of M08 Checkout Backend on 2026-12-13; it does not claim that any branch has been pushed.

## A. Executive Summary

M06–M08 provide backend catalog management, per-customer persistent shopping carts, and transactional checkout using the existing WPF/Core/Infrastructure solution and SQL Server schema. Business rules, authorization, validation, SQL access, and persistence are implemented in Core services and Infrastructure repositories. Across M06–M08, the test suite now contains **82 test methods** (**46** unit/regression and **36** integration): Catalog (`13`/`4`) and Cart (`16`/`18`) results are based on the earlier M08.9 verification, while Checkout (`17`/`14`) was re-verified after M08.10F hardening (all 82 tests were not rerun together in the final review).

This scope does not complete the overall M07 milestone or its WPF shopping/cart UI. Checkout UI, payment-provider integration, MQTT (M11), deployment hardening (DEP-01), and end-to-end UI acceptance are outside this backend handover. No schema change, Entity Framework Core layer, or ASP.NET Core conversion was introduced.

Milestone status supported by the available decisions:

| Scope | Status |
|---|---|
| M06 Admin Catalog Backend | **OWNER ACCEPTED** (12/12/2026); accepted independently of WPF. |
| M07.3A/3B Cart Backend | **OWNER ACCEPTED**; overall M07 remains **IN PROGRESS** until WPF scope is completed. |
| M08 Checkout Backend | **OWNER ACCEPTED** (2026-12-13); implemented, merged, and hardened through M08.10F. Accepted for Backend scope independently of WPF UI. |

## B. Git and Milestone History

| Change | Commit | Verified relationship |
|---|---|---|
| M06 Catalog Backend | `658af2ad76a3f0eef58473d450fac3760f87cda9` | 13 backend/test files; parent `62c1de3a2a4fd63b2445c88ff6ddd47b7cbbe6b7`. |
| M06/M07 acceptance documentation | `ce061b08893ed818c9685915cf440915612532e3` | Two implementation documents; parent is the M06 Catalog commit. |
| M07 Cart Backend | `4429b90e1cc108f0161871b001f2d4ed6abd022d` | 10 Core/Infrastructure/test files; based on `62c1de3`. |
| M06 + M07 integration | `b48b4632b732b6cddabf84d1f65fd5425ed079f5` | Merge of `ce061b0` and `4429b90`. |
| M08 Checkout Backend | `cd57c6318466d096a730b7df34b52bc2dfb83a08` | 17 Core/Infrastructure/test files; parent is `b48b463`. |
| M08 integration | `eee2cf8edd74a761d2c7543e9132aa98d7af7f77` | Merge of `b48b463` and `cd57c63`; current integration HEAD for this handover. |

The current branch is `integration/m06-m07-backend`. M08.10A–F hardening updates (`CheckoutRepository.cs`, `CheckoutServiceTests.cs`, `CheckoutRepositoryIntegrationTests.cs`) and this handover document remain uncommitted in the local worktree on top of `eee2cf8edd74a761d2c7543e9132aa98d7af7f77`. These are local history facts; this handover makes no claim about remote push status.

## C. Architecture

The solution contains `Supermarket.Core`, `Supermarket.Infrastructure`, `Supermarket.WPF`, and `Supermarket.Tests`.

- **Core** owns domain models, DTOs, enums, repository interfaces, services, validation, session authorization, and business exceptions. It does not reference Infrastructure or WPF.
- **Infrastructure** references Core and implements repositories using ADO.NET and `Microsoft.Data.SqlClient` against SQL Server.
- **WPF** references Core and Infrastructure. Its composition root is `src/Supermarket.WPF/App.xaml.cs`.
- **Tests** reference Core, Infrastructure, and WPF; the test project uses xUnit v3 and VSTest.

The intended call path is `View → ViewModel → Core Service → Repository Interface → Infrastructure Repository → SQL Server`. SQL and persistence logic reside in Infrastructure; business decisions reside in Core. WPF is not an ASP.NET Core Web API, and the project does not use EF Core.

**Current wiring limit:** `App.xaml.cs` currently registers `IUserSession`/`UserSession`, SQL connection factory, `IUserRepository`/`UserRepository`, and `AuthService`. It does not register `ProductService`, `CategoryService`, `CartService`, `CheckoutService`, or their repository bindings. Thus backend integration does not imply these milestone services are already wired into WPF navigation or views.

Relevant project packages in the current project files include `Microsoft.Data.SqlClient` 7.1.2 in Infrastructure; `CommunityToolkit.Mvvm` 8.4.2 and `Microsoft.Extensions.DependencyInjection` 8.0.1 in WPF; and `xunit.v3` 3.2.2, `xunit.runner.visualstudio` 3.1.5, and `Microsoft.NET.Test.Sdk` 17.14.1 in Tests. No package was added for M06–M08.

## D. M06 — Admin Catalog

### Contracts and implementation

- `ProductService` uses `IProductRepository`; `CategoryService` uses `ICategoryRepository`. Implementations are `ProductRepository` and `CategoryRepository` in Infrastructure.
- Catalog DTOs are `ProductCatalogItem` and `ProductSearchCriteria`; models are the existing `Product` and `Category`.
- Product operations include `SearchAsync`, `GetByIdAsync`, `AddAsync`, `UpdateAsync`, `DiscontinueAsync`, `AdjustStockByDeltaAsync`, and `SetStockQuantityAsync`.
- Category operations include `GetAllAsync`, `GetByIdAsync`, `AddAsync`, `UpdateAsync`, and `DeleteIfUnusedAsync`.
- Mutations require Admin session authorization. Product prices are validated for nonnegative `DECIMAL(18,2)` range and scale; stock is an integer and cannot be negative. Customer product searches exclude inactive products.
- Discontinuing a product changes its active state instead of deleting it. Category deletion distinguishes missing categories from categories still referenced by products and refuses deletion while in use.

### Accepted scope and limits

OWNER accepted M06 Backend on 12/12/2026. `CostPrice`, the below-cost warning, and product-image persistence are Deferred/Backlog; current `Products` DDL has neither `CostPrice` nor an image column. The database schema was not changed. Absolute stock compare-and-set uses `expectedQuantity`; OWNER accepted its no-op behavior and the ABA limitation (a value can change and return to the expected value). M06 does not add RowVersion or another concurrency token.

Test evidence at M08.9: Catalog unit/regression tests 13/13 passed; Catalog repository integration tests 4/4 passed.

## E. M07 — Shopping Cart Backend

### Contracts and behavior

- `CartService` uses `ICartRepository`; Infrastructure implements it as `CartRepository`.
- Contracts include `AddCartItemRequest`, `CartDto`, `CartItemDto`, and internal repository data `CartItemDetails`; persistence uses existing `Cart` and `CartItem` models.
- Service operations: `GetCartAsync`, `AddItemAsync`, `UpdateQuantityAsync`, `RemoveItemAsync`, and `ClearCartAsync`.
- Each operation requires a valid Customer session. `UserId` comes from `IUserSession.CurrentUser`; it is not supplied by the UI request. Repository reads and writes are scoped by that user.
- Adding an existing Product increases the existing line. The repository contract requires no duplicate Product line and validates active status and stock at write time. Quantity zero on update routes to remove; negative quantities are rejected. Cart operations do not reserve or decrement stock.
- Inactive or understocked items remain readable and can be removed. Prices and totals are returned from current Product data. Clearing removes CartItems but preserves the Cart.

### Status and limits

OWNER accepted M07.3A/3B Cart Backend. Overall M07 remains IN PROGRESS; M07.4 WPF/UI integration is not complete or accepted by this backend milestone. Previously recorded concurrency/idempotency limitations remain backlog items; cart operations are not a stock reservation or checkout mechanism.

Test evidence at M08.9: Cart unit tests 16/16 passed; Cart repository integration tests 18/18 passed.

## F. M08 — Checkout Backend

### Contracts and flow

- `CheckoutService` exposes `GetSnapshotAsync` and `CheckoutAsync`; it depends on `ICheckoutRepository`, `IUserSession`, and `IPaymentSimulator`.
- `CheckoutRepository` implements `ICheckoutRepository` in Infrastructure. DTOs include `CheckoutRequest`, `CheckoutLineConfirmationDto`, `CheckoutSnapshotDto`/line, `CheckoutResultDto`, and result lines. Persistence uses existing `Order` and `OrderItem` models plus `CheckoutSnapshot` data.
- The service authorizes Customer and derives `UserId` from the session. The confirmation request contains ProductId/name/price/quantity, not UserId or CartId. It rejects invalid/duplicate lines and changed name, price, or quantity, requiring the customer to review and confirm again.
- `SuccessfulPaymentSimulator` always succeeds locally and does not contact a payment provider. Tests can provide a failing simulator. A simulated failure occurs before the repository write and does not create an Order or decrement stock.
- The repository reloads and verifies the confirmed Cart inside a single `SERIALIZABLE` SQL transaction. It locks User, Cart, CartItems, then Products in ascending ProductId order; creates an Order and OrderItems with name/price snapshots; conditionally decrements active Product stock; deletes only the purchased CartItems; and commits. Pre-commit failures roll back. Order status is `Pending`; payment status is recorded as `Paid` for the approved successful simulation.
- Stock decrement requires the Product to remain active and `StockQuantity >= requested quantity`; exactly one affected row is required. The schema already contains `Orders`, `OrderItems`, snapshot name/price fields, and stock/quantity constraints; M08 does not change DDL.
- SQL Server deadlock 1205 retries the full transaction with a maximum of two retries (`MaximumDeadlockRetries = 2`, up to 3 total attempts), including deadlock 1205 raised at `CommitAsync`. Other Commit exceptions are mapped to `CheckoutOutcomeUnknownException` with the original exception preserved in `InnerException`; after `commitAttempted = true`, the repository neither retries nor calls `RollbackAsync`.
- Internal test seams in `CheckoutRepository` (no public API or `ICheckoutRepository` impact): `CheckoutFaultPoint.AfterOrderAndStockUpdatesBeforeCartDelete` (used to verify rollback and pre-commit SQL 1205 deadlocks) and an optional `internal` `Func<SqlTransaction, CancellationToken, Task>? commitTransaction` delegate (defaulting to `(transaction, cancellationToken) => transaction.CommitAsync(cancellationToken)`) added in M08.10F to test `CommitAsync` exception mapping and Commit-stage `1205` retry directly.

### Idempotency and reconciliation

There is no persistent idempotency key. After an ambiguous Commit outcome, the system cannot infer whether SQL Server committed. Reconcile the order and database state before asking the customer to retry; do not automatically retry an ambiguous outcome. The successful-request replay test confirms the cleared Cart does not produce a second Order, but it is not a durable idempotency mechanism.

## G. Database and Configuration

SQL Server remains the authoritative data store. `SqlConnectionFactory` in `src/Supermarket.Infrastructure/Data/SqlConnectionFactory.cs` uses `Microsoft.Data.SqlClient`, parses configuration through `SqlConnectionStringBuilder`, exposes the configured database name, and opens asynchronous connections. It does not print the connection string in validation errors.

The Test Project's `TestDatabaseGuard`:

1. Reads `SUPERMARKET_TEST_DB_CONNECTION_STRING` first.
2. If absent, reads `database-test.local.txt` from the Test Project output directory (`AppContext.BaseDirectory`). The project copies the local file to output only when the source file exists.
3. Rejects a configured database name other than the exact expected `SingleStoreSupermarket_Test` before opening a connection. Integration fixtures also check the opened connection's database before fixture operations.

The application connection setting is `SUPERMARKET_DB_CONNECTION_STRING`; the Integration Test setting is separate. The local test file and credentials are machine-local and must not be committed. This handover contains no connection string, password, or credential.

The tests create fixture rows and perform cleanup scoped to fixture identities. Catalog tests use scoped cleanup, Cart uses an async fixture, and Checkout uses an async disposable fixture and transaction. Integration runs are authorized only against `SingleStoreSupermarket_Test`; this document records prior outcomes and does not connect to SQL.

## Testing Runbook

Run commands from the repository root in Windows PowerShell. The test project is tests/Supermarket.Tests/Supermarket.Tests.csproj and targets net8.0-windows; it references the WPF project, so building/running this project can also build WPF as a project dependency.

### Unit tests

Run the M06–M08 catalog, cart, and checkout service unit-test classes:

    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName~CatalogServiceTests|FullyQualifiedName~CartServiceTests|FullyQualifiedName~CheckoutServiceTests"

Run all tests other than classes whose names include IntegrationTests:

    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName!~IntegrationTests"

### Integration tests

Run each repository integration-test class separately:

    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName~CatalogRepositoryIntegrationTests"
    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName~CartRepositoryIntegrationTests"
    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName~CheckoutRepositoryIntegrationTests"

### Test database configuration and safety

TestDatabaseGuard reads the process environment variable SUPERMARKET_TEST_DB_CONNECTION_STRING first. To populate it from a locally protected file for this PowerShell process, use the following pattern and replace only the local file path; the connection string value is not printed by this assignment:

    $env:SUPERMARKET_TEST_DB_CONNECTION_STRING = (Get-Content -Raw '<local-protected-connection-string-file>').Trim()

Do not echo the variable or paste credentials into this document, source control, command history, or logs. Remove the process value after the run with:

    Remove-Item Env:SUPERMARKET_TEST_DB_CONNECTION_STRING -ErrorAction SilentlyContinue

Alternatively, place the raw connection string in the machine-local file tests/Supermarket.Tests/database-test.local.txt (one connection string, no sample credentials). The test project copies this file to its output directory when the source file exists. Keep the local file out of commits.

**Safety gate:** run Integration Tests only when TestDatabaseGuard accepts the configured database name as exactly SingleStoreSupermarket_Test. The guard checks the configured catalog before opening a connection, and each integration fixture verifies the opened connection database before fixture operations. If the guard skips the tests, rejects the catalog, or the database target cannot be confirmed, stop; do not redirect tests to another database.

## H. Verification Evidence (M08.9 Baseline & M08.10A–F Hardening)

### Latest Test Method Inventory and Verification Scope

| Area | Unit/Regression | Integration | Verification Currency |
|---|---:|---:|---|
| Catalog | 13 | 4 | Based on earlier M08.9 verification (not rerun in final review) |
| Cart | 16 | 18 | Based on earlier M08.9 verification (not rerun in final review) |
| Checkout | 17 | 14 | Re-verified after M08.10F (`0` warnings, `0` errors) |
| **Total** | **46** | **36** | **82 test methods** |

> **Scope note:** Catalog and Cart results (`13`/`4` and `16`/`18`) are carried forward from the M08.9 integration verification and were **not** rerun in the final review. Only Checkout (`17`/`14`) was re-verified after M08.10F; all 82 tests were **not** rerun together in a single run.

### M08.9 Integration Baseline (Historical Checkpoint)

- Builds: `Supermarket.Core`, `Supermarket.Infrastructure`, `Supermarket.Tests` — `0` warnings, `0` errors.
- Reported pass counts at M08.9 (`73/73` before M08.10A–F additions): Catalog `13/13` unit/regression + `4/4` integration; Cart `16/16` unit + `18/18` integration; Checkout `13/13` unit + `9/9` integration.

### M08.10A–F Checkout Hardening Checkpoints

- **M08.10A/B & M08.10C (Intermediate Checkpoint)**:
  - Added Checkout service validation unit tests (`CheckoutServiceTests`: **17/17 PASS**; confirms validation failures do not call `IPaymentSimulator` or `ICheckoutRepository`).
  - Added and ran `SnapshotChangeAfterServicePreflightIsRejectedWithoutWrites` (**1/1 PASS** on `SingleStoreSupermarket_Test`).
- **M08.10D (Intermediate Checkpoint — Concurrency Hardening)**:
  - Hardened same-cart concurrent checkout (`ConcurrentCheckoutRequestsForOneCartCreateOnlyOneOrder`) and last-stock-unit competition (`TwoCustomersCompetingForLastUnitCannotOversell`) with `AsyncConcurrencyBarrier` coordination at `IPaymentSimulator` (10s timeout, no `Thread.Sleep`).
  - Each concurrency test passed its initial run and 5 consecutive repeat runs (**5/5 PASS** each).
  - Checkout Integration Suite at M08.10D: **10/10 PASS**.
- **M08.10E (Intermediate Checkpoint — Deadlock 1205 Retry Hardening)**:
  - Added real SQL Server deadlock `1205` tests using `CheckoutFaultPoint.AfterOrderAndStockUpdatesBeforeCartDelete`: `Deadlock1205BeforeCommitRetriesCompleteTransactionAndSucceedsOnce` (retry succeeds once) and `Deadlock1205ExceedingRetryLimitRollsBackAndPreservesOriginalSqlException` (3 attempts, full rollback, `CheckoutPersistenceException` preserving `SqlException(1205)`).
  - Checkout Integration Suite at M08.10E: **12/12 PASS**; `CheckoutServiceTests`: **17/17 PASS**.
- **M08.10F (Latest Verified Checkout State)**:
  - Added optional `internal` `Func<SqlTransaction, CancellationToken, Task>? commitTransaction` delegate seam in `CheckoutRepository` (default production behavior remains `transaction.CommitAsync(cancellationToken)`).
  - `AmbiguousCommitFailureMapsToOutcomeUnknownWithoutRetryOrRollback`: **1/1 PASS** — verifies non-1205 Commit exception maps to `CheckoutOutcomeUnknownException`, preserves exact `InnerException` instance, invokes commit delegate once, and performs no retry and no rollback after Commit attempt.
  - `Commit1205RetriesCompleteTransactionAndSucceedsOnce`: **1/1 PASS** — verifies SQL deadlock `1205` at Commit triggers the existing bounded retry policy and persists a single valid Order without duplicate stock decrement.
  - Latest build (`Supermarket.Tests.csproj`): **0 warnings, 0 errors**.
  - Latest Checkout Integration Suite (`CheckoutRepositoryIntegrationTests`): **14/14 PASS** on `SingleStoreSupermarket_Test`.
  - Latest Checkout Unit Suite (`CheckoutServiceTests`): **17/17 PASS**.

All integration tests used `SingleStoreSupermarket_Test` after verifying the actual database via `TestDatabaseGuard`. Connection strings were supplied process-only from the approved local configuration and cleared in `finally`. Fixture cleanup completed without test failure.

## I. Known Limitations and Risks

- M08 Checkout Backend is **OWNER ACCEPTED** (2026-12-13) for the current Backend scope; Checkout UI and end-to-end UI acceptance remain separate future work.
- M08 has no persistent idempotency key (as previously approved). An ambiguous Commit (`CheckoutOutcomeUnknownException`) requires reconciliation before retry.
- Payment is a local success/failure simulator (`SuccessfulPaymentSimulator`), not a real payment gateway.
- `CostPrice`, below-cost warning, and product-image persistence remain deferred under the OWNER-approved M06 scope; schema was not expanded.
- WPF DI registration (`App.xaml.cs`), Customer Cart/Checkout views, and interaction flows are not part of the completed backend integration.
- M07 overall remains **IN PROGRESS** until its WPF UI scope is completed; acceptance of Cart Backend (`M07.3A/3B`) does not finish M07.
- MQTT remains deferred to **M11**.
- DEP-01 least-privilege SQL deployment remains backlog before deployment beyond the approved local demo exception. No permissions were changed by these milestones.
- Existing implementation plan/log contain historical status entries from before M08 integration; use the Git commits and this dated handover for the integrated M06–M08 snapshot. The plan/log were not edited in this task.

## J. Suggested Next Steps (not executed)

1. Wire the accepted Core services and Infrastructure repositories into the WPF composition root, then implement Customer Cart UI and Checkout interaction.
2. Complete the remaining M07 UI work and obtain separate acceptance for overall M07.
3. Plan Checkout UI and end-to-end UI acceptance as separate follow-up work (M08 Backend is already OWNER ACCEPTED).
4. Decide on a real payment-provider integration separately; the current simulator has no provider behavior.
5. Define future idempotency and reconciliation handling for ambiguous outcomes.
6. Resolve DEP-01 least-privilege deployment configuration before deployment outside the approved local demo environment.

No step in this list was started by this handover task.