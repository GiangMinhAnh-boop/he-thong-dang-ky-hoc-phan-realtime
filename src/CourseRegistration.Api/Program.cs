// >>> [THÊM MỚI - TUẦN 6: using]
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CourseRegistration.Contracts;
using CourseRegistration.Grpc;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.SignalR;
using RabbitMQ.Client;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSignalR();

// Doc dia chi gRPC tu cau hinh (mac dinh localhost:5101)
var capacityGrpcUrl = builder.Configuration["GrpcServices:CapacityUrl"] ?? "http://localhost:5101";
builder.Services.AddSingleton(_ => GrpcChannel.ForAddress(capacityGrpcUrl));
builder.Services.AddSingleton(provider =>
    new CourseCapacityService.CourseCapacityServiceClient(
        provider.GetRequiredService<GrpcChannel>()));

// >>> [THÊM MỚI - TUẦN 6: dang ky DI cho RabbitMQ]
builder.Services.AddSingleton<RegistrationJobStore>();
builder.Services.AddSingleton<RabbitMqPublisher>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// Danh sach dang ky tam luu RAM
var regLock = new object();
var registrations = new List<Registration>();
var nextRegId = 1;
var pendingSubjectKeys = new HashSet<(string StudentId, string SubjectCode)>();

// ================= 1. REST API (GOI COURSE CAPACITY QUA gRPC) =================

// GET /courses
app.MapGet("/courses", async (
    CourseCapacityService.CourseCapacityServiceClient capacityClient,
    CancellationToken ct) =>
{
    try
    {
        var reply = await capacityClient.GetCoursesAsync(
            new EmptyRequest(),
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: ct);

        return Results.Ok(reply.Courses.Select(ToCourseDto).ToList());
    }
    catch (RpcException ex)
    {
        return MapGrpcError(ex);
    }
});

// GET /courses/{id}
app.MapGet("/courses/{id:int}", async (
    int id,
    CourseCapacityService.CourseCapacityServiceClient capacityClient,
    CancellationToken ct) =>
{
    try
    {
        var course = await capacityClient.GetCourseAsync(
            new CourseIdRequest { CourseId = id },
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: ct);

        return Results.Ok(ToCourseDto(course));
    }
    catch (RpcException ex)
    {
        return MapGrpcError(ex);
    }
});

// POST /registrations
app.MapPost("/registrations", async (
    CreateRegistrationRequest req,
    CourseCapacityService.CourseCapacityServiceClient capacityClient,
    IHubContext<CourseHub> hub,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.StudentId))
        return Results.BadRequest(new ApiError("INVALID_STUDENT", "Ma sinh vien khong duoc rong."));

    var studentId = req.StudentId.Trim();

    CourseListReply allCoursesReply;
    try
    {
        allCoursesReply = await capacityClient.GetCoursesAsync(
            new EmptyRequest(),
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: ct);
    }
    catch (RpcException ex)
    {
        return MapGrpcError(ex);
    }

    var courseMap = allCoursesReply.Courses.Select(ToCourseDto).ToDictionary(c => c.Id);
    if (!courseMap.TryGetValue(req.CourseId, out var targetCourse))
        return Results.NotFound(new ApiError("NOT_FOUND", "Khong tim thay lop hoc phan."));

    var targetSubject = GetSubjectCode(targetCourse.Code);
    var pendingKey = (studentId.ToUpperInvariant(), targetSubject.ToUpperInvariant());

    lock (regLock)
    {
        var activeRegs = registrations
            .Where(r => r.StudentId.Equals(studentId, StringComparison.OrdinalIgnoreCase) &&
                        r.Status == "Active")
            .ToList();

        if (activeRegs.Any(r => r.CourseId == req.CourseId))
            return Results.Conflict(new ApiError("DUPLICATE", "Sinh vien da dang ky lop hoc phan nay."));

        var conflictCourse = activeRegs
            .Select(r => courseMap.GetValueOrDefault(r.CourseId))
            .FirstOrDefault(c => c is not null &&
                GetSubjectCode(c.Code).Equals(targetSubject, StringComparison.OrdinalIgnoreCase));

        if (conflictCourse is not null)
            return Results.Conflict(new ApiError(
                "DUPLICATE_SUBJECT",
                $"Sinh vien da dang ky lop {conflictCourse.Code} cua hoc phan {targetSubject}. Vui long huy lop cu truoc khi doi sang {targetCourse.Code}."));

        if (!pendingSubjectKeys.Add(pendingKey))
            return Results.Conflict(new ApiError(
                "REGISTRATION_IN_PROGRESS",
                $"Yeu cau dang ky hoc phan {targetSubject} cua sinh vien {studentId} dang duoc xu ly."));
    }

    SeatChangeReply reply;
    Registration reg;
    Course updatedCourse;

    try
    {
        reply = await capacityClient.ReserveSeatAsync(
            new CourseIdRequest { CourseId = req.CourseId },
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: ct);

        updatedCourse = ToCourseDto(reply.Course);

        lock (regLock)
        {
            reg = new Registration(nextRegId++, studentId, req.CourseId, "Active", DateTime.UtcNow);
            registrations.Add(reg);
        }
    }
    catch (RpcException ex)
    {
        return MapGrpcError(ex);
    }
    finally
    {
        lock (regLock)
        {
            pendingSubjectKeys.Remove(pendingKey);
        }
    }

    await hub.Clients.Group(updatedCourse.Code).SendAsync("CourseCapacityUpdated", updatedCourse, ct);
    if (updatedCourse.EnrolledCount == updatedCourse.MaxCapacity)
    {
        await hub.Clients.All.SendAsync(
            "GlobalAnnouncement",
            $"[THONG BAO] Lop {updatedCourse.Code} da CHINH THUC DAY!",
            ct);
    }

    return Results.Created($"/registrations/{reg.Id}", new { Registration = reg, Course = updatedCourse });
});

