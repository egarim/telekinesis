namespace Telekinesis.Abstractions;

/// <summary>
/// A backend that can take back letters a person never meant to type: the first moment of a key chord that a voice
/// assistant listens for goes to whatever window has the keyboard.
/// </summary>
public interface ITypedTextBackend
{
    /// <summary>
    /// Deletes the text right before the cursor of the focused text field, only when it is exactly one of
    /// <paramref name="typed"/>. The first that matches is deleted; when none does, nothing is touched.
    /// </summary>
    /// <param name="onlyLook">Say whether it would match, and delete nothing.</param>
    Task<ActionResult> TakeBackAsync(IReadOnlyList<string> typed, bool onlyLook = false, CancellationToken ct = default);
}
