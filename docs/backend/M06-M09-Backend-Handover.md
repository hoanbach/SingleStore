# Backend Handover — M06–M09

**Repository snapshot:** `integration/m06-m07-backend` as of 2026-12-13 (latest code commit `fb2acfd76b6681cda2b4b5d1ec2cf16432ff8927`)
**Revision date:** 2026-12-13
**Scope:** Backend handover for M06 Admin Catalog, M07 Shopping Cart Backend, M08 Checkout Backend, and M09 Orders Backend, with current branch status for M10–M12.

## Audience

This handover is for Backend maintainers and incoming developers who will take over, operate, or continue development of the SingleStore Supermarket backend. It summarizes the implemented Core and Infrastructure contracts, test configuration, verification evidence, accepted milestone boundaries, and remaining work.

> This handover reflects branch `integration/m06-m07-backend` as of 2026-12-13 through commits `f9a7671` (Integration Test Stabilization), `972d22b` (M09 Orders Backend), `72be20a` (M10 Dashboard Backend), and `fb2acfd` (M10 WPF Dashboard). Older milestone tables in `docs/03-Implementation/Implementation-Plan.md` and the opening summary of `Implementation-Log.md` predate M08–M10 integration and are not a current status source for M08–M10. This document records OWNER acceptance of M06, M07.3A/3B, and M08 (2026-12-13), while keeping M09 as **READY FOR OWNER ACCEPTANCE** and M10 pending desktop visual acceptance; it does not claim that any branch has been pushed.

## A. Executive Summary

M06–M09 provide backend catalog management, per-customer persistent shopping carts, transactional checkout, and order management/history using the existing WPF/Core/Infrastructure solution and SQL Server schema. Business rules, authorization, validation, SQL access, and persistence are implemented in Core services and Infrastructure repositories. Across M06–M09, the backend test suite contains **113 test methods** (**67** unit/regression and **46** integration): Catalog (`13`/`4`) and Cart (`16`/`18`) results are based on the earlier M08.9 verification, Checkout (`17`/`14`) was re-verified after M08.10F hardening, and Orders (`21`/`10`) was verified at the M09 Final Acceptance Audit (all 113 tests were not rerun together in a single run).

This scope does not complete the overall M07 milestone or WPF UI integration for M06–M09. Catalog/Cart/Checkout/Orders UI, payment-provider integration, MQTT (M11), deployment hardening (DEP-01), and end-to-end UI acceptance are outside this backend handover. The system is **not** declared production-ready. No schema change, Entity Framework Core layer, NuGet package addition, or ASP.NET Core conversion was introduced.

Milestone status supported by the available decisions:

| Scope | Status |
|---|---|
| M06 Admin Catalog Backend | **OWNER ACCEPTED** (12/12/2026); WPF UI not yet integrated. |
| M07 Shopping Cart | **M07.3A/3B Backend OWNER ACCEPTED**; overall M07 remains **IN PROGRESS** because Shopping, Product Detail, Cart UI, and DI are missing. |
| M08 Checkout Backend | **OWNER ACCEPTED** (2026-12-13); implemented, merged, and hardened through M08.10F. Checkout UI and DI are still missing. |
| M09 Orders Backend | **READY FOR OWNER ACCEPTANCE** (M09.1/M09.2/M09.3 PASS; `31/31` tests passed at M09 audit; committed at `972d22b`). Orders UI and DI are missing; not yet formally OWNER ACCEPTED. |
| M10 Dashboard & Statistics | **IMPLEMENTED / CODE REVIEW READY** (Backend committed at `72be20a`, WPF Dashboard committed at `fb2acfd`). Pending OWNER visual acceptance on desktop. |
| M11 MQTT | **NOT STARTED**. |
| M12 Final Testing & Hardening | **NOT STARTED**. |

## B. Git and Milestone History

