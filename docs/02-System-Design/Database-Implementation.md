# Bước 2.5 — Triển khai SQL Server

Căn cứ: SRS v1.0 và Database Design v1.0. Giữ nguyên 7 bảng, không đổi yêu cầu. Ngày 26/11/2026.

## Thực hiện trong SSMS
1. Cài SQL Server Developer/Express và SSMS. Kết nối localhost hoặc .\SQLEXPRESS bằng Windows Authentication.
2. File > Open > File, mở từng script, nhấn F5 theo thứ tự 01, 02, 03, 04. Không chạy lại 01/02 trên dữ liệu đang sử dụng.
3. Refresh Databases, mở SingleStoreSupermarket > Tables. Kỳ vọng 7 bảng.

| Script | Nội dung | Kết quả kỳ vọng |
|---|---|---|
| 01_CreateDatabase.sql | Tạo database, 7 bảng, PK/FK/UQ/CHECK/DEFAULT | 7 bảng |
| 02_SeedData.sql | Seed dữ liệu trong transaction | 3 users, 3 categories, 4 products, 2 carts, 2 cart items, 0 orders/order items |
| 03_TestConstraints.sql | 11 kiểm thử âm độc lập, rollback | 11 PASS |
| 04_DemoCheckout.sql | Demo checkout, mặc định rollback | 1 đơn, 2 dòng, 60000 VNĐ, kho Coca 47, Oreo 18, giỏ rỗng trong transaction |

## Giải thích
CREATE DATABASE tạo database; USE chọn database; GO phân cách batch trong SSMS. IDENTITY sinh ID; PRIMARY KEY định danh; REFERENCES tạo FK (NO ACTION mặc định); UNIQUE chống trùng; CHECK kiểm tra miền giá trị; DEFAULT cung cấp giá trị khi bỏ qua cột; N'...' lưu Unicode. BEGIN TRAN/COMMIT/ROLLBACK bảo đảm tính nguyên tử. TRY/CATCH xử lý lỗi. Seed không giả định ID bắt đầu từ 1. Hash Identity V3 PBKDF2-HMAC-SHA512, salt riêng, 100000 vòng; tài khoản admin01/customer01/customer02 dùng Demo@123 chỉ cho demo. C# dùng PasswordHasher<TUser>.VerifyHashedPassword; không so sánh hash chuỗi trực tiếp. Không dùng mật khẩu demo trong production.

## Kiểm thử và giới hạn
Các test SQL chỉ kiểm tra constraints; chưa chứng minh phân quyền, chuyển trạng thái, MQTT, thanh toán, cạnh tranh nhiều client. Script 04 là demo SQL, không phải service checkout hoàn chỉnh: giả định thanh toán thành công và giá đã được chấp thuận, chưa có kiểm thử đồng thời hoặc MQTT. Khi triển khai service phải khóa giỏ, kiểm tra quyền, giá, chống đặt lặp, xử lý deadlock và publish sau commit. Không có SQL Server trong môi trường soạn file nên chưa chạy các script; mọi kết quả là kỳ vọng. Rollback có thể làm IDENTITY nhảy số. Không thêm index tùy chọn ở bước này. Chưa push GitHub.

## Lưu repository
`database/scripts/` chứa 4 script; `docs/03-System-Design/Database-Implementation.md` chứa tài liệu này. Bước 2.5 chỉ hoàn tất sau khi chạy và xác nhận kết quả SSMS.
