using Telekinesis.Abstractions;

namespace Telekinesis.Cli;

/// <summary>
/// Holds back an action whose application says, through Medium, that a person must agree to it first. The caller has to
/// state that they did. That is a statement, not a proof: it stops an agent that did not ask, not one that lies.
/// </summary>
internal static class Confirmation
{
    public static async Task<ActionResult?> RefuseUnconfirmedAsync(
        BackendProvider provider, ElementRef element, bool confirmed, CancellationToken ct = default)
    {
        if (confirmed) return null;
        var backend = await provider.GetForAppAsync(element.ApplicationId, ct);
        return Check(await backend.ReadElementAsync(element, ct));
    }

    internal static ActionResult? Check(AccessibleElement element) =>
        element.RequiresConfirmation != true ? null : ActionResult.Failed(ActionPath.NativeAction,
            $"\"{element.Name}\" needs a person's yes first{(element.Risk is { } risk ? $" (risk: {risk})" : "")}. " +
            "Tell them exactly what will happen, and only if they agree repeat this with confirmed set.");
}
