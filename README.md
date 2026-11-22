# HỆ THỐNG ĐĂNG KÝ HỌC PHẦN THỜI GIAN THỰC

## 1. Thông tin chung
* **Học phần:** Phát triển ứng dụng phân tán
* **Đề tài:** Hệ thống đăng ký học phần thời gian thực (Real-time Course Registration System)
* **Sinh viên thực hiện:** [Nhập Họ và Tên của bạn] - [Mã SV]
* **Công nghệ sử dụng:** .NET 10, ASP.NET Core Minimal API (RESTful), SignalR (WebSocket).

---

## 2. Kiến trúc hệ thống
Hệ thống kết hợp hai mô hình giao tiếp trên nền tảng .NET 10:
1. **RESTful API (Yêu cầu – Phản hồi):** Xử lý các thao tác nghiệp vụ chính như lấy danh sách học phần (`GET /api/courses`) và gửi yêu cầu đăng ký (`POST /api/courses/{courseId}/register`), kèm kiểm tra dữ liệu đầu vào và trả về mã trạng thái HTTP chuẩn (`200 OK`, `400 Bad Request`, `404 Not Found`).
2. **SignalR Hub (Đẩy dữ liệu thời gian thực):** Ngay sau khi một sinh viên đăng ký thành công qua REST API, máy chủ chủ động phát tán (broadcast) sự kiện `CourseSlotUpdated` qua đường dẫn `/hubs/courses` tới toàn bộ máy khách đang kết nối để cập nhật sĩ số lớp ngay lập tức mà không cần tải lại trang.
3. **Xử lý đồng thời (Concurrency):** Sử dụng `ConcurrentDictionary` kết hợp khóa `Lock` để ngăn chặn tranh chấp dữ liệu (race condition) khi nhiều sinh viên cùng đăng ký vào suất cuối cùng của lớp học phần.

---

## 3. Cấu trúc thư mục dự án
```text
Hệ thống đăng ký học phần thời gian thực/
├── CourseRegistration.slnx               # Tệp quản lý Solution (.NET 10)
├── README.md                             # Tài liệu báo cáo và hướng dẫn chạy
├── .gitignore                            # Loại bỏ thư mục biên dịch bin/, obj/
└── src/
    └── CourseRegistration.Api/
        ├── Program.cs                    # Mã nguồn chính (REST Endpoints, SignalR Hub, Service)
        └── CourseRegistration.Api.csproj # Cấu hình dự án .NET 10