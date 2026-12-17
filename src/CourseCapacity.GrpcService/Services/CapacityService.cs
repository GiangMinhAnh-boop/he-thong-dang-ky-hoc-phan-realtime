using CourseRegistration.Grpc;
using Grpc.Core;

namespace CourseCapacity.GrpcService.Services;

public sealed class CapacityService(CourseCapacityStore store)
    : CourseRegistration.Grpc.CourseCapacityService.CourseCapacityServiceBase
{
    public override Task<CourseListReply> GetCourses(EmptyRequest request, ServerCallContext context)
    {
        var reply = new CourseListReply();
        reply.Courses.AddRange(store.GetAll());
        return Task.FromResult(reply);
    }

    public override Task<CourseInfo> GetCourse(CourseIdRequest request, ServerCallContext context)
    {
        var course = store.GetById(request.CourseId);
        if (course is null)
            throw new RpcException(new Status(StatusCode.NotFound, "Khong tim thay lop hoc phan."));

        return Task.FromResult(course);
    }

    public override Task<SeatChangeReply> ReserveSeat(CourseIdRequest request, ServerCallContext context)
    {
        var (found, full, course) = store.ReserveSeat(request.CourseId);
        if (!found)
            throw new RpcException(new Status(StatusCode.NotFound, "Khong tim thay lop hoc phan."));

        if (full)
            throw new RpcException(new Status(StatusCode.FailedPrecondition, "Lop hoc phan da du cho."));

        return Task.FromResult(new SeatChangeReply
        {
            Success = true,
            Message = "Giu cho thanh cong.",
            Course = course
        });
    }

    public override Task<SeatChangeReply> ReleaseSeat(CourseIdRequest request, ServerCallContext context)
    {
        var (found, course) = store.ReleaseSeat(request.CourseId);
        if (!found)
            throw new RpcException(new Status(StatusCode.NotFound, "Khong tim thay lop hoc phan."));

        return Task.FromResult(new SeatChangeReply
        {
            Success = true,
            Message = "Tra cho thanh cong.",
            Course = course
        });
    }
}