// DELETE /registrations/{id}
app.MapDelete("/registrations/{id:int}", async (
    int id,
    CourseCapacityService.CourseCapacityServiceClient capacityClient,
    IHubContext<CourseHub> hub,
    CancellationToken ct) =>
{
    Registration? reg;
    lock (regLock)
    {
        reg = registrations.FirstOrDefault(r => r.Id == id && r.Status == "Active");
    }

    if (reg is null)
        return Results.NotFound(new ApiError("NOT_FOUND", "Khong tim thay luot dang ky dang hoat dong."));

    SeatChangeReply reply;
    try
    {
        reply = await capacityClient.ReleaseSeatAsync(
            new CourseIdRequest { CourseId = reg.CourseId },
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: ct);
    }
    catch (RpcException ex)
    {
        return MapGrpcError(ex);
    }

    lock (regLock)
    {
        var regIndex = registrations.FindIndex(r => r.Id == id && r.Status == "Active");
        if (regIndex >= 0)
            registrations[regIndex] = registrations[regIndex] with { Status = "Cancelled" };
    }

    var updatedCourse = ToCourseDto(reply.Course);
    await hub.Clients.Group(updatedCourse.Code).SendAsync("CourseCapacityUpdated", updatedCourse, ct);

    return Results.Ok(new { Message = "Huy dang ky thanh cong.", RegistrationId = id, Course = updatedCourse });
});

// GET /students/{studentId}/registrations
app.MapGet("/students/{studentId}/registrations", async (
    string studentId,
    CourseCapacityService.CourseCapacityServiceClient capacityClient,
    CancellationToken ct) =>
{
    List<Registration> studentRegs;
    lock (regLock)
    {
        studentRegs = registrations
            .Where(r => r.StudentId.Equals(studentId, StringComparison.OrdinalIgnoreCase) && r.Status == "Active")
            .ToList();
    }

    if (studentRegs.Count == 0)
        return Results.Ok(Array.Empty<object>());

    try
    {
        var reply = await capacityClient.GetCoursesAsync(
            new EmptyRequest(),
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: ct);

        var courseMap = reply.Courses.Select(ToCourseDto).ToDictionary(c => c.Id);
        var list = studentRegs
            .Select(r => new
            {
                r.Id,
                r.StudentId,
                r.Status,
                r.CreatedAt,
                Course = courseMap.GetValueOrDefault(r.CourseId)
            })
            .ToList();

        return Results.Ok(list);
    }
    catch (RpcException ex)
    {
        return MapGrpcError(ex);
    }
});