| Change | Commit | Verified relationship |
|---|---|---|
| M06 Catalog Backend | `658af2ad76a3f0eef58473d450fac3760f87cda9` | 13 backend/test files; parent `62c1de3a2a4fd63b2445c88ff6ddd47b7cbbe6b7`. |
| M06/M07 acceptance documentation | `ce061b08893ed818c9685915cf440915612532e3` | Two implementation documents; parent is the M06 Catalog commit. |
| M07 Cart Backend | `4429b90e1cc108f0161871b001f2d4ed6abd022d` | 10 Core/Infrastructure/test files; based on `62c1de3`. |
| M06 + M07 integration | `b48b4632b732b6cddabf84d1f65fd5425ed079f5` | Merge of `ce061b0` and `4429b90`. |
| M08 Checkout Backend | `cd57c6318466d096a730b7df34b52bc2dfb83a08` | 17 Core/Infrastructure/test files; parent is `b48b463`. |
| M08 integration | `eee2cf8edd74a761d2c7543e9132aa98d7af7f77` | Merge of `b48b463` and `cd57c63`. |
| M08 hardening & handover commit | `832188d8684a01def75895fa8df6e4a493d88bb9` | M08.10A–F hardening and M06–M08 handover committed on `integration/m06-m07-backend`. |
| Integration Test Stabilization | `f9a76711645e1d85721dee5883e178b82c383940` | `DatabaseIntegrationCollection` serialization, stock concurrency assertion fix, and fixture cleanup hardening (`8` test files). |
| M09 Orders Backend | `972d22ba19d68aa332a470c2b63655e7adf4cd75` | M09 Core contracts, `OrderService`, `OrderRepository`, and unit/integration tests (`11` files). |
| M10 Dashboard Backend | `72be20a2f3aa2f5fbf87737aceb1a52aa22594f3` | M10 Core contracts, `StatisticsService`, `StatisticsRepository`, and unit/integration tests (`12` files). |
| M10 WPF Dashboard | `fb2acfd76b6681cda2b4b5d1ec2cf16432ff8927` | `DashboardView`, `DashboardViewModel`, DI registration, `AdminShellViewModel` wiring, and WPF/MVVM tests (`9` files). |

The current branch is `integration/m06-m07-backend` (snapshot as of 2026-12-13). M09 Orders Backend (`972d22b`), Integration Test Stabilization (`f9a7671`), M10 Dashboard Backend (`72be20a`), and M10 WPF Dashboard (`fb2acfd`) are committed locally on this branch; M09 is no longer an uncommitted worktree change. These are local history facts; this handover makes no claim about remote push status.

## C. Architecture

The solution contains `Supermarket.Core`, `Supermarket.Infrastructure`, `Supermarket.WPF`, and `Supermarket.Tests`.

- **Core** owns domain models, DTOs, enums, repository interfaces, services, validation, session authorization, and business exceptions. It does not reference Infrastructure or WPF.
- **Infrastructure** references Core and implements repositories using ADO.NET and `Microsoft.Data.SqlClient` against SQL Server.
- **WPF** references Core and Infrastructure. Its composition root is `src/Supermarket.WPF/App.xaml.cs`.
- **Tests** reference Core, Infrastructure, and WPF; the test project uses xUnit v3 and VSTest.

The intended call path is `View → ViewModel → Core Service → Repository Interface → Infrastructure Repository → SQL Server`. SQL and persistence logic reside in Infrastructure; business decisions reside in Core. WPF is not an ASP.NET Core Web API, and the project does not use EF Core.

**Current wiring limit:** `App.xaml.cs` retains the M05 foundation registrations (`IUserSession`/`UserSession`, `SqlConnectionFactory`, `IUserRepository`/`UserRepository`, `AuthService`) and now includes the M10 Dashboard registrations (`IStatisticsRepository`/`StatisticsRepository`, `StatisticsService`, `DashboardViewModel`, wired into `AdminShellViewModel` at `fb2acfd`). It still does **not** register `ProductService`, `CategoryService`, `CartService`, `CheckoutService`, `OrderService`, or their repository bindings (`IProductRepository`, `ICategoryRepository`, `ICartRepository`, `ICheckoutRepository`, `IPaymentSimulator`, `IOrderRepository`). Thus M06–M09 backend integration does not imply those milestone services are wired into WPF DI, navigation, or views.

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

## G. M09 — Orders Backend (READY FOR OWNER ACCEPTANCE)

### Contracts and files

- **Core DTOs** (`src/Supermarket.Core/DTOs/`): `OrderSearchCriteria`, `OrderSummaryDto`, `OrderItemDetailDto`, `OrderDetailDto`.
- **Core Enum & Exceptions**: `OrderStatusUpdateResult` (`Updated`, `NotFound`, `StatusConflict`) in `src/Supermarket.Core/Enums/OrderStatusUpdateResult.cs`; `OrderExceptions.cs` (`OrderAuthorizationException`, `OrderNotFoundException`, `OrderInvalidStatusTransitionException`, `OrderStatusConflictException`, `OrderValidationException`).
- **Core Interface & Service**: `IOrderRepository` (`src/Supermarket.Core/Interfaces/IOrderRepository.cs`) and `OrderService` (`src/Supermarket.Core/Services/OrderService.cs`).
- **Infrastructure Repository**: `OrderRepository` (`src/Supermarket.Infrastructure/Repositories/OrderRepository.cs`) using parameterized ADO.NET (`Microsoft.Data.SqlClient`).
- **Tests**: `OrderServiceTests` (`tests/Supermarket.Tests/Orders/OrderServiceTests.cs`) and `OrderRepositoryIntegrationTests` (`tests/Supermarket.Tests/Database/OrderRepositoryIntegrationTests.cs`).

