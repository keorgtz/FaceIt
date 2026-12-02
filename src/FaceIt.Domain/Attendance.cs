namespace FaceIt.Domain;

public enum UserRole { Employee, Administrator }
public enum PunchKind { Entry, Exit }
public enum PunchMethod { Password, Face }
public enum FaceProcessor { Cpu, Gpu }
public enum StationTheme { Light, Dark }

public interface IEntity
{
    int Id { get; }
}

public interface IUser : IEntity
{
    string Username { get; }
    string DisplayName { get; }
    UserRole Role { get; }
    bool IsActive { get; }
}

public interface IAttendanceRecord : IEntity
{
    int UserId { get; }
    PunchKind Kind { get; }
    PunchMethod Method { get; }
    DateTime OccurredUtc { get; }
}

public interface IStationSettings
{
    string StationName { get; }
    bool FaceEnabled { get; }
    int CameraIndex { get; }
    string? CameraDeviceId { get; }
    string? CameraDeviceName { get; }
    double MinimumSimilarity { get; }
    FaceProcessor Processor { get; }
    int GpuIndex { get; }
    StationTheme Theme { get; }
}

public sealed class User : IUser
{
    public int Id { get; set; }
    public required string Username { get; set; }
    public required string DisplayName { get; set; }
    public required string PasswordHash { get; set; }
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public byte[]? ProtectedFace { get; set; }
}

public sealed class AttendanceRecord : IAttendanceRecord
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public PunchKind Kind { get; set; }
    public PunchMethod Method { get; set; }
    public DateTime OccurredUtc { get; set; }

    public static bool CanFollow(PunchKind requested, PunchKind? previous) => requested switch
    {
        PunchKind.Entry => previous is null or PunchKind.Exit,
        PunchKind.Exit => previous == PunchKind.Entry,
        _ => false
    };
}

public sealed class StationSettings : IEntity, IStationSettings
{
    public int Id { get; set; } = 1;
    public string StationName { get; set; } = "Estación principal";
    public bool FaceEnabled { get; set; } = true;
    public int CameraIndex { get; set; }
    public string? CameraDeviceId { get; set; }
    public string? CameraDeviceName { get; set; }
    public double MinimumSimilarity { get; set; } = 0.50;
    public FaceProcessor Processor { get; set; } = FaceProcessor.Cpu;
    public int GpuIndex { get; set; }
    public StationTheme Theme { get; set; }
}