// ================= 2. GRAPHQL ENDPOINT (TUAN 4 - LAY DU LIEU QUA gRPC) =================
app.MapPost("/graphql", async (
    GraphqlRequest request,
    CourseCapacityService.CourseCapacityServiceClient capacityClient,
    CancellationToken ct) =>
{
    try
    {
        var reply = await capacityClient.GetCoursesAsync(
            new EmptyRequest(),
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: ct);

        var courses = reply.Courses.Select(ToCourseDto).ToList();
        var response = ExecuteQuery(request.Query, courses);
        return response.HasErrors
            ? Results.BadRequest(response)
            : Results.Ok(response);
    }
    catch (RpcException ex)
    {
        return MapGrpcError(ex);
    }
});

// ================= 3. SIGNALR HUB (TUAN 3) =================
app.MapHub<CourseHub>("/hubs/courses");

// >>> [THÊM MỚI - TUẦN 6: endpoint RabbitMQ bat dong bo]
// ================= 4. RABBITMQ ASYNC REGISTRATION (TUAN 6) =================
app.MapPost("/api/registrations/async", async (
    AsyncRegistrationRequest request,
    RegistrationJobStore store,
    RabbitMqPublisher publisher,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.StudentId))
        return Results.BadRequest(new ApiError("INVALID_STUDENT", "Ma sinh vien khong duoc rong."));
    if (request.CourseId <= 0)
        return Results.BadRequest(new ApiError("INVALID_COURSE", "Ma lop hoc phan khong hop le."));

    var studentId = request.StudentId.Trim();
    var jobId = store.CreateProcessingJob();
    var job = new RegistrationJobMessage(
        jobId,
        studentId,
        request.CourseId,
        request.Priority,
        DateTimeOffset.UtcNow);

    await publisher.PublishAsync(job, ct);

    return Results.Accepted(
        $"/api/registrations/async/{jobId}",
        new RegistrationAcceptedResponse(jobId, "Processing", $"/api/registrations/async/{jobId}"));
});

app.MapGet("/api/registrations/async/{jobId:int}", (
    int jobId,
    RegistrationJobStore store) =>
{
    var status = store.GetStatus(jobId);
    return status is null
        ? Results.NotFound(new ApiError("NOT_FOUND", "Khong tim thay phieu dang ky."))
        : Results.Ok(new RegistrationStatusResponse(jobId, status));
});

app.Run();

// ================= HAM HO TRO =================
static Course ToCourseDto(CourseInfo c) =>
    new(c.Id, c.Code, c.Name, c.MaxCapacity, c.EnrolledCount);

static string GetSubjectCode(string code)
{
    var dotIndex = code.IndexOf('.');
    return dotIndex > 0 ? code[..dotIndex].Trim() : code.Trim();
}

static IResult MapGrpcError(RpcException ex) => ex.StatusCode switch
{
    StatusCode.NotFound => Results.NotFound(new ApiError("NOT_FOUND", ex.Status.Detail)),
    StatusCode.FailedPrecondition => Results.BadRequest(new ApiError("COURSE_FULL", ex.Status.Detail)),
    StatusCode.InvalidArgument => Results.BadRequest(new ApiError("INVALID_ARGUMENT", ex.Status.Detail)),
    StatusCode.DeadlineExceeded => Results.Json(
        new ApiError("CAPACITY_TIMEOUT", "CourseCapacity Service phan hoi qua han."),
        statusCode: StatusCodes.Status504GatewayTimeout),
    _ => Results.Json(
        new ApiError("CAPACITY_UNAVAILABLE", $"Khong goi duoc CourseCapacity Service ({ex.StatusCode}): {ex.Status.Detail}"),
        statusCode: StatusCodes.Status503ServiceUnavailable)
};

static GraphqlResponse ExecuteQuery(string? query, List<Course> courses)
{
    if (string.IsNullOrWhiteSpace(query))
        return GraphqlResponse.FromError("Truy van GraphQL khong duoc rong.");

    var requestedFields = ParseCourseFields(query);
    if (requestedFields.Count == 0)
        return GraphqlResponse.FromError("Truy van can co dang: query { courses { id code name } }.");

    var supportedFields = new HashSet<string>(StringComparer.Ordinal)
        { "id", "code", "name", "maxCapacity", "enrolledCount", "remainingSeats" };

    var unsupported = requestedFields
        .Where(f => !supportedFields.Contains(f))
        .ToArray();

    if (unsupported.Length > 0)
        return GraphqlResponse.FromError(
            $"Truong khong ho tro: {string.Join(", ", unsupported)}. " +
            $"Cac truong ho tro: {string.Join(", ", supportedFields)}");

    var shaped = courses
        .Select(c => ShapeCourse(c, requestedFields))
        .ToArray();

    return GraphqlResponse.FromData(new Dictionary<string, object?>
    {
        ["courses"] = shaped
    });
}