### Behavior and invariants

- **Admin**: Searches and views all orders (`SearchAsync` by `OrderId`, customer `FullName` or `Username`, and `OrderStatus` using a single `JOIN dbo.Users` + `LEFT JOIN dbo.OrderItems` query computing `ItemCount = SUM(Quantity)` and `DistinctProductCount = COUNT(DISTINCT ProductId)`), views order details, and advances order status strictly sequentially (`Pending → Confirmed → Completed`) via `AdvanceStatusAsync`. Skipping steps, moving backward, self-transitions, and invalid enum values are rejected.
- **Customer**: Views only own order history (`GetByUserIdAsync` scoped by `IUserSession.CurrentUser.UserId`) and own order details (`GetDetailByIdAsync` enforces `requiredUserId = currentUser.UserId` in SQL). Accessing another customer's `OrderId` returns `OrderNotFoundException` without leaking order existence.
- **Snapshots**: Order details read `ProductNameSnapshot` and `UnitPrice` from `dbo.OrderItems`, remaining unchanged when `Products.Name` or `Products.Price` is updated later.
- **Concurrency & isolation**: `OrderRepository.UpdateStatusAsync` executes a conditional SQL update (`UPDATE dbo.Orders SET Status = @NewStatus WHERE OrderId = @OrderId AND Status = @ExpectedCurrentStatus`), distinguishing `Updated`, `NotFound`, and `StatusConflict` (`OrderStatusConflictException` at service level) so concurrent updates cannot overwrite each other. Status transitions never modify `PaymentStatus` or `Products.StockQuantity` and never call `CheckoutService` or `IPaymentSimulator`.

### M09 Audit Notes

- `ConcurrentStatusUpdatesAllowOnlyOneWinnerAndReturnStatusConflict` uses `Task.WhenAll` without a mid-method synchronization barrier before `UPDATE` (because `UpdateStatusAsync` is a single atomic SQL statement).
- WPF DI registration (`App.xaml.cs`) for `OrderService`/`IOrderRepository` belongs to the later WPF UI integration scope.

## H. Database and Configuration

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

Run the M06–M09 catalog, cart, checkout, and order service unit-test classes:

    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName~CatalogServiceTests|FullyQualifiedName~CartServiceTests|FullyQualifiedName~CheckoutServiceTests|FullyQualifiedName~OrderServiceTests"

Run all tests other than classes whose names include IntegrationTests:

    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName!~IntegrationTests"

### Integration tests

Run each repository integration-test class separately:

    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName~CatalogRepositoryIntegrationTests"
    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName~CartRepositoryIntegrationTests"
    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName~CheckoutRepositoryIntegrationTests"
    dotnet test .\tests\Supermarket.Tests\Supermarket.Tests.csproj --filter "FullyQualifiedName~OrderRepositoryIntegrationTests"

### Test database configuration and safety

TestDatabaseGuard reads the process environment variable SUPERMARKET_TEST_DB_CONNECTION_STRING first. To populate it from a locally protected file for this PowerShell process, use the following pattern and replace only the local file path; the connection string value is not printed by this assignment:

    $env:SUPERMARKET_TEST_DB_CONNECTION_STRING = (Get-Content -Raw '<local-protected-connection-string-file>').Trim()

Do not echo the variable or paste credentials into this document, source control, command history, or logs. Remove the process value after the run with:

    Remove-Item Env:SUPERMARKET_TEST_DB_CONNECTION_STRING -ErrorAction SilentlyContinue

Alternatively, place the raw connection string in the machine-local file tests/Supermarket.Tests/database-test.local.txt (one connection string, no sample credentials). The test project copies this file to its output directory when the source file exists. Keep the local file out of commits.

**Safety gate:** run Integration Tests only when TestDatabaseGuard accepts the configured database name as exactly SingleStoreSupermarket_Test. The guard checks the configured catalog before opening a connection, and each integration fixture verifies the opened connection database before fixture operations. If the guard skips the tests, rejects the catalog, or the database target cannot be confirmed, stop; do not redirect tests to another database.

## I. Verification Evidence (M08.9 Baseline, M08.10A–F Hardening & M09 Audit)

### Latest Test Method Inventory and Verification Scope

