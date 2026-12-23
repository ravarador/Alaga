using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Tablets;

namespace Alaga.Web.App;

/// <summary>
/// The classroom calls of the Android app (Milestone 1.7, task 4, server side): one endpoint for
/// each operation of <see cref="IClassroomStore"/>, which the app's <c>ApiClassroomStore</c> calls.
/// Each one takes the unlocked session's token and the tablet's credential (docs/design/app-sign-in.md,
/// step 6) and hands over to the same <see cref="ServerClassroomStore"/> as the web tablet, so the
/// rules, tenancy and audit are the web tablet's. Entries keep the time the tablet gave them, so an
/// entry queued while offline arrives with its original time (docs/design/phase-1-spike.md, section 3).
/// </summary>
public static class AppClassroomEndpoints
{
    public static IEndpointRouteBuilder MapAppClassroomEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var classroom = endpoints.MapGroup(AppEndpoints.Prefix).DisableAntiforgery().RequireAuthorization(AppEndpoints.TabletPolicy);

        classroom.MapGet("/day", (HttpContext context, TabletService tablets, IClassroomStore store) =>
            WithSessionAsync(context, tablets, async () => TypedResults.Ok(await store.LoadDayAsync(context.RequestAborted))));
        classroom.MapPost("/entries", (ClassroomEntry entry, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.SaveAsync(entry, context.RequestAborted)));
        classroom.MapPost("/reports", (ReportEntryRecord entry, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.SaveReportAsync(entry, context.RequestAborted)));
        classroom.MapPost("/photos", (ClassroomPhotoUpload photo, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.SavePhotoAsync(photo, context.RequestAborted)));
        classroom.MapDelete("/photos/{photoId:guid}", (Guid photoId, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.RemovePhotoAsync(photoId, context.RequestAborted)));
        classroom.MapGet("/children/{childId:guid}/messages", (Guid childId, HttpContext context, TabletService tablets, IClassroomStore store) =>
            WithSessionAsync(context, tablets, async () => TypedResults.Ok(await store.LoadMessagesAsync(childId, context.RequestAborted))));
        classroom.MapPost("/children/{childId:guid}/messages", (Guid childId, MessageRequest message, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.SendMessageAsync(childId, message.Text ?? "", context.RequestAborted)));
        classroom.MapPost("/incidents", (IncidentRecord incident, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.SaveIncidentAsync(incident, context.RequestAborted)));
        classroom.MapPost("/doses", (MedicationDoseRecord dose, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.SaveDoseAsync(dose, context.RequestAborted)));
        classroom.MapPost("/observations", (ClassroomObservation observation, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.SaveObservationAsync(observation, context.RequestAborted)));
        classroom.MapPost("/notices", (AttendanceNoticeRecord notice, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.SaveNoticeAsync(notice, context.RequestAborted)));
        classroom.MapPost("/plans/{planId:guid}/read", (Guid planId, PlanReader reader, HttpContext context, TabletService tablets, IClassroomStore store) =>
            SavedAsync(context, tablets, () => store.ReadPlanAsync(planId, reader.StaffMemberId, context.RequestAborted)));
        return endpoints;
    }

    public sealed record MessageRequest(string? Text);

    /// <summary>Whom the tablet named as the reader of a child's plan.</summary>
    public sealed record PlanReader(Guid StaffMemberId);

    /// <summary>A save: its answer, saved or refused with the reason, as the web tablet gets it.</summary>
    private static Task<IResult> SavedAsync(HttpContext context, TabletService tablets, Func<Task<ClassroomSaveResult>> save) =>
        WithSessionAsync(context, tablets, async () => TypedResults.Ok(await save()));

    /// <summary>
    /// Runs a call as the unlocked tablet session: only when the session goes with the tablet's
    /// credential and still holds. A session that ends meanwhile is answered 401, like an unknown tablet.
    /// </summary>
    private static async Task<IResult> WithSessionAsync(HttpContext context, TabletService tablets, Func<Task<IResult>> call)
    {
        context.RequestServices.GetRequiredService<CurrentUser>().User = context.User;
        if (await AppEndpoints.SessionTabletAsync(context, tablets) is null)
        {
            return TypedResults.Json(new AppEndpoints.Problem(Alaga.Ratios.Localization.Words.Of(AppEndpoints.UnknownTablet)), statusCode: StatusCodes.Status401Unauthorized);
        }
        try
        {
            return await call();
        }
        catch (ClassroomLockedException locked)
        {
            return TypedResults.Json(new AppEndpoints.Problem(locked.Message), statusCode: StatusCodes.Status401Unauthorized);
        }
    }
}
