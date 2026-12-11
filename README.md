# SingleStore

SingleStoreSupermarket — Aurafarming Store
Ứng dụng WPF một cửa hàng, dùng SQL Server trong môi trường demo nội bộ. M03 đã được nghiệm thu ngày 05/12/2026 với kết nối SQL và kiểm thử đọc. Toàn bộ M04 đã được chủ dự án nghiệm thu ngày 08/12/2026: 60 Passed/0 Failed/0 Skipped, Build 0 error/0 warning, kiểm tra trực quan 12 PASS/0 FAIL và 1 nội dung chưa kiểm tra (DPI Scaling). NuGet Audit không báo lỗ hổng theo nguồn hiện tại. Nhánh COMMIT checkout thật chưa được kiểm thử và thuộc milestone nghiệp vụ checkout.

Kiểm tra giao diện nền tảng M04.4.D
Mở SingleStoreSupermarket.sln bằng Visual Studio 2022 và nhấn F5: từ M05.4, MainWindow hiển thị LoginView với logo và ảnh nền đã cung cấp. Chủ dự án đã nghiệm thu trực quan LoginView ngày 11/12/2026. Để xem hai Shell và Dialog mà không thêm đăng nhập giả vào ứng dụng, mở Test Explorer, tìm PreviewShellAndDialogsWhenDebuggingSelectedTest, nhấp phải Debug Selected Tests. Test mở MainWindow và cửa sổ điều khiển riêng của Test Project. Bấm Mở Admin Shell hoặc Mở Customer Shell để xem DataTemplate, bấm Dialog xác nhận/thông báo để kiểm tra modal, Owner, focus, Enter/Esc; bấm Đăng xuất để kiểm tra trở về LoginView. Thử đổi kích thước, DPI và xem Debug → Windows → XAML Binding Failures. Đóng cửa sổ điều khiển để kết thúc test. Khi chạy Run All thông thường, fixture này kết thúc ngay và không xác nhận kiểm tra trực quan.

Sidebar Admin/Customer hiện có bốn vùng nút chưa tích hợp logo/icon; logo mới chỉ được dùng tại LoginView trong phạm vi M05.4. Rê chuột lên từng vùng khoảng 300 ms để xem Tooltip bên phải, dùng Tab để kiểm tra focus và bấm các vùng nút để kiểm tra điều hướng/Selected. Không lấy icon từ ảnh mockup làm tài nguyên ứng dụng.

Kiểm tra LoginView M05.4 bằng F5
Để thử đăng nhập mà không tác động database chính, cấu hình SUPERMARKET_DB_CONNECTION_STRING trỏ tới SingleStoreSupermarket_Test trên instance đã xác nhận, rồi khởi động lại Visual Studio từ phiên Windows nhận biến môi trường đó. Dùng tài khoản seed và mật khẩu đã được cấp riêng; không ghi mật khẩu vào repository hoặc ảnh chụp màn hình.

Nhấn F5: kiểm tra ảnh quầy rau, logo, màu sắc, chữ tiếng Việt và cửa sổ mở ở Login; thử resize, DPI và xem Debug → Windows → XAML Binding Failures.
Dùng Tab đi qua Username, PasswordBox, icon con mắt và Đăng nhập; kiểm tra focus. Nhập mật khẩu, bật/tắt icon con mắt rồi nhấn Enter để đăng nhập.
Thử sai thông tin: phải ở lại Login và thấy lỗi tiếng Việt; mật khẩu được xóa khỏi ô nhập sau mỗi lần bấm Đăng nhập. Thử Username dài hơn 50 ký tự: nút đăng nhập phải bị khóa. Khi đang xử lý, nút và ô nhập phải bị khóa để tránh gửi lặp.
Đăng nhập Admin: vào Admin Shell/Dashboard; đăng xuất: quay về Login sạch. Đăng nhập Customer: vào Customer Shell/Mua sắm; đăng xuất và kiểm tra phiên cũ không còn. Nội dung trang nghiệp vụ trong Shell thuộc milestone sau.
Nút hiện/ẩn dùng icon con mắt vẽ bằng WPF; ô Username và Mật khẩu cũng có icon trong ô nhập. Logo Login sử dụng file PNG tách nền do chủ dự án cung cấp. Chủ dự án xác nhận M05.4 đạt 19/20 nội dung thủ công, 0 FAIL; chỉ còn thao tác nhấn đăng nhập lặp chưa thử thủ công. Test tự động M05.5 đã kiểm tra nút bị vô hiệu và Repository chỉ được gọi một lần khi xác thực đang chờ.

M05 ACCEPTED WITH EXCEPTION ngày 11/12/2026: 114 test Passed, Build 0 error/0 warning theo lần kiểm tra có thay đổi code; SQL-02 được chủ dự án chấp nhận với ngoại lệ Windows Authentication local. Tài khoản kết nối hiện có quyền sysadmin/db_owner; việc dùng principal với quyền tối thiểu nằm ở backlog Deployment DEP-01 trong Implementation-Plan.md. Không dùng kết nối quyền cao này làm cấu hình triển khai ngoài demo local đã duyệt.

