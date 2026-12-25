namespace CourseRegistration.Contracts;

public static class MessagingNames
{
    public const string RegistrationQueue = "coursereg.registration.jobs";
}

public sealed record AsyncRegistrationRequest(
    string StudentId,
    int CourseId,
    int Priority = 1);

public sealed record RegistrationJobMessage(
    int JobId,
    string StudentId,
    int CourseId,
    int Priority,
    DateTimeOffset SubmittedAt);

public sealed record RegistrationAcceptedResponse(
    int JobId,
    string Status,
    string StatusUrl);

public sealed record RegistrationStatusResponse(
    int JobId,
    string Status);