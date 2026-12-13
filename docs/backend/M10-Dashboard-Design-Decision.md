# M10 Dashboard Design & SQL-08 Verification

**Repository:** `hoanbach/SingleStore`
**Branch:** `integration/m06-m07-backend` | **Design Baseline HEAD:** `832188d8684a01def75895fa8df6e4a493d88bb9`
**Date:** 2026-12-13
**Phase:** M10.0 — Design & SQL-08 Verification (design decisions OWNER APPROVED on 2026-12-13; M10.1–M10.4 subsequently implemented at `72be20a` and `fb2acfd`)

---

## 1. Official Scope

Derived strictly from `docs/01.Requirement-Analysis/SRS.md` (`FR-09`), `docs/02-System-Design/Design-Review.md` (`DR-02`, `SQL-08`, `T16`), `docs/02-System-Design/UI-Design .md` (`ADM-01`, `ADM-01-E`, `Q04–Q06`), `docs/03-Implementation/Implementation-Plan.md` (`M10 3.10`), and `docs/03-Implementation/Codex-Prompts.md` (`P10`):

- **Role**: Admin-only (`DashboardView` / `DashboardViewModel`). Customer has no access to Dashboard or Statistics.
- **Core Capabilities**:
  - Revenue and order statistics filtered by **Hôm nay / 7 ngày / 30 ngày** (`Q06`).
  - Revenue counts **only `Status = 'Completed'`** orders, grouped/filtered by **`Orders.OrderDate`** (`DR-02`, `Q04`). Historical day revenue may change when an older order transitions to `Completed`; UI labels must state *"Doanh thu đơn hoàn tất theo ngày đặt hàng"*.
  - Daily revenue chart (`ADM-01`), active product count, low-stock alerts for integer stock **1–4** (`Q05`), out-of-stock count (**0**), top-selling products, recent orders, and empty state (`ADM-01-E`).
  - No extra chart types beyond what `ADM-01`/`ADM-01-E` specify unless approved; no schema changes; no new NuGet packages without approval.

---

## 2. SQL-08 Verification (`dbo.Orders.OrderDate`) — PASS

Verified against `database/script/01_CreateDatabase.sql` and read-only metadata queries on `SingleStoreSupermarket_Test` (via `TestDatabaseGuard` target check):

| Item | DDL (`01_CreateDatabase.sql`) | Live `SingleStoreSupermarket_Test` | Match |
|---|---|---|---|
| Column | `OrderDate` | `OrderDate` | Exact |
| Data Type | `DATETIME2(0)` | `datetime2(0)` | Exact |
| Nullability | `NOT NULL` | `IsNullable = False` | Exact |
| Default Constraint | `DEFAULT SYSDATETIME()` | `(sysdatetime())` | Exact |
| Indexes on `dbo.Orders` | `PRIMARY KEY (OrderId)` | `CLUSTERED` on `OrderId` (no index on `OrderDate`) | Exact |

**Server clock observation (`SingleStoreSupermarket_Test`)**:
- `SYSDATETIME()` = `2026-12-13 16:52:18`, `GETUTCDATE()` = `2026-12-13 09:52:18`, `DATEDIFF(MINUTE, GETUTCDATE(), SYSDATETIME()) = 420`.
- `OrderDate` is stored as timezone-naive `DATETIME2(0)` populated by SQL Server's `SYSDATETIME()`. The database does **not** store an explicit timezone ID or offset; therefore, C# must not convert `OrderDate` to UTC (consistent with `Order.cs`).

---

## 3. Date Boundary Specification

### Half-Open Calendar Intervals `[StartInclusive, EndExclusive)`

Let `Today` be `DATE` (`00:00:00`) and `Tomorrow = DATEADD(DAY, 1, Today)`:

| Period | StartInclusive | EndExclusive | Calendar Days Covered |
|---|---|---|---|
| **Today** | `Today 00:00:00` | `Tomorrow 00:00:00` | 1 day (today) |
| **Last 7 days** | `Today - 6 days 00:00:00` | `Tomorrow 00:00:00` | 7 days (today + 6 prior days) |
| **Last 30 days** | `Today - 29 days 00:00:00` | `Tomorrow 00:00:00` | 30 days (today + 29 prior days) |