| Area | Unit/Regression | Integration | Verification Currency |
|---|---:|---:|---|
| Catalog | 13 | 4 | Based on earlier M08.9 verification (not rerun in final review) |
| Cart | 16 | 18 | Based on earlier M08.9 verification (not rerun in final review) |
| Checkout | 17 | 14 | Re-verified after M08.10F (`0` warnings, `0` errors) |
| Orders (M09) | 21 | 10 | Verified at M09 Final Acceptance Audit (`31/31` passed; `0` warnings, `0` errors) |
| **Total** | **67** | **46** | **113 test methods** |

> **Scope note:** Catalog (`13`/`4`) and Cart (`16`/`18`) results are carried forward from the M08.9 integration verification and were **not** rerun in the M09 audit. Checkout (`17`/`14`) was verified after M08.10F, and Orders (`21`/`10`) was verified at the M09 Final Acceptance Audit; all 113 tests were **not** rerun together in a single run.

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

All M08 and M09 integration tests used `SingleStoreSupermarket_Test` after verifying the actual database via `TestDatabaseGuard`. Connection strings were supplied process-only from the approved local configuration and cleared in `finally`. Fixture cleanup completed without test failure.

### M09 Final Acceptance Audit Results

- **M09.1 Core Contracts**: PASS (7 files).
- **M09.2 OrderService**: PASS (`OrderServiceTests`: **21/21 PASS**).
- **M09.3 OrderRepository**: PASS (`OrderRepositoryIntegrationTests`: **10/10 PASS** on `SingleStoreSupermarket_Test`).
- **Build (`Supermarket.Tests.csproj`)**: **0 warnings, 0 errors**.
- **M09 Total**: **31/31 tests Passed**.

## J. Known Limitations and Risks

- `App.xaml.cs` now includes M05 foundation and M10 Dashboard registrations (`IStatisticsRepository`, `StatisticsService`, `DashboardViewModel`), but has **not** registered DI bindings for M06–M09 services/repositories (`ProductService`, `CategoryService`, `CartService`, `CheckoutService`, `OrderService`, and their repositories).
- WPF UI integration for M06–M09 (`ProductManagementView`, `ShoppingView`, `CartView`, `OrderManagementView`, `OrderHistoryView`, `OrderDetailView`, and related dialogs) is not implemented in this backend scope.
- M08 Checkout Backend is **OWNER ACCEPTED** (2026-12-13); M09 Orders Backend is **READY FOR OWNER ACCEPTANCE** (not yet formally OWNER ACCEPTED); M10 Dashboard Backend and WPF Dashboard are implemented and code-review READY, but **not yet visually accepted on desktop by OWNER**. UI integration and end-to-end UI acceptance remain separate work.
- M08 has no persistent idempotency key (as previously approved). An ambiguous Commit (`CheckoutOutcomeUnknownException`) requires reconciliation before retry.
- Payment is a local success/failure simulator (`SuccessfulPaymentSimulator`), not a real payment gateway.
- `CostPrice`, below-cost warning, and product-image persistence remain deferred under the OWNER-approved M06 scope; schema was not expanded.
- M07 overall remains **IN PROGRESS** until its WPF UI scope is completed; acceptance of Cart Backend (`M07.3A/3B`) does not finish M07.
- MQTT remains deferred to **M11**.
- No database schema changes or unapproved NuGet packages were introduced.
- DEP-01 least-privilege SQL deployment remains backlog before deployment beyond the approved local demo exception. The system is **not** declared production-ready.
- M09 audit notes: concurrency test (`ConcurrentStatusUpdatesAllowOnlyOneWinnerAndReturnStatusConflict`) has no mid-method barrier before `UPDATE`, and WPF DI wiring for Orders belongs to later UI integration.
- Existing implementation plan/log contain historical status entries from before M08/M09 integration; use the Git commits and this dated handover for the integrated M06–M09 snapshot. The plan/log were not edited in this task.

## K. Suggested Next Steps (not executed)

1. OWNER performs visual acceptance of **M10 WPF Dashboard** on desktop.
2. Integrate WPF UI and DI (`App.xaml.cs`, Views, ViewModels, Dialogs) for **M06–M09** (completing remaining M07 Shopping/Product Detail/Cart UI and M06/M08/M09 screens).
3. OWNER performs formal acceptance of **M09 Orders Backend**.
4. Design and implement **M11 MQTT** (`OrderCreated`, `OrderStatusChanged`) after architecture approval.
5. Execute **M12 Final Verification & Hardening**, including resolving **DEP-01** least-privilege SQL deployment configuration and deciding future real payment-provider / reconciliation / idempotency requirements outside the approved local demo environment.

No step in this list was started by this handover task.