static List<string> ParseCourseFields(string query)
{
    var normalized = Regex.Replace(query, @"\s+", " ");
    var match = Regex.Match(
        normalized,
        @"courses\s*\{\s*(?<fields>[A-Za-z\s]+?)\s*\}",
        RegexOptions.IgnoreCase);

    if (!match.Success)
        return [];

    return match.Groups["fields"].Value
        .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.Ordinal)
        .ToList();
}

static Dictionary<string, object?> ShapeCourse(Course course, List<string> fields)
{
    var shaped = new Dictionary<string, object?>();
    foreach (var field in fields)
    {
        shaped[field] = field switch
        {
            "id" => course.Id,
            "code" => course.Code,
            "name" => course.Name,
            "maxCapacity" => course.MaxCapacity,
            "enrolledCount" => course.EnrolledCount,
            "remainingSeats" => course.RemainingSeats,
            _ => null
        };
    }
    return shaped;
}

// ================= MODELS & DTOs =================
record Course(int Id, string Code, string Name, int MaxCapacity, int EnrolledCount)
{
    public int RemainingSeats => Math.Max(0, MaxCapacity - EnrolledCount);
}

record Registration(int Id, string StudentId, int CourseId, string Status, DateTime CreatedAt);
record CreateRegistrationRequest(string StudentId, int CourseId);
record ApiError(string Code, string Message);
record GraphqlRequest(string Query);

sealed record GraphqlResponse(Dictionary<string, object?>? Data, string[]? Errors)
{
    public bool HasErrors => Errors is { Length: > 0 };
    public static GraphqlResponse FromData(Dictionary<string, object?> data) => new(data, null);
    public static GraphqlResponse FromError(string message) => new(null, [message]);
}

// ================= SIGNALR HUB =================
public class CourseHub : Hub
{
    public async Task CheckMyStatus(string studentId)
    {
        await Clients.Caller.SendAsync("PersonalMessage", $"He thong xac nhan tai khoan {studentId} dang truc tuyen.");
    }

    public async Task WatchCourse(string courseCode)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, courseCode);
        await Clients.Group(courseCode).SendAsync("GroupMessage", $"[Log] Mot sinh vien vua bat theo doi lop {courseCode}.");
    }

    public override async Task OnConnectedAsync()
    {
        await Clients.All.SendAsync("SystemMessage", $"Client {Context.ConnectionId[..8]} vua ket noi.");
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await Clients.All.SendAsync("SystemMessage", $"Client {Context.ConnectionId[..8]} da ngat ket noi.");
        await base.OnDisconnectedAsync(exception);
    }
}

// >>> [THÊM MỚI - TUẦN 6: store & publisher RabbitMQ]
// ================= RABBITMQ STORE & PUBLISHER (TUAN 6) =================
public sealed class RegistrationJobStore
{
    private int _nextJobId = 1000;
    private readonly ConcurrentDictionary<int, string> _statuses = new();

    public int CreateProcessingJob()
    {
        var jobId = Interlocked.Increment(ref _nextJobId);
        _statuses[jobId] = "Processing";
        return jobId;
    }

    public string? GetStatus(int jobId) =>
        _statuses.GetValueOrDefault(jobId);
}

public sealed class RabbitMqPublisher(IConfiguration configuration)
{
    private readonly string _hostName = configuration["RabbitMq:HostName"] ?? "localhost";

    public async Task PublishAsync(RegistrationJobMessage job, CancellationToken ct)
    {
        var factory = new ConnectionFactory { HostName = _hostName };
        await using var connection = await factory.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

        await channel.QueueDeclareAsync(
            queue: MessagingNames.RegistrationQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: ct);

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(job));
        var properties = new BasicProperties
        {
            ContentType = "application/json",
            MessageId = job.JobId.ToString(CultureInfo.InvariantCulture),
            Persistent = true
        };

        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: MessagingNames.RegistrationQueue,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: ct);
    }
}