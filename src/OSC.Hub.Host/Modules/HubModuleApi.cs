using System.Net;

namespace OSC.Hub.Host.Modules;

internal static class HubModuleApi
{
    public static bool IsLoopback(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress is null
        || IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress);

    public static IResult? ConflictIfLocked(ModuleOperationsGate gate)
    {
        if (!gate.IsLocked)
            return null;

        var snap = gate.Snapshot();
        return Results.Json(new
        {
            ok = false,
            error = "module_operation_in_progress",
            phase = snap.Phase,
            moduleId = snap.ModuleId
        }, statusCode: StatusCodes.Status409Conflict);
    }
}
