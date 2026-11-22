using Microsoft.AspNetCore.SignalR;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSignalR();
var app = builder.Build();

// Dữ liệu mẫu (Cho lớp INT3306 sắp đầy để test Broadcast)
var courses = new List<CourseDto>
{
    new(1, "INT3306", "Phát triển ứng dụng phân tán", 40, 38), 
    new(2, "INT2204", "Lập trình hướng đối tượng", 50, 20)
};

app.MapGet("/api/courses", () => Results.Ok(courses));

// POST: Đăng ký môn học
app.MapPost("/api/courses/{id:int}/enroll", async (int id, EnrollRequest request, IHubContext<CourseHub> hub) =>
{
    var index = courses.FindIndex(c => c.Id == id);
    if (index < 0) return Results.NotFound(new ApiError("NOT_FOUND", "Không tìm thấy lớp."));

    var current = courses[index];
    if (current.EnrolledCount >= current.MaxCapacity)
        return Results.BadRequest(new ApiError("FULL", "Lớp đã đầy."));

    var updated = current with { EnrolledCount = current.EnrolledCount + 1 };
    courses[index] = updated;

    // 1. GROUP MESSAGE: Báo sĩ số mới cho những ai đang theo dõi môn này
    await hub.Clients.Group(updated.Code).SendAsync("CourseCapacityUpdated", updated);

    // 2. BROADCAST (ALL): Nếu lớp vừa đầy, thông báo bằng Loa Toàn Trường cho tất cả Client
    if (updated.EnrolledCount == updated.MaxCapacity)
    {
        await hub.Clients.All.SendAsync("GlobalAnnouncement", $"[THÔNG BÁO] Lớp {updated.Code} đã CHÍNH THỨC ĐẦY!");
    }

    return Results.Ok(new { Message = "Đăng ký thành công!", Course = updated });
});

app.MapHub<CourseHub>("/hubs/courses");
app.Run();

// ================= DTOs =================
public record CourseDto(int Id, string Code, string Name, int MaxCapacity, int EnrolledCount);
public record EnrollRequest(string StudentId);
public record ApiError(string Code, string Message);

// ================= HUB CHO ĐỀ TÀI (Thay cho PingHub) =================
public class CourseHub : Hub
{
    // ECHO: Client tự tra cứu hệ thống
    public async Task CheckMyStatus(string studentId)
    {
        await Clients.Caller.SendAsync("PersonalMessage", $"Hệ thống xác nhận tài khoản {studentId} đang trực tuyến.");
    }

    // JOIN GROUP: Đăng ký nhận thông báo thay đổi của 1 môn cụ thể
    public async Task WatchCourse(string courseCode)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, courseCode);
        await Clients.Group(courseCode).SendAsync("GroupMessage", $"[Log] Một sinh viên vừa bật theo dõi lớp {courseCode}.");
    }

    // SYSTEM MESSAGES: Vòng đời kết nối
    public override async Task OnConnectedAsync()
    {
        await Clients.All.SendAsync("SystemMessage", $"Client {Context.ConnectionId[..8]} vừa kết nối vào cổng đăng ký.");
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await Clients.All.SendAsync("SystemMessage", $"Client {Context.ConnectionId[..8]} đã rời khỏi cổng đăng ký.");
        await base.OnDisconnectedAsync(exception);
    }
}