using CourseRegistration.Grpc;

namespace CourseCapacity.GrpcService.Services;

public sealed class CourseCapacityStore
{
    private readonly object _lock = new();
    private readonly List<CourseState> _courses =
    [
        new(1, "INT3306.N1", "Phat trien ung dung phan tan (N1)", 40, 38),
        new(2, "INT2204.N1", "Lap trinh huong doi tuong (N1)", 50, 20),
        new(3, "INT3110.N1", "Co so du lieu (N1)", 45, 45),
        new(4, "INT3306.N2", "Phat trien ung dung phan tan (N2)", 40, 25),
        new(5, "INT2204.N2", "Lap trinh huong doi tuong (N2)", 50, 49),
        new(6, "INT3110.N2", "Co so du lieu (N2)", 45, 30)
    ];

    public List<CourseInfo> GetAll()
    {
        lock (_lock)
        {
            return _courses.Select(ToProto).ToList();
        }
    }

    public CourseInfo? GetById(int courseId)
    {
        lock (_lock)
        {
            var found = _courses.FirstOrDefault(c => c.Id == courseId);
            return found is null ? null : ToProto(found);
        }
    }

    public (bool Found, bool Full, CourseInfo? Course) ReserveSeat(int courseId)
    {
        lock (_lock)
        {
            var index = _courses.FindIndex(c => c.Id == courseId);
            if (index < 0) return (false, false, null);

            var current = _courses[index];
            if (current.EnrolledCount >= current.MaxCapacity)
                return (true, true, ToProto(current));

            var updated = current with { EnrolledCount = current.EnrolledCount + 1 };
            _courses[index] = updated;
            return (true, false, ToProto(updated));
        }
    }

    public (bool Found, CourseInfo? Course) ReleaseSeat(int courseId)
    {
        lock (_lock)
        {
            var index = _courses.FindIndex(c => c.Id == courseId);
            if (index < 0) return (false, null);

            var current = _courses[index];
            var updated = current with { EnrolledCount = Math.Max(0, current.EnrolledCount - 1) };
            _courses[index] = updated;
            return (true, ToProto(updated));
        }
    }

    private static CourseInfo ToProto(CourseState c) => new()
    {
        Id = c.Id,
        Code = c.Code,
        Name = c.Name,
        MaxCapacity = c.MaxCapacity,
        EnrolledCount = c.EnrolledCount,
        RemainingSeats = Math.Max(0, c.MaxCapacity - c.EnrolledCount)
    };

    private sealed record CourseState(int Id, string Code, string Name, int MaxCapacity, int EnrolledCount);
}