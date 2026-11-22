using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;

var baseUrl = "http://localhost:5000";
var hubConnection = new HubConnectionBuilder()
    .WithUrl($"{baseUrl}/hubs/courses")
    .WithAutomaticReconnect() // Tự động thử kết nối lại nếu rớt mạng
    .Build();

// Đăng ký nhận các loại thông điệp từ Server
hubConnection.On<string>("SystemMessage", msg => Console.WriteLine($"[Hệ Thống] {msg}"));
hubConnection.On<string>("PersonalMessage", msg => Console.WriteLine($"[Cá Nhân - Echo] {msg}"));
hubConnection.On<string>("GroupMessage", msg => Console.WriteLine($"[Nhóm] {msg}"));
hubConnection.On<string>("GlobalAnnouncement", msg => Console.WriteLine($"\n🚨 [LOA TOÀN TRƯỜNG - Broadcast] {msg} 🚨\n"));

hubConnection.On<CourseDto>("CourseCapacityUpdated", course => 
{
    Console.WriteLine($"\n[CẬP NHẬT NHÓM {course.Code}] Sĩ số mới: {course.EnrolledCount}/{course.MaxCapacity}");
});

await hubConnection.StartAsync();
Console.WriteLine("=== ĐÃ KẾT NỐI VÀO HỆ THỐNG ĐĂNG KÝ (SIGNALR) ===\n");

// 1. Test tính năng ECHO
Console.WriteLine("-> Đang kiểm tra trạng thái cá nhân (Echo)...");
await hubConnection.InvokeAsync("CheckMyStatus", "SV001");
await Task.Delay(1000);

// 2. Test tính năng GROUP (Tham gia nhóm INT3306)
Console.WriteLine("-> Đang đăng ký theo dõi môn INT3306 (Group)...");
await hubConnection.InvokeAsync("WatchCourse", "INT3306");
await Task.Delay(1000);

Console.WriteLine("\n[Bấm phím Enter để giả lập gửi POST Đăng ký môn INT3306...]");
using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

while (true)
{
    Console.ReadLine();
    var response = await http.PostAsJsonAsync("/api/courses/1/enroll", new { StudentId = "SV" + Random.Shared.Next(100, 999) });
    if (!response.IsSuccessStatusCode)
    {
        Console.WriteLine("❌ Đăng ký lỗi (Lớp đã đầy).");
    }
}
        
record CourseDto(int Id, string Code, string Name, int MaxCapacity, int EnrolledCount);