- **Why half-open `[StartInclusive, EndExclusive)`**: `OrderDate` is `DATETIME2(0)`. Using `OrderDate >= @StartInclusive AND OrderDate < @EndExclusive` includes the entire start day (`00:00:00`) and entire end day (`23:59:59`) without off-by-one second gaps and remains sargable if an index on `OrderDate` is added later.
- **Client vs. SQL Server clock alignment**: Because `OrderDate` defaults to SQL Server `SYSDATETIME()`, production queries should anchor `Today` on SQL Server (`CAST(SYSDATETIME() AS DATE)`) by default so client/DB clock skew cannot exclude just-placed orders. `IStatisticsRepository` / `StatisticsService` should accept an optional `DateOnly? referenceDate = null` (or internal/test date parameter) for deterministic boundary testing.

---

## 4. Metric Definitions

| # | Metric | Formula & Source | Filter / Period Sensitivity | Status |
|---|---|---|---|---|
| 1 | **Total Orders** | `COUNT(*)` from `dbo.Orders` | Filtered by selected period (`OrderDate >= @StartInclusive AND OrderDate < @EndExclusive`), all statuses (`Pending`, `Confirmed`, `Completed`). | **OWNER APPROVED (2026-12-13)** |
| 2 | **Pending Orders** | `COUNT(*)` from `dbo.Orders` where `Status = N'Pending'` | Global all-time operational backlog (`Status = N'Pending'`, independent of selected period). | **OWNER APPROVED (2026-12-13)** |
| 3 | **Active Products** | `COUNT(*)` from `dbo.Products` where `IsActive = 1` | **Not period-sensitive** (current catalog state). | Official (`ADM-01`) / **OWNER APPROVED (2026-12-13)** |
| 4 | **Revenue** | `COALESCE(SUM(TotalAmount), 0)` from `dbo.Orders` | `Status = N'Completed'` AND `OrderDate >= @StartInclusive AND OrderDate < @EndExclusive` (DR-02). Orders placed on day D1 and completed on D2 count under D1. | Official (`DR-02`, `Q04`) / **OWNER APPROVED (2026-12-13)** |
| 5 | **Daily Revenue Chart** | `CAST(OrderDate AS DATE) AS [Date], COALESCE(SUM(TotalAmount), 0) AS Revenue` from `dbo.Orders` | `Status = N'Completed'` AND `OrderDate >= @StartInclusive AND OrderDate < @EndExclusive`; zero-filled for days in period with no completed orders. | Official (`DR-02`, `ADM-01`) / **OWNER APPROVED (2026-12-13)** |
| 6 | **Low Stock Products** | `dbo.Products` where `IsActive = 1 AND StockQuantity BETWEEN 1 AND 4` | **Not period-sensitive**; excludes `0` (Out of Stock) and inactive products (`Q05`: 1–4). | Official (`Q05`, `ADM-01`) / **OWNER APPROVED (2026-12-13)** |
| 7 | **Out of Stock Products** | `COUNT(*)` from `dbo.Products` where `IsActive = 1 AND StockQuantity = 0` | **Not period-sensitive**; excludes discontinued (`IsActive = 0`). | Official (`ADM-01`, `UI-Design`) / **OWNER APPROVED (2026-12-13)** |
| 8 | **Top Selling Products** | `TOP (@TopLimit)` (default 5) from `dbo.OrderItems oi JOIN dbo.Orders o ON o.OrderId = oi.OrderId` grouped by `oi.ProductId`, using latest `ProductNameSnapshot` selected by `o.OrderDate DESC, oi.OrderItemId DESC`, ranked by `SUM(oi.Quantity) DESC, SUM(oi.UnitPrice * oi.Quantity) DESC, ProductId ASC`. | `o.Status = N'Completed'` AND `o.OrderDate >= @StartInclusive AND o.OrderDate < @EndExclusive`. | **OWNER APPROVED (2026-12-13)** |
| 9 | **Recent Orders** | `TOP (@RecentLimit)` (default 5) from `dbo.Orders o JOIN dbo.Users u` ordered by `o.OrderDate DESC, o.OrderId DESC`. | Global latest orders across all statuses (independent of selected period). | **OWNER APPROVED (2026-12-13)** |
| 10 | **Empty State** | Zero orders/revenue in selected period: `Revenue = 0`, `TotalOrders = 0`, empty chart/top-selling/recent lists, while Active Products & Low/Out-of-Stock sections remain visible (`ADM-01-E`). | Triggered by real DB state; never fabricated. | Official (`ADM-01-E`) / **OWNER APPROVED (2026-12-13)** |

