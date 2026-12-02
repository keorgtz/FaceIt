using FaceIt.Domain;

namespace FaceIt.Application;

public interface IUserSummary : IUser
{
    bool HasFace { get; }
}

public sealed record UserSummary(int Id, string Username, string DisplayName, UserRole Role, bool IsActive,
    bool HasFace) : IUserSummary;

public sealed record SaveUser(int? Id, string Username, string DisplayName, string Password, UserRole Role, bool IsActive);

public interface IAttendanceItem : IAttendanceRecord
{
    string DisplayName { get; }
}

public sealed record AttendanceItem(int Id, int UserId, string DisplayName, PunchKind Kind, PunchMethod Method,
    DateTime OccurredUtc) : IAttendanceItem;

public sealed record StationOptions(string StationName, bool FaceEnabled, int CameraIndex, double MinimumSimilarity,
    FaceProcessor Processor, int GpuIndex, StationTheme Theme, string? CameraDeviceId = null,
    string? CameraDeviceName = null) : IStationSettings
{
    public static StationOptions From(IStationSettings settings) => new(settings.StationName, settings.FaceEnabled,
        settings.CameraIndex, settings.MinimumSimilarity, settings.Processor, settings.GpuIndex, settings.Theme,
        settings.CameraDeviceId, settings.CameraDeviceName);
}

public sealed record FaceCandidate(int UserId, byte[] ProtectedFace);
public sealed record FaceCapture(float[] Embedding, string ProcessorLabel);
public sealed record CameraFrame(byte[] Preview, string Instruction);
public sealed record CameraDevice(string Id, string Name, int CaptureIndex);

public interface IAttendanceStore
{
    bool HasAdministrator();
    User? FindUser(string username);
    User? FindUser(int id);
    void CreateFirstAdministrator(User user);
    IReadOnlyList<UserSummary> ListUsers();
    UserSummary SaveUser(SaveUser request, string? passwordHash);
    void SaveFace(int id, byte[]? protectedFace);
    IReadOnlyList<FaceCandidate> ListFaceCandidates();
    AttendanceItem AddPunch(int userId, PunchKind kind, PunchMethod method, DateTime occurredUtc,
        byte[]? expectedFace = null);
    IReadOnlyList<AttendanceItem> ListRecentPunches();
    IReadOnlyList<AttendanceReportEntry> ListAttendance(DateTime? fromUtc, DateTime? beforeUtc, int? userId, PunchKind? kind);
    IReadOnlyList<TimelinePunch> ListTimelinePunches(int? userId, DateTime fromUtc, DateTime beforeUtc);
    StationOptions GetOptions();
    void SaveOptions(StationOptions options);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public interface IFaceTemplateProtector
{
    byte[] Protect(float[] embedding);
    float[]? TryUnprotect(byte[] template);
}

public interface IFaceCamera
{
    Task<FaceCapture> CaptureAsync(IStationSettings settings, IProgress<CameraFrame> preview,
        CancellationToken cancellationToken);
}

public interface ICameraCatalog
{
    IReadOnlyList<CameraDevice> ListDevices();
}

public sealed class AttendanceException(string message) : Exception(message);
