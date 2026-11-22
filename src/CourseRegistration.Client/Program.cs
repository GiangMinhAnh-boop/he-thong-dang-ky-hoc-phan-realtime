using System.Net;
using System.Net.Http.Json;

// Kết nối tới cổng 5000 (cổng API đang chạy)
var baseUrl = "http://localhost:5000";
using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

Console.WriteLine("=== BẮT ĐẦU KIỂM THỬ API ===\n");

// 1. Gọi GET /api/courses
Console.WriteLine("1. Đọc danh sách học phần:");
var courses = await http.GetFromJsonAsync<List<CourseDto>>("/api/courses");
foreach (var c in courses ?? [])
{
    Console.WriteLine($"   [{c.Id}] {c.Code} - {c.Name} ({c.EnrolledCount}/{c.MaxCapacity})");
}

// 2. Gọi POST /api/courses để tạo môn mới
Console.WriteLine("\n2. Thêm học phần mới:");
var newCourse = new CreateCourseRequest("INT3401", "Trí tuệ nhân tạo", 30);
var postResponse = await http.PostAsJsonAsync("/api/courses", newCourse);
if (postResponse.StatusCode == HttpStatusCode.Created)
{
    var created = await postResponse.Content.ReadFromJsonAsync<CourseDto>();
    Console.WriteLine($"   -> Thành công (201 Created): [{created?.Id}] {created?.Name}");
}

// 3. Gọi GET /api/courses/999 để test lỗi 404 Not Found
Console.WriteLine("\n3. Tìm học phần không tồn tại (ID = 999):");
var notFoundResponse = await http.GetAsync("/api/courses/999");
if (notFoundResponse.StatusCode == HttpStatusCode.NotFound)
{
    var error = await notFoundResponse.Content.ReadFromJsonAsync<ApiError>();
    Console.WriteLine($"   -> Lỗi 404: {error?.Message}");
}

// ================= DTO CỦA CLIENT =================
record CourseDto(int Id, string Code, string Name, int MaxCapacity, int EnrolledCount);
record CreateCourseRequest(string Code, string Name, int MaxCapacity);
record ApiError(string Code, string Message);