---

## 5. Query Design Proposal (ADO.NET)

- **Separate focused queries over one connection** in `StatisticsRepository` (avoiding `Orders × OrderItems` JOIN multiplication on `Orders.TotalAmount`):
  1. **Order summary & daily revenue**: `SELECT CAST(OrderDate AS DATE), Status, COUNT(*), COALESCE(SUM(TotalAmount), 0) FROM dbo.Orders WHERE OrderDate >= @StartInclusive AND OrderDate < @EndExclusive GROUP BY CAST(OrderDate AS DATE), Status;` (plus optional all-time pending count if decided).
  2. **Product & stock summary**: `SELECT COUNT(CASE WHEN IsActive = 1 THEN 1 END), COUNT(CASE WHEN IsActive = 1 AND StockQuantity = 0 THEN 1 END), COUNT(CASE WHEN IsActive = 1 AND StockQuantity BETWEEN 1 AND 4 THEN 1 END) FROM dbo.Products;` + list query for low-stock rows (`StockQuantity BETWEEN 1 AND 4 ORDER BY StockQuantity ASC, Name ASC`).
  3. **Top selling products (matching M10.3 `StatisticsRepository`)**: CTE `QualifyingLines` filters `o.Status = N'Completed' AND o.OrderDate >= @StartInclusive AND o.OrderDate < @EndExclusive` and assigns `ROW_NUMBER() OVER (PARTITION BY oi.ProductId ORDER BY o.OrderDate DESC, oi.OrderItemId DESC) AS SnapshotRank`; CTE `Aggregated` computes `SUM(Quantity) AS TotalQuantitySold` and `SUM(UnitPrice * Quantity) AS TotalRevenue` grouped by `ProductId`; the outer query selects `TOP (@TopLimit)` joining `Aggregated` with `QualifyingLines` where `SnapshotRank = 1` to return the latest `ProductNameSnapshot` (never `MAX(ProductNameSnapshot)`), ordered by `TotalQuantitySold DESC, TotalRevenue DESC, ProductId ASC`.
  4. **Recent orders**: `SELECT TOP (@RecentCount) ... FROM dbo.Orders o INNER JOIN dbo.Users u ON u.UserId = o.UserId ... ORDER BY o.OrderDate DESC, o.OrderId DESC;`.
- All queries use parameterized `SqlCommand` (`Microsoft.Data.SqlClient`), `CancellationToken`, `await using`, and sargable `[StartInclusive, EndExclusive)` predicates on `OrderDate`. No schema edits and no new NuGet packages.

---

## 6. Architecture Proposal

`WPF DashboardView / DashboardViewModel` → `Core StatisticsService` (`IStatisticsRepository`, `IUserSession`) → `Infrastructure StatisticsRepository` (`Func<SqlConnectionFactory>`) → `SQL Server`

- **Authorization**: `StatisticsService` enforces `UserRole.Admin` via `IUserSession.CurrentUser` before any repository call; `Customer` or unauthenticated callers are rejected with `StatisticsAuthorizationException` (or `UnauthorizedAccessException`).
- **Constraints**: Pure ADO.NET (no EF Core, no ASP.NET Core); no edits to `App.xaml.cs` or WPF during M10.0.

---

## 7. Decisions and Open Questions

| Decision | Official requirement | Recommended option | Status |
|---|---|---|---|
| **Date range semantics** | `Q06`: Today, 7 days, 30 days (`UI-Design .md`) | Half-open `[Today, Tomorrow)`, `[Today-6d, Tomorrow)`, `[Today-29d, Tomorrow)` | **OWNER APPROVED (2026-12-13)** |
| **Timezone / Clock** | `OrderDate` is `DATETIME2(0) DEFAULT SYSDATETIME()` (`01_CreateDatabase.sql`) | Anchor on SQL Server `CAST(SYSDATETIME() AS DATE)` (no UTC conversion); allow optional test date parameter | **OWNER APPROVED (2026-12-13)** |
| **Top selling definition** | `ADM-01` lists "sản phẩm bán chạy" without formula | `Status = 'Completed'` in period, ranked by `SUM(Quantity)` then `SUM(LineTotal)`, top 5 | **OWNER APPROVED (2026-12-13)** |
| **Period-affected metrics** | `DR-02` specifies Revenue & Daily chart by `OrderDate` | Revenue, Daily chart, Top selling, and Total Orders follow period; Pending Orders = all-time operational backlog | **OWNER APPROVED (2026-12-13)** |
| **Recent Orders definition** | `ADM-01` shows "đơn gần đây" | Top 5 latest orders globally (`ORDER BY OrderDate DESC, OrderId DESC`) | **OWNER APPROVED (2026-12-13)** |
| **Empty state** | `ADM-01-E`: zero revenue/orders, keep product/stock zones | Return empty collections + zero totals from real DB; no fake data | **OWNER APPROVED (2026-12-13)** |
| **Low-stock threshold** | `Q05`: 1–4 low stock; 0 out of stock | `IsActive = 1 AND StockQuantity BETWEEN 1 AND 4` (low), `= 0` (out) | **OWNER APPROVED (2026-12-13)** |
| **Authorization & Architecture** | `FR-09`, `SRS.md`: Admin-only Dashboard | Admin-only via `IUserSession`, ADO.NET `StatisticsRepository`, no EF Core / no schema change | **OWNER APPROVED (2026-12-13)** |

---

## 8. M10 Acceptance Criteria (`T16`)

1. **Authorization**: Only `Admin` can query Dashboard statistics; `Customer` and unauthenticated sessions are rejected before repository calls.
2. **DR-02 Date Allocation**: An order placed on day `D1` and completed on day `D2` is included in `D1`'s revenue and excluded from `D2`'s revenue; `Pending` and `Confirmed` orders are excluded from revenue.
3. **Date Boundaries**: Boundary orders at `00:00:00` and `23:59:59` of start/end dates are included accurately for Today, 7-day, and 30-day windows; orders 1 second outside `[StartInclusive, EndExclusive)` are excluded.
4. **Stock Thresholds**: Products with active stock `0`, `1`, `4`, `5` and inactive products are classified accurately (`1–4` in Low Stock; `0` in Out of Stock; `5` and inactive excluded).
5. **Empty State**: With zero orders in the period, totals/charts return `0`/empty while active product and stock metrics remain accurate.

---

## 9. Proposed Implementation Sequence (`M10.1–M10.4`)

1. **M10.1 — Core Contracts**: `DashboardPeriod` enum, DTOs (`DashboardSummaryDto`, `DailyRevenuePointDto`, `LowStockProductDto`, `TopSellingProductDto`, `RecentOrderDto`), `StatisticsExceptions`, `IStatisticsRepository`.
2. **M10.2 — `StatisticsService` + Unit Tests**: Admin-only authorization, date-range calculation & zero-fill daily series, `StatisticsServiceTests`.
3. **M10.3 — `StatisticsRepository` + Integration Tests (`T16`)**: Parameterized ADO.NET queries and `StatisticsRepositoryIntegrationTests` on `SingleStoreSupermarket_Test`.
4. **M10.4 — WPF `DashboardView` / `DashboardViewModel` & DI Wiring**: UI implementation (`ADM-01`, `ADM-01-E`) and `App.xaml.cs` registration (only when UI scope is assigned).