Chủ dự án đã kiểm tra trực quan M04.4 với 12 PASS/0 FAIL; DPI Scaling chưa kiểm tra và được chuyển sang giai đoạn UI cùng logo/icon chính thức, nội dung View và tinh chỉnh mockup. M04.5 không chạy lại F5 thủ công; mở Test Explorer và Run All để nghiệm thu lại 60 test nếu cần.

Các phần còn lại sau M04: hoàn thiện sidebar icon-only cho Admin/Customer bằng logo/icon chính thức, Tooltip trên icon thật, nội dung các View và kiểm thử DPI trong giai đoạn UI; kiểm thử ánh xạ SQL–enum khi Repository thật được triển khai. Không dùng ảnh mockup làm asset runtime khi chưa được duyệt.

Cấu hình kết nối local (M03)
Ứng dụng đọc SUPERMARKET_DB_CONNECTION_STRING khi cần tạo kết nối tới database được cấu hình; khi nghiệm thu Login M05, biến này phải trỏ tới SingleStoreSupermarket_Test như phần hướng dẫn F5 ở trên. Integration Test ưu tiên SUPERMARKET_TEST_DB_CONNECTION_STRING; nếu biến này thiếu, Test Project đọc file local tests/Supermarket.Tests/database-test.local.txt. Test luôn từ chối database không tên SingleStoreSupermarket_Test. Biến môi trường và file local không được lưu trong Git. Nếu dùng file .env để tự quản lý biến môi trường, file đó đã được .gitignore loại trừ; ứng dụng không tự nạp .env.

Ví dụ cho máy SQL Server local đã được chủ dự án xác nhận, dùng Windows Authentication và không chứa mật khẩu:

$env:SUPERMARKET_DB_CONNECTION_STRING = 'Server=.\SQLEXPRESS01;Database=SingleStoreSupermarket;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
$env:SUPERMARKET_TEST_DB_CONNECTION_STRING = 'Server=.\SQLEXPRESS01;Database=SingleStoreSupermarket_Test;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
SQL Server local hiện dùng chứng chỉ chưa được Windows tin cậy. Encrypt=True vẫn mã hóa đường truyền, nhưng TrustServerCertificate=True bỏ bước xác thực danh tính server; chỉ dùng cách này trong demo local/LAN tin cậy. Trên máy khác hoặc môi trường thật, cài chứng chỉ được tin cậy và dùng TrustServerCertificate=False. Nếu chọn biến môi trường, Visual Studio cần được mở từ phiên shell đã đặt biến hoặc khởi động lại sau khi thiết lập biến cho tài khoản Windows; cửa sổ đang mở không tự nhận biến mới.

Để Test Explorer chạy integration test khi mở Visual Studio từ Start Menu, tạo tests/Supermarket.Tests/database-test.local.txt với một dòng connection string cho database test. Ví dụ trên máy đã xác nhận:

Server=localhost\SQLEXPRESS01;Database=SingleStoreSupermarket_Test;Integrated Security=True;Encrypt=True;TrustServerCertificate=True
File này đã được tạo trên máy phát triển hiện tại, nằm trong .gitignore và được Build sao chép vào output của Test Project. Sau khi chỉnh file, Build Solution rồi Run All trong Test Explorer; không cần đặt biến môi trường. Trên máy khác phải tạo file local tương ứng hoặc đặt biến môi trường. Nếu thiếu cả hai, các integration test cần kết nối SQL sẽ Skipped với thông báo cấu hình thiếu; nếu trỏ sai database, test thất bại trước khi mở kết nối.

Chạy test không cần SQL bằng dotnet test SingleStoreSupermarket.sln --filter "Category!=Integration". Chạy integration bằng dotnet test SingleStoreSupermarket.sln --filter "Category=Integration" sau khi database test đã được tạo và seed. Không chạy script 01–02 nguyên bản trên database chính để chuẩn bị test.

Trên máy khác, xác nhận lại instance, quyền Windows Authentication và tên database chính trước khi cấu hình. Database test cần tên chính xác SingleStoreSupermarket_Test, schema dbo từ bản sao của database/script/01_CreateDatabase.sql và dữ liệu mẫu từ bản sao của 02_SeedData.sql, trong đó mọi tham chiếu SingleStoreSupermarket đã đổi thành SingleStoreSupermarket_Test. Kiểm tra các lệnh CREATE DATABASE, USE và ghi dữ liệu trước khi chạy; không chạy bản gốc để chuẩn bị test. Nếu dùng sqlcmd với script UTF-8, thêm -f 65001 để giữ đúng tên tiếng Việt trong seed; -C chỉ dùng cho chứng chỉ local chưa được tin cậy. Sau khi đặt biến môi trường, mở lại Visual Studio 2022 để Test Explorer nhận cấu hình